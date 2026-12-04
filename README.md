# OpenSoundcore

**English** | [Русский](README.ru.md)

A lightweight Windows tray app for **Soundcore** earbuds. It ships as a single `.exe` with no installer,
no account and no cloud, and talks to the earbuds directly over Bluetooth.

The feature set follows [OpenFreebuds](https://github.com/melianmiko/OpenFreebuds) (a similar app for
Huawei FreeBuds). The Soundcore protocol is ported from [OpenSCQ30](https://github.com/Oppzippy/OpenSCQ30).

![Equalizer page, dark theme](docs/screenshots/sound-dark.png)

## Features

- **Tray icon** with a battery bar and connection state. Its menu shows battery levels, EQ presets,
  gaming mode, multipoint devices and connect / disconnect. Optional per-earbud battery numbers in the tray.
- **Notifications** on connect and on low battery.
- **Equalizer**: 22 Soundcore presets plus your own 8-band curve. Drag the points with the mouse,
  save and load your curves, adjust the left / right volume balance.
- **Touch controls**: single, double and triple tap and long press for each earbud, plus a reset to
  factory defaults.
- **Multipoint**: turn it on or off, see the paired devices, and connect, disconnect or forget them.
- **Other settings**: voice prompts, gaming mode (low latency) and auto power off.
- **On-connect defaults**: pick a noise-canceling mode, an EQ preset and a gaming mode state that are
  applied every time the earbuds connect. For example, earbuds with ANC always start in noise canceling.
- **Connect / disconnect the earbuds from Windows** right from the tray, with no third-party tools.
- **Global keyboard shortcuts** for every action.
- **HTTP API** for scripts, Stream Deck, home automation and so on.
- Start with Windows, light and dark themes, English and Russian UI.
- **Diagnostics**: decoded device state, packet log, raw packet sender and a one-click report.

| | |
|---|---|
| ![Overview](docs/screenshots/overview.png) | ![Touch controls](docs/screenshots/gestures.png) |
| ![Multipoint](docs/screenshots/multipoint.png) | ![On-connect defaults](docs/screenshots/on-connect.png) |

<p align="center"><img src="docs/screenshots/tray-menu.png" alt="Tray menu" width="300"></p>

## Supported devices

| Model | Status |
|---|---|
| soundcore **V40i** (A3878) | Tested on real hardware |
| soundcore **V20i** (A3876) | Same protocol as the V40i, expected to work (not tested) |
| Other Soundcore models | Not supported yet. The "Generic" profile on the Diagnostics page may show battery and firmware only |

OpenSCQ30 supports many more Soundcore models. Porting them is mostly a matter of adding their state
layouts to `Protocol/`. Pull requests are welcome.

### Notes on the V40i

- The V40i has an open-ear design and **no noise-canceling modes**. It answers the sound-mode request
  with an empty stub, so the noise-canceling option on the "On connect" page is disabled for it.
  It turns on automatically for models that report ANC support.
- **The gaming mode byte is inverted** on the V40i: `0` means low latency. A latency test confirmed
  it: writing `1` added about 200 ms. The app handles this for the A3878. Other models keep the
  OpenSCQ30 behaviour, where `1` means on.
- The V40i rejects the **LDAC** command, so LDAC can't be switched from here.
- The V40i has no lights, so the lights section is hidden.

## Download and usage

1. Pair the earbuds in Windows (**Settings → Bluetooth & devices**).
2. Download `OpenSoundcore.exe` from the [Releases](../../releases/latest) page and run it.
3. Pick your earbuds on the **Overview** page. From then on the app connects automatically whenever the
   earbuds connect to the PC.

Requirements: Windows 10 version 2004 (build 19041) or later, or Windows 11, x64. The exe is
self-contained, so .NET doesn't need to be installed.

The exe isn't code-signed, so Windows SmartScreen may warn on first launch. Click **More info → Run anyway**.

Settings and the log are stored in `%APPDATA%\OpenSoundcore\` (`config.json`, `OpenSoundcore.log`).
Starting the exe again doesn't open a second copy. It brings up the window of the running one.

### Command-line options

| Option | Description |
|---|---|
| `--minimized` | Start in the tray without opening the window (used by "Start with Windows") |
| `--demo` | Demo mode: simulates a V40i, so no real earbuds are needed |
| `--demo-anc` | Demo mode that simulates a model with noise canceling |
| `--lang en\|ru` | UI language for this run |
| `--theme system\|light\|dark` | Theme for this run |
| `--device AA:BB:CC:DD:EE:FF` | Select the device by its Bluetooth address |
| `--screenshots <folder>` | Save a picture of every page, the tray icons and the tray menu, then exit. Uses demo mode unless `--device` is given |

## HTTP API

Enable it on the **Remote control** page. It's off by default. The default port is 21201, and only this
PC can reach it unless you allow access from the local network.

| Request | Result |
|---|---|
| `GET /` | A small web page with buttons for every action |
| `GET /state` | Device state as JSON |
| `GET /list_shortcuts` | List of available actions |
| `GET /<action>` | Run an action |

Actions: `toggle_connect`, `connect`, `disconnect`, `next_mode`, `mode_noise_canceling`,
`mode_transparency`, `mode_normal`, `next_eq`, `prev_eq`, `eq_signature`, `eq_custom`,
`toggle_gaming_mode`, `toggle_voice_prompt`, `toggle_dual_connections`, `refresh`, `show_settings`.

If you set a secret, pass it in the `X-Secret` header or as `?secret=...`.

```powershell
Invoke-RestMethod http://127.0.0.1:21201/state
Invoke-RestMethod http://127.0.0.1:21201/toggle_gaming_mode
```

The same actions can be bound to global keyboard shortcuts on the **Keyboard shortcuts** page.

## Known limitations

- **Voice prompts on the V40i**: during testing the earbuds rejected a write of the value they already
  had. It isn't confirmed yet whether turning voice prompts on and off works. If the command is
  rejected, the app shows an error and the checkbox reverts.
- **Connect / disconnect from Windows** uses the Windows Bluetooth audio driver
  (`KSPROPSETID_BtAudio`). It finds the device's audio endpoint, but the actual reconnect and disconnect
  haven't been verified on hardware yet.
- Only one pair of earbuds is controlled at a time.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
./build.ps1
```

The output is `dist\OpenSoundcore.exe`, a self-contained single file of about 53 MB. For a small exe
that needs the .NET 10 Desktop Runtime installed, run:

```powershell
./build.ps1 -FrameworkDependent
```

For ARM64, add `-Runtime win-arm64`.

The app icon is generated by a small tool:

```powershell
dotnet run --project tools/IconGen -- src/OpenSoundcore/Assets/app.ico
```

## How it works

The app opens an RFCOMM connection to the vendor service `0cf12d31-fac3-4553-bd80-d6832e7…`, or to
the SPP service as a fallback, through the Windows Runtime Bluetooth APIs. It then exchanges the same
packets as the official app:

- outbound: `08 EE 00 00 00 <command:2> <length:2 LE> <body> <checksum>`
- inbound: `09 FF 00 00 <status> <command:2> <length:2 LE> <body> <checksum>`

The checksum is the low byte of the sum of all preceding bytes.

| Folder | Contents |
|---|---|
| `src/OpenSoundcore/Protocol/` | Packet framing, V-series state parsing, equalizer (including DRC), commands |
| `src/OpenSoundcore/Bluetooth/` | RFCOMM link, demo transport, Windows audio connect / disconnect |
| `src/OpenSoundcore/Services/` | Connection manager with auto-reconnect, actions, hotkeys, HTTP server, config, log, localization |
| `src/OpenSoundcore/UI/` | Settings window, tray, custom controls such as the EQ graph |

It's built with C#, .NET 10 and WinForms, with no third-party dependencies.

## Credits

- [OpenSCQ30](https://github.com/Oppzippy/OpenSCQ30) by Kyle Scheuing: the Soundcore protocol
  implementation this project is based on.
- [OpenFreebuds](https://github.com/melianmiko/OpenFreebuds) by MelianMiko: the inspiration for the app's
  design and feature set.

## License

[GPL-3.0-or-later](LICENSE.txt), the same as OpenSCQ30, from which the protocol code is derived.

This project isn't affiliated with or endorsed by Anker Innovations. "Soundcore" is a trademark of
Anker Innovations.
