// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.App;

/// <summary>All UI text in one place. A missing key throws.</summary>
public sealed class Strings
{
    public string this[string key] => All[key];

    static readonly Dictionary<string, string> All = new()
    {
        ["off"] = "Off", ["booting"] = "Starting", ["running"] = "Running", ["stopping"] = "Stopping",
        ["restarted"] = "It stopped responding and was restarted",
        ["gaveup"] = "It keeps stopping. Change the RAM or graphics setting, then start again.",
        ["black"] = "Android runs, but the graphics driver shows no picture. Open Settings, choose Graphics: Chrome fix, then stop and start. If that does not help, choose Without GPU, which is slow.",
        ["blackStill"] = "Android runs, but the graphics driver shows no picture. Open Settings, choose Graphics: Without GPU, then stop and start. That is slow, so also try a newer graphics driver.",
        ["blackChrome"] = "Is Chrome black? Some graphics drivers cannot draw it. Open Settings, choose Graphics: Chrome fix, then stop and start.",
        ["blackAnyway"] = "Android runs, but there is no picture. Stop and start it once more.",
        ["trayShow"] = "Show Halka", ["trayHide"] = "Hide Halka", ["trayQuit"] = "Quit",
        ["credit"] = Halka.Core.Credit.Text,
        ["report"] = "Report a problem", ["reportTip"] = "Opens a page in your browser with the details filled in. You read it and send it yourself; it needs a GitHub account.",
        ["usageAsk"] = "May Halka be counted?",
        ["usageWhat"] = "Once a day it would send its version and the versions of your system and of Android. Aptabase, which does the counting, also sees your country and region. No name, no account, nothing from inside Android.",
        ["usageYes"] = "Yes, count me", ["usageNo"] = "No", ["usageSetting"] = "Count this Halka once a day",
        ["updateOffer"] = "is here", ["updateHow"] = "It takes a few seconds. Phones that are on stay on.", ["updateLater"] = "Later",
        ["updateLaterTip"] = "It installs itself when you close Halka.", ["updateCheck"] = "Check for updates", ["updateApply"] = "Update now", ["updateLooking"] = "Looking for a newer version",
        ["updateNone"] = "This is the newest version.", ["updateLoading"] = "Downloading", ["updateReady"] = "is ready. Halka restarts in a few seconds; phones that are on stay on.",
        ["updateFailed"] = "The update server could not be reached.", ["updateStore"] = "The Microsoft Store keeps this copy up to date.", ["updateNotInstalled"] = "Only an installed Halka can update itself.",
        ["firstStart"] = "Starting. The first time takes a few minutes and uses the computer heavily.",
        ["start"] = "Start", ["stop"] = "Stop", ["close"] = "Close window", ["minimize"] = "Minimize",
        ["handle"] = "Drag to move. Double-click for full screen, F11 to come back.", ["smaller"] = "Smaller", ["larger"] = "Larger",
        ["back"] = "Back", ["home"] = "Home", ["recents"] = "Recent apps",
        ["screenshot"] = "Screenshot", ["install"] = "Install APK", ["sim"] = "SIM and network", ["settings"] = "Settings",
        ["setupTitle"] = "Choose your Android",
        ["setupBody"] = "It comes straight from Google and is downloaded once.",
        ["loadLicense"] = "Read the license", ["accept"] = "I have read and accept the Android SDK license",
        ["download"] = "Download and install", ["cancel"] = "Pause",
        ["stageDownloading"] = "Downloading", ["stageVerifying"] = "Verifying", ["stageExtracting"] = "Unpacking", ["stageDone"] = "Ready",
        ["Emulator"] = "Engine", ["PlatformTools"] = "Connection tools",
        ["installing"] = "Installing", ["installed"] = "Installed", ["saved"] = "Saved", ["sent"] = "Sent",
        ["simNote"] = "A simulated SIM for testing. Calls and SMS never reach a real carrier.",
        ["number"] = "Number", ["message"] = "Message", ["sendSms"] = "Send SMS", ["call"] = "Call", ["hangup"] = "End call",
        ["network"] = "Network", ["signal"] = "Signal", ["battery"] = "Battery", ["location"] = "Location",
        ["proxy"] = "Proxy", ["proxyHint"] = "host:port:user:password", ["proxyZone"] = "Match the time zone to the proxy", ["proxyRtc"] = "Stop WebRTC leaks in Chrome",
        ["proxyOn"] = "Use proxy", ["proxyOff"] = "Turn off", ["noProxy"] = "No proxy. HTTP and socks5:// both work.", ["proxySaved"] = "Used each time this device starts.", ["proxyTrying"] = "Connecting", ["proxyStays"] = "It stays set until you turn it off, so nothing goes around it.", ["proxyEnding"] = "Turning it off", ["proxyEmpty"] = "Write the proxy above first, for example 203.0.113.7:8080",
        ["dns"] = "DNS", ["dnsAuto"] = "Automatic", ["dnsOwn"] = "Own server", ["dnsHint"] = "abc123.d.adguard-dns.com", ["dnsUse"] = "Use this DNS", ["use"] = "Use",
        ["dnsTrying"] = "Trying the server", ["dnsOn"] = "In use now.", ["dnsLater"] = "Used when this device starts.",
        ["dnsNote"] = "Looks up web addresses. Pages opened through a proxy are looked up by the proxy.",
        ["apply"] = "Apply", ["applyRadio"] = "Apply signal, battery and network", ["applyLocation"] = "Apply location", ["locationHelp"] = "Write the location as two numbers, for example 23.8103, 90.4125", ["dismiss"] = "Dismiss",
        ["net.full"] = "Full speed", ["net.5g"] = "5G", ["net.4g"] = "4G", ["net.3g"] = "3G", ["net.edge"] = "EDGE", ["net.2g"] = "2G", ["net.off"] = "No connection",
        ["ram"] = "Memory", ["cores"] = "Processor cores", ["gpuSlow"] = "Slow: the processor draws everything. Choose the GPU, or Chrome fix if Chrome stays black.", ["gpu"] = "Graphics", ["watchdog"] = "Restart by itself if it hangs",
        ["quickboot"] = "Quick start (snapshot)", ["nextStart"] = "Takes effect the next time you start.",
        ["gpu.host"] = OperatingSystem.IsMacOS() ? "Mac's GPU" : "PC's GPU", ["gpu.host-no-vulkan"] = (OperatingSystem.IsMacOS() ? "Mac's GPU" : "PC's GPU") + ", Chrome fix", ["gpu.auto"] = "Automatic", ["badFile"] = "The file is damaged, or is not what its name says.", ["gpu.swiftshader_indirect"] = "Without GPU",
        ["devices"] = "Devices", ["tools"] = "Tools",
        ["devicesNote"] = "Stop a device to clone it with its apps and data.",
        ["newDevice"] = "New device", ["version"] = "Android version", ["showAll"] = "Show betas and special builds",
        ["playNote"] = "Google Play is for the Play Store and Gmail. Without Google it is lighter.",
        ["startAll"] = "Start all", ["stopAll"] = "Stop all", ["sync"] = "Repeat my touches on all open devices",
        ["open"] = "Open", ["clone"] = "Clone", ["delete"] = "Delete", ["confirmDelete"] = "Delete for good?", ["cloning"] = "Cloning", ["noRoom"] = "there is not enough free memory to start more devices.",
        ["screen"] = "Screen", ["record"] = "Record", ["stopRecord"] = "Stop", ["recording"] = "Recording the screen",
        ["rotate"] = "Rotate", ["fullscreen"] = "Full screen", ["pin"] = "Always on top", ["fingerprint"] = "Fingerprint",
        ["volumeUp"] = "Volume up", ["volumeDown"] = "Volume down",
        ["macros"] = "Macros", ["macroNote"] = "Record taps and typing, then replay them on any device.",
        ["macroRecord"] = "Record", ["macroSave"] = "Stop and save", ["macroPlay"] = "Play", ["macroStop"] = "Stop", ["times"] = "Times", ["macroEmpty"] = "Nothing was tapped or typed, so nothing was saved.", ["noMacros"] = "No macros yet",
        ["keys"] = "Keyboard keys", ["keysNote"] = "Give a key a spot on the screen, for playing games with the keyboard.",
        ["addKey"] = "Add a key", ["pickSpot"] = "Click the spot on the screen", ["pressKey"] = "Now press a key", ["remove"] = "Remove",
        ["copied"] = "Copied to Download",
        ["weight"] = "Memory in use", ["coresUnit"] = "cores", ["failed"] = "That did not work",
    };
}
