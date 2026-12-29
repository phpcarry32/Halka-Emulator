# The page in the Microsoft Store

This file is the only source for the submission of Halka Emulator (Store ID 9P6MSJP724X9). Where a field in Partner Center differs, this file is right.
Copy each part into the field of the same name and save each page. The Store listing is in English (United States).

The owner does these by hand: the declaration under Age ratings, the uploads, and "Submit for certification".
Pictures, for Desktop: `store/screenshots`, in the order of their numbers. Store logo (300 x 300): `store/store-icon-300.png`.
Store logos and wide picture: `store/art/poster-1440x2160.png` (9:16 Poster art), `store/art/box-2160x2160.png` (1:1 Box art), `store/art/wide-3840x2160.png` (16:9 Super hero art).

| Field | Answer |
| --- | --- |
| Price | Free |
| Category | Developer tools |
| Does the product collect personal information? | Yes (only after the person agrees). Privacy policy: `https://github.com/phpcarry32/Halka-Emulator/blob/main/PRIVACY.md` |
| Website | `https://github.com/phpcarry32/Halka-Emulator` |
| Support | `https://github.com/phpcarry32/Halka-Emulator/issues` |
| System requirements | Minimum: 8 GB memory, x64. Recommended: 16 GB memory |
| Device family | Windows 10/11 Desktop only |
| Markets, visibility | All markets, everyone can find it in the Store |
| Publishing hold | Publish as soon as it passes certification |
| Copyright and trademark info | Copyright 2026 phpcarry32 and the Halka Emulator contributors. Android and Google Play are trademarks of Google LLC. |
| Additional license terms | Apache License 2.0: `https://github.com/phpcarry32/Halka-Emulator/blob/main/LICENSE` |
| Developed by | PHPCARRY |
| Restricted capability runFullTrust | The text after "Why runFullTrust" below. The field appears after the package is uploaded |

## Short description

A light, open-source Android emulator for your PC. No ads, no account.

## Description

Halka Emulator runs Android on your Windows PC in a clean window without borders. It needs Google's Android Emulator and an Android system image, and downloads both from Google after you accept Google's license. It also needs hardware virtualization, with Windows Hypervisor Platform turned on or the Android Emulator hypervisor driver installed.

Halka is free, open source, and shows no ads.

Choose the Android version you want, from Android 5 to the newest. Google Play is available for most versions from Android 9. You do not need Android Studio.

Made for people who test apps, and for everyone who wants a phone on the PC:
• Run several phones at once, and clone one with all its apps
• Install APK files by dropping them on the phone
• Receive test SMS and calls on a simulated SIM, and choose 5G, 4G, 3G or slower
• Give each phone its own proxy, with a matching time zone
• Choose the DNS of each phone, for example one that blocks many ads (Android 9 or newer)
• Move the window and change its size with the handle above the phone
• Put keyboard keys on the screen, and record and replay macros
• Take screenshots and videos with one button
• Control your phones from the terminal with the "halka" command

If Android stops answering, Halka restarts it.

What you need: a 64-bit PC with 8 GB of memory, virtualization turned on in the BIOS, and about 15 GB of free disk space. The first download is about 1.6 GB for Android 17, or about 3 GB with Google Play. Older versions are smaller.

To remove Halka completely: stop all phones, uninstall Halka in Windows Settings, then delete the folder ".halka" in your user folder. It holds the downloaded Android versions and everything on your phones.

Good to know: the SIM is simulated, so calls and SMS never reach a real network. Some apps made only for ARM phones do not run. Speed and games have not been measured on real PCs yet. Google decides about signing in to Google accounts.

Halka is an independent project. It is not made or approved by Google. Android and Google Play are trademarks of Google LLC.

## What's new in this version

• Choose the DNS of each phone, for example one that blocks many ads (Android 9 or newer)
• A handle above the phone moves the window and changes its size
• Volume buttons beside the screen, and smaller panels that fit without scrolling
• Better mouse wheel, touchpad and keyboard, with letters of every language
• If Chrome stays black: Settings, Graphics, "PC's GPU, Chrome fix"
• Many fixes for starting and stopping phones

## Search terms

android emulator, emulator, apk, app testing, virtual phone, adb, android

## Notes for certification

Halka Emulator is an open-source desktop app (https://github.com/phpcarry32/Halka-Emulator) that starts Google's official Android Emulator. No sign-in is needed.

How to test: open Halka, read and accept Google's Android SDK license, choose "Android 14" without Google Play (about 1.2 GB), press Download, then Start. The first start of Android can take a few minutes. The PC needs hardware virtualization (Intel VT-x or AMD-V, with Windows Hypervisor Platform or the Android Emulator hypervisor driver; the Store package itself contains no driver). In a virtual machine without nested virtualization Halka opens and downloads, but Android cannot start; Halka then says why.

Why runFullTrust: Halka is a Win32 desktop app (.NET). It starts the emulator engine as a separate process, talks to it on local ports, and keeps the Android disk images in the user profile.

Downloads: the person chooses an Android version and accepts Google's license; Halka then gets the engine and the Android image from Google's own server (dl.google.com) and checks them against Google's list. This is the described purpose of the app. Nothing is downloaded from the developer.

Privacy: one message a day, without a name or account, is sent only after the person says yes to a question in the app.

## Age rating questions

Online content: yes, because Android inside Halka has a browser and can have the Play Store. A utility for developers. No violence, no gambling, no purchases, no user-to-user communication by Halka itself, no location sharing. If asked whether the app gives access to the internet or to other apps: yes, Android inside it contains a browser and can install apps.
