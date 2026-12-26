# Halka Emulator

A light, open-source Android 14 emulator for Windows, with a borderless window and full control from the terminal.
Halka is a small front end for Google's official Android Emulator engine.

![Design preview; Android is not running in this picture](docs/design-preview.png)

> **Status: early.** The code is tested without a real device. Boot time, speed and memory use on a real PC have not been measured yet.

## Install

1. Run `HalkaEmulator-win-Setup.exe`. It needs no administrator rights and adds `halka` to your terminal.
   The installer is not code-signed yet, so Windows SmartScreen may show a warning.
2. Open Halka Emulator, read and accept Google's Android SDK license, and let it download the engine (about 1.2 GB, once).
3. Press **Start**.

You need 64-bit Windows 10 or 11, 8 GB RAM or more, about 10 GB of free disk space, and virtualization turned on.
`halka doctor` checks these for you.

## Terminal

```
halka setup                       halka sms 01700000000 "Hello"
halka doctor                      halka call 01700000000
halka start --watch               halka network 3g
halka status                      halka gps 23.8103 90.4125
halka install app.apk             halka battery 20 unplugged
halka screenshot                  halka record 30
halka config ram 3072             halka update
halka stop                        halka help
```

`--watch` keeps an eye on Android and restarts it if it stops answering. The app window does this by default.

## What it cannot do

- The SIM is simulated. Calls, SMS and network types are for testing and never reach a real mobile operator. There is no 5G option.
- The light Android image has no Play Store and no Google Play services.
- Apps built only for ARM phones may not run.
- No emulator can promise never to hang. Halka detects it and restarts the device instead.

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
