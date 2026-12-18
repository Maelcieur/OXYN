/*
 * Joy-Con UART driver for Nintendo Switch
 *
 * Copyright (c) 2019-2026 CTCaer
 *
 * This program is free software; you can redistribute it and/or modify it
 * under the terms and conditions of the GNU General Public License,
 * version 2, as published by the Free Software Foundation.
 *
 * This program is distributed in the hope it will be useful, but WITHOUT
 * ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or
 * FITNESS FOR A PARTICULAR PURPOSE.  See the GNU General Public License for
 * more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <http://www.gnu.org/licenses/>.
 */

#include <string.h>

#include <input/joycon.h>
#include <gfx_utils.h>
#include <power/max17050.h>
#include <power/regulator_5v.h>
#include <soc/clock.h>
#include <soc/fuse.h>
#include <soc/gpio.h>
#include <soc/pinmux.h>
#include <soc/timer.h>
#include <soc/uart.h>
#include <soc/t210.h>

// For disabling driver when logging is enabled.
#include <libs/lv_conf.h>

#define JC_WIRED_SND_MAGIC "\x19\x01\x03"  // Type, Destination, Group.
#define JC_WIRED_RCV_MAGIC "\x19\x81\x03"  // Type, Destination, Group.

#define JC_WIRED_RPT_OUT         0x43
#define JC_WIRED_RPT_IN          0x53
#define JC_WIRED_CMD             0x91
#define JC_WIRED_HID             0x92
#define JC_WIRED_ECHO            0x93 // CMD OUT.
#define JC_WIRED_INIT_REPLY      0x94
#define JC_WIRED_HANDSHAKE       0xA5 // Enable Wired CMDs (JC_WIRED_CMD).

#define JC_HORI_INPUT_RPT_CMD    0x9A
#define JC_HORI_INPUT_RPT        0x00

#define JC_WIRED_CMD_GET_INFO    0x01
#define JC_WIRED_CMD_SET_CHARGER 0x02
#define JC_WIRED_CMD_GET_CHARGER 0x03
#define JC_WIRED_CMD_SET_ATTACH  0x04
#define JC_WIRED_CMD_GET_ATTACH  0x05
#define JC_WIRED_CMD_BATT_VOLT   0x06
#define JC_WIRED_CMD_WAKE_REASON 0x07
#define JC_WIRED_CMD_HID_CONN    0x10 // Enable HID CMDs (JC_WIRED_HID).
#define JC_WIRED_CMD_HID_DISC    0x11
#define JC_WIRED_CMD_SET_HIDRATE 0x12 // Output report rate.
#define JC_WIRED_CMD_GET_HIDRATE 0x13
#define JC_WIRED_CMD_SET_PAIRING 0x18 // Manual pairing.
#define JC_WIRED_CMD_SET_BRATE   0x20
#define JC_WIRED_CMD_ECHO_TEST   0x40

#define JC_HID_OUTPUT_RPT        0x01
#define JC_HID_RUMBLE_RPT        0x10

#define JC_HID_INPUT_RPT         0x30
#define JC_HID_SUBMCD_RPT        0x21

#define JC_HID_SUBCMD_HCI_STATE  0x06
#define  HCI_STATE_SLEEP         0x00
#define  HCI_STATE_RECONNECT     0x01
#define  HCI_STATE_PAIR          0x02
#define  HCI_STATE_HOME          0x04
#define JC_HID_SUBCMD_SPI_READ   0x10
#define  SPI_READ_OFFSET         0x20
#define JC_HID_SUBCMD_RUMBLE_CTL 0x48
#define JC_HID_SUBCMD_CHARGE_SET 0x51
#define JC_HID_SUBCMD_SND_RUMBLE 0xFF // Custom.

#define JC_SIO_OUTPUT_RPT        0x91
#define JC_SIO_INPUT_RPT         0x92
#define  JC_SIO_CMD_ACK          0x80

#define JC_SIO_CMD_INIT          0x01
#define JC_SIO_CMD_UNK02         0x02
#define JC_SIO_CMD_VER_RPT       0x03
#define JC_SIO_CMD_UNK20         0x20 // JC_WIRED_CMD_SET_BRATE
#define JC_SIO_CMD_UNK21         0x21
#define JC_SIO_CMD_UNK22         0x22
#define JC_SIO_CMD_UNK40         0x40
#define JC_SIO_CMD_STATUS        0x41
#define JC_SIO_CMD_IAP_VER       0x42


#define JC_BTN_MASK_L 0xFF2900 // 0xFFE900: with charge status.
#define JC_BTN_MASK_R 0x0056FF

#define JC_ID_L     0x01 // Joycon (L). Mask for Hori (L).
#define JC_ID_R     0x02 // Joycon (R). Mask for Hori (R).
#define JC_ID_HORI  0x20 // Mask for Hori. Actual ids: 0x21, 0x22.

#define JC_CRC8_POLY 0x8D

enum
{
	JC_STATE_START         = 0,
	JC_STATE_HANDSHAKED    = 1,
	JC_STATE_INFO_PARSED   = 2,
	JC_STATE_BRATE_CHANGED = 3,
	JC_STATE_HID_NO_CONN   = 4,
	JC_STATE_HID_CONN      = 5,
	JC_STATE_INIT_DONE     = 6
};

enum
{
	JC_BATT_EMPTY = 0,
	JC_BATT_CRIT  = 1, // 3300 - 3599 mV.
	JC_BATT_LOW   = 2, // 3600 - 3759 mV.
	JC_BATT_MID   = 3, // 3760 - 3899 mV.
	JC_BATT_FULL  = 4  // 3900 - 4200 mV.
};

#define JC_CHRG_CFG_SUPL0 0x00 // 100 OFF.
#define JC_CHRG_CFG_SUPL1 0x10 // EN2 OFF.
#define JC_CHRG_CFG_100MA 0x04 // 100 ON.
#define JC_CHRG_CFG_200MA 0x14 // EN2 ON.

enum
{
	JC_CHRG_STATE_INIT = 0,
	JC_CHRG_STATE_OFF  = 1, // Regulator OFF.
	JC_CHRG_STATE_SUPL = 2, // JC_CHRG_CFG_SUPL0.
	JC_CHRG_STATE_SLOW = 3, // JC_CHRG_CFG_100MA.
	JC_CHRG_STATE_FAST = 4, // JC_CHRG_CFG_200MA.
};

static const u8 _sio_init[] = {
	JC_SIO_OUTPUT_RPT, JC_SIO_CMD_INIT,
	0x00, 0x00, 0x00, 0x00, 0x00, 0x95
};

static const u8 _sio_set_rpt_version[] = {
	JC_SIO_OUTPUT_RPT, JC_SIO_CMD_VER_RPT,
	// old fw:   0x00, 0x0D (0.13). New 3.4.
	// force_update_en:      0x01
	0x00, 0x00, 0x03, 0x04, 0x00, 0xDA
};

// Every 8ms.
static const u8 _sio_pad_status[] = {
	JC_SIO_OUTPUT_RPT, JC_SIO_CMD_STATUS,
	0x00, 0x00, 0x00, 0x00, 0x00, 0xB0
};

static const u8 _jc_init_wake[] = {
	0xA1, 0xA2, 0xA3, 0xA4
};

static const u8 _jc_init_handshake[] = {
	0x19, 0x01, 0x03, 0x07, 0x00,           // Uart header.
	JC_WIRED_HANDSHAKE, 0x02,               // Cmd and Replay echo.
	0x01, 0x7E, 0x00, 0x00, 0x00            // Handshake magic.
};

static const u8 _jc_init_get_info[]  = {
	0x19, 0x01, 0x03, 0x07, 0x00,           // Uart header.
	JC_WIRED_CMD, JC_WIRED_CMD_GET_INFO,    // Cmd and subcmd.
	0x00, 0x00, 0x00, 0x00,  0x24           // Hdr crc.
};

static const u8 _jc_init_switch_brate[]  = {
	0x19, 0x01, 0x03, 0x0F, 0x00,           // Uart header.
	JC_WIRED_CMD, JC_WIRED_CMD_SET_BRATE,   // Cmd and subcmd.
	0x08, 0x00, 0x00, 0xBD,  0xB1,          // Subcmd data size, data crc and hdr crc.
	// Baudrate 3 megabaud.
	0xC0, 0xC6, 0x2D, 0x00, 0x00, 0x00, 0x00, 0x00
};

static const u8 _jc_init_hid_disconnect[]  = {
	0x19, 0x01, 0x03, 0x07, 0x00,           // Uart header.
	JC_WIRED_CMD, JC_WIRED_CMD_HID_DISC,    // Cmd and subcmd.
	0x00, 0x00, 0x00, 0x00,  0x0E           // Hdr crc.
};

static const u8 _jc_init_set_hid_rate[]  = {
	0x19, 0x01, 0x03, 0x0B, 0x00,           // Uart header.
	JC_WIRED_CMD, JC_WIRED_CMD_SET_HIDRATE, // Cmd and subcmd.
	0x04, 0x00, 0x00, 0x12,  0xA6,          // Subcmd data size, data crc and hdr crc.
	// Output report rate 15 ms. (5/10/15 supported).
	0x0F, 0x00, 0x00, 0x00

	// 5 ms.
	// 0x04, 0x00, 0x00, 0x0E, 0xD5,
	// 0x05, 0x00, 0x00, 0x00
};

static const u8 _jc_init_hid_connect[]  = {
	0x19, 0x01, 0x03, 0x07, 0x00,           // Uart header.
	JC_WIRED_CMD, JC_WIRED_CMD_HID_CONN,    // Cmd and subcmd.
	0x00, 0x00, 0x00, 0x00, 0x3D            // Hdr crc.
};

static const u8 _jc_nx_pad_status[]  = {
	0x19, 0x01, 0x03, 0x08, 0x00,           // Uart header.
	JC_WIRED_HID, 0x00,                     // Cmd.
	0x01, 0x00, 0x00, 0x69,  0x2D,          // Subcmd data size, data crc and hdr crc.
	// Contents do not matter.
	0x1F
};

static const u8 _jc_hori_pad_status[] = {
	0x19, 0x01, 0x03, 0x07, 0x00,           // Uart header.
	JC_HORI_INPUT_RPT_CMD, 0x01,            // Hori cmd and hori subcmd.
	0x00, 0x00, 0x00, 0x00, 0x48            // Hdr crc.
};

// code: Channel code. vibc: Vibration code.
typedef struct
{
	u32 rsvd   :20;
	u32 code_hi:5;
	u32 code_lo:5;
	u32 fmt    :2; // Must be 1.
} jc_rumble_fmt1_t;

typedef struct
{
	u32 rsvd   :2;
	u32 freq_hi:7;
	u32 amp_hi :7;
	u32 freq_lo:7;
	u32 amp_lo :7;
	u32 fmt    :2; // Must be 1.
} jc_rumble_fmt1_28bit_t;

typedef struct
{
	u32 rdvd   :10;
	u32 vibc_hi:5;
	u32 vibc_lo:5;
	u32 code_hi:5;
	u32 code_lo:5;
	u32 fmt    :2; // Must be 2.
} jc_rumble_fmt2_t;

typedef struct
{
	u32 is_high :1;
	u32 freq    :7;
	u32 vibc_hi1:5;
	u32 vibc_lo1:5;
	u32 vibc_hi0:5; // vibc_lo0 if is_high.
	u32 amp     :7;
	u32 fmt     :2; // Must be 2.
} jc_rumble_fmt2_14bit_t;

typedef struct
{
	u32 vibc_hi1:5;
	u32 vibc_lo1:5;
	u32 vibc_hi0:5;
	u32 vibc_lo0:5;
	u32 code_hi :5;
	u32 code_lo :5;
	u32 fmt     :2; // Must be 3.
} jc_rumble_fmt3_t;

typedef struct
{
	u32 is_high:1;
	u32 is_7bit:1;
	u32 is_fm  :1;
	u32 vibc_hi1:5;
	u32 vibc_lo1:5;
	u32 vibc_hi0:5;
	u32 vibc_lo0:5;
	u32 amfm    :7;
	u32 fmt     :2; // Must be 1 (not 3).
} jc_rumble_fmt3_7bit_t;

typedef struct _jc_rumble_t
{
	union {
		jc_rumble_fmt1_t       fmt1;
		jc_rumble_fmt1_28bit_t fmt1_28b;
		jc_rumble_fmt3_7bit_t  fmt3_7b;
		jc_rumble_fmt2_t       fmt2;
		jc_rumble_fmt2_14bit_t fmt2_14b;
		jc_rumble_fmt3_t       fmt3;
		u32 r32;
		u8  r8[4];
	};
} __attribute__((packed)) jc_rumble_t;

typedef struct _jc_uart_hdr_t
{
	u8  magic[3]; // Type, Destination, Group.
	u16 total_size;
} __attribute__((packed)) jc_uart_hdr_t;

typedef struct _jc_wired_hdr_t
{
	jc_uart_hdr_t uart_hdr;
	u8  cmd;
	u8  subcmd;
	u16 payload_size;
	// As out, cmd exists query. For JC_WIRED_CMD_SET_PAIRING: 1-4 pairing step.
	// As in, 0xF: exists. For JC_WIRED_CMD_SET_HIDRATE: 1 wrong rate.
	u8  status;
	u8  crc_payload;
	u8  crc_hdr;
	u8  payload[];
} __attribute__((packed)) jc_wired_hdr_t;

typedef struct _jc_hid_out_rpt_t
{
	u8 cmd;
	u8 pkt_id;
	jc_rumble_t rumble[2];
	u8 subcmd;
	u8 subcmd_data[];
} __attribute__((packed)) jc_hid_out_rpt_t;

typedef struct _jc_hid_in_rpt_t
{
	u8  cmd;
	u8  pkt_id;      // Latency timer. 5 ms lsb (every 4 x 1.25 ms).
	u8  conn_info:4; // Connection detect.
	u8  batt_info:4; // Power info.
	u16 btn_right:12;
	u16 btn_left:12;
	u16 stick_left_x:12;
	u16 stick_left_y:12;
	u16 stick_right_x:12;
	u16 stick_right_y:12;
	u8  vib_decider; // right:4, left:4 (bit3 en, bit2-0 buffer avail).
	u8  submcd_ack;
	u8  subcmd;
	u8  subcmd_data[];
} __attribute__((packed)) jc_hid_in_rpt_t;

typedef struct _jc_hid_out_spi_read_t
{
	u32 addr;
	u8  size;
} __attribute__((packed)) jc_hid_out_spi_read_t;

typedef struct _jc_hid_in_spi_read_t
{
	u32 addr;
	u8  size;
	u8  data[];
} __attribute__((packed)) jc_hid_in_spi_read_t;

typedef struct _jc_hid_in_pair_data_t
{
	u8  magic;
	u8  size;
	u16 checksum;
	u8  mac[6];
	u8  ltk[16];
	u8  pad0[10];
	u8  bt_caps; // bit3: Secure conn supported host, bit5: Paired to TBFC supported host, bit6: iTBFC page supported
	u8  pad1;
} __attribute__((packed)) jc_hid_in_pair_data_t;

typedef struct _jc_sio_out_rpt_t
{
	u8  cmd;
	u8  subcmd;
	u16 payload_size;
	u8  data[2];
	u8  crc_payload;
	u8  crc_hdr;
	u8  payload[];
} __attribute__((packed)) jc_sio_out_rpt_t;

typedef struct _jc_sio_in_rpt_t
{
	u8  cmd;
	u8  subcmd;
	u16 payload_size;
	u8  status;
	u8  unk;
	u8  crc_payload;
	u8  crc_hdr;
	u8  payload[];
} __attribute__((packed)) jc_sio_in_rpt_t;

typedef struct _jc_hid_in_sixaxis_rpt_t
{
	s16 acc_x;
	s16 acc_y;
	s16 acc_z;
	s16 gyr_x;
	s16 gyr_y;
	s16 gyr_z;
} __attribute__((packed)) jc_hid_in_sixaxis_rpt_t;

typedef struct _jc_sio_hid_in_rpt_t
{
	u8  type;
	u8  pkt_id; // Latency timer.
	u8  unk;
	u16 btn_right:12;
	u16 btn_left:12;
	u16 stick_left_x:12;
	u16 stick_left_y:12;
	u16 stick_right_x:12;
	u16 stick_right_y:12;
	u8  sixaxis_rpt; // bit0-3: report num. bit4-7: imu type.
	// Each report is 800 us?
	jc_hid_in_sixaxis_rpt_t sixaxis[15];
} __attribute__((packed)) jc_sio_hid_in_rpt_t;

typedef struct _jc_dev_t
{
	u8   buf[0x100];
	u8   uart;
	u8   type;
	u8   state;
	u8   pkt_id;
	bool detected;
	bool connected;
	bool sio_mode;
	bool rumble_sent;
	bool charger_req;
	u32  last_received_time; // Reset with JC_WIRED_CMD_HID_CONN/JC_WIRED_HID. If exceeded HID mode disconnects.
	u32  last_status_req_time;
	u32  last_chrger_chk_time;
	u8   init_step;    // SwitchDeck : étape de l'initialisation non bloquante (JC_INIT_*).
	u8   init_retries;
	u32  init_next;    // Heure de la prochaine étape.
	bool vib_on;       // SwitchDeck : vibration en cours.
	u32  vib_off_time;
	u8   mac[6];
} jc_dev_t;

static jc_dev_t jc_l = {0};
static jc_dev_t jc_r = {0};

static bool jc_init_done = false;

static jc_gamepad_rpt_t jc_gamepad;

static void _jc_rcv_pkt(jc_dev_t *jc);

static u8 _jc_crc(const u8 *data, u16 len)
{
	u8 crc = 0;
	for (u16 i = 0; i < len; i++)
	{
		crc ^= data[i];
		for (u16 j = 0; j < 8; j++)
		{
			if ((crc & 0x80) != 0)
				crc = (u8)((crc << 1) ^ JC_CRC8_POLY);
			else
				crc <<= 1;
		}
	}
	return crc;
}

static void _jc_power_supply(u8 uart, bool enable)
{
	if (enable)
	{
		if (regulator_5v_get_dev_enabled(1 << uart))
			return;

		regulator_5v_enable(1 << uart);

		if (jc_gamepad.sio_mode)
			return;

		if (jc_init_done)
		{
			if (uart == UART_C)
				gpio_write(GPIO_PORT_CC, GPIO_PIN_3, GPIO_HIGH);
			else
				gpio_write(GPIO_PORT_K, GPIO_PIN_3, GPIO_HIGH);
			return;
		}

		if (uart == UART_C)
		{
			// Joy-Con(L) Charge Enable.
			PINMUX_AUX(PINMUX_AUX_SPDIF_IN) = PINMUX_PULL_DOWN | 1;
			gpio_direction_output(GPIO_PORT_CC, GPIO_PIN_3, GPIO_HIGH);
		}
		else
		{
			// Joy-Con(R) Charge Enable.
			PINMUX_AUX(PINMUX_AUX_GPIO_PK3) = PINMUX_DRIVE_4X | PINMUX_PULL_DOWN | 2;
			gpio_direction_output(GPIO_PORT_K, GPIO_PIN_3, GPIO_HIGH);
		}
	}
	else
	{
		if (!regulator_5v_get_dev_enabled(1 << uart))
			return;

		regulator_5v_disable(1 << uart);

		if (jc_gamepad.sio_mode)
			return;

		if (uart == UART_C)
			gpio_write(GPIO_PORT_CC, GPIO_PIN_3, GPIO_LOW);
		else
			gpio_write(GPIO_PORT_K, GPIO_PIN_3, GPIO_LOW);
	}
}

static void _jc_rail_detect()
{
	// Turn on Joy-Con detect. (UARTB/C TX). UART CTS also if HW flow control and irq is enabled.
	PINMUX_AUX(PINMUX_AUX_UART2_TX) = PINMUX_INPUT_ENABLE;
	PINMUX_AUX(PINMUX_AUX_UART3_TX) = PINMUX_INPUT_ENABLE;
	gpio_direction_input(GPIO_PORT_G, GPIO_PIN_0);
	gpio_direction_input(GPIO_PORT_D, GPIO_PIN_1);
	usleep(20);

	//! HW BUG: Unlatch gpio buffer.
	(void)gpio_read(GPIO_PORT_H, GPIO_PIN_6);
	(void)gpio_read(GPIO_PORT_E, GPIO_PIN_6);

	// Read H6/E6 which are shared with UART TX pins.
	jc_r.detected = !gpio_read(GPIO_PORT_H, GPIO_PIN_6);
	jc_l.detected = !gpio_read(GPIO_PORT_E, GPIO_PIN_6);

	// Turn off Joy-Con detect. (UARTB/C TX).
	PINMUX_AUX(PINMUX_AUX_UART2_TX) = 0;
	PINMUX_AUX(PINMUX_AUX_UART3_TX) = 0;
	gpio_config(GPIO_PORT_G, GPIO_PIN_0, GPIO_MODE_SPIO);
	gpio_config(GPIO_PORT_D, GPIO_PIN_1, GPIO_MODE_SPIO);
	usleep(20);
}

static void _jc_conn_check()
{
	if (jc_gamepad.sio_mode)
	{
		//! TODO: Is there a way to detect a broken Sio?
		jc_l.detected = true;

		return;
	}

	_jc_rail_detect();

	// Check if a Joy-Con was disconnected.
	if (!jc_l.detected)
	{
		jc_l.pkt_id = 0;

		jc_l.connected   = false;
		jc_l.rumble_sent = false;
		jc_l.charger_req = false;
		jc_l.last_received_time = 0;

		jc_gamepad.conn_l = false;

		jc_gamepad.batt_info_l    = 0;
		jc_gamepad.batt_chrg_l    = 0;
		jc_gamepad.bt_conn_l.type = 0;
		jc_gamepad.buttons &= ~JC_BTN_MASK_L;
	}

	if (!jc_r.detected)
	{
		jc_r.pkt_id = 0;

		jc_r.connected   = false;
		jc_r.rumble_sent = false;
		jc_r.charger_req = false;
		jc_r.last_received_time = 0;

		jc_gamepad.conn_r = false;

		jc_gamepad.batt_info_r    = 0;
		jc_gamepad.batt_chrg_r    = 0;
		jc_gamepad.bt_conn_r.type = 0;
		jc_gamepad.buttons &= ~JC_BTN_MASK_R;
	}
}

static void _joycon_send_raw(u8 uart_port, const u8 *buf, u16 size)
{
	uart_send(uart_port, buf, size);
	uart_wait_xfer(uart_port, UART_TX_IDLE);
}

static u16 _jc_packet_add_uart_hdr(jc_wired_hdr_t *rpt, u8 cmd, u8 subcmd, u16 payload_size, bool crc)
{
	memcpy(rpt->uart_hdr.magic, JC_WIRED_SND_MAGIC, sizeof(rpt->uart_hdr.magic));

	rpt->uart_hdr.total_size = sizeof(jc_wired_hdr_t) - sizeof(jc_uart_hdr_t) + payload_size;
	rpt->cmd = cmd;
	rpt->subcmd = subcmd;
	rpt->payload_size = payload_size; // Only used if JC_WIRED_CMD.

	// Only calculated if JC_WIRED_CMD/JC_WIRED_HID and result never checked?
	// if (payload_size)
	// 	rpt->crc_payload = crc ? _jc_crc(rpt->payload, payload_size) : 0;

	// Only calculated if JC_WIRED_CMD/JC_WIRED_HID/JC_WIRED_HANDSHAKE and result only checked on HORI.
	rpt->crc_hdr = crc ? _jc_crc(&rpt->cmd, sizeof(jc_wired_hdr_t) - sizeof(jc_uart_hdr_t) - 1) : 0;

	return (rpt->uart_hdr.total_size + sizeof(jc_uart_hdr_t));
}

static u16 _jc_hid_output_rpt_craft(jc_wired_hdr_t *rpt, const u8 *payload, u16 payload_size, bool crc)
{
	if (payload)
		memcpy(rpt->payload, payload, payload_size);

	return _jc_packet_add_uart_hdr(rpt, JC_WIRED_HID, 0, payload_size, crc);
}

static void _jc_send_hid_output_rpt(jc_dev_t *jc, jc_hid_out_rpt_t *hid_pkt, u16 size, bool crc)
{
	u8 rpt[0x50];
	memset(rpt, 0, sizeof(rpt));

	hid_pkt->pkt_id = (jc->pkt_id++ & 0xF);
	u32 rpt_size = _jc_hid_output_rpt_craft((jc_wired_hdr_t *)rpt, (u8 *)hid_pkt, size, crc);

	_joycon_send_raw(jc->uart, rpt, rpt_size);
}

static void _jc_send_hid_cmd(jc_dev_t *jc, u8 subcmd, const u8 *data, u16 size)
{
	static const u8 rumble_mute[8] = { 0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40 };
	static const u8 rumble_init[8] = { 0xc2, 0xc8, 0x03, 0x72, 0xc2, 0xc8, 0x03, 0x72 };

	u8 temp[0x30] = {0};

	jc_hid_out_rpt_t *hid_pkt = (jc_hid_out_rpt_t *)temp;
	memcpy(hid_pkt->rumble, rumble_mute, sizeof(rumble_mute));

	if (subcmd == JC_HID_SUBCMD_SND_RUMBLE)
	{
		bool send_r_rumble = jc_r.connected && !jc_r.rumble_sent;
		bool send_l_rumble = jc_l.connected && !jc_l.rumble_sent;

		// Enable rumble.
		hid_pkt->cmd    = JC_HID_OUTPUT_RPT;
		hid_pkt->subcmd = JC_HID_SUBCMD_RUMBLE_CTL;
		hid_pkt->subcmd_data[0] = 1;
		if (send_r_rumble)
			_jc_send_hid_output_rpt(&jc_r, hid_pkt, 0x10, false);
		if (send_l_rumble)
			_jc_send_hid_output_rpt(&jc_l, hid_pkt, 0x10, false);

		msleep(15);

		if (send_r_rumble)
			_jc_rcv_pkt(&jc_r);
		if (send_l_rumble)
			_jc_rcv_pkt(&jc_l);

		// Send rumble.
		hid_pkt->cmd = JC_HID_RUMBLE_RPT;
		memcpy(hid_pkt->rumble, rumble_init, sizeof(rumble_init));
		if (send_r_rumble)
			_jc_send_hid_output_rpt(&jc_r, hid_pkt, 10, false);
		if (send_l_rumble)
			_jc_send_hid_output_rpt(&jc_l, hid_pkt, 10, false);

		msleep(15);

		// Mute rumble.
		hid_pkt->cmd = JC_HID_RUMBLE_RPT;
		memcpy(hid_pkt->rumble, rumble_mute, sizeof(rumble_mute));
		if (send_r_rumble)
			_jc_send_hid_output_rpt(&jc_r, hid_pkt, 10, false);
		if (send_l_rumble)
			_jc_send_hid_output_rpt(&jc_l, hid_pkt, 10, false);
	}
	else
	{
		bool crc_needed = jc->type & JC_ID_HORI;

		hid_pkt->cmd    = JC_HID_OUTPUT_RPT;
		hid_pkt->subcmd = subcmd;
		if (data)
			memcpy(hid_pkt->subcmd_data, data, size);

		_jc_send_hid_output_rpt(jc, hid_pkt, sizeof(jc_hid_out_rpt_t) + size, crc_needed);
	}
}

static void _jc_parse_input(jc_dev_t *jc, const jc_hid_in_rpt_t *hid_pkt)
{
	u32 btn_tmp;
	btn_tmp = hid_pkt->btn_right | hid_pkt->btn_left << 12;

	if (jc->type & JC_ID_L)
	{
		jc_gamepad.buttons &= ~JC_BTN_MASK_L;
		jc_gamepad.buttons |= (btn_tmp & JC_BTN_MASK_L);

		jc_gamepad.lstick_x = hid_pkt->stick_left_x;
		jc_gamepad.lstick_y = hid_pkt->stick_left_y;

		jc_gamepad.batt_info_l = hid_pkt->batt_info;
	}
	else if (jc->type & JC_ID_R)
	{
		jc_gamepad.buttons &= ~JC_BTN_MASK_R;
		jc_gamepad.buttons |= (btn_tmp & JC_BTN_MASK_R);

		jc_gamepad.rstick_x = hid_pkt->stick_right_x;
		jc_gamepad.rstick_y = hid_pkt->stick_right_y;

		jc_gamepad.batt_info_r = hid_pkt->batt_info;
	}
}

static void _jc_parse_wired_hid(jc_dev_t *jc, const u8 *packet, int size)
{
	const jc_hid_in_rpt_t *hid_pkt = (jc_hid_in_rpt_t *)packet;

	switch (hid_pkt->cmd)
	{
	case JC_HORI_INPUT_RPT:
		if (!(jc->type & JC_ID_HORI))
			return;

	case JC_HID_INPUT_RPT:
		// Discard incomplete hid packets.
		if (size < 12)
			break;

		_jc_parse_input(jc, hid_pkt);

		jc_gamepad.conn_l = jc_l.connected;
		jc_gamepad.conn_r = jc_r.connected;
		break;

	case JC_HID_SUBMCD_RPT:
		// Paquet trop court pour porter l'en-tête des sous-commandes : ignoré.
		if (size < (int)sizeof(jc_hid_in_rpt_t))
			break;

		if (hid_pkt->subcmd == JC_HID_SUBCMD_SPI_READ)
		{
			// Réponse de lecture SPI : en-tête + adresse/taille + les 0x1A octets d'appairage lus plus bas.
			if (size < (int)(sizeof(jc_hid_in_rpt_t) + sizeof(jc_hid_in_spi_read_t) + 0x1A))
				break;

			jc_bt_conn_t *bt_conn;

			if (jc->type & JC_ID_L)
				bt_conn = &jc_gamepad.bt_conn_l;
			else
				bt_conn = &jc_gamepad.bt_conn_r;

			jc_hid_in_spi_read_t  *spi_info  = (jc_hid_in_spi_read_t *)hid_pkt->subcmd_data;
			jc_hid_in_pair_data_t *pair_data = (jc_hid_in_pair_data_t *)spi_info->data;

			// Check if the reply is pairing info.
			if (spi_info->size == 0x1A && pair_data->magic == 0x95 && pair_data->size == 0x22)
			{
				bt_conn->type = jc->type;

				memcpy(bt_conn->mac, jc->mac, 6);
				memcpy(bt_conn->host_mac, pair_data->mac, 6);
				for (u32 i = 16; i > 0; i--)
					bt_conn->ltk[16 - i] = pair_data->ltk[i - 1];
			}
		}
		else if (hid_pkt->subcmd == JC_HID_SUBCMD_CHARGE_SET)
			jc->charger_req = false;

		_jc_parse_input(jc, hid_pkt);

		break;

	default:
		break;
	}
}

static void _jc_parse_wired_init(jc_dev_t *jc, const jc_wired_hdr_t *pkt, int size)
{
	// Discard empty packets.
	if (size <= 0)
		return;

	const u8 *payload = pkt->payload;

	switch (pkt->subcmd)
	{
	case JC_WIRED_CMD_GET_INFO:
		// Le type et l'adresse (7 octets) doivent être dans le paquet reçu.
		if ((int)(size - sizeof(jc_wired_hdr_t)) < 7)
			break;

		if (!pkt->status)
		{
			for (int i = 6; i > 0; i--)
			jc->mac[6 - i] = payload[i];
			jc->type = payload[0];
			jc->state = JC_STATE_INFO_PARSED;
		}
		break;

	case JC_WIRED_CMD_SET_BRATE:
		if (!pkt->status)
			jc->state = JC_STATE_BRATE_CHANGED;
		break;

	case JC_WIRED_CMD_HID_DISC:
		if (pkt->status == 0xF)
			jc->state = JC_STATE_HID_NO_CONN;
		break;

	case JC_WIRED_CMD_HID_CONN:
		if (!pkt->status)
			jc->state = JC_STATE_HID_CONN;
		break;

	case JC_WIRED_CMD_SET_HIDRATE:
		jc->state = JC_STATE_INIT_DONE;
		jc->connected = true;
		break;

	default:
		break;
	}
}

static void _jc_uart_pkt_parse(jc_dev_t *jc, const jc_wired_hdr_t *pkt, int size)
{
	switch (pkt->cmd)
	{
	case JC_HORI_INPUT_RPT_CMD:
	case JC_WIRED_HID:
		_jc_parse_wired_hid(jc, pkt->payload, size - sizeof(jc_wired_hdr_t));
		break;

	case JC_WIRED_INIT_REPLY:
		_jc_parse_wired_init(jc, pkt, size);
		break;

	case JC_WIRED_HANDSHAKE:
		jc->state = JC_STATE_HANDSHAKED;
		break;

	default:
		break;
	}

	jc->last_received_time = get_tmr_ms();
}

static void _jc_sio_parse_payload(jc_dev_t *jc, u8 cmd, const u8 *payload, int size)
{
	switch (cmd)
	{
	case JC_SIO_CMD_STATUS:
		// Discard incomplete packets.
		if (size < 12)
			break;

		jc_sio_hid_in_rpt_t *hid_pkt = (jc_sio_hid_in_rpt_t *)payload;
		jc_gamepad.buttons = hid_pkt->btn_right | hid_pkt->btn_left << 12;
		jc_gamepad.home    = !gpio_read(GPIO_PORT_V, GPIO_PIN_3);

		jc_gamepad.lstick_x = hid_pkt->stick_left_x;
		jc_gamepad.lstick_y = hid_pkt->stick_left_y;
		jc_gamepad.rstick_x = hid_pkt->stick_right_x;
		jc_gamepad.rstick_y = hid_pkt->stick_right_y;

		jc_gamepad.batt_info_l = jc_l.connected;
		jc_gamepad.batt_info_r = gpio_read(GPIO_PORT_E, GPIO_PIN_7); // Set IRQ status.

		jc_gamepad.conn_l = jc_l.connected;
		jc_gamepad.conn_r = jc_l.connected;
		break;

	default:
		break;
	}
}

static void _jc_sio_uart_pkt_parse(jc_dev_t *jc, const jc_sio_in_rpt_t *pkt, int size)
{
	if (pkt->crc_hdr != _jc_crc((u8 *)pkt, sizeof(jc_sio_in_rpt_t) - 1))
		return;

	u8 cmd = pkt->subcmd & (~JC_SIO_CMD_ACK);
	switch (cmd)
	{
	case JC_SIO_CMD_INIT:
		if (!pkt->status)
			jc->state = JC_STATE_HANDSHAKED;
		break;

	case JC_SIO_CMD_VER_RPT:
		if (!pkt->status)
			jc->state = JC_STATE_HID_CONN;
		break;

	case JC_SIO_CMD_IAP_VER:
	case JC_SIO_CMD_STATUS:
		_jc_sio_parse_payload(jc, cmd, pkt->payload, size - sizeof(jc_sio_in_rpt_t));
		break;

	case JC_SIO_CMD_UNK02:
	case JC_SIO_CMD_UNK20:
	case JC_SIO_CMD_UNK21:
	case JC_SIO_CMD_UNK22:
	case JC_SIO_CMD_UNK40:
	default:
		break;
	}

	jc->last_received_time = get_tmr_ms();
}

static void _jc_rcv_pkt(jc_dev_t *jc)
{
	if (!jc->detected)
		return;

	u32 len = uart_recv(jc->uart, (u8 *)jc->buf, sizeof(jc->buf));
	if (len > sizeof(jc->buf))
		len = sizeof(jc->buf); // Jamais plus que ce qui est réellement dans le tampon.
	if (len < sizeof(jc_sio_in_rpt_t))
		return;

	// For Joycon, check uart reply magic. L'en-tête complet doit être présent avant de lire ses champs.
	jc_wired_hdr_t *jc_pkt = (jc_wired_hdr_t *)jc->buf;
	if (!jc->sio_mode && !memcmp(jc_pkt->uart_hdr.magic, JC_WIRED_RCV_MAGIC, sizeof(jc_pkt->uart_hdr.magic)))
	{
		if (len >= sizeof(jc_wired_hdr_t))
			_jc_uart_pkt_parse(jc, jc_pkt, len);

		return;
	}

	// For Sio, check uart output report and command ack.
	jc_sio_in_rpt_t *sio_pkt = (jc_sio_in_rpt_t *)(jc->buf);
	if (jc->sio_mode && sio_pkt->cmd == JC_SIO_INPUT_RPT && (sio_pkt->subcmd & JC_SIO_CMD_ACK) == JC_SIO_CMD_ACK)
	{
		_jc_sio_uart_pkt_parse(jc, sio_pkt, len);

		return;
	}
}

static bool _jc_handle_charging(jc_dev_t *jc)
{
	if (jc->last_chrger_chk_time > get_tmr_ms())
		return false;

	jc->last_chrger_chk_time = get_tmr_ms() + 5000;

	u8 old_mode, batt_now;
	if (jc->uart == UART_B)
	{
		batt_now = jc_gamepad.batt_info_r;
		old_mode = jc_gamepad.batt_chrg_r;
	}
	else
	{
		batt_now = jc_gamepad.batt_info_l;
		old_mode = jc_gamepad.batt_chrg_l;
	}

	// Let battery level settle if init.
	u8 new_mode = old_mode;
	if (!old_mode)
	{
		new_mode = JC_CHRG_STATE_SUPL;
		if ((batt_now >> 1) <= JC_BATT_LOW)
			new_mode = JC_CHRG_STATE_SLOW;

		goto set_mode;
	}

	// Resend if no reply.
	if (jc->charger_req)
		goto set_mode;

	// Power supply control based on battery levels and charging.
	switch (batt_now >> 1)
	{
	case JC_BATT_EMPTY:
	case JC_BATT_CRIT:
	case JC_BATT_LOW:
		new_mode = JC_CHRG_STATE_SLOW;
		break;

	case JC_BATT_MID:
		if (!(batt_now & 1))
			new_mode = JC_CHRG_STATE_SUPL;
		break;

	case JC_BATT_FULL:
		new_mode = JC_CHRG_STATE_OFF;
		break;
	}

	// Check if already configured.
	if (new_mode == old_mode)
		return false;

set_mode:
	if (jc->uart == UART_B)
		jc_gamepad.batt_chrg_r = new_mode;
	else
		jc_gamepad.batt_chrg_l = new_mode;

	switch (new_mode)
	{
	case JC_CHRG_STATE_OFF:
		_jc_power_supply(jc->uart, false);
		new_mode = JC_CHRG_CFG_SUPL0;
		break;
	case JC_CHRG_STATE_SUPL:
		_jc_power_supply(jc->uart, true);
		new_mode = JC_CHRG_CFG_SUPL0;
		break;
	case JC_CHRG_STATE_SLOW:
		_jc_power_supply(jc->uart, true);
		new_mode = JC_CHRG_CFG_100MA;
		break;
	}

	_jc_send_hid_cmd(jc, JC_HID_SUBCMD_CHARGE_SET, (u8 *)&new_mode, sizeof(new_mode));
	jc->charger_req = true;

	jc->last_status_req_time = get_tmr_ms() + 15;

	return true;
}

static bool _jc_send_enable_rumble(jc_dev_t *jc)
{
	bool send_r_rumble = jc_r.connected && !jc_r.rumble_sent;
	bool send_l_rumble = jc_l.connected && !jc_l.rumble_sent;

	// Do not sent report yet if second Joy-Con is expected to be initialized.
	if ((send_r_rumble && !jc_l.rumble_sent && jc_l.state == JC_STATE_HID_CONN) ||
		(send_l_rumble && !jc_r.rumble_sent && jc_r.state == JC_STATE_HID_CONN))
		return 1;

	// Send init rumble or request nx pad status report.
	if (send_r_rumble || send_l_rumble)
	{
		_jc_send_hid_cmd(jc, JC_HID_SUBCMD_SND_RUMBLE, NULL, 0);

		if (jc_l.connected)
			jc_l.rumble_sent = true;
		if (jc_r.connected)
			jc_r.rumble_sent = true;

		jc->last_chrger_chk_time = get_tmr_ms() + 5000;

		return 1;
	}

	return 0;
}

static void _jc_req_status(jc_dev_t *jc)
{
	if (!jc->connected || jc->init_step)
		return;

	if (jc->last_status_req_time > get_tmr_ms())
		return;

	bool is_nxpad = !(jc->type & JC_ID_HORI) && !jc->sio_mode;

	// Init/maintenance for Joy-Con.
	if (is_nxpad)
	{
		if (_jc_send_enable_rumble(jc))
			return;

		if (_jc_handle_charging(jc))
			return;
	}

	if (is_nxpad)
		_joycon_send_raw(jc->uart, _jc_nx_pad_status,   sizeof(_jc_nx_pad_status));
	else if (jc->sio_mode)
		_joycon_send_raw(jc->uart, _sio_pad_status,     sizeof(_sio_pad_status));
	else
		_joycon_send_raw(jc->uart, _jc_hori_pad_status, sizeof(_jc_hori_pad_status));

	jc->last_status_req_time = get_tmr_ms() + (!jc->sio_mode ? 15 : 7);
}

static bool _jc_validate_pairing_info(const u8 *buf, bool *is_hos)
{
	u8 crc = 0;
	for (u32 i = 0; i < 0x22; i++)
		crc += buf[4 + i];

	crc += 0x68; // Host is Switch.

	if ((crc ^ 0x55) == buf[2])
		*is_hos = true;

	crc -= 0x68;
	crc += 0x08; // Host is PC.

	if (*is_hos || (crc ^ 0x55) == buf[2])
		return true;

	return false;
}

jc_gamepad_rpt_t *jc_get_bt_pairing_info(bool *is_l_hos, bool *is_r_hos)
{
	u8 retries;
	jc_bt_conn_t *bt_conn;

	if (!jc_init_done || jc_gamepad.sio_mode)
		return NULL;

	// Detect and init if needed.
	for (u32 i = 0; i < 6; i++)
	{
		joycon_poll();
		msleep(15);
	}

	while ((jc_l.last_status_req_time + 15) > get_tmr_ms())
	{
		_jc_rcv_pkt(&jc_r);
		_jc_rcv_pkt(&jc_l);
	}

	bt_conn = &jc_gamepad.bt_conn_l;
	memset(bt_conn->host_mac, 0, 6);
	memset(bt_conn->ltk,      0, 16);

	bt_conn = &jc_gamepad.bt_conn_r;
	memset(bt_conn->host_mac, 0, 6);
	memset(bt_conn->ltk,      0, 16);

	// Setup initial SPI address.
	jc_hid_out_spi_read_t subcmd_data_l;
	subcmd_data_l.addr = 0x2000;
	subcmd_data_l.size = 0x1A;

	jc_hid_out_spi_read_t subcmd_data_r;
	subcmd_data_r.addr = 0x2000;
	subcmd_data_r.size = 0x1A;

	bool jc_r_found = jc_r.connected ? false : true;
	bool jc_l_found = jc_l.connected ? false : true;

	// Set mode to HW controlled RTS.
	uart_set_mode(jc_l.uart, UART_AO_TX_HW_RX);
	uart_set_mode(jc_r.uart, UART_AO_TX_HW_RX);

	u32 total_retries = 10;
retry:
	retries = 10;
	while (retries)
	{
		u32 time_now = get_tmr_ms();
		if ((!jc_l_found && jc_l.last_status_req_time < time_now) || (!jc_r_found && jc_r.last_status_req_time < time_now))
		{
			if (!jc_l_found)
			{
				_jc_send_hid_cmd(&jc_l, JC_HID_SUBCMD_SPI_READ, (u8 *)&subcmd_data_l, sizeof(jc_hid_out_spi_read_t));
				jc_l.last_status_req_time = get_tmr_ms() + 15;
			}

			if (!jc_r_found)
			{
				_jc_send_hid_cmd(&jc_r, JC_HID_SUBCMD_SPI_READ, (u8 *)&subcmd_data_r, sizeof(jc_hid_out_spi_read_t));
				jc_r.last_status_req_time = get_tmr_ms() + 15;
			}

			retries--;
		}

		// Wait for the first 36 bytes to arrive.
		msleep(5);

		if (!jc_l_found)
		{
			memset(jc_l.buf, 0, 0x100);
			_jc_rcv_pkt(&jc_l);

			bool is_hos = false;
			if (_jc_validate_pairing_info(&jc_l.buf[SPI_READ_OFFSET], &is_hos))
			{
				bool is_active = jc_l.buf[SPI_READ_OFFSET] == 0x95;

				if (!is_active)
					subcmd_data_l.addr += sizeof(jc_hid_in_pair_data_t); // Get next slot.
				else
					jc_l_found = true; // Entry is active.

				if (jc_l_found && is_hos)
					*is_l_hos = true;
			}
		}

		if (!jc_r_found)
		{
			memset(jc_r.buf, 0, 0x100);
			_jc_rcv_pkt(&jc_r);

			bool is_hos = false;
			if (_jc_validate_pairing_info(&jc_r.buf[SPI_READ_OFFSET], &is_hos))
			{
				bool is_active = jc_r.buf[SPI_READ_OFFSET] == 0x95;

				if (!is_active)
					subcmd_data_r.addr += sizeof(jc_hid_in_pair_data_t); // Get next slot.
				else
					jc_r_found = true; // Entry is active.

				if (jc_r_found && is_hos)
					*is_r_hos = true;
			}
		}

		if (jc_l_found && jc_r_found)
			break;
	}

	if (!jc_l_found || !jc_r_found)
	{
		if (total_retries)
		{
			total_retries--;
			goto retry;
		}

		if (!jc_l_found)
		{
			bt_conn = &jc_gamepad.bt_conn_l;
			memset(bt_conn->host_mac, 0, 6);
			memset(bt_conn->ltk,      0, 16);
		}

		if (!jc_r_found)
		{
			bt_conn = &jc_gamepad.bt_conn_r;
			memset(bt_conn->host_mac, 0, 6);
			memset(bt_conn->ltk,      0, 16);
		}
	}

	// Restore mode to manual RTS.
	uart_set_mode(jc_l.uart, UART_AO_TX_MN_RX);
	uart_set_mode(jc_r.uart, UART_AO_TX_MN_RX);

	return &jc_gamepad;
}

/*
 * SwitchDeck : initialisation d'un Joy-Con découpée en étapes courtes et non bloquantes.
 *
 * Le pilote d'origine enchaînait toute la connexion (réveil, poignée de main, débit, HID : jusqu'à ~1,8 s de
 * msleep) dans un seul appel, donc pendant une session le tactile se figeait et la réponse au PC attendait.
 * Ici chaque appel de _jc_conn_init() n'avance que d'une étape quand son délai est écoulé, puis rend la main.
 * La séquence d'envois et les conditions d'échec sont celles du pilote d'origine.
 */
enum
{
	JC_INIT_IDLE = 0,    // Rien en cours : prochain essai complet après 1800 ms sans réception.
	JC_INIT_WAKE,        // Réveil + poignée de main à envoyer.
	JC_INIT_HS_WAIT,     // Réponse de la poignée de main attendue.
	JC_INIT_INFO_WAIT,   // Réponse « infos » attendue.
	JC_INIT_BRATE_WAIT,  // Réponse du changement de débit attendue.
	JC_INIT_DISC_WAIT,   // Réponse de la déconnexion HID attendue.
	JC_INIT_CONN_WAIT,   // Réponse de la connexion HID attendue.
	JC_INIT_RATE_WAIT,   // Réponse du rythme HID attendue (traitée ensuite par les lectures normales).
	JC_INIT_SIO_BOOT,    // Sio : fin de la remise à zéro.
	JC_INIT_SIO_INIT_WAIT,
	JC_INIT_SIO_VER_WAIT
};

// Fin de l'initialisation, réussie ou non : le prochain essai complet n'a lieu qu'après 1800 ms.
static void _jc_init_end(jc_dev_t *jc)
{
	jc->init_step = JC_INIT_IDLE;
	jc->last_received_time = get_tmr_ms();
}

static void _jc_init_ok(jc_dev_t *jc)
{
	jc->state = JC_STATE_INIT_DONE;
	jc->connected = true;
	_jc_init_end(jc);
}

// Programme l'étape suivante dans delay_ms.
static void _jc_init_next(jc_dev_t *jc, u8 step, u32 delay_ms)
{
	jc->init_step = step;
	jc->init_next = get_tmr_ms() + delay_ms;
}

// Début d'une initialisation complète : alimentation, UART, premier envoi à l'étape suivante.
static void _jc_init_begin(jc_dev_t *jc)
{
	if (!jc->sio_mode)
		_jc_power_supply(jc->uart, true);

	// Mask out buttons and set connected to false.
	if (jc->uart == UART_B)
	{
		jc_gamepad.batt_chrg_r = 0;
		jc_gamepad.buttons &= ~JC_BTN_MASK_R;
		jc_gamepad.conn_r = false;
	}
	else
	{
		jc_gamepad.batt_chrg_l = 0;
		jc_gamepad.buttons &= ~JC_BTN_MASK_L;
		jc_gamepad.conn_l = false;
	}

	// Initialize uart to 1 megabaud and manual RTS.
	uart_init(jc->uart, 1000000, UART_AO_TX_MN_RX);

	jc->state = JC_STATE_START;
	jc->init_retries = 10;

	if (!jc->sio_mode)
	{
		jc_gamepad.buttons = 0;

		// Set TX and RTS inversion for Joycon.
		uart_invert(jc->uart, true, UART_INVERT_TXD | UART_INVERT_RTS);

		_jc_init_next(jc, JC_INIT_WAKE, 0);
	}
	else
	{
		// Set Sio NPOR low to configure BOOT0 mode.
		gpio_write(GPIO_PORT_CC, GPIO_PIN_5, GPIO_LOW);
		usleep(300);
		gpio_write(GPIO_PORT_T, GPIO_PIN_0, GPIO_LOW);
		gpio_write(GPIO_PORT_CC, GPIO_PIN_5, GPIO_HIGH);

		_jc_init_next(jc, JC_INIT_SIO_BOOT, 100);
	}
}

static void _jc_init_step(jc_dev_t *jc)
{
	switch (jc->init_step)
	{
	case JC_INIT_WAKE:
		// Wake up the controller.
		_joycon_send_raw(jc->uart, _jc_init_wake, sizeof(_jc_init_wake));
		_jc_rcv_pkt(jc); // Clear RX FIFO.

		// Do a handshake.
		_joycon_send_raw(jc->uart, _jc_init_handshake, sizeof(_jc_init_handshake));
		_jc_init_next(jc, JC_INIT_HS_WAIT, 4);
		break;

	case JC_INIT_HS_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state == JC_STATE_HANDSHAKED)
		{
			// Get info about the controller.
			_joycon_send_raw(jc->uart, _jc_init_get_info, sizeof(_jc_init_get_info));
			_jc_init_next(jc, JC_INIT_INFO_WAIT, 2);
		}
		else if (--jc->init_retries)
			_jc_init_next(jc, JC_INIT_WAKE, 0);
		else
			_jc_init_end(jc);
		break;

	case JC_INIT_INFO_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state != JC_STATE_INFO_PARSED)
		{
			_jc_init_end(jc);
			break;
		}

		if (!(jc->type & JC_ID_HORI))
		{
			// Request 3 megabaud change.
			_joycon_send_raw(jc->uart, _jc_init_switch_brate, sizeof(_jc_init_switch_brate));
			_jc_init_next(jc, JC_INIT_BRATE_WAIT, 2);
		}
		else
		{
			// Hori. Unset RTS inversion.
			uart_invert(jc->uart, false, UART_INVERT_RTS);
			_jc_init_ok(jc);
		}
		break;

	case JC_INIT_BRATE_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state == JC_STATE_BRATE_CHANGED)
		{
			// Reinitialize uart to 3 megabaud and manual RTS.
			uart_init(jc->uart, 3000000, UART_AO_TX_MN_RX);
			uart_invert(jc->uart, true, UART_INVERT_TXD | UART_INVERT_RTS);

			// Make sure HID is disconnected and check connection. Reply expected after 30ms.
			jc->init_retries = 10;
			_joycon_send_raw(jc->uart, _jc_init_hid_disconnect, sizeof(_jc_init_hid_disconnect));
			_jc_init_next(jc, JC_INIT_DISC_WAIT, 5);
		}
		else
		{
			// Create HID connection with the new rate.
			_joycon_send_raw(jc->uart, _jc_init_hid_connect, sizeof(_jc_init_hid_connect));
			_jc_init_next(jc, JC_INIT_CONN_WAIT, 2);
		}
		break;

	case JC_INIT_DISC_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state == JC_STATE_HID_NO_CONN)
		{
			// Create HID connection with the new rate.
			_joycon_send_raw(jc->uart, _jc_init_hid_connect, sizeof(_jc_init_hid_connect));
			_jc_init_next(jc, JC_INIT_CONN_WAIT, 2);
		}
		else if (--jc->init_retries)
		{
			_joycon_send_raw(jc->uart, _jc_init_hid_disconnect, sizeof(_jc_init_hid_disconnect));
			_jc_init_next(jc, JC_INIT_DISC_WAIT, 5);
		}
		else
			_jc_init_end(jc); // Was connected before or no response. Do a reinit.
		break;

	case JC_INIT_CONN_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state != JC_STATE_HID_CONN)
		{
			_jc_init_end(jc);
			break;
		}

		// Set hid packet rate.
		_joycon_send_raw(jc->uart, _jc_init_set_hid_rate, sizeof(_jc_init_set_hid_rate));
		_jc_init_next(jc, JC_INIT_RATE_WAIT, 2);
		break;

	case JC_INIT_RATE_WAIT:
		_jc_rcv_pkt(jc);
		_jc_init_end(jc); // La réponse du rythme (connected = true) est traitée par les lectures suivantes.
		break;

	case JC_INIT_SIO_BOOT:
		// Clear RX FIFO.
		_jc_rcv_pkt(jc);

		// Initialize the controller.
		jc->init_retries = 10;
		_joycon_send_raw(jc->uart, _sio_init, sizeof(_sio_init));
		_jc_init_next(jc, JC_INIT_SIO_INIT_WAIT, 5);
		break;

	case JC_INIT_SIO_INIT_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state == JC_STATE_HANDSHAKED)
		{
			// Set output report version.
			jc->init_retries = 10;
			_joycon_send_raw(jc->uart, _sio_set_rpt_version, sizeof(_sio_set_rpt_version));
			_jc_init_next(jc, JC_INIT_SIO_VER_WAIT, 5);
		}
		else if (--jc->init_retries)
		{
			_joycon_send_raw(jc->uart, _sio_init, sizeof(_sio_init));
			_jc_init_next(jc, JC_INIT_SIO_INIT_WAIT, 5);
		}
		else
			_jc_init_end(jc);
		break;

	case JC_INIT_SIO_VER_WAIT:
		_jc_rcv_pkt(jc);
		if (jc->state == JC_STATE_HID_CONN)
			_jc_init_ok(jc);
		else if (--jc->init_retries)
		{
			_joycon_send_raw(jc->uart, _sio_set_rpt_version, sizeof(_sio_set_rpt_version));
			_jc_init_next(jc, JC_INIT_SIO_VER_WAIT, 5);
		}
		else
			_jc_init_end(jc);
		break;

	default:
		_jc_init_end(jc);
		break;
	}
}

static void _jc_conn_init(jc_dev_t *jc)
{
	if (!jc->detected)
	{
		jc->init_step = JC_INIT_IDLE; // Débranché en cours de route : on repart de zéro au prochain rail.
		return;
	}

	if (jc->init_step == JC_INIT_IDLE)
	{
		/*
		 * Try to reinit if no input report.
		 * Actual connection timeout is 2000ms on official Joycon.
		 * Based on last JC_WIRED_CMD_HID_CONN/JC_WIRED_HID sent.
		 */
		if (((u32)get_tmr_ms() - jc->last_received_time) <= 1800)
			return;

		_jc_init_begin(jc);
		return;
	}

	// Étape suivante seulement quand son délai est écoulé (comparaison sûre au débordement du compteur).
	if ((s32)(get_tmr_ms() - jc->init_next) >= 0)
		_jc_init_step(jc);
}

// Vibration courte (SwitchDeck) : rumble « init » du pilote (fréquences éprouvées) avec une amplitude réglable.
static const u8 _jc_rumble_mute[8] = { 0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40 };

static void _jc_send_rumble(jc_dev_t *jc, u32 amp)
{
	u8 temp[0x30] = {0};
	jc_hid_out_rpt_t *hid_pkt = (jc_hid_out_rpt_t *)temp;
	hid_pkt->cmd = JC_HID_RUMBLE_RPT;

	if (!amp)
		memcpy(hid_pkt->rumble, _jc_rumble_mute, sizeof(_jc_rumble_mute));
	else
	{
		// Même format 1 que le rumble d'initialisation (0xc2 0xc8 0x03 0x72 pour amp = 100).
		u32 word = 2 | (0x30u << 2) | (amp << 9) | (3u << 16) | (amp << 23) | (1u << 30);
		memcpy(&hid_pkt->rumble[0], &word, sizeof(word));
		memcpy(&hid_pkt->rumble[1], &word, sizeof(word));
	}

	_jc_send_hid_output_rpt(jc, hid_pkt, 10, false);
}

void jc_vibrate(u8 mask, u8 intensity, u16 duration_ms)
{
	// Rien sur les commandes intégrées de la Switch Lite, ni sur les manettes Hori (pas de rumble connu).
	if (!jc_init_done || jc_gamepad.sio_mode || !intensity || !duration_ms)
		return;

	u32 amp = 1 + (u32)MIN(intensity, 100) * 99 / 100; // 1-100.
	jc_dev_t *devs[2] = { &jc_l, &jc_r };
	for (u32 i = 0; i < 2; i++)
	{
		jc_dev_t *jc = devs[i];
		if (!(mask & (1 << i)) || !jc->connected || !jc->rumble_sent || (jc->type & JC_ID_HORI) || jc->init_step != JC_INIT_IDLE)
			continue;

		_jc_send_rumble(jc, amp);
		jc->vib_on = true;
		jc->vib_off_time = get_tmr_ms() + duration_ms;
	}
}

// Coupe la vibration à l'heure prévue (appelée à chaque lecture).
static void _jc_vibrate_tick(jc_dev_t *jc)
{
	if (!jc->vib_on)
		return;

	if (!jc->connected)
		jc->vib_on = false;
	else if ((s32)(get_tmr_ms() - jc->vib_off_time) >= 0)
	{
		_jc_send_rumble(jc, 0);
		jc->vib_on = false;
	}
}

void jc_init_hw()
{
	jc_l.uart = UART_C;
	jc_r.uart = UART_B;

	jc_l.sio_mode = fuse_read_hw_type() == FUSE_NX_HW_TYPE_HOAG;
	jc_gamepad.sio_mode = jc_l.sio_mode;

#if !defined(DEBUG_UART_PORT) || !(DEBUG_UART_PORT)
	// Sio Initialization.
	if (jc_gamepad.sio_mode)
	{
		// Enable 4 MHz clock to Sio.
		clock_enable_extperiph2();
		PINMUX_AUX(PINMUX_AUX_TOUCH_CLK) = PINMUX_PULL_DOWN;

		// Configure Sio HOME BUTTON.
		PINMUX_AUX(PINMUX_AUX_LCD_GPIO1) = PINMUX_INPUT_ENABLE | PINMUX_TRISTATE | PINMUX_PULL_UP | 1;
		gpio_direction_input(GPIO_PORT_V, GPIO_PIN_3);

		// Configure Sio IRQ
		PINMUX_AUX(PINMUX_AUX_GPIO_PE7)  = PINMUX_INPUT_ENABLE | PINMUX_TRISTATE | PINMUX_PULL_UP;
		gpio_direction_input(GPIO_PORT_E, GPIO_PIN_7);

		// Configure Sio NRST and BOOT0.
		PINMUX_AUX(PINMUX_AUX_CAM1_STROBE) = PINMUX_PULL_DOWN | 1;
		PINMUX_AUX(PINMUX_AUX_CAM2_PWDN)   = PINMUX_PULL_DOWN | 1;

		// Set BOOT0 to flash mode. (output high is sram mode).
		gpio_direction_output(GPIO_PORT_T, GPIO_PIN_0, GPIO_LOW);

		// NRST to pull down.
		gpio_direction_input(GPIO_PORT_T, GPIO_PIN_1);

		// Configure Sio NPOR.
		PINMUX_AUX(PINMUX_AUX_USB_VBUS_EN1) = PINMUX_IO_HV | PINMUX_LPDR | 1;
		gpio_direction_output(GPIO_PORT_CC, GPIO_PIN_5, GPIO_LOW);
	}
	else
	{
		_jc_power_supply(UART_C, true);
		_jc_power_supply(UART_B, true);
	}

#if 0 // Already set by hw init.
	// Set Joy-Con IsAttached pinmux. Shared with UARTB/UARTC TX.
	PINMUX_AUX(PINMUX_AUX_GPIO_PE6) = PINMUX_INPUT_ENABLE | PINMUX_TRISTATE;
	PINMUX_AUX(PINMUX_AUX_GPIO_PH6) = PINMUX_INPUT_ENABLE | PINMUX_TRISTATE;

	// Set Joy-Con IsAttached mode. Shared with UARTB/UARTC TX.
	gpio_config(GPIO_PORT_E, GPIO_PIN_6, GPIO_MODE_GPIO);
	gpio_config(GPIO_PORT_H, GPIO_PIN_6, GPIO_MODE_GPIO);
#endif

	// Configure pinmuxing for UART B and C.
	if (!jc_gamepad.sio_mode)
		pinmux_config_uart(UART_B);
	pinmux_config_uart(UART_C);

	// Enable UART B and C clocks.
	if (!jc_gamepad.sio_mode)
		clock_enable_uart(UART_B);
	clock_enable_uart(UART_C);

	jc_init_done = true;
#endif
}

void jc_deinit()
{
	if (!jc_init_done)
		return;

	jc_init_done = false;
	jc_l.init_step = jc_r.init_step = 0; // Initialisation en cours abandonnée (JC_INIT_IDLE).
	jc_l.vib_on = jc_r.vib_on = false;

	if (!jc_gamepad.sio_mode)
	{
		// Disable power.
		_jc_power_supply(UART_B, false);
		_jc_power_supply(UART_C, false);

		// Send sleep command.
		u8 data = HCI_STATE_SLEEP;
		if (jc_r.connected && !(jc_r.type & JC_ID_HORI))
		{
			_jc_send_hid_cmd(&jc_r, JC_HID_SUBCMD_HCI_STATE, &data, 1);
			_jc_rcv_pkt(&jc_r);
		}
		if (jc_l.connected && !(jc_l.type & JC_ID_HORI))
		{
			_jc_send_hid_cmd(&jc_l, JC_HID_SUBCMD_HCI_STATE, &data, 1);
			_jc_rcv_pkt(&jc_l);
		}
	}
	else
	{
		// Disable Sio NPOR.
		gpio_write(GPIO_PORT_CC, GPIO_PIN_5, GPIO_LOW);

		// Disable 4 MHz clock to Sio.
		clock_disable_extperiph2();
	}

	// Disable UART B and C clocks.
	if (!jc_gamepad.sio_mode)
		clock_disable_uart(UART_B);
	clock_disable_uart(UART_C);
}

jc_gamepad_rpt_t *joycon_poll()
{
	if (!jc_init_done)
		return NULL;

	_jc_conn_check();

	// Une seule étape d'initialisation par appel et par manette : jamais d'attente bloquante ici.
	_jc_conn_init(&jc_r);
	_jc_conn_init(&jc_l);

	_jc_req_status(&jc_r);
	_jc_req_status(&jc_l);

	_jc_rcv_pkt(&jc_r);
	_jc_rcv_pkt(&jc_l);

	_jc_vibrate_tick(&jc_r);
	_jc_vibrate_tick(&jc_l);

	return &jc_gamepad;
}

// SwitchDeck : état du pilote pour le diagnostic (bit 7 = détecté sur le rail, bit 6 = connecté,
// bits 0-3 = étape de connexion JC_STATE_*). Renvoyé au PC dans la réponse USB.
u8 jc_debug_state(bool left)
{
	jc_dev_t *jc = left ? &jc_l : &jc_r;
	return (jc->detected ? 0x80 : 0) | (jc->connected ? 0x40 : 0) | (jc->state & 0xF);
}
