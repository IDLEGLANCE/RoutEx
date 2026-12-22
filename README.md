<div align="center">

<img src="docs/header.png" alt="RoutEx: Route your sound." width="100%">

**Play your PC's sound on several devices at once.** Two pairs of headphones, or headphones and speakers, each with its own volume and delay.

[![Version](https://img.shields.io/badge/version-26.12.2-B9A7FF?labelColor=262033)](../../releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-B9A7FF?labelColor=262033)](#install)
[![Made with](https://img.shields.io/badge/made%20with-C%23%20%C2%B7%20WinUI%203-B9A7FF?labelColor=262033)](https://learn.microsoft.com/windows/apps/winui/winui3/)
[![License](https://img.shields.io/badge/license-GPL--3.0--or--later-B9A7FF?labelColor=262033)](LICENSE)

[Download](../../releases) · [Features](#features) · [Usage](#usage) · [Build](#build-from-source) · [License](#license) · [GitHub](https://github.com/IDLEGLANCE/RoutEx)

---

## Features

| | |
| --- | --- |
| **Several outputs** | Your default device is the source. Switch on any other output device and it plays a copy of the same sound. |
| **Volume and mute** | A volume slider and a mute button for every device. |
| **Delay** | Delay a device by up to 400 ms. |
| **Sound per app** | Send only selected apps to a device, or all except some (for example a voice chat). The apps keep playing on your default device too. |
| **Device detection** | New devices show up with *Refresh devices*, without resetting the ones you already set up. |
| **Remembers everything** | Volume, delay, on or off, chosen apps, window size and position. A device that comes back is switched on again. |
| **Tray and autostart** | Optional tray icon, start with Windows and start minimized. |
| **Update check** | A dot on the settings button tells you when a newer version exists. Can be turned off. |
| **Low latency** | The output buffer is 10, 20 or 30 ms. |

**Private by design.** No account and no telemetry. Everything stays on your PC. The only network access is the update check: once a day RoutEx asks GitHub for the latest release and sends no personal data (GitHub sees your IP address, as with any web page). Nothing is downloaded or installed automatically, and you can turn the check off under *Settings → General*.

## Install

Download `RoutEx-Setup-<version>.exe` from [Releases](../../releases). It installs for the current user only, needs no admin rights and adds a Start menu entry. Running the setup again offers an update or an uninstall that also removes your data.

> [!NOTE]
> The builds are not code-signed, so Windows SmartScreen may warn on first start. Choose **More info → Run anyway**.

Requirements: Windows 10 (build 17763) or Windows 11, 64-bit. *Sound per app* needs Windows 11 or Windows 10 build 20348 or later.

## Usage

**Connect.** Plug in the devices you want to use and press **Refresh devices**.

**Switch on.** Click the icon of a device. Its sound follows the source, your Windows default device.

**Delay.** Expand a row to set the delay for that device.

**Apps.** Click the small badge on a device icon. With **Only selected** you choose the apps you want to hear; none selected means every sound. With **All except** you mute single apps for that device. While an app is muted there, Windows system sounds are not copied.

The source device is shown on top. Its slider controls the Windows volume of your default device. It cannot be delayed.

<details>
<summary><b>Notes on delay</b></summary>

Bluetooth adds its own delay, often 100 to 300 ms, depending on the headphones and codec. RoutEx cannot reduce that. To line up outputs, delay the faster device (for example your speakers) until it matches the Bluetooth one.

</details>

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```powershell
dotnet build RoutEx -c Debug
```

The app is written to `Build\RoutEx.exe`.

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run:

```powershell
.\installer\build-installer.ps1
```

<details>
<summary><b>Project layout</b></summary>

| Path | Contents |
| :--- | :--- |
| `RoutEx/` | The WinUI 3 app: audio engine, interface, settings and tray |
| `installer/` | Inno Setup script, build script and installer images |
| `docs/` | Logo |

</details>

## License

RoutEx is free software under the **GNU GPL v3 or later**, see [LICENSE](LICENSE). It is provided as is, without warranty.

| Component | License |
| --- | --- |
| [NAudio](https://github.com/naudio/NAudio) | MIT |
| [.NET](https://dotnet.microsoft.com) | MIT |
| [Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/) | Microsoft Software License Terms |

The full texts are in [RoutEx/THIRD-PARTY-NOTICES.txt](RoutEx/THIRD-PARTY-NOTICES.txt). VB-Cable and Voicemeeter are products of VB-Audio and are not affiliated with this project.

</div>
