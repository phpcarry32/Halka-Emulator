**Windows only** (64-bit Windows 10 or 11). An early version. Download `HalkaEmulator-win-Setup.exe` and open it; nothing else is needed. Later versions arrive inside Halka itself (Settings, Check for updates).

- Fixed on Windows: the picture stood still after a tap until the window was resized
- Fixed: at the very first start Android with Google Play could refuse the connection and never finish starting
- Changing the time zone or the proxy no longer waits up to a minute for Android's answer
- After a crash, a power cut or a forced restart nothing goes back to an older state: Android starts from its disk as it is
- Copied files and installed apps are written to the disk at once
- If a snapshot does not wake up, Halka starts Android again by itself with the snapshot's files
- Halka says "ready" only when Android's home screen is really there, not when there is just a wallpaper
- If the state saved at the last stop is stuck, Android starts from the beginning by itself; your apps and files stay
- The phone keeps its own shape however you pull the window: no black bands at any side
- Says plainly when a proxy refuses its login

The installer is not signed yet, so Windows may warn: choose More info, then Run anyway. Android itself is downloaded from Google after you accept its license.
