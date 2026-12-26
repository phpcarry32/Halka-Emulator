**Windows only** (64-bit Windows 10 or 11). An early version. Download `HalkaEmulator-win-Setup.exe` and open it; nothing else is needed. Later versions arrive inside Halka itself (Settings, Check for updates).

- Halka has an icon next to the clock: a click shows Halka, a right click can hide it while Android keeps running, start or stop Android, update, or quit
- Faster: Android gets full priority while its window is in front, and the live picture needs less memory and work
- Fixed: a phone that was stopped from the terminal still looked as if it ran
- Fixed: a busy PC, or another program that uses adb, could make Halka restart a healthy phone
- Fixed: a setting changed in the window undid settings changed from the terminal
- Fixed: a mapped key could stay pressed after switching to another window
- Fixed: closing the window while the phone was stopping could cut that short
- Fixed: updating the engine could fail while its helper adb was still running
- Stopping a phone that is slow or still starting is quicker, and never brings back an older state
- Opening Halka again shows the one that is already running

The installer is not signed yet, so Windows may warn: choose More info, then Run anyway. Android itself is downloaded from Google after you accept its license.
