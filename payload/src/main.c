/*
 * SwitchDeck - payload bare-metal lancé depuis hekate.
 * Transforme la Switch en écran de dashboard et stream deck pour le PC (OXYN) :
 * le PC dessine tout et l'envoie par USB, la Switch affiche et renvoie le tactile.
 *
 * Basé sur la BDK de hekate (CTCaer), GPLv2.
 */

#include <string.h>

#include <bdk.h>

#include "deck_link.h"
#include "night.h"
#include "screen.h"

extern void pivot_stack(u32 stack_top);
extern u8 launch_reloc[], launch_reloc_end[];

static void _power_off()
{
	deck_link_jc_power(false);
	screen_brightness(0);
	power_set_state(POWER_OFF_RESET);
}

static void _reboot()
{
	deck_link_jc_power(false);
	screen_brightness(0);
	power_set_state(POWER_OFF_REBOOT);
}

static void _enter_rcm()
{
	deck_link_jc_power(false);
	screen_brightness(0);
	power_set_state(REBOOT_RCM);
}

// Attend le relâchement des boutons, au plus BUTTON_RELEASE_MS : un bouton coincé ne doit pas bloquer le payload.
#define BUTTON_RELEASE_MS 3000

static void _wait_buttons_released()
{
	u32 deadline = get_tmr_ms() + BUTTON_RELEASE_MS;
	while (btn_read() && get_tmr_ms() < deadline)
		msleep(10);
}

static bool ram_fast_ok;

// Entraîne la DRAM avec Minerva (bibliothèque de hekate sur la SD). Sans elle, la DRAM
// reste à 204 MHz : tout marche, mais les transferts d'images sont environ deux fois plus lents.
static void _ram_init()
{
	if (sd_mount())
		return;

	minerva_str_t *mtc = zalloc(sizeof(minerva_str_t));
	ram_fast_ok = !minerva_init(mtc);
	sd_end();

	// 800 MHz se passe d'entraînement périodique : idéal pendant l'attente du PC.
	if (ram_fast_ok)
		minerva_change_freq(FREQ_800);
}

// 1600 MHz pendant une session (entraînement périodique fait par deck_link), 800 MHz sinon.
static void _ram_fast(bool fast)
{
	if (ram_fast_ok)
		minerva_change_freq(fast ? FREQ_1600 : FREQ_800);
}

static bool usb_ready = true;

// Écran atténué tant qu'aucun PC ne parle : mode nuit (image + heure + batterie) si un kit a été reçu,
// sinon écran d'attente. Sans effet visible si déjà affiché.
static void _show_idle()
{
	if (usb_ready && night_valid())
		night_show();
	else
	{
		night_hide();
		screen_draw_waiting(usb_ready);
		screen_brightness(BRIGHTNESS_IDLE);
	}
}

// Le PC a dit BYE ou s'est tu : retour à l'attente, l'USB reste connecté.
static void _on_idle()
{
	deck_link_jc_power(screen_has_external_power());
	_ram_fast(false);
	_show_idle();
}

// Appelée par DECK_CMD_WAKE seulement (v8) : ni la connexion USB ni un PING ne passent ici, la Switch garde son
// écran de nuit ou d'attente tant que le PC n'a pas de vraie image à montrer.
static void _on_connected()
{
	night_hide();
	_ram_fast(true);
	screen_brightness(BRIGHTNESS_NORMAL);
	screen_draw_connected(ram_fast_ok);
	deck_link_jc_power(true);
}

// Retour à hekate : même principe que _launch_payload de hekate. Le fichier est lu dans le tas (DRAM), le
// matériel est remis dans l'état laissé par RCM, puis un relogeur recopié sous l'entrée standard des payloads
// (0x40010000) le charge à sa place et y saute. Renvoie faux (rien n'a changé) si hekate est introuvable.
#define HEKATE_ENTRY 0x40010000
#define HEKATE_MAX   0x30000     // Tient dans l'IRAM, comme la limite de hekate.
#define RELOC_STUB   0x40005000  // Zone de pile libre sous notre image : ni écrasée par hekate, ni utilisée plus tard.

static bool _launch_hekate()
{
	static const char *const paths[] = { "bootloader/update.bin", "payload.bin" };

	if (sd_mount())
		return false;

	void *buf = NULL;
	u32 size = 0;
	for (u32 i = 0; i < ARRAY_SIZE(paths) && !buf; i++)
	{
		size = 0;
		buf = sd_file_read(paths[i], &size);
		if (buf && (!size || size > HEKATE_MAX))
		{
			free(buf);
			buf = NULL;
		}
	}
	sd_end();

	if (!buf)
		return false;

	// Le relogeur copie par blocs de 16 octets.
	u32 len = ALIGN(size, 0x10);
	memcpy((void *)RELOC_STUB, launch_reloc, launch_reloc_end - launch_reloc);

	deck_link_jc_power(false);
	screen_brightness(0);
	hw_deinit(false);

	void (*reloc)(u32, u32, u32, u32) = (void *)RELOC_STUB;
	reloc((u32)buf, HEKATE_ENTRY, len, HEKATE_ENTRY);

	return true; // Inatteignable.
}

// Sans appui pendant ce délai, le menu (ouvert par erreur ?) se referme et l'attente du PC reprend.
#define MENU_TIMEOUT_MS 30000

enum { MENU_POWER_OFF, MENU_REBOOT, MENU_HEKATE, MENU_CLOSE };

// Exécute un choix du menu ; renvoie vrai si le menu doit se fermer.
static bool _menu_run(int item, int *selected, const char **note)
{
	switch (item)
	{
	case MENU_POWER_OFF:
		_power_off();
		break;
	case MENU_REBOOT:
		_reboot();
		break;
	case MENU_HEKATE:
		if (!_launch_hekate()) // Ne revient que si hekate est introuvable.
		{
			*selected = MENU_HEKATE;
			*note = "hekate introuvable sur la SD (bootloader/update.bin ou payload.bin).";
		}
		return false;
	}
	return true;
}

// Menu ouvert par VOL+ et VOL- pendant l'attente du PC : toucher un bouton, ou VOL+ / VOL- pour se déplacer
// puis POWER pour valider.
static void _menu()
{
	night_hide();
	screen_forget();
	screen_brightness(BRIGHTNESS_NORMAL);
	int selected = MENU_CLOSE;
	const char *note = NULL;
	screen_draw_menu(selected, note);
	_wait_buttons_released();

	int touched = -1; // Bouton sous le doigt depuis l'appui (validé au relâchement s'il n'a pas changé).
	u16 last_x = 0, last_y = 0;
	u32 deadline = get_tmr_ms() + MENU_TIMEOUT_MS;
	while (get_tmr_ms() < deadline)
	{
		int redraw = -1;
		u8 btn = btn_read();
		if (btn)
		{
			deadline = get_tmr_ms() + MENU_TIMEOUT_MS;
			if (btn & BTN_POWER)
			{
				_wait_buttons_released();
				if (_menu_run(selected, &selected, &note))
					break;
				redraw = selected;
			}
			else if (btn & BTN_VOL_UP)
				redraw = (selected + SCREEN_MENU_COUNT - 1) % SCREEN_MENU_COUNT;
			else if (btn & BTN_VOL_DOWN)
				redraw = (selected + 1) % SCREEN_MENU_COUNT;
			_wait_buttons_released();
		}

		touch_event_t ev;
		if (!touch_poll(&ev))
		{
			if (ev.touch)
			{
				deadline = get_tmr_ms() + MENU_TIMEOUT_MS;
				last_x = ev.x;
				last_y = ev.y;
				int hit = screen_menu_hit(ev.x, ev.y);
				if (touched == -1 && hit >= 0)
				{
					touched = hit;
					redraw = hit; // Le bouton touché s'allume tout de suite.
				}
				else if (hit != touched)
					touched = -2; // Le doigt a glissé hors du bouton : pas d'action au relâchement.
			}
			else if (touched != -1)
			{
				// Au relâchement, seul x est fiable : on garde la dernière position connue.
				if (touched >= 0 && screen_menu_hit(last_x, last_y) == touched)
				{
					if (_menu_run(touched, &selected, &note))
						break;
					redraw = selected;
				}
				touched = -1;
			}
		}

		if (redraw >= 0)
		{
			selected = redraw;
			screen_draw_menu(selected, note);
		}
		msleep(10);
	}

	_wait_buttons_released();
}

void ipl_main()
{
	hw_init();

	// Pile sous le payload, tas en DRAM, comme hekate.
	pivot_stack(IPL_LOAD_ADDR);
	heap_init((void *)IPL_HEAP_START);

	display_init();
	bpmp_clk_rate_set(BPMP_CLK_NORMAL);

	screen_init();
	night_init(_power_off); // Tampon du kit nuit réservé ici ; s'il échoue, tout kit sera refusé (BAD_NIGHT).
	touch_power_on();
	_ram_init();

	// Le bouton qui a servi à lancer le payload depuis hekate peut être encore enfoncé.
	_wait_buttons_released();

	while (true)
	{
		_show_idle();

		deck_link_res_t res = deck_link_session(_on_connected, _on_idle);
		usb_ready = res != DECK_LINK_INIT_ERROR;
		_ram_fast(false);

		switch (res)
		{
		case DECK_LINK_POWER_OFF:
			_power_off();
			break;

		case DECK_LINK_REBOOT:
			_reboot();
			break;

		case DECK_LINK_ENTER_RCM:
			_enter_rcm();
			break;

		case DECK_LINK_LAUNCH_HEKATE:
			if (!_launch_hekate())
			{
				screen_brightness(BRIGHTNESS_NORMAL);
				screen_draw_menu(MENU_HEKATE, "hekate introuvable sur la SD (bootloader/update.bin ou payload.bin).");
				msleep(3000);
			}
			break;

		case DECK_LINK_USER_ABORT:
			_menu();
			break;

		case DECK_LINK_INIT_ERROR:
			msleep(1000);
			break;

		default: // Pas de PC ou PC parti : on se remet en attente.
			break;
		}
	}
}
