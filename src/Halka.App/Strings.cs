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
        ["start"] = "Start", ["stop"] = "Stop", ["close"] = "Close window", ["minimize"] = "Minimize",
        ["back"] = "Back", ["home"] = "Home", ["recents"] = "Recent apps",
        ["screenshot"] = "Screenshot", ["install"] = "Install APK", ["sim"] = "SIM and network", ["settings"] = "Settings",
        ["setupTitle"] = "First-time setup",
        ["setupBody"] = "The Android engine will be downloaded from Google. This is needed only once.",
        ["loadLicense"] = "Read the license", ["accept"] = "I have read and accept the Android SDK license",
        ["download"] = "Download and install", ["cancel"] = "Pause",
        ["stageDownloading"] = "Downloading", ["stageVerifying"] = "Verifying", ["stageExtracting"] = "Unpacking", ["stageDone"] = "Ready",
        ["Emulator"] = "Engine", ["PlatformTools"] = "Connection tools",
        ["dropHint"] = "While Android runs, drop an APK here to install it",
        ["installing"] = "Installing", ["installed"] = "Installed", ["saved"] = "Saved", ["sent"] = "Sent",
        ["simNote"] = "A simulated SIM for testing. Calls and SMS never reach a real carrier.",
        ["number"] = "Number", ["message"] = "Message", ["sendSms"] = "Send SMS", ["call"] = "Call", ["hangup"] = "End call",
        ["network"] = "Network", ["signal"] = "Signal", ["battery"] = "Battery", ["location"] = "Location", ["apply"] = "Apply",
        ["net.full"] = "Full speed", ["net.5g"] = "5G", ["net.4g"] = "4G", ["net.3g"] = "3G", ["net.edge"] = "EDGE", ["net.2g"] = "2G", ["net.off"] = "No connection",
        ["ram"] = "RAM for Android", ["cores"] = "Processor cores", ["gpu"] = "Graphics", ["watchdog"] = "Restart by itself if it hangs",
        ["quickboot"] = "Quick start (snapshot)", ["nextStart"] = "Takes effect the next time you start.",
        ["gpu.host"] = "PC's GPU", ["gpu.auto"] = "Automatic", ["gpu.swiftshader_indirect"] = "Without GPU",
        ["devices"] = "Devices", ["tools"] = "Tools",
        ["devicesNote"] = "Clone a device to copy its apps and data. Stop it first.",
        ["newDevice"] = "New device", ["version"] = "Android version", ["showAll"] = "Show betas and special builds",
        ["playNote"] = "Choose one with Google Play for Play Store and Gmail sign-in. Those without Google are smaller and lighter.",
        ["startAll"] = "Start all", ["stopAll"] = "Stop all", ["sync"] = "Repeat my touches on all open devices",
        ["open"] = "Open", ["clone"] = "Clone", ["delete"] = "Delete", ["confirmDelete"] = "Delete for good?", ["cloning"] = "Cloning",
        ["screen"] = "Screen", ["record"] = "Record screen", ["stopRecord"] = "Stop recording", ["recording"] = "Recording the screen",
        ["rotate"] = "Rotate", ["fullscreen"] = "Full screen (F11)", ["pin"] = "Always on top", ["fingerprint"] = "Touch fingerprint sensor",
        ["volumeUp"] = "Volume up", ["volumeDown"] = "Volume down",
        ["macros"] = "Macros", ["macroNote"] = "Record taps and typing, then replay them on any device.",
        ["macroRecord"] = "Record", ["macroSave"] = "Stop and save", ["macroPlay"] = "Play", ["macroStop"] = "Stop", ["times"] = "Times", ["noMacros"] = "No macros yet",
        ["keys"] = "Keyboard keys", ["keysNote"] = "Give a key a spot on the screen, for playing games with the keyboard.",
        ["addKey"] = "Add a key", ["pickSpot"] = "Click the spot on the screen", ["pressKey"] = "Now press a key", ["remove"] = "Remove",
        ["copied"] = "Copied to Download",
        ["weight"] = "Weight", ["coresUnit"] = "cores", ["failed"] = "That did not work",
    };
}
