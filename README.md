# OpenSoundcore

**English** | [Русский](README.ru.md)

[![Download OpenSoundcore.exe](https://img.shields.io/github/v/release/98rambo/OpenSoundcore?label=Download%20OpenSoundcore.exe&style=for-the-badge&logo=windows&color=2D7FF9)](https://github.com/98rambo/OpenSoundcore/releases/latest/download/OpenSoundcore.exe)

**[Download the latest version](https://github.com/98rambo/OpenSoundcore/releases/latest/download/OpenSoundcore.exe)**
(Windows 10 / 11, x64, nothing to install) · [all releases and changes](https://github.com/98rambo/OpenSoundcore/releases)

A lightweight Windows tray app for **Soundcore** headphones: earbuds, open-ear and over-ear models.
It ships as a single `.exe` with no installer, no account and no cloud. It talks to the headphones
directly over Bluetooth, using the same control protocol as the official soundcore app.

The feature set follows [OpenFreebuds](https://github.com/melianmiko/OpenFreebuds) (a similar app for
Huawei FreeBuds). The Soundcore protocol is ported from [OpenSCQ30](https://github.com/Oppzippy/OpenSCQ30).

![Equalizer page, dark theme](docs/screenshots/sound-dark.png)

## Features

- **Tray icon** with a battery bar and connection state. Its menu shows battery levels, noise canceling
  modes, EQ presets, gaming mode, multipoint devices and connect / disconnect. Optional per-earbud battery
  numbers in the tray.
- **Noise canceling**: switch between noise canceling, transparency and normal mode from the tray menu,
  a keyboard shortcut or the HTTP API.
- **On-connect defaults**: pick a noise canceling mode, an EQ preset and a gaming mode state that are
  applied every time the headphones connect. For example, headphones that always power on with noise
  canceling can switch to normal mode right after they connect.
- **Equalizer**: 22 Soundcore presets plus your own 8-band curve. Drag the points with the mouse,
  save and load your curves, adjust the left / right volume balance.
- **Touch controls**: single, double and triple tap and long press for each earbud, plus a reset to
  factory defaults.
- **Multipoint**: turn it on or off, see the paired devices, and connect, disconnect or forget them.
- **Other settings**: voice prompts, gaming mode (low latency), auto power off and lights.
- **Notifications** on connect and on low battery.
- **Connect / disconnect the headphones from Windows** right from the tray, with no third-party tools.
- **Global keyboard shortcuts** for every action.
- **HTTP API** for scripts, Stream Deck, home automation and so on.
- Start with Windows, light and dark themes, English and Russian UI.
- **Diagnostics**: decoded device state, packet log, raw packet sender and a one-click report.

The app only shows the settings your headphones actually report, so the set of pages depends on the
model. See [Compatibility](#compatibility).

| | |
|---|---|
| ![Overview](docs/screenshots/overview.png) | ![Touch controls](docs/screenshots/gestures.png) |
| ![Multipoint](docs/screenshots/multipoint.png) | ![On-connect defaults](docs/screenshots/on-connect.png) |

<p align="center"><img src="docs/screenshots/tray-menu.png" alt="Tray menu" width="300"></p>

## Compatibility

Soundcore headphones share one control protocol: the app opens the vendor's Bluetooth service and
exchanges the same packets as the official app. That's why it isn't tied to a single model. What differs
between models is the layout of the state packet, the block in which the headphones report their battery,
EQ, button settings and so on. The layout decides which pages the app can fill in.

| Feature | Works on |
|---|---|
| Connection and auto-reconnect, tray, notifications, keyboard shortcuts, HTTP API, diagnostics | Any Soundcore headphones with the vendor control service |
| Noise canceling, transparency and normal mode, the on-connect mode | Models with ANC, both earbuds and over-ear. The app detects support on the first connection |
| Battery levels and firmware version | Earbuds that use the common Soundcore state layout |
| Equalizer, touch controls, multipoint, voice prompts, gaming mode, auto power off, lights | Models whose full state layout is implemented. At the moment that's the V-series layout |

Tested on hardware: **soundcore V40i** (A3878), with the full feature set. Users also report that noise
canceling modes and the on-connect mode work on over-ear Soundcore headphones.

**Tried it on another model?** Please open an issue with the report from the **Diagnostics** page
(the **Save report…** button), even if everything works. It shows which parts of the state the app
understood and helps add the model properly.

**Adding a model.** OpenSCQ30 describes the state layouts of many more Soundcore models. Porting one is
mostly a matter of adding its layout to `Protocol/`. Pull requests are welcome.

<details>
<summary>Model notes: soundcore V40i</summary>

- The V40i has an open-ear design and **no noise-canceling modes**. It answers the sound-mode request
  with an empty stub, so the noise-canceling option on the "On connect" page is disabled for it.
- **Gaming mode doesn't lower latency right away** on the V40i. After the sound starts it begins with the
  usual buffer and shrinks it over about a minute. In an acoustic loopback test it was briefly *slower*
  than normal mode for the first ~25 s, then pulled ahead and settled about 150 ms lower. A short click test
  taken right after switching can therefore make it look inverted. It isn't: `1` means on, as in OpenSCQ30.
- The V40i rejects the **LDAC** command, so LDAC can't be switched from here.
- The V40i has no lights, so the lights section is hidden.
- The **V20i** (A3876) uses the same protocol and is expected to work, but hasn't been tested.

</details>

## Download and usage

1. Pair the headphones in Windows (**Settings → Bluetooth & devices**).
2. [Download `OpenSoundcore.exe`](https://github.com/98rambo/OpenSoundcore/releases/latest/download/OpenSoundcore.exe)
   and run it. No installation is needed.
3. Pick your headphones on the **Overview** page. From then on the app connects automatically whenever
   the headphones connect to the PC.

Requirements: Windows 10 version 2004 (build 19041) or later, or Windows 11, x64. The exe is
self-contained, so .NET doesn't need to be installed.

The exe isn't code-signed yet, so Windows may warn about it:

- the browser may say the file **isn't commonly downloaded**. Choose **Keep**;
- on first launch, Windows SmartScreen may show **Windows protected your PC**. Click
  **More info → Run anyway**.

This warning means Windows hasn't seen the file before. It isn't a virus detection. To check that the
file is the original one, compare its SHA-256 with the one in the release notes:
`Get-FileHash OpenSoundcore.exe`.

Settings and the log are stored in `%APPDATA%\OpenSoundcore\` (`config.json`, `OpenSoundcore.log`).
Starting the exe again doesn't open a second copy. It brings up the window of the running one.

### Command-line options

| Option | Description |
|---|---|
| `--minimized` | Start in the tray without opening the window (used by "Start with Windows") |
| `--demo` | Demo mode: simulates open-ear earbuds (a V40i), so no real headphones are needed |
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
An action the connected model doesn't support returns an error.

If you set a secret, pass it in the `X-Secret` header or as `?secret=...`.

```powershell
Invoke-RestMethod http://127.0.0.1:21201/state
Invoke-RestMethod http://127.0.0.1:21201/mode_transparency
```

The same actions can be bound to global keyboard shortcuts on the **Keyboard shortcuts** page.

## Known limitations

- **Connect / disconnect from Windows** uses the Windows Bluetooth audio driver
  (`KSPROPSETID_BtAudio`). It finds the device's audio endpoint, but the actual reconnect and disconnect
  haven't been verified on hardware yet.
- **Voice prompts on the V40i**: during testing the earbuds rejected a write of the value they already
  had. It isn't confirmed yet whether turning voice prompts on and off works. If the command is
  rejected, the app shows an error and the checkbox reverts.
- Only one pair of headphones is controlled at a time.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/).

**Status:** signing is being set up. Releases up to 1.0.1 are not signed.

- Release files are built from this repository by the [Build workflow](.github/workflows/build.yml) on
  GitHub-hosted runners. Nothing is built or signed on a developer's machine.
- Every signing request is approved by hand.
- Committers and reviewers: [98rambo](https://github.com/98rambo)
- Approvers: [98rambo](https://github.com/98rambo)

The release process is described in [docs/RELEASING.md](docs/RELEASING.md).

**Privacy policy.** This program will not transfer any information to other networked systems unless
specifically requested by the user or the person installing or operating it. It talks only to the
headphones you select, over Bluetooth. The HTTP API is off by default, and when it's on it only answers
requests from this PC unless you allow access from the local network.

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
| `src/OpenSoundcore/Protocol/` | Packet framing, state parsing (common part and the V-series layout), equalizer (including DRC), commands |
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
