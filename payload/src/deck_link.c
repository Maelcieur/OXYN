/*
 * SwitchDeck - session USB avec OXYN.
 *
 * On réutilise le gadget UMS de la BDK pour son transport bulk EP1 IN/OUT ;
 * ses descripteurs sont remplacés dans usb_descriptors.c (classe vendeur, WinUSB).
 */

#include <string.h>

#include <bdk.h>
#include <libs/compr/lz4.h>

#include "deck_link.h"
#include "deck_proto.h"
#include "night.h"
#include "screen.h"

// Silence du PC pendant une session avant de repasser à l'attente (OXYN envoie un PING toutes les 100 ms
// au moins). L'USB reste initialisé et énuméré : c'est le PC qui réveille la Switch (DECK_CMD_WAKE), pas l'inverse.
#define CMD_TIMEOUT_MS 4000

// Hôte considéré perdu (PC éteint, câble débranché, bus en suspension, erreurs de transfert) après ce délai :
// seulement alors l'USB est désinitialisé pour attendre une nouvelle énumération.
#define HOST_LOST_MS 5000

// Les lectures synchrones de la BDK ne traitent pas les requêtes de contrôle de l'hôte
// (CLEAR_FEATURE...) : on attend donc la commande par tranches courtes (~2 µs par unité).
#define CMD_SLICE 25000 // ~50 ms.

// Délai des transferts dont le PC est déjà à l'origine (données, réponse).
#define XFER_TIMEOUT USB_XFER_SYNCED_DATA

// Batterie et état de charge : relus toutes les 5 s seulement (bus I2C lent), pas à chaque réponse (60 par seconde).
#define BATTERY_READ_MS 5000

#define BUTTONS_REBOOT (BTN_VOL_UP | BTN_VOL_DOWN)

// Contrôles de cohérence avec la BDK, faits à la compilation : le tampon USB de sortie (USB_EP_BULK_OUT_MAX_XFER
// octets à USB_EP_BULK_OUT_BUF_ADDR) doit contenir la plus grande donnée acceptée, sans dépasser l'espace 32 bits.
_Static_assert(DECK_DATA_MAX <= USB_EP_BULK_OUT_MAX_XFER, "DECK_DATA_MAX dépasse le tampon USB de sortie");
_Static_assert((unsigned long long)USB_EP_BULK_OUT_BUF_ADDR + DECK_DATA_MAX <= 0x100000000ULL, "tampon USB de sortie hors de l'espace 32 bits");
_Static_assert(DECK_ALIGN_BLOCK(DECK_SCREEN_W * DECK_SCREEN_H * 4) <= DECK_DATA_MAX, "un écran entier ne tient pas dans une commande");
_Static_assert(DECK_BLOCK_SIZE + DECK_NIGHT_IMAGE_BYTES < DECK_DATA_MAX, "un kit nuit ne tient pas dans une commande");
_Static_assert(sizeof(deck_cmd_t) <= DECK_BLOCK_SIZE && sizeof(deck_reply_t) <= DECK_BLOCK_SIZE, "bloc de commande ou de réponse trop grand");

// Crochet de btn.c (copie modifiée de la BDK) appelé à chaque tour de la boucle d'attente USB.
extern void (*btn_vol_hook)();

static usb_ops_t usb_ops;

static u8 *const out_buf = (u8 *)USB_EP_BULK_OUT_BUF_ADDR;
static u8 *const in_buf  = (u8 *)USB_EP_BULK_IN_BUF_ADDR;

// Tampon de travail des rectangles compressés qui ne font pas toute la largeur (réservé une fois).
static u8 *lz4_scratch;

// Événements tactiles en attente d'envoi au PC.
static deck_touch_ev_t touch_ev[DECK_MAX_EVENTS];
static u32 touch_ev_count;
static bool touch_down;
static u16 touch_x, touch_y;

// Vrai jusqu'à la première réponse d'une session : le PC doit alors renvoyer tout l'affichage et la luminosité.
static bool session_new;

// Écran allumé par DECK_CMD_WAKE (session normale) ; faux = nuit ou attente. Sans WAKE, aucune commande ne
// réveille la Switch.
static bool awake;

// Le PC a envoyé au moins une commande depuis la connexion (même sans réveiller l'écran).
static bool host_active;

// Joy-Con (v6) : alimentés pendant la session, ou en attente si la Switch reçoit une alimentation externe.
static bool jc_on;
static u32 jc_pressed; // Appuis accumulés depuis la dernière réponse.
static u32 jc_last;
static jc_gamepad_rpt_t *jc_pad; // État lu au dernier cycle (une seule lecture par cycle, voir _jc_update).

// Batterie lue pour les réponses.
static int bat_cached = -1;
static bool chg_cached;
static bool bat_read;
static u32 next_bat_read;

void jc_vibrate(u8 mask, u8 intensity, u16 duration_ms); // joycon.c

static void _touch_push(u16 type, u16 x, u16 y)
{
	// File pleine : un déplacement est abandonné ; un appui ou un relâchement ne l'est jamais, il prend la place
	// du dernier déplacement en attente, à défaut du plus ancien événement.
	if (touch_ev_count == DECK_MAX_EVENTS)
	{
		if (type == DECK_TOUCH_MOVE)
			return;

		u32 victim = 0;
		for (u32 i = touch_ev_count; i > 0; i--)
		{
			if (touch_ev[i - 1].type == DECK_TOUCH_MOVE)
			{
				victim = i - 1;
				break;
			}
		}
		memmove(&touch_ev[victim], &touch_ev[victim + 1], (touch_ev_count - victim - 1) * sizeof(touch_ev[0]));
		touch_ev_count--;
	}

	deck_touch_ev_t *ev = &touch_ev[touch_ev_count++];
	ev->type = type;
	ev->x = x;
	ev->y = y;
	ev->rsvd = 0;
}

static void _touch_update()
{
	touch_event_t ev;
	if (touch_poll(&ev))
		return;

	if (ev.touch)
	{
		if (!touch_down)
			_touch_push(DECK_TOUCH_DOWN, ev.x, ev.y);
		else if (ev.x != touch_x || ev.y != touch_y)
			_touch_push(DECK_TOUCH_MOVE, ev.x, ev.y);

		touch_down = true;
		touch_x = ev.x;
		touch_y = ev.y;
	}
	else if (touch_down)
	{
		// Au relâchement, seul x est fiable (voir touch.c) : on renvoie la dernière position connue.
		_touch_push(DECK_TOUCH_UP, touch_x, touch_y);
		touch_down = false;
	}
}

static void _touch_reset()
{
	touch_ev_count = 0;
	touch_down = false;
}

// Lit les Joy-Con (le pilote limite lui-même le rythme des échanges et ne bloque plus : son initialisation est
// découpée en étapes) et retient les nouveaux appuis. Appelée une seule fois par cycle, depuis _wait_cmd ; la
// réponse au PC réutilise cet état (jc_pad) sans interroger les manettes une seconde fois.
static void _jc_update()
{
	jc_pad = NULL;
	if (!jc_on)
		return;
	jc_gamepad_rpt_t *pad = joycon_poll();
	if (!pad)
		return;
	jc_pressed |= pad->buttons & ~jc_last;
	jc_last = pad->buttons;
	jc_pad = pad;
}

void deck_link_jc_power(bool on)
{
	if (on == jc_on)
		return;
	jc_on = on;
	jc_pressed = 0;
	jc_last = 0;
	jc_pad = NULL;
	if (on)
		jc_init_hw();
	else
		jc_deinit();
}

u8 jc_debug_state(bool left); // joycon.c (copie locale du pilote de la BDK)

static void _fill_jc(deck_reply_t *rpl)
{
	jc_gamepad_rpt_t *pad = jc_pad;
	if (!pad)
		return;
	rpl->jc_dbg_l = jc_debug_state(true);
	rpl->jc_dbg_r = jc_debug_state(false);
	rpl->jc_buttons = pad->buttons & 0xFFFFFF;
	rpl->jc_pressed = jc_pressed & 0xFFFFFF;
	rpl->lstick_x = pad->lstick_x;
	rpl->lstick_y = pad->lstick_y;
	rpl->rstick_x = pad->rstick_x;
	rpl->rstick_y = pad->rstick_y;
	rpl->jc_flags = (pad->conn_l ? DECK_JC_LEFT : 0) | (pad->conn_r ? DECK_JC_RIGHT : 0) | (pad->sio_mode ? DECK_JC_LITE : 0);
	rpl->jc_batt_l = pad->batt_info_l;
	rpl->jc_batt_r = pad->batt_info_r;
}

static void _battery_refresh()
{
	if (bat_read && (s32)(get_tmr_ms() - next_bat_read) < 0)
		return;

	bat_cached = screen_battery_percent();
	chg_cached = screen_charging();
	bat_read = true;
	next_bat_read = get_tmr_ms() + BATTERY_READ_MS;
}

static int _send_reply(u32 seq, u16 status)
{
	_touch_update();
	_battery_refresh();

	// Dormante : le tactile et les Joy-Con ne sont pas relayés (le PC ne montre rien à la Switch).
	if (!awake)
		touch_ev_count = 0;

	deck_reply_t *rpl = (deck_reply_t *)in_buf;
	memset(in_buf, 0, DECK_BLOCK_SIZE);

	rpl->magic    = DECK_REPLY_MAGIC;
	rpl->version  = DECK_PROTO_VERSION;
	rpl->status   = status;
	rpl->seq      = seq;
	rpl->screen_w = SCREEN_W;
	rpl->screen_h = SCREEN_H;
	rpl->battery  = bat_cached >= 0 ? bat_cached : 0xFF;
	rpl->charging = (chg_cached ? DECK_REPLY_CHARGING : 0) | (session_new ? DECK_REPLY_NEW_SESSION : 0)
		| (awake ? 0 : DECK_REPLY_ASLEEP);
	rpl->buttons  = btn_read_vol();
	rpl->ev_count = touch_ev_count;
	memcpy(rpl->ev, touch_ev, touch_ev_count * sizeof(deck_touch_ev_t));
	if (awake)
		_fill_jc(rpl);

	u32 written = 0;
	int res = usb_ops.usb_device_ep1_in_write(in_buf, DECK_BLOCK_SIZE, &written, XFER_TIMEOUT);
	if (!res)
	{
		touch_ev_count = 0;
		session_new = false;
		jc_pressed = 0;
	}

	return res;
}

// Entraînement périodique de la DRAM à 1600 MHz (obligatoire, sans effet sinon). Appelé aussi entre les blocs
// d'un long transfert : une image de 3,6 Mo dure assez longtemps pour que l'échéance tombe en plein milieu.
static void _dram_train()
{
	static u32 next_dram_train;

	if (get_tmr_ms() >= next_dram_train)
	{
		minerva_periodic_training();
		next_dram_train = get_tmr_ms() + EMC_PERIODIC_TRAIN_MS;
	}
}

// Reçoit exactement len octets (multiple de DECK_BLOCK_SIZE, déjà borné par l'appelant) par blocs : même transfert
// que usb_device_ep1_out_read_big de la BDK, mais l'entraînement de la DRAM passe entre les blocs, et la quantité
// réellement reçue est vérifiée. Renvoie 0 si tout est arrivé.
static int _read_data(u8 *dst, u32 len)
{
	u32 done = 0;
	while (done < len)
	{
		u32 chunk = MIN(len - done, (u32)USB_EP_BUFFER_MAX_SIZE);
		u32 got = 0;

		int res = usb_ops.usb_device_ep1_out_read(dst + done, chunk, &got, XFER_TIMEOUT);
		if (res)
			return res;
		if (got != chunk)
			return USB_ERROR_XFER_ERROR;

		done += chunk;
		_dram_train();
	}

	return 0;
}

static bool _rect_geometry_ok(const deck_cmd_t *cmd)
{
	u32 x = cmd->x, y = cmd->y, w = cmd->w, h = cmd->h;

	return w && h && x + w <= SCREEN_W && y + h <= SCREEN_H;
}

// La quantité de données jointe à la commande est celle que cette commande attend, ni plus ni moins (v8).
// data_len est déjà un multiple de DECK_BLOCK_SIZE et au plus DECK_DATA_MAX.
static bool _data_len_ok(const deck_cmd_t *cmd)
{
	switch (cmd->cmd)
	{
	case DECK_CMD_RECT:
	{
		if (!_rect_geometry_ok(cmd))
			return false;

		u32 raw = (u32)cmd->w * cmd->h * 4; // <= 1280 * 720 * 4 : tient dans un u32.
		if (cmd->flags & DECK_FLAG_LZ4)
			return cmd->arg >= 1 && cmd->arg < raw && cmd->data_len == DECK_ALIGN_BLOCK(cmd->arg);

		return cmd->data_len == DECK_ALIGN_BLOCK(raw);
	}

	case DECK_CMD_NIGHT:
		// Sans données : efface le kit. Sinon en-tête + image au minimum, sans dépasser le tampon.
		return !cmd->data_len || (cmd->data_len >= DECK_BLOCK_SIZE + DECK_NIGHT_IMAGE_BYTES && cmd->data_len <= DECK_DATA_MAX);

	default:
		return !cmd->data_len;
	}
}

// Un rectangle brut pleine largeur est déjà au format du tampon : on le reçoit directement dedans,
// sans copie, si son adresse respecte l'alignement exigé par l'USB. À n'appeler que si _data_len_ok().
static u8 *_rect_direct_dest(const deck_cmd_t *cmd)
{
	if (cmd->cmd != DECK_CMD_RECT || (cmd->flags & DECK_FLAG_LZ4) || cmd->x || cmd->w != SCREEN_W)
		return NULL;

	u8 *dest = (u8 *)(screen_fb() + cmd->y * SCREEN_W);
	if ((u32)dest % USB_EP_BUFFER_ALIGN)
		return NULL;

	return dest;
}

static u16 _handle_rect(const deck_cmd_t *cmd, bool received_in_place)
{
	u32 raw = (u32)cmd->w * cmd->h * 4;

	if (cmd->flags & DECK_FLAG_LZ4)
	{
		// Données compressées dans out_buf : pleine largeur, on décompresse directement dans le tampon d'écran ;
		// sinon dans le tampon de travail puis recopie. Une décompression qui ne donne pas exactement
		// w * h * 4 octets (LZ4_decompress_safe ne sort jamais du tampon donné) est refusée.
		bool full = !cmd->x && cmd->w == SCREEN_W;
		u8 *dst = full ? (u8 *)(screen_fb() + cmd->y * SCREEN_W) : lz4_scratch;
		if (!dst)
			return DECK_STATUS_BAD_RECT;

		int n = LZ4_decompress_safe((const char *)out_buf, (char *)dst, cmd->arg, raw);
		if (n < 0 || (u32)n != raw)
			return DECK_STATUS_BAD_RECT;

		if (!full)
			screen_blit(cmd->x, cmd->y, cmd->w, cmd->h, (const u32 *)dst);
	}
	else if (!received_in_place)
		screen_blit(cmd->x, cmd->y, cmd->w, cmd->h, (const u32 *)out_buf);

	if (cmd->flags & DECK_FLAG_PRESENT)
		screen_present();

	return DECK_STATUS_OK;
}

// Attend le prochain bloc commande en restant réactif (contrôle USB, boutons, tactile, heure de nuit).
// Écran allumé (awake) : un silence de CMD_TIMEOUT_MS renvoie DECK_LINK_IDLE ; sinon (nuit, attente) on attend
// sans limite. Retourne DECK_LINK_DISCONNECTED si un bloc est arrivé (à lire dans out_buf), sinon le motif d'arrêt.
// L'hôte est perdu si le bus reste en suspension (PC éteint ou câble retiré) ou en erreur HOST_LOST_MS.
// Pendant l'attente (y compris l'énumération USB de la BDK) : heure de la nuit et points de l'écran d'attente.
static void _idle_tick()
{
	night_tick();
	screen_tick();
}

static deck_link_res_t _wait_cmd(bool *received)
{
	static u32 next_jc_power_check;

	*received = false;
	u32 deadline = get_tmr_ms() + CMD_TIMEOUT_MS;
	u32 bad_since = 0; // Début de la suspension ou des erreurs en cours, 0 si le bus est sain.

	while (!awake || get_tmr_ms() < deadline)
	{
		night_tick(); // Heure de nuit, sécurité batterie (aussi en session).
		screen_tick();
		_dram_train();

		u8 btn = btn_read();
		if (btn & BTN_POWER)
			return DECK_LINK_POWER_OFF;
		if ((btn & BUTTONS_REBOOT) == BUTTONS_REBOOT)
			return awake ? DECK_LINK_REBOOT : DECK_LINK_USER_ABORT;

		// Requêtes de contrôle de l'hôte (reset, reconfiguration...). Un reset du canal bulk n'a de sens que si le PC parle.
		if (usb_ops.usbd_handle_ep0_ctrl_setup(NULL) && host_active)
			return DECK_LINK_DISCONNECTED;

		_touch_update();
		if (!awake && get_tmr_ms() >= next_jc_power_check)
		{
			deck_link_jc_power(screen_has_external_power());
			next_jc_power_check = get_tmr_ms() + 1000;
		}
		_jc_update(); // Seule interrogation des Joy-Con de ce cycle.

		bool bad = usb_ops.usb_device_get_suspended();

		// Effacé avant chaque essai : si le bloc arrive pile à l'expiration de la tranche,
		// la marque reste visible et on ne le perd pas.
		*(vu32 *)out_buf = 0;

		u32 got = 0;
		int res = usb_ops.usb_device_ep1_out_read(out_buf, DECK_BLOCK_SIZE, &got, CMD_SLICE);
		if (!res && got == DECK_BLOCK_SIZE)
		{
			*received = true;
			return DECK_LINK_DISCONNECTED;
		}
		if (res == USB_ERROR_TIMEOUT && *(vu32 *)out_buf == DECK_CMD_MAGIC)
		{
			*received = true;
			return DECK_LINK_DISCONNECTED;
		}

		if (res != USB_ERROR_TIMEOUT)
		{
			// Lecture réussie mais incomplète, ou erreur : en session une erreur de transfert est fatale ;
			// avant la première commande on laisse le temps à l'hôte de se réénumérer.
			if (host_active)
				return DECK_LINK_DISCONNECTED;

			bad = true;
			msleep(10);
		}

		if (!bad)
			bad_since = 0;
		else if (!bad_since)
			bad_since = get_tmr_ms() | 1;
		else if (get_tmr_ms() - bad_since >= HOST_LOST_MS)
			return DECK_LINK_DISCONNECTED;
	}

	return DECK_LINK_IDLE;
}

// Sert le PC tant que l'hôte est là. Seul DECK_CMD_WAKE réveille la Switch (on_connected) ; BYE ou un silence la
// remettent en attente (on_idle) sans toucher à l'USB. Retourne le motif d'arrêt de la session.
static deck_link_res_t _serve(void (*on_connected)(), void (*on_idle)())
{
	deck_link_res_t requested_action = DECK_LINK_IDLE;

	awake = false;
	host_active = false;
	session_new = false;
	_touch_reset();

	while (true)
	{
		bool received;
		deck_link_res_t wait_res = _wait_cmd(&received);
		if (!received)
		{
			if (wait_res != DECK_LINK_IDLE)
				return wait_res;

			awake = false;
			if (on_idle)
				on_idle();
			continue;
		}

		deck_cmd_t cmd;
		memcpy(&cmd, out_buf, sizeof(cmd));
		if (cmd.magic != DECK_CMD_MAGIC)
			return DECK_LINK_DISCONNECTED; // Désynchronisé : on repart d'une session propre.

		host_active = true;

		// data_len invalide en soi (non multiple de 512, ou plus grand que le tampon USB) : refusé sans rien lire.
		// La session continue ; si le PC avait vraiment envoyé des données, le bloc suivant sera désynchronisé
		// (magic invalide) et la session repartira proprement.
		if (cmd.data_len % DECK_BLOCK_SIZE || cmd.data_len > DECK_DATA_MAX)
		{
			if (_send_reply(cmd.seq, DECK_STATUS_BAD_CMD))
				return DECK_LINK_DISCONNECTED;
			continue;
		}

		// Les données sont toujours lues en entier pour rester synchronisé, même si la commande est refusée ;
		// elles ne vont dans un vrai tampon (écran, kit nuit) que si la commande est valide.
		bool len_ok = _data_len_ok(&cmd);
		u8 *direct = NULL;
		if (len_ok && cmd.cmd == DECK_CMD_NIGHT)
			direct = night_dest(cmd.data_len); // Le kit nuit est reçu directement à sa place (NULL : refusé).
		else if (len_ok && awake)
			direct = _rect_direct_dest(&cmd);

		if (cmd.data_len && _read_data(direct ? direct : out_buf, cmd.data_len))
			return DECK_LINK_DISCONNECTED;

		u16 status = DECK_STATUS_OK;
		bool refresh_idle = false; // Écran de nuit ou d'attente à redessiner (kit changé pendant que la Switch dort).
		if (!len_ok)
		{
			status = cmd.cmd == DECK_CMD_RECT ? DECK_STATUS_BAD_RECT : cmd.cmd == DECK_CMD_NIGHT ? DECK_STATUS_BAD_NIGHT : DECK_STATUS_BAD_CMD;
		}
		else
		{
			switch (cmd.cmd)
			{
			case DECK_CMD_PING:
				break;

			case DECK_CMD_WAKE:
				if (!awake)
				{
					awake = true;
					session_new = true;
					_touch_reset();
					if (on_connected)
						on_connected();
				}
				break;

			case DECK_CMD_RECT:
				status = awake ? _handle_rect(&cmd, direct != NULL) : DECK_STATUS_ASLEEP;
				break;

			case DECK_CMD_PRESENT:
				if (awake)
					screen_present();
				else
					status = DECK_STATUS_ASLEEP;
				break;

			case DECK_CMD_BRIGHTNESS:
				if (awake)
					screen_brightness(MIN(cmd.arg, 100) * 255 / 100);
				else
					status = DECK_STATUS_ASLEEP;
				break;

			case DECK_CMD_NIGHT:
				// Sans données : efface le kit (déjà invalidé par night_dest). Sans tampon (refusé), les données
				// ont été lues dans out_buf et sont ignorées.
				if (cmd.data_len && (!direct || !night_load(cmd.data_len)))
					status = DECK_STATUS_BAD_NIGHT;
				else
					refresh_idle = !awake;
				break;

			case DECK_CMD_NIGHT_TIME:
				night_set_time(cmd.arg);
				break;

			case DECK_CMD_NIGHT_BRIGHT:
				if (!night_set_brightness(cmd.arg))
					status = DECK_STATUS_BAD_NIGHT;
				break;

			case DECK_CMD_SWITCH_ACTION:
				// RCM et hekate quittent le payload : écran allumé et argument de confirmation obligatoires.
				if (!awake)
					status = DECK_STATUS_ASLEEP;
				else if ((cmd.arg >> 16) != DECK_SWITCH_CONFIRM)
					status = DECK_STATUS_BAD_CMD;
				else if ((cmd.arg & 0xFFFF) == DECK_SWITCH_ACTION_RCM)
					requested_action = DECK_LINK_ENTER_RCM;
				else if ((cmd.arg & 0xFFFF) == DECK_SWITCH_ACTION_HEKATE)
					requested_action = DECK_LINK_LAUNCH_HEKATE;
				else
					status = DECK_STATUS_BAD_CMD;
				break;

			case DECK_CMD_VIBRATE:
				// Sans effet (statut OK) si les Joy-Con sont coupés ou absents, ou sur la Switch Lite.
				if (awake && jc_on)
				{
					u32 target = (cmd.arg >> 24) & 3;
					jc_vibrate(target && target != 3 ? target : (DECK_VIBRATE_LEFT | DECK_VIBRATE_RIGHT),
						MIN((cmd.arg >> 16) & 0xFF, 100), MIN(cmd.arg & 0xFFFF, DECK_VIBRATE_MAX_MS));
				}
				break;

			case DECK_CMD_BYE:
				if (_send_reply(cmd.seq, status))
					return DECK_LINK_DISCONNECTED;

				if (awake)
				{
					awake = false;
					if (on_idle)
						on_idle();
				}
				continue;

			default:
				status = DECK_STATUS_BAD_CMD;
				break;
			}
		}

		if (_send_reply(cmd.seq, status))
			return DECK_LINK_DISCONNECTED;
		if (refresh_idle && on_idle)
			on_idle();
		if (status == DECK_STATUS_OK && requested_action != DECK_LINK_IDLE)
			return requested_action;
	}
}

deck_link_res_t deck_link_session(void (*on_connected)(), void (*on_idle)())
{
	// Contrôles à l'initialisation : adresses des tampons USB alignées, tampon de travail du LZ4 réservé.
	if ((u32)out_buf % USB_EP_BUFFER_ALIGN || (u32)in_buf % USB_EP_BUFFER_ALIGN)
		return DECK_LINK_INIT_ERROR;
	if (!lz4_scratch)
		lz4_scratch = malloc(SCREEN_W * SCREEN_H * 4); // Sans lui, seuls les rectangles compressés partiels sont refusés.

	if (hw_get_chip_id() == GP_HIDREV_MAJOR_T210)
		usb_device_get_ops(&usb_ops);
	else
		xusb_device_get_ops(&usb_ops);

	if (usb_ops.usb_device_init())
	{
		usb_ops.usbd_end(false, true);
		return DECK_LINK_INIT_ERROR;
	}

	deck_link_res_t res;

	// Attente du PC (jusqu'à ~90 s, VOL+ et VOL- pour interrompre).
	// Pendant ce temps, l'heure de nuit continue d'avancer.
	btn_vol_hook = _idle_tick;
	int enum_res = usb_ops.usb_device_enumerate(USB_GADGET_UMS);
	btn_vol_hook = NULL;
	if (enum_res)
	{
		// La BDK renvoie USER_ABORT aussi au bout des ~90 s sans PC : le menu ne s'ouvre que si VOL+ et VOL-
		// sont réellement enfoncés, sinon on relance simplement l'attente (nuit ou écran d'attente conservés).
		bool user_abort = enum_res == USB_ERROR_USER_ABORT && btn_read_vol() == (BTN_VOL_UP | BTN_VOL_DOWN);
		res = user_abort ? DECK_LINK_USER_ABORT : DECK_LINK_TIMEOUT;
		goto out;
	}

	res = _serve(on_connected, on_idle);

out:
	usb_ops.usbd_end(true, false);
	awake = false;
	host_active = false;

	return res;
}
