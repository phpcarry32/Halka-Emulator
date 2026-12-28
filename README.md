<div align="center">

<img src="docs/logo.svg" width="96" alt="Halka Emulator logo: a white feather on a sunset">

# Halka Emulator: open-source Android emulator for Windows and Mac

**Run Android 5 to Android 17 on Windows and macOS. Google Play, many phones at once, no ads, and full control from the terminal.**

[![Latest version](https://img.shields.io/github/v/release/phpcarry32/Halka-Emulator?label=version)](https://github.com/phpcarry32/Halka-Emulator/releases/latest)
[![Build](https://github.com/phpcarry32/Halka-Emulator/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/phpcarry32/Halka-Emulator/actions/workflows/build.yml)
[![License: Apache 2.0](https://img.shields.io/badge/license-Apache--2.0-blue)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![macOS on Apple and Intel chips](https://img.shields.io/badge/macOS-Apple%20%7C%20Intel-555555)

### [Download for Windows](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-win-Setup.exe) · Mac: [Apple chip](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-osx-arm64-Setup.pkg) or [Intel](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-osx-x64-Setup.pkg)

[All downloads](https://github.com/phpcarry32/Halka-Emulator/releases/latest) · [Features](#features) · [Install](#install) · [Terminal commands](#terminal-commands) · [FAQ](#faq)

<img src="docs/android-17-emulator-windows.jpg" width="900" alt="Halka Emulator with Android 17 on its screen: an incoming test call, the Devices panel with cloned phones, and the tools for recording and macros">

</div>

Halka Emulator is a free, open-source Android emulator for Windows PCs and Macs. It runs Google's official Android system images on Google's own
Android Emulator engine, in a small borderless window, and you do not need Android Studio. It is made for trying apps, running several Android
phones side by side, and automating Android from the command line.

> **Status: early.** Every change is tried automatically on real Android 14 (Windows, Linux and Intel Macs) and Android 17 (Linux) in slow virtual machines
> without a graphics card. On Macs with an Apple chip Halka itself is tried, but Android could not be yet. Speed, games and
> the choice of the faster graphics card have not been tried on a real PC yet.

## Features

| | |
| --- | --- |
| **Any Android version** | Every version Google publishes for your kind of computer, from Android 5 to Android 17 and the betas |
| **Google Play** | Play Store, Gmail and Google sign-in, or a smaller Android without Google |
| **Many phones at once** | Clone a phone with its apps and data, run several together, and repeat your touches on all of them |
| **Simulated SIM** | Receive test SMS and calls, set the signal, and choose 5G, 4G, 3G or slower |
| **Proxy** | An HTTP or SOCKS5 proxy for each phone, also with a login. The time zone follows the proxy, and WebRTC in Chrome stays behind it |
| **DNS of your choice** | AdGuard, Cloudflare, Google, Quad9 or your own server for each phone, encrypted. Needs Android 9 or newer |
| **Location and sensors** | GPS position, GPX routes, battery level, fingerprint, rotation |
| **Install and share files** | APK, APKS, XAPK and APKM files, and files copied to the phone |
| **Window** | A handle above the phone moves the window and makes it smaller or larger. Volume buttons beside the screen, full screen with F11 |
| **Mouse and keyboard** | Scroll with the wheel, also sideways, and type in any language. Ctrl+V pastes from your computer, and Ctrl+A, C, X and Z work in Android |
| **Keyboard keys and macros** | Put keys on spots of the screen, or record touches and play them again |
| **Screenshots and video** | One button, saved in your Pictures folder |
| **Quick start and snapshots** | The phone comes back as you left it, and you can save and return to any state |
| **Watchdog** | If Android stops answering, Halka restarts it |
| **Full terminal control** | Phones, apps, SIM, network, files and settings are also `halka` commands, for scripts and test automation |
| **No ads, no account** | Open source under Apache 2.0. Nothing about you is sent unless you agree to be [counted](#counting) |

## Screenshots

<table>
<tr>
<td align="center"><img src="docs/android-emulator-multiple-devices.jpg" alt="Devices panel of Halka Emulator: clone, start and delete several Android phones on one PC"><br><b>Many phones.</b> Clone one, or start them all</td>
<td align="center"><img src="docs/android-emulator-sms-proxy.jpg" alt="SIM and network panel of Halka Emulator: send a test SMS, make a test call, set the network speed, a proxy and the DNS"><br><b>SIM and network.</b> Test SMS, calls, 5G, proxy and DNS</td>
</tr>
<tr>
<td align="center"><img src="docs/android-emulator-keyboard-macros.jpg" alt="Tools panel of Halka Emulator: record the screen, rotate, map keyboard keys and record macros"><br><b>Tools.</b> Recording, keyboard mapping, macros</td>
<td align="center"><img src="docs/android-emulator-settings.jpg" alt="Settings panel of Halka Emulator next to the Android settings: RAM, processor cores and graphics"><br><b>Settings.</b> RAM, cores and graphics</td>
</tr>
</table>

<sub>The window of Halka 0.3.20, drawn by its own code. The Android screens in it were captured earlier from Android 17 with Google Play running in Halka;
the clock and the status icons were set with Android's demo mode.</sub>

## Install

### Windows

1. [Download `HalkaEmulator-win-Setup.exe`](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-win-Setup.exe) and open it. It needs no administrator rights and adds `halka` to your terminal.
   The installer is not code-signed yet, so Windows SmartScreen may show a warning: choose **More info**, then **Run anyway**.
2. Open Halka Emulator, read and accept Google's Android SDK license, choose an Android version, and let it download that and the engine
   (about 3 GB for Android 17 with Google Play, about 1.6 GB without Google).
3. Press **Start**.

### Mac

1. Download the installer for your Mac: [Apple chip (M1 and later)](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-osx-arm64-Setup.pkg) or [Intel](https://github.com/phpcarry32/Halka-Emulator/releases/latest/download/HalkaEmulator-osx-x64-Setup.pkg).
   The Apple menu, **About This Mac**, shows which one you have.
2. Open it. macOS will refuse at first, because Halka is not registered with Apple (that costs a yearly fee). Go to **System Settings, Privacy & Security**,
   scroll down and choose **Open Anyway**. The same can happen once more when you first open Halka. It needs no password and goes into the
   Applications folder in your home folder.
3. Continue as on Windows: accept the license, choose an Android version, press **Start**. New Terminal windows know the `halka` command.

New versions arrive inside Halka itself.

### System requirements

| | |
| --- | --- |
| Windows | 64-bit Windows 10 or 11 |
| Mac | macOS 14 or later, Apple chip or Intel |
| RAM | 8 GB or more |
| Free disk space | About 15 GB, better on an SSD |
| Processor | On a PC: virtualization turned on in the BIOS. On a Mac: nothing to do |

`halka doctor` checks the memory and the disk space and, once the engine is installed, virtualization.

## Choose your Android version

Halka offers every version that Google publishes for your kind of computer, from Android 5 to the newest one and its betas.
New devices use Android 17 with Google Play, so Play Store and Gmail sign-in are there.

```
halka images                      halka images all
halka new work --android 15       halka new old-phone --android 8.1 --type light
halka images install 16           halka images remove "android-36;default;x86_64"
```

`--type` is `play` (Play Store), `google` (Google services only) or `light` (no Google, smallest).
Not every version comes in every type; `halka images` shows what there is. Each device keeps the version it was made with. Very old versions may not know some of the commands below.

## Run many Android phones at once

```
halka clone halka                 halka clone halka --count 5
halka devices                     halka start --all
halka -d halka-2 install app.apk  halka -d all sms 01700000000 "Hello"
```

You can create as many as your disk holds. Each running device took 3.5 GB (light) to 4.7 GB (Google Play) of RAM in our tests, which sets how many can
run together. That was with the memory setting at 2.5 GB. On a computer with 24 GB of RAM or more a new device gets 4 GB and takes more; the engine allows 64 at most. In the window, **Devices** does the same, and can repeat your touches on all open devices.

## Terminal commands

```
halka setup | doctor | start [--watch] | stop | status | update
halka install app.apk             halka open com.example.app
halka sms 01700000000 "Hello"     halka call 01700000000
halka network 5g                  halka wifi off
halka proxy host:port:user:password            # time zone and Chrome's WebRTC follow the proxy
halka dns adguard                              # or cloudflare, google, quad9, your own server, off
halka gps 23.8103 90.4125         halka battery 20 unplugged
halka dark on                     halka rotate landscape
halka setting set system font_scale 1.2
halka tap 360 640                 halka type "hello"
halka screenshot                  halka record 30
halka push photo.jpg              halka snapshot save clean
halka route walk.gpx 5            halka macro play "<name>" 10
halka config ram 3072             halka usage off
halka help
```

What the window does with Android can be done here too, except recording a macro. And there is more: `halka shell`, `halka adb` and `halka console` give direct access
to Android and the engine. `halka help` lists every command.

`--watch` keeps an eye on Android and restarts it if it stops answering. The app window does this by default.

## What it cannot do

- The proxy covers everything that respects Android's proxy setting: browsers, Play Store and most apps. An app that ignores it still uses your PC's address. WebRTC protection works in Chrome only. On a device's very first start the proxy begins a moment after Android is ready.
- The proxy, with its password, is stored in Halka's folder in your user profile: on Windows encrypted for your Windows account, on a Mac as plain text. Its time zone is looked up at ipwho.is, ipapi.co or ipinfo.io, through the proxy itself.
- The DNS of your choice needs Android 9 or newer. It looks up web addresses, encrypted, straight from your computer and not through the proxy. Pages opened through a proxy are looked up by the proxy.
- The SIM is simulated. Calls, SMS and network types are for testing and never reach a real mobile operator. 5G mode only removes the speed limit.
- Google decides about Google accounts. It may still ask for a phone number or refuse a sign-in, and Halka does not hide that it is an emulator.
- On Windows and Intel Macs, apps built only for ARM phones may not run. On Macs with an Apple chip Android itself is ARM, so those apps fit there.
- No emulator can promise never to hang. Halka detects it and restarts the device instead.

## FAQ

**Is there a free, open-source Android emulator for Windows?**
Yes. Halka Emulator is free, its code is here under the Apache 2.0 license, and it shows no ads.

**Does it need Android Studio?**
No. Halka downloads the engine and Android straight from Google by itself.

**Does it have the Google Play Store?**
Yes, choose an Android "with Google Play". Google itself decides about signing in to an account.

**Can I run it on a PC with little RAM?**
8 GB is the least. A phone without Google took about 3.5 GB in our tests and one with Google Play about 4.7 GB, so on 8 GB run one at a time.

**How many Android phones can I run at the same time?**
As many as your RAM allows, 64 at most.

**Can I use a different proxy for each phone?**
Yes, in the window or with `halka -d halka-2 proxy host:port:user:password`.

**Can I control the Android emulator from the command line?**
Yes. Install apps, tap, type, take screenshots, send test SMS and more with [`halka`](#terminal-commands). `halka adb` gives plain adb.

**Which Android versions can I use?**
Android 5 to Android 17, and the betas that Google publishes.

**Chrome stays black. What can I do?**
Open Settings in Halka, choose Graphics: **PC's GPU, Chrome fix**, then stop and start the phone. In the terminal: `halka config gpu host-no-vulkan`.
If that does not help, choose **Without GPU**, which is slow.

**Can I block ads in Android?**
Many of them: choose AdGuard as the DNS in SIM and network, or run `halka dns adguard`. Ads that come from the same address as the page or video stay.

**Is it good for games?**
Not tested yet, and games built only for ARM phones may not run. For heavy games an emulator made for gaming is the safer choice today.

**Does it work on a Mac?**
Yes, there is an [installer](#mac) for Intel Macs and one for Apple chips (M1 and later). Android has been tried on Intel Macs; on Apple chips not yet, so please [report](https://github.com/phpcarry32/Halka-Emulator/issues) how it goes.

**Does it work on Linux?**
There is no Linux version to download. The tests run there, so building it from source should work.

## Found a problem?

Press **Report a problem** in Settings or next to an error message, or run `halka report`. Your browser opens a
[report](https://github.com/phpcarry32/Halka-Emulator/issues) with the versions, settings and error filled in. Nothing is sent until you press the
button on that page, which needs a GitHub account. Reports are public: Halka takes out your proxy, user name, addresses and phone numbers, but please look before you send.

## Counting

Halka asks once whether it may be counted. Until you say yes, nothing is sent. After a yes, the app window sends one message a day to
[Aptabase](https://aptabase.com) with the version of Halka, the main version of Windows or macOS, and the version of Android. Aptabase works out the country and region from your
address. There is no name, no account, no number that stays the same from day to day, and nothing from inside Android. Change it in Settings or with
`halka usage off`. All of it is in [`UsageCount.cs`](src/Halka.Core/UsageCount.cs).

Everything that Halka sends, and to whom, is on one page: [Privacy](PRIVACY.md).

## Where things are kept

Android, your phones and the settings are in `.halka` in your user folder (`%USERPROFILE%\.halka` on Windows, `~/.halka` on a Mac). Set `HALKA_HOME` to use another folder.
Uninstalling Halka leaves this folder in place, so your Android data survives; delete it yourself to free the space.
Screenshots and recordings go to the folder `Halka` in your Pictures. The few things that Halka writes elsewhere are listed under [Privacy](PRIVACY.md#what-stays-on-your-computer).

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet test tests/Halka.Tests
dotnet run --project src/Halka.App
dotnet run --project src/Halka.Cli -- help
```

To build the installer: `dotnet tool install -g vpk --version 1.2.161`, then run `./build-installer.sh` in Git Bash, or `./build-mac.sh` on a Mac.

| Folder | What it holds |
| --- | --- |
| `src/Halka.Core` | Engine setup, start/stop, control, watchdog |
| `src/Halka.App` | The window (Avalonia) |
| `src/Halka.Cli` | The `halka` command |
| `tests/Halka.Tests` | Tests, including headless rendering of the window |

## Credit and license

Made by [phpcarry32](https://github.com/phpcarry32) and the Halka Emulator contributors.

You may use, change and share this code, also in products you sell, **but the credit has to stay**: the Apache 2.0 license requires you to pass on
[NOTICE](NOTICE) and keep the copyright lines in the source. Please also show this where your users can see it:

> Based on [Halka Emulator](https://github.com/phpcarry32/Halka-Emulator) by phpcarry32

AI agents find the same rules in [AGENTS.md](AGENTS.md).

[Apache-2.0](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the parts made by others.

Android, Google Play and Gmail are trademarks of Google LLC. Halka Emulator is an independent project, not made or endorsed by Google.
