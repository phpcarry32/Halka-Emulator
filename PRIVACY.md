# Privacy

This is about Halka Emulator, the program, from the Microsoft Store or from GitHub. It is made by phpcarry32 and the Halka Emulator contributors.

**Halka has no account, no ads and no tracking. What you do in Android stays on your computer and in the apps you use there.**

## What Halka sends

| What | When | To whom |
| --- | --- | --- |
| The version of Halka, the main version of Windows or macOS, and the version of Android | Once a day, **only if you said yes** when Halka asked | [Aptabase](https://aptabase.com/legal/privacy), which works out the country and region from your internet address |
| Requests for the list of Android versions, the license and the files | When you open Devices, look for, download or update an Android version or the engine | Google (dl.google.com) |
| A request for the address, place and time zone of your proxy | Only if you use a proxy: when you set it while Android is on, and each time that phone starts, also with "Match the time zone" off | ipwho.is, ipapi.co or ipinfo.io, through that proxy |
| The names of the web addresses that a phone looks up, encrypted. Pages opened through a proxy are looked up by the proxy instead | Only if you choose a DNS server for that phone in Halka | The service you chose: AdGuard, Cloudflare, Google, Quad9 or your own server. It is asked directly, not through the proxy |
| A made-up name ending in `metric.gstatic.com`, to test that DNS server | When you choose it while Android is on, and each time that phone starts | The same DNS service |
| A look for a newer Halka | A few times a day, not in the copy from the Microsoft Store | GitHub |

Like every website, these services see the internet address that the request comes from. Counting holds no name, no account and no number
that stays the same from day to day. Turn it off in Settings or with `halka usage off`.

Your proxy itself, if you set one, receives what Android sends through it.

**Report a problem** opens a page on GitHub in your browser. Its link carries your versions, a few settings, the memory and processor threads of
your PC, and the error, so GitHub receives these when the page opens. Halka first tries to take out names, addresses and proxy logins.
The report becomes public only when you submit it there.

## What stays on your computer

Halka keeps Android, its settings and its logs in the folder `.halka` in your user profile, and screenshots and videos in the folder `Halka` in your Pictures.
A proxy, with its password, is kept there too: on Windows encrypted for your Windows account, on a Mac as plain text. Halka's makers have no access to any of it. Delete a phone in Halka, or the whole folder, to remove it.
Uninstalling Halka does not delete this folder.

Outside that folder Halka writes only this:

- **On Windows, the choice of the faster graphics card.** When a phone starts with the PC's GPU, Halka asks Windows to run the engine on the faster card.
  This is an entry for each program of the engine in the registry, under `HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences`. You find it in Windows under
  Settings, System, Display, Graphics. A choice that you made there stays. Uninstalling Halka does not remove the entries; you can remove them there.
- **The `halka` command.** On Windows the installer adds Halka's folder to your user's `Path`, and uninstalling takes it out again.
  On a Mac Halka adds one line to `.zprofile` in your home folder, which you can delete.
- **The picture of the phone.** While a phone is open, its present picture is in a temporary file, which goes away when the window closes.
- **The clipboard.** Text that you copy inside Android is also put on your computer's clipboard while Halka's window is in use. The other way, it is passed on only when you paste.

The program itself is where its installer or the Microsoft Store puts it. Google's engine and its tools also keep a few small files of their own, such as `.emulator_console_auth_token` in your user folder.

## Google and other apps

The engine and Android come from Google and are under [Google's terms](https://developer.android.com/studio/terms) and [privacy policy](https://policies.google.com/privacy).
If you sign in to Google or use an app inside Android, their own rules apply.

## Questions

Ask at https://github.com/phpcarry32/Halka-Emulator/issues. Questions there are public.
