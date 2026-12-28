<p align="center"><img src="docs/logo.png" width="128" alt="OXYN"></p>

<h1 align="center">OXYN</h1>

<p align="center">
Desktop widgets for Windows, a Nintendo Switch turned into a USB stream deck, and a console mode for your TV.<br>
<b>English</b> · <a href="README.fr.md">Français</a>
</p>

---

OXYN is a Windows application (WPF, .NET 8) with four parts:

- **Desktop widgets**, pinned to the desktop below your windows, like icons: hardware monitoring, audio, now playing,
  clock, calendar, weather, power cost, shortcuts, search bar and Claude usage quota.
- **An island** at the top of the screen: music, controls, search, agenda and widgets one hover away.
- **A Switch used as a second screen.** With the SwitchDeck payload, a Nintendo Switch plugged in over USB-C becomes a
  1280×720 touch screen. The PC renders the widgets and tiles, the Switch displays them and sends touch input back.
  Tiles can control OBS Studio, Twitch and Voicemod, and run plugins.
- **Console mode**: play your PC games on a TV with a living-room interface driven by a gamepad.

> The user interface is in French.

Latest release: [V2.12.1](https://github.com/Maelcieur/OXYN/releases/tag/V2.12.1).

## Contents

- [What's new in 2.12.1](#whats-new-in-2121)
- [Screenshots](#screenshots)
- [Installation](#installation)
- [Settings](#settings)
- [Modules](#modules)
- [Island](#island)
- [Compatibility](#compatibility)
- [Switch module (SwitchDeck)](#switch-module-switchdeck)
- [Connected apps (stream deck)](#connected-apps-stream-deck)
- [Console mode](#console-mode)
- [Plugins and icon packs](#plugins-and-icon-packs)
- [Building](#building)
- [Repository layout](#repository-layout)
- [Data](#data)
- [Troubleshooting](#troubleshooting)
- [Licenses and credits](#licenses-and-credits)

## What's new in 2.12.1

- **Bar style chosen in the island**: right-click a bar, or pencil › **Barres**, and pick one of the seven designs from a preview.
- **Audio output buttons** now have the same size and look as the other island buttons; the active output's icon is colored.
- **Volume percentages** in the per-app volume widget, in every shape; they are easier to read in the island.

From 2.12.0:

- **Audio output buttons in the island**: one button per output (headset, speakers, TV…) with its icon; click to switch.
  Right-click to change the icon or its color, or to hide an output. They replace the Audio output widget in the island's pages
  once, on the first start; the widget can be added back.
- **New volume bars**: thick, blocks, equalizer, neon, dots and wave, for the island (**Île › Pages › Style des barres**) and
  the per-app volume widget (**Forme du volume**), which also gets a thick column.
- **Fixed**: the vertical volume bars show their gradient instead of a single color.

From 2.11.2:

- **Animations capped at 60 images per second**: on a 120 Hz or faster screen, moving widgets such as the spinning record no
  longer redraw at the full screen rate.

From 2.11.1:

- **Lighter Switch screen**: each widget is drawn on its own, only when it changes, instead of redrawing the whole screen for
  every image. On our test PC, OXYN went from about 32% to 10% of one processor core on a busy page.
- **Nothing is drawn** while the Switch screen is off after inactivity.
- **Images per second**: the maximum is now 15 (**Switch › Appareil**).

From 2.11.0:

- **Widget editor reorganized**: each setting has one place. **Content** is what the widget shows, **Card** its background,
  outline, shadow and size, **All elements** the shared style, then each element with its texts and buttons below it.
- **Half as many settings on screen**: duplicates are gone, and settings that have no effect yet stay hidden.
- **Mouse battery**: a sleeping mouse keeps its last percentage in the widget, the island and on the Switch, even after
  OXYN restarts. The real value comes back about 10 seconds after the mouse does.
- **Settings pages**: page transitions are now in **Switch › Appareil**; widget locking is only at the bottom of the menu.

The Switch payload is unchanged (protocol v8): there is no need to copy `switchdeck.bin` again when coming from 2.9.0 or
later. From an older version, copy it to the SD card.

The island, rounded screen corners and widget resizing arrived in
[2.10.0](https://github.com/Maelcieur/OXYN/releases/tag/V2.10.0).
Full list: [release V2.12.1](https://github.com/Maelcieur/OXYN/releases/tag/V2.12.1).

## Screenshots

<table>
  <tr>
    <td width="30%" valign="top"><img src="docs/bureau.jpg" alt="Desktop widgets"><br><sub>Desktop widgets</sub></td>
    <td valign="top"><img src="docs/switch-materiel.jpg" alt="OXYN on a Nintendo Switch"><br><sub>The Switch plugged in over USB-C: live hardware stats, clock and audio output</sub></td>
  </tr>
</table>

**Island**

![Folded and unfolded island](docs/ile.png)<br><sub>Folded with the current track and the visualizer, then unfolded on the controls page</sub>

**On the Switch**

| | |
|---|---|
| ![Modules on the Switch](docs/switch-materiel.jpg)<br><sub>Temperatures, drive, network, RAM, CPU, GPU, Voicemod, clock, glass tiles, audio output</sub> | ![Music on the Switch](docs/switch-musique.jpg)<br><sub>Now playing, visualizer, Voicemod, audio output</sub> |
| ![Tiles on the Switch](docs/switch-tuiles.jpg)<br><sub>Stream Deck-style tiles: textured plate, recessed glass buttons</sub> | ![Weather on the Switch](docs/switch-meteo.jpg)<br><sub>Weather, flip clock, air quality, calendar, moon, Claude quota, sensor bars</sub> |

**Console mode**

| | |
|---|---|
| ![Console mode on the TV](docs/console-zelda.jpg)<br><sub>The TV interface: covers, platform tabs, play time and gamepad hints</sub> | ![Red theme](docs/console-rouge.jpg)<br><sub>Game description and a theme with an animated background</sub> |
| ![Gold theme](docs/console-or.jpg)<br><sub>Each theme changes the colors, the background and the game artwork</sub> | ![Console mode settings](docs/parametres-console.png)<br><sub>Console mode settings (earlier layout of the window)</sub> |
| ![3D covers](docs/console-jaquettes-3d.jpg)<br><sub>3D covers: games shelved spine out, the selected one slides out in its platform's case</sub> | ![3D covers and themes](docs/console-jaquettes-3d-themes.jpg)<br><sub>Theme panel: live preview, Y turns 3D covers on or off</sub> |

**Settings** (these captures show an earlier layout of the window; the content has moved into the menu)

| | |
|---|---|
| ![Switch page](docs/parametres-switch.png)<br><sub>Switch: live preview, pages, tile inspector and icon editor</sub> | ![Widget inspector](docs/parametres-switch-widget.png)<br><sub>Inspector of a widget selected in the preview</sub> |
| ![Joy-Con](docs/parametres-joycon.png)<br><sub>Joy-Con view: an action for each button</sub> | ![Modules](docs/parametres-modules.png)<br><sub>Module selection</sub> |
| ![Customize](docs/personnaliser-module.png)<br><sub>Module customization with a clickable preview</sub> | ![Connected apps](docs/parametres-applications.png)<br><sub>Connected apps: OBS Studio, Twitch, Voicemod</sub> |
| ![Alerts](docs/parametres-alertes.png)<br><sub>Alerts: temperatures, mouse battery, Claude quota</sub> | ![General](docs/parametres-general.png)<br><sub>General settings</sub> |

## Installation

1. Download **OXYN.zip** from the [latest release](https://github.com/Maelcieur/OXYN/releases/latest) and extract it.
2. Run **OxynSetup.exe**. It replaces any previous version and keeps your settings.
3. Optional: tick "Tous les capteurs" (all sensors) to read CPU temperature, motherboard sensors and fans (see
   [Compatibility](#compatibility)).
4. For the Switch, copy `switchdeck.bin` (attached to the release) to `sd:/bootloader/payloads/`
   (see [Switch module](#switch-module-switchdeck)).

Installed versions from 2.6.0 can update themselves: **Settings → System → Mises à jour**. OXYN checks the latest
release on GitHub, checks the installer's SHA-256 digest and its ECDSA signature, installs it over the current version
(settings kept) and restarts. A release without a valid signature is never installed automatically; OXYN offers to open
the release page instead.

Command-line arguments: `--settings` opens Settings; `--no-first-run` (or `OXYN_SKIP_FIRST_RUN=1`) skips the
first-launch connections window (automated test instances). Launching OXYN while it is already running opens its Settings.

## Settings

The Settings window has a ten-entry menu and a search across every setting.

| Entry | Content |
|---|---|
| **Thème** | Ready-made themes (9 built in, including "Edge noir"), colors, fonts, base style, rounded screen corners |
| **Widgets** | Module selection, one editor per widget (content, card, elements, live preview), power cost, city, agendas |
| **Île** | The island: shape, behavior, indicators, pages, appearance |
| **Switch** | Three views: **Écran** (pages and tiles), **Manettes** (Joy-Con), **Appareil** (brightness, FPS, sleep) |
| **Mode console** | Themes and intro, games and emulators, cheat codes, TV and sound output, controller |
| **Notifications** | Alerts: CPU and GPU temperature, mouse battery, Claude quota |
| **Comptes** | Connected apps (OBS Studio, Twitch, Voicemod), SteamGridDB, CheatSlips, Google TV, agendas |
| **Plugins** | Installed plugins, GitHub catalog, approval and permissions |
| **Profils** | Save, export and import profiles (`.oxynprofile`) |
| **Système** | Start with Windows, updates, performance, keyboard shortcuts, hidden elements, reset, privacy |

- **Cascading styles**: theme, then module, then element. A badge shows where each value comes from and ↺ goes back
  to the inherited value. Colors, fonts, sizes (in points) and opacities (in %) work the same way everywhere.
- **Editor**: the list on the left, live preview in the middle, settings on the right. Each setting has one place:
  **Content** (what the widget shows), **Card** (background, outline, shadow, size), **All elements** (shared style), then
  each element with its texts below it. **+ Add** creates a shape then a reading; elements can be duplicated,
  hidden and shown again. Ctrl+Z and Ctrl+Y undo and redo.
- **Own look on the Switch**: a per-widget option; otherwise the Switch follows the desktop look.
- **Profiles**: four "Include" boxes choose what a profile carries. Accounts, agenda, weather city, tiles and Joy-Con
  are never exported.
- **On the desktop**: drag widgets with the mouse (snapping; hold Alt to move freely) and resize them from the
  bottom-right corner. **Right-click** a widget to
  customize it, lock positions or hide it. Clicking a widget opens the related tool: CPU, GPU and RAM open the Task
  Manager, Network opens the network settings, Disk opens the clicked drive, the calendar opens the day or appointment.

## Modules

| Id | Module | Data source |
|---|---|---|
| `cpu`, `gpu`, `ram` | CPU, GPU, memory | Sensor bridge (LibreHardwareMonitor + PawnIO), otherwise LibreHardwareMonitor inside OXYN |
| `network` | Network throughput; optional: ping (jitter, packet loss), Wi-Fi or cable link, local and public IP | Network interface counters, ping, [ipify](https://www.ipify.org) for the public IP (off by default) |
| `disk` | Drives | `DriveInfo` |
| `media` | Now playing: 4 layouts, time bar, shuffle and repeat, cover as a disc or spinning vinyl | Windows.Media.Control API (Spotify, browsers, VLC…) |
| `volumemixer` | Per-app volume | Core Audio (NAudio) |
| `audio` | Audio output | Core Audio + IPolicyConfig |
| `mouse` | Logitech mouse battery | HID++ 2.0 (HidSharp) |
| `power` | Power cost in € | Measured GPU power, estimated CPU, Windows event log for history |
| `claude` | Claude usage quota | Claude Code token (read only) |
| `visualizer` | Audio visualizer | Audio output capture (NAudio) |
| `clock` | One clock module with four styles (colored tiles, round dial, digital, flip); date, seconds, 12-hour display and time zone are options | System clock |
| `calendar` | Month calendar with an agenda: events, reminders, next appointments; `.ics` import and subscriptions | System clock, `agenda.json`, `.ics` files or addresses |
| `weather` | Weather, forecast from 1 to 7 days or hour by hour, animated icons | [Open-Meteo](https://open-meteo.com) (free, no account) |
| `moon` | Moon phase: real Moon picture shaded to the current phase, name, illumination, next phases, moonrise and moonset | Computed offline (Meeus terms, within a few hours) |
| `sun` | Sunrise and sunset: sun path, times, day length, next event, twilights, golden hour | Open-Meteo, same city as the weather |
| `airquality` | Air quality (European or US index, PM2.5, PM10, NO₂, O₃, pollen, evolution curve) | Open-Meteo, same city as the weather |
| `temperatures` | Curves of every chosen temperature (CPU, GPU, memory modules, motherboard, SSD…) on one chart | Sensor bridge (LibreHardwareMonitor + PawnIO) |
| `sensorbars` | Bars for any sensor (temperatures, loads, RAM, VRAM, fans…) | Sensor bridge (LibreHardwareMonitor + PawnIO) |
| `searchbar` | Search bar (desktop only): built-in or added engines, suggestions, bookmarks, `/xxx` commands | Chosen engine; bookmarks from Chrome, Edge, Brave, Opera or typed |
| `shortcuts` | Shortcut bar | `shortcuts.json` |

New modules are hidden until you turn them on. Older `tileclock` and `analogclock` modules are converted
automatically into the `clock` module.

- **Clock**: four styles, digits centered on their real shape.
- **Now playing**: Compact, Banner (large cover), Vinyl (spinning record with the cover as its label) or Sleeve
  (cover with the record sliding out) layouts; thin, thick or segmented time bar (click to seek); buttons with or
  without background; colored halo taken from the cover. Cover, track, time bar and buttons can be moved.
- **Network**: below the throughput graph, optional rows for the ping (green, orange or red depending on quality),
  jitter and lost pings, the link (Wi-Fi with network name and signal, or cable, and its speed) and the IP addresses.
  The ping interval is 5 seconds or more, adjustable.
- **Curves** (temperatures, network): smoothed, scrolling continuously, over a period of 5 seconds to 2 minutes.
- **Sensor bars**: pick any reading, one bar each; segmented, solid or gradient bars, color per bar, glow, alert color
  above a threshold.
- **Search bar**: a module without a card (drag the bar to move it, click to type). Enter searches with the chosen
  engine or opens the typed address; the pill on the left switches engines (Google, Bing, DuckDuckGo, Brave, Ecosia,
  Qwant, YouTube, plus your own engines: a name and a URL with `{texte}`, or ready-made sites such as Wikipedia,
  Amazon, GitHub). Search suggestions are off by default. Bookmarks are picked from Chrome, Edge, Brave or Opera, or
  typed by hand. `/xxx` commands: none by default, add the ones you want (summarize, translate, explain… sent to
  Google's AI Mode, or offline spell checking).
- **Alerts**: CPU and GPU temperature, mouse battery, Claude quota.
- **Freshness**: readings that are out of date (weather offline, sensor error) are marked as such. A sleeping
  mouse keeps its last percentage until it comes back.
- **Pause**: widgets pause when the session is locked or the PC goes to sleep (timers, ping, audio capture, animations).
- **Screens**: correct placement with a screen on the left or above, and when a screen is unplugged; per-monitor DPI.

## Island

A bar at the top of the screen, as a notch attached to the edge or a floating pill. It is on by default and can be turned
off in **Settings → Île**.

- **Folded**: time, date, track and cover, visualizer, weather, batteries, volume, network, any sensor… on the left, in
  the middle and on the right. Its width stays fixed while values change.
- **Unfolded** on hover or click: pages with their own icon. The pencil lets you add, move, resize or remove elements,
  choose the small icons, and add pages (**+**).
- **Elements**: Wi-Fi, Bluetooth, mute, microphone, sleep, lock, screen off, dark mode, main volume, one volume bar per
  application, brightness, web and application search, shortcuts, timer, alerts, and most widgets.
- **Audio outputs**: one button per output, with its own icon, name and color, shared with the Audio output widget.
- **Bar style**: seven designs for the volume, brightness and per-app bars.
- **Short notices**: new track, volume, audio output, alerts.
- It hides behind real full-screen games and videos, and in console mode.

## Compatibility

Most readings work on any Windows 10/11 PC with no setup: CPU load, memory, network, drives and graphics card
(NVIDIA, AMD or Intel). A few exceptions:

- **CPU temperature, motherboard, fans, memory**: tick the "Tous les capteurs" option in the installer (one
  administrator prompt). It installs the PawnIO driver and the sensor bridge, a scheduled task started at sign-in, with
  no window. The bridge is installed from a checked copy (SHA-256 fingerprints).
- **Mouse battery**: Logitech mice supporting HID++ only.
- **Fans**: graphics card fans are read with no setup; motherboard fans (CPU, case) through the sensor bridge. Fans on
  a hub or RGB controller are read only if that controller is supported.

## Switch module (SwitchDeck)

The [`payload/`](payload) folder contains a bare-metal payload launched from
[hekate](https://github.com/CTCaer/hekate). Once running, the Switch waits for OXYN on its USB-C port.
OXYN 2.12.1 uses **protocol v8** and refuses older payloads.

**Install**: copy `switchdeck.bin`, provided in the release, to `sd:/bootloader/payloads/` and launch it from hekate
(*Payloads*). Windows installs the WinUSB driver automatically (Microsoft OS descriptors).

> The payload runs directly on the hardware. It does not touch the console's NAND or system software,
> but use it at your own risk.

![Modules on the Switch](docs/switch-materiel.jpg)

**Pages and tiles**
- Pages of modules and tiles (apps, links, keyboard shortcuts, commands, speaker and mic mute, OBS Studio, Twitch,
  Voicemod, plugins).
- The **Tuiles de la page** widget can have its own subpages, independent of the full-screen pages. In a tile's
  inspector, choose **Page du widget → Nouvelle page**, then add **Page précédente** and **Page suivante** actions
  from the library to navigate. Each arrow tile can also be mapped to a Joy-Con button.
- System actions in the library: power off into RCM, or relaunch hekate from `bootloader/update.bin` or `payload.bin`.
  These, administrator commands and Twitch posts ask for a second press.
- Swipe between pages, touch sliders, VOL± buttons control the Windows volume.
- Page transitions: none, slide, fade, slide-and-fade or zoom, with duration and easing.

**Look**
- **3D glass buttons** that press in when touched, or flat tiles; transparent background available. In glass style,
  empty cells show blank buttons, like the unused keys of a real Stream Deck.
- **Stream Deck-style tile widget**: optional rounded background (color or texture; a black grain texture is built in,
  and you can add your own), each button recessed in its own well. The grid fills the widget (up to 16 × 9).
- **Each page has its own style**: tile and icon size, glass or flat, names, background (color, image), clock. "Apply
  this style to all pages" in one click.
- **Active tile** (mic muted, live on air, active scene…): custom color and second icon, button that stays pressed.

**Switch settings page** (Settings → Switch)
- Live preview in the middle, page previews below, a resizable right-hand panel for the action library and the
  settings of the selected tile or Joy-Con control. Click or drag an action onto a tile; the left menu can be hidden
  (Ctrl+B).
- **Layout editor**: drag and resize modules and their elements in the live preview, with alignment grid and guides;
  Ctrl-click to select several elements. Fine placement: 5 px grid, Alt to place freely, arrow keys (1 px, Shift: 10 px).
  Ctrl+Z undoes. Balanced, gaming, monitoring and compact layouts are available as a starting point.
- **Inspector**: click a widget in the preview to edit its Switch settings below it. For a tile: custom icon size and
  its own name display.

**Joy-Con**
- The Joy-Con attached to the Switch (or a Switch Lite's controls) trigger actions. In the **Manettes** view, click a
  button (or drop an action on it) to assign a tile action, a page change, a direct jump to a page, a cursor over the
  tiles or the volume. Sticks: tile cursor, volume, mouse or scroll; they can be recalibrated. Assignments are shared by
  all pages or specific to one.
- Vibration on touch.

**Device**
- **Night mode**: with the PC off, the Switch shows a picture and the time (internal clock synced by the PC). The
  screen stays off until the first image.
- Safety power-off at 5 % battery; screen sleep after inactivity.
- Menu (VOL+ and VOL- while waiting): power off, reboot, return to hekate.
- With the PC off, the Joy-Con can charge when the Switch detects external USB power; they stay off on battery.

## Connected apps (stream deck)

In **Settings → Comptes → Applications connectées**, **+ Ajouter une application** enables OBS Studio, Twitch or
Voicemod. You then create tiles of that type from the Switch page's action library. Tiles show the live state (active
scene, streaming or recording, mode on, mic muted…) and are dimmed while the app is not connected.

| App | Connection | Tile actions |
|---|---|---|
| **OBS Studio** | OBS 28+ WebSocket server (*Tools → WebSocket Server Settings*): host, port, password | Switch scene, stream, record and pause, virtual camera, replay buffer and save, mute an audio input, show/hide a source, Studio Mode transition |
| **Twitch** | "Se connecter à Twitch": confirm a code on twitch.tv, no password in OXYN (minimal permissions) | Clip (link copied), marker, chat message, ad, chat modes (slow, emote-only, followers, subscribers), Shield Mode, title, category |
| **Voicemod** | Voicemod running on the PC; allow OXYN in Voicemod the first time | Voice changer, load a voice, random voice, play a soundboard sound, stop sounds, mic, Hear Myself, background effect |

- **Typing on the Switch**: a Twitch *message*, *title* or *category* tile can ask for its text when pressed. An AZERTY
  keyboard then opens on the Switch, with the account's Twitch emotes and a category search with box art. From the
  desktop, a small input window opens on the PC instead.
- **Voicemod**: voices and sounds are picked from Voicemod's own lists and use their picture as the tile icon.
- The OBS password and the Twitch tokens are encrypted (DPAPI) and never exported in profiles.

## Console mode

Play your PC games on a TV connected over HDMI, with a living-room interface driven by a gamepad. Settings in
**Settings → Mode console**.

![Console mode on the TV](docs/console-zelda.jpg)

- **Switching**: the PC screens turn off, only the TV stays active and the sound goes to the TV (set once at the start,
  so you can then switch to a headset; Discord and Teams outputs are left alone). On the way back, the screen layout,
  desktop icons, widgets and apps come back as they were. After a crash, displays, paused games and minimized windows are
  restored at the next start. Emergency shortcut: **Ctrl+Alt+End**.
- **Game detection**: Steam, Epic, GOG and Game Pass games are found on the first start.
- **TV interface**: covers, animated background, description, play time, gamepad battery, 21 themes with live preview
  (Menu button). **3D covers** (setting, or **Y** in the theme panel): games are shelved spine out, and the selected
  game slides out in a case that depends on its platform (generic sizes and colors, no logos).
- **"Orbit" intro** with its own soundtrack. **A** during the animation jumps straight to "Welcome", **B** skips it.
- **Real play time**: Steam (`localconfig.vdf`) and Switch emulators (Eden / yuzu and forks, Ryujinx), otherwise OXYN's
  own counter.
- **Games**: `.exe` program, `.lnk` / `.url` shortcut, `steam://` link, or emulator + ROM (presets for Dolphin, PCSX2,
  DuckStation, PPSSPP, RPCS3, Cemu, Ryujinx, Eden / yuzu, Xemu, mGBA, RetroArch). Covers and descriptions from Steam,
  or SteamGridDB with a free key. The menu comes back as soon as the game closes. **Quit** (X) closes the game.
  Launching a second game offers to resume or close the first one.
- **Back to PC** asks for confirmation and waits for the game to close before switching the display.
- **Guide menu** (short press on the Xbox button in game): battery, session and total play time, Resume, Cheats, FPS
  counter, Console menu, Quit and Back to PC. The game is paused while a menu is open (setting "Pause the game in menus").
- **FPS counter** (setting or Guide menu): top right of the TV, green / yellow / red, measured with PresentMon.
- **Cheats** (Switch emulator games):
  - **Value search** in the emulator's memory: search a known value, refine, name it, then change it (±1, ±10, exact
    value) or freeze it. Pointer cheats keep their paths and the value is found again automatically
    (`console-cheats.json`). Names can be edited with the controller.
  - **Cheat codes** in the Atmosphère format: `.txt` files or online search (switch-cheats-db, and
    [CheatSlips](https://www.cheatslips.com) with a free token), installed as emulator add-ons, disabled by default.
    Export to Atmosphère is available.
- **Mouse**: the cursor hides in game after 2 s without moving and comes back when console mode ends.
- **Controllers**: Xbox, **PlayStation (DualSense and DualShock 4, USB and Bluetooth)** and **Switch Pro / Joy-Con**
  (USB or Bluetooth; − = View, + = Menu, L / R = LB / RB, Home = Xbox button). Every connected controller is shown top
  right with its battery, and a discreet notification appears over the game when a battery drops to 50 % then gets low.

| | |
|---|---|
| ![Red theme](docs/console-rouge.jpg)<br><sub>Game description and a theme with an animated background</sub> | ![Gold theme](docs/console-or.jpg)<br><sub>Each theme changes the colors, the background and the artwork</sub> |
| ![3D covers](docs/console-jaquettes-3d.jpg)<br><sub>3D covers</sub> | ![3D covers and themes](docs/console-jaquettes-3d-themes.jpg)<br><sub>Theme panel with live preview</sub> |

**Xbox controller**

| Action | Buttons |
|---|---|
| Start console mode from the PC | **View ⧉ + Menu ≡** (can be changed: LB+RB+Menu, LB+RB+View) |
| Volume (menu and games) | **View ⧉ + RT** / **View ⧉ + LT** |
| Navigate, play, back | D-pad or stick, **A**, **B** |
| Platforms / themes / info / quit the game | **LB RB** / **Menu ≡** / **Y** / **X** |
| Guide menu during a game (pause, cheats, FPS…) | Short press on the Xbox button |
| Back to the menu during a game | Hold the Xbox button |

### TV over the network (optional)

With a **Google TV / Android TV** on the same network, OXYN can **turn it on** when console mode starts, switch it to
the **PC's HDMI input**, change its **real volume**, and **put it on standby** on the way back (two separate options).
In the TV section of the settings: *Search*, *Pair* (a code appears on the TV), then choose the PC's HDMI input and *Test*.

| TV | Turn on / off | TV volume | PC's HDMI input |
|---|---|---|---|
| Google TV / Android TV (Sony, TCL, Hisense, Philips, Xiaomi…) | Yes (*) | Yes | Yes: *Test*, otherwise *Find the method* |
| Samsung (Tizen), LG (webOS), non-Android Philips | No | Windows volume | No |
| TV not on the network | No | Windows volume | No |

(*) To turn the TV on from standby, enable network wake-up on the TV: *Wake on Wireless LAN* (Wi-Fi) or *Wake-on-LAN*
(cable), sometimes *Turn on with Chromecast*. Each brand switches inputs its own way: **Find the method** tries the
known methods one by one and keeps the one that shows the PC's input.

## Plugins and icon packs

- **Plugins**: a plugin is a small program (exe, Node.js, Python or PowerShell) talking to OXYN over a local
  WebSocket. Its actions show up in the Switch page's action library; it can update its tiles' title, image and state
  live. A plugin must be approved before it runs, with its permissions shown.
  - **Catalog** (Settings → Plugins): GitHub search (topics `oxyn-plugin`, `streamdeck-plugin`), one-click install of
    the latest release (downloads are checked by fingerprint), and updates. "Tested with OXYN" plugins (not
    code-reviewed) are listed in [plugins/catalogue.json](plugins/catalogue.json).
  - **Elgato Stream Deck plugins**: open-source plugins (unencrypted `.streamDeckPlugin`, `.sdPlugin` folder) work,
    with their property inspector shown in the tile inspector (WebView2). Node.js is downloaded once from nodejs.org if
    the PC has none. Elgato Marketplace plugins are encrypted and do not work; neither do dial actions (Stream Deck +).
  - Writing a plugin: [docs/plugins.md](docs/plugins.md) (French) and the [plugins/exemple-compteur](plugins/exemple-compteur) sample.
- **Icon packs**: in a tile's icon chooser, **Pack d'icônes…** imports a Stream Deck icon pack
  (`.streamDeckIconPack`, SVG icons included), a zip or a folder of images. Each pack becomes a searchable category.
  A monochrome pack icon can be recolored.

## Building

### Windows application

Requirements: .NET 8 SDK and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
# Development
dotnet build Oxyn.sln -c Debug

# Release build, then installer (Oxyn\installer\output\OxynSetup.exe)
dotnet publish Oxyn\Oxyn.csproj -c Release -o Oxyn\bin\publish
dotnet build Oxyn.SensorBridge -c Release   # sensor bridge, picked up by the installer
.\Oxyn\Tools\MakeBridgeManifest.ps1          # SHA-256 of the bridge and install script, checked before the elevated copy
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" Oxyn\installer\Oxyn.iss
.\Oxyn\Tools\SignRelease.ps1                 # signs OxynSetup.exe, writes OxynSetup.exe.sig and OXYN.zip
```

The version is set in `Oxyn\Oxyn.csproj` (`<Version>`) and must be mirrored in `Oxyn\installer\Oxyn.iss`
(`MyAppVersion`).

**Publishing a release (update signature).** OXYN installs an update silently only if it carries a valid ECDSA P-256
signature. The private key is in `Oxyn\Secrets\`, which is not in the repository (excluded from git): back it up
elsewhere and never publish it. It is created once by `Oxyn\Tools\NewSigningKey.ps1`; the public key is in
`UpdateSignature.PublicKey`. `SignRelease.ps1` puts `OxynSetup.exe.sig` inside `OXYN.zip`, next to `OxynSetup.exe` (one
asset, one download). Publish `OXYN.zip` as the release asset with the version tag (`V2.12.1`), together with
`switchdeck.bin`. Replacing the key means shipping a hand-installed version.

The Voicemod Control API key is not in the repository either: it is embedded at build time from
`Oxyn\Secrets\voicemod.key`, an untracked file. Without it everything builds, but the Voicemod integration reports a
missing key. Keys are issued by Voicemod. The Twitch application client ID is public and lives in the code.

### Switch payload

Requirements: [devkitPro](https://devkitpro.org/wiki/Getting_Started) with devkitARM, and git.

```powershell
$env:MSYSTEM = 'MSYS'
& C:\devkitPro\msys2\usr\bin\bash.exe -l payload/build.sh          # output: payload/output/switchdeck.bin
& C:\devkitPro\msys2\usr\bin\bash.exe -l payload/build.sh clean
```

On first run, `build.sh` downloads the hekate BDK (pinned to v6.5.4) into `third_party/hekate`.

The USB protocol is defined twice and both copies must stay identical:
`payload/src/deck_proto.h` (Switch) and `Oxyn/Deck/DeckProtocol.cs` (PC).

## Repository layout

```
├── Oxyn/                 WPF application
│   ├── App.xaml(.cs)        Startup: single instance, global error handling, tray icon
│   ├── WidgetManager*.cs    Module registry, window creation, refresh loop
│   ├── Windows/             Windows: widget frame, Settings, shortcut and tile dialogs
│   ├── Widgets/             Each module's content
│   ├── Controls/            Reusable controls: gauges, curves, editor and inspector, free layout
│   ├── Deck/                Switch module: protocol and USB link, screen rendering, tiles, keyboard, night mode
│   ├── Console/             Console mode TV interface: intros, 3D covers, Guide menu, FPS, cheats
│   ├── Services/            Business logic and system access (sensors, audio, media, power, profiles, agenda,
│   │                        updates, OBS, Twitch, Voicemod, icon packs, styles in cascade)
│   ├── Plugins/             Plugins: manifests (OXYN and Stream Deck), WebSocket host, Node.js, GitHub catalog
│   ├── Infrastructure/      Cross-cutting: paths, logging, safe JSON files, single instance
│   ├── Interop/             Win32/COM calls (desktop, global hotkey, simulated input, audio output)
│   ├── Converters/, Models/, Themes/, Assets/
│   ├── Tools/               Sensor bridge setup, bridge manifest, release signing, PresentMon (FPS)
│   └── installer/           Inno Setup script
├── Oxyn.SensorBridge/      Sensor bridge (.NET Framework 4.7.2, LibreHardwareMonitor + PawnIO)
├── payload/                Switch payload in C (GPL-2.0)
├── plugins/                Sample plugin and the catalog's "tested with OXYN" list
└── docs/                   Documentation images, plugin guide
```

Design rules:

- **A failing module never stops the others**: every read is guarded, repeated errors are logged only once per session.
- **No data loss**: files are written atomically; an unreadable file is set aside (`*.corrupt-date.json`) instead of
  being overwritten; a failed save is reported.
- **System resources are released**: audio COM objects, processes, icon handles.

## Data

Everything lives in `%AppData%\Oxyn`. OXYN used to be called **SysDeck**; settings from SysDeck 1.x are no longer converted.
The installer replaces the previous installation. The sensor bridge writes in `C:\ProgramData\Oxyn`.

| File / folder | Content |
|---|---|
| `config.json` | Settings, theme, module appearance, positions, Switch, connected apps. The OBS password and the Twitch tokens are encrypted (DPAPI, current Windows account). |
| `config.avant-refonte.json` | Copy of the configuration made when updating to 2.9.0 |
| `shortcuts.json` | Shortcut bar entries |
| `agenda.json` | Events and reminders of the calendar |
| `custom-colors.json` | Custom colors of the color picker |
| `power-usage.json` | Power usage history |
| `console-games.json`, `console-state.json` | Console mode games; state to restore after a crash |
| `console-cheats.json`, `cheat-codes.json` | Saved cheat values; cheat codes per game |
| `Icons/`, `Backgrounds/`, `Fonts/` | Copies of imported icons, background images and fonts |
| `IconPacks/` | Imported icon packs (SVG converted to PNG) |
| `Plugins/`, `logs/plugins/` | Installed plugins and their logs |
| `Runtime/`, `WebView2/` | Node.js downloaded for plugins, profile of the plugin settings page engine |
| `logs/oxyn.log` | Log (1 MB max, the previous one is kept as `oxyn.old.log`); `logs/rapports/` holds error reports |

The `OXYN_DATA_DIR` environment variable points to another folder (portable profile); one instance runs per
data folder.

## Troubleshooting

- **A module stays empty**: check `%AppData%\Oxyn\logs\oxyn.log`.
- **After a crash**: an error report can be copied from the window that offers it.
- **No CPU temperature or motherboard sensors**: reinstall OXYN with "Tous les capteurs" ticked. Setup is logged in
  `C:\ProgramData\Oxyn\install-sensors.log`, the bridge itself in `C:\ProgramData\Oxyn\sensor-bridge.log`. PawnIO must
  appear in Windows' installed apps; if the bridge stops writing, OXYN restarts its task.
- **The Xbox button does not open the Guide menu**: in Windows, turn off "Open Xbox Game Bar using this button on a
  controller"; Steam Input can also take the button.
- **CheatSlips codes: "Quota exceeded for today"**: the free account has a daily limit, try again the next day.
- **Switch not detected**: make sure the payload shows "En attente du PC" and use a USB-C data cable.
- **Switch refused or Joy-Con do nothing**: copy the `switchdeck.bin` of the release to the SD card (protocol v8
  required).
- **TV does not turn on**: network wake-up not enabled on the TV, or TV on a "guest" Wi-Fi isolated from the PC.
- **TV blinks a few seconds after switching**: a DisplayPort screen of the PC goes to deep sleep and disconnects;
  disable its deep sleep.
- **An emulator closes right away**: see `%AppData%\Oxyn\logs\oxyn.log`.
- **Search bar shows no bookmarks**: none are added by default; add them in the widget's settings. "Ajouter depuis le
  navigateur" only reads Chromium browsers (Chrome, Edge, Brave, Opera), and only the one set as the default browser in
  Windows; otherwise use "Ajouter à la main".
- **Search bar: "/" shows nothing**: there are no commands by default; add them in the widget's settings.
- **Weather, air quality or sun empty**: set the city in the Widgets settings, then "Rechercher".
- **Connected app in error**: the app's card (Settings → Comptes) shows the reason. Make sure OBS or Voicemod is
  running. For Twitch, sign out and back in after an update that asks for new permissions.

## Licenses and credits

- Windows application (everything except `payload/`): [MIT](LICENSE).
- Switch payload (`payload/`): [GPL-2.0](payload/LICENSE), because it is built on the
  [hekate](https://github.com/CTCaer/hekate) BDK (CTCaer, naehrwert).
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0),
  [NAudio](https://github.com/naudio/NAudio) (MIT), [HidSharp](https://www.zer7.com/software/hidsharp) (Apache-2.0).
- [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel, MIT) for FPS measurement.
- [Inter](https://github.com/rsms/inter) font (SIL Open Font License 1.1) for the Switch payload screens.
- [PawnIO](https://pawnio.eu) (namazso, GPL-2.0), hardware access driver, installed unchanged by its official installer.
- Brand logos: [Simple Icons](https://simpleicons.org) (CC0). Trademarks belong to their owners.
- [SharpVectors](https://github.com/ElinamLLC/SharpVectors) (BSD-3-Clause) for SVG icons,
  [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) (Microsoft) for plugin settings pages,
  [Node.js](https://nodejs.org) (MIT, downloaded on demand) for JavaScript plugins.
- Weather, air quality, sunrise and sunset data: [Open-Meteo.com](https://open-meteo.com) (CC BY 4.0).
- Moon picture: LROC color map from NASA's Scientific Visualization Studio ([CGI Moon Kit](https://svs.gsfc.nasa.gov/4720)), projected to a disc.

Nintendo Switch and Joy-Con are trademarks of Nintendo. Stream Deck and Elgato are trademarks of Corsair. OBS Studio,
Twitch and Voicemod are trademarks of their respective owners. This project is not affiliated with or endorsed by
Nintendo, Corsair, OBS, Twitch or Voicemod.
