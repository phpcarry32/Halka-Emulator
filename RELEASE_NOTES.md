An early version for Windows 10 and 11 (64-bit). Download `HalkaEmulator-win-Setup.exe` and open it.

**There is no Mac version any more**, because too few people used it. 0.3.19 was the last one; it stays available and gets no more updates.

If Halka is already installed, open Settings and press Check for updates. When it is ready, press Update now: up to 0.3.19, Halka may otherwise close by itself about a minute later. From 0.3.20 on it waits until you close it.

## New in 0.3.20

- **Choose the DNS of each phone**, for example AdGuard, which blocks many ads. In SIM and network, or with `halka dns adguard`. Needs Android 9 or newer
- **A handle above the phone** moves the window while Android runs. Its buttons make the window smaller or larger, and a double-click fills the screen
- **Volume buttons** beside the screen
- **Smaller panels** that fit beside the phone without scrolling
- **Mouse and keyboard**: every turn of the wheel counts, also sideways. Page Up, Page Down, Ctrl+A, C, X and Z, and letters of every language work
- **If Chrome stays black**: open Settings, choose Graphics: "PC's GPU, Chrome fix", then stop and start the phone
- **Two graphics cards**: Halka asks Windows to use the faster one, unless you chose one in Windows yourself
- **Memory**: on a computer with 24 GB or more, a new phone gets 4 GB

## Not proven yet

- The choice of the faster graphics card, speed and games were not tried on a real PC
- The installer is not signed with a paid certificate. Windows may warn: choose More info, then Run anyway.

## From the versions just before

- On Windows the proxy with its password is stored encrypted for your Windows account. If you saved one before that, set it once more
- If the proxy's own process ends while a phone runs, Halka starts it again
- A phone that hangs after a quick start is noticed at once and started again from the beginning
- On a slow computer Halka waits longer for Android, and presses Wait when Android says that an app does not answer
- The makers of Halka are named in Settings and in `halka version`, and the license and its notices come with the program
- `halka push` and `halka pull` end with a clear message when Android does not answer

Android itself is downloaded from Google after you accept its license.
