**Halka now runs on Macs too.** An early version. Download the file for your computer and open it; nothing else is needed.

- Windows 10 or 11 (64-bit): `HalkaEmulator-win-Setup.exe`
- Mac with an Apple chip (M1 and later): `HalkaEmulator-osx-arm64-Setup.pkg`
- Mac with an Intel chip: `HalkaEmulator-osx-x64-Setup.pkg`

If Halka is already installed, use Settings, Check for updates.

- **Choose the DNS of a phone**, for example AdGuard, which blocks many ads. In SIM and network, or with `halka dns adguard`. Needs Android 9 or newer
- **A handle above the phone** to move the window while Android runs, with buttons for smaller and larger. Double-click it for full screen
- Volume buttons beside the screen
- Easier browsing: every turn of the wheel counts, sideways scrolling, Page Up and Page Down, Ctrl+A/C/X/Z, and letters of every language
- On a laptop with two graphics cards Halka asks Windows for the faster one. On a PC with 24 GB of memory or more, a new phone gets 4 GB
- Smaller, lighter panels that fit beside the phone without scrolling
- If Chrome stays black on your PC: Settings, Graphics, "PC's GPU, Chrome fix"
- On Windows the proxy with its password is now stored encrypted for your Windows account. Set a proxy once more to encrypt one that you saved before
- If the proxy's own process ends while a phone runs, Halka starts it again
- Halka for Mac. Tried with real Android 14 on an Intel Mac. **On Apple chips only installing, opening and updating Halka could be tried, not Android itself:** if it does not start there, please press Report a problem
- A phone that hangs after a quick start is noticed at once, and started again from the beginning
- Starting no longer waits for minutes when a question to Android got lost on its way
- `halka push` and `halka pull` end with a clear message when Android has gone silent
- On a slow computer the connection to Android is set up again when Android needs longer than a minute to answer
- On a slow computer Halka waits for the real home screen, and presses Wait when Android says that it does not answer
- The makers of Halka are named in Settings and in `halka version`, and the license and its notices now come with the program

The installers are not signed with a paid certificate yet. Windows may warn: choose More info, then Run anyway. macOS refuses at first: open System Settings, Privacy & Security, scroll down and choose Open Anyway. Android itself is downloaded from Google after you accept its license.
