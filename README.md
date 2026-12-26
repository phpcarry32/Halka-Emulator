<img src="docs/logo.svg" width="96" alt="Halka logo: a white feather on a sunset">

# Halka Emulator

A light, open-source Android emulator for Windows, with a borderless window and full control from the terminal.
Halka is a small front end for Google's official Android Emulator engine.

![Design preview; Android is not running in this picture](docs/design-preview.png)

> **Status: early.** Every change is tried automatically on real Android 14 (Windows and Linux) and Android 17 (Linux) in slow virtual machines
> without a graphics card. Speed and games on a real PC have not been measured yet.

## Install

1. Run `HalkaEmulator-win-Setup.exe`. It needs no administrator rights and adds `halka` to your terminal.
   The installer is not code-signed yet, so Windows SmartScreen may show a warning.
2. Open Halka Emulator, read and accept Google's Android SDK license, choose an Android version, and let it download that and the engine
   (about 3 GB for Android 17 with Google Play, about 1.6 GB without Google).
3. Press **Start**.

Halka is for Windows only. You need 64-bit Windows 10 or 11, 8 GB RAM or more, about 15 GB of free disk space, and virtualization turned on.
`halka doctor` checks these for you.

## Choose your Android

Halka offers every version that Google publishes for PCs, from Android 5 to the newest one and its betas.
New devices use Android 17 with Google Play, so Play Store and Gmail sign-in are there.

```
halka images                      halka images all
halka new work --android 15       halka new old-phone --android 9 --type light
halka images install 16           halka images remove "android-36;default;x86_64"
```

`--type` is `play` (Play Store), `google` (Google services only) or `light` (no Google, smallest).
Each device keeps the version it was made with. Very old versions may not know some of the commands below.

## Many devices

```
halka clone halka                 halka clone halka --count 5
halka devices                     halka start --all
halka -d halka-2 install app.apk  halka -d all sms 01700000000 "Hello"
```

You can create as many as your disk holds. Each running device took 3.5 GB (light) to 4.7 GB (Google Play) of RAM in our tests, which sets how many can
run together; the engine allows 64 at most. In the window, **Devices** does the same, and can repeat your touches on all open devices.

## Terminal

```
halka setup | doctor | start [--watch] | stop | status | update
halka install app.apk             halka open com.example.app
halka sms 01700000000 "Hello"     halka call 01700000000
halka network 5g                  halka wifi off
halka proxy host:port:user:password            # time zone and Chrome's WebRTC follow the proxy
halka gps 23.8103 90.4125         halka battery 20 unplugged
halka dark on                     halka rotate landscape
halka setting set system font_scale 1.2
halka tap 360 640                 halka type "hello"
halka screenshot                  halka record 30
halka push photo.jpg              halka snapshot save clean
halka route walk.gpx 5            halka macro play login 10
halka config ram 3072             halka usage off
halka help
```

Everything in the window can be done here, and more: `halka shell`, `halka adb` and `halka console` give direct access
to Android and the engine. `halka help` lists every command.

`--watch` keeps an eye on Android and restarts it if it stops answering. The app window does this by default.

## What it cannot do

- The proxy covers everything that respects Android's proxy setting: browsers, Play Store and most apps. An app that ignores it still uses your PC's address. WebRTC protection works in Chrome only. On a device's very first start the proxy begins a moment after Android is ready.
- The proxy, with its password, is stored as plain text in Halka's folder in your user profile. Its time zone is looked up at ipwho.is, ipapi.co or ipinfo.io, through the proxy itself.
- The SIM is simulated. Calls, SMS and network types are for testing and never reach a real mobile operator. 5G mode only removes the speed limit.
- Google decides about Google accounts. It may still ask for a phone number or refuse a sign-in, and Halka does not hide that it is an emulator.
- Apps built only for ARM phones may not run.
- No emulator can promise never to hang. Halka detects it and restarts the device instead.

## Found a problem?

Press **Report a problem** in Settings or next to an error message, or run `halka report`. Your browser opens a
[report](https://github.com/phpcarry32/Halka-Emulator/issues) with the versions, settings and error filled in. Nothing is sent until you press the
button on that page, which needs a GitHub account. Reports are public: Halka takes out your proxy, user name, addresses and phone numbers, but please look before you send.

## Counting

Halka asks once whether it may be counted. Until you say yes, nothing is sent. After a yes, the app window sends one message a day to
[Aptabase](https://aptabase.com) with the version of Halka, Windows 10 or 11, and the version of Android. Aptabase works out the country and region from your
address. There is no name, no account, no number that stays the same from day to day, and nothing from inside Android. Change it in Settings or with
`halka usage off`. All of it is in [`UsageCount.cs`](src/Halka.Core/UsageCount.cs).

## Where things are kept

Everything Halka downloads or creates is in `%USERPROFILE%\.halka`. Set `HALKA_HOME` to use another folder.
Uninstalling Halka leaves this folder in place, so your Android data survives; delete it yourself to free the space.
Screenshots and recordings go to `Pictures\Halka`.

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet test tests/Halka.Tests
dotnet run --project src/Halka.App
dotnet run --project src/Halka.Cli -- help
```

To build the installer: `dotnet tool install -g vpk --version 1.2.161`, then run `./build-installer.sh` in Git Bash.

| Folder | What it holds |
| --- | --- |
| `src/Halka.Core` | Engine setup, start/stop, control, watchdog |
| `src/Halka.App` | The window (Avalonia) |
| `src/Halka.Cli` | The `halka` command |
| `tests/Halka.Tests` | Tests, including headless rendering of the window |

## License

[Apache-2.0](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the parts made by others.
