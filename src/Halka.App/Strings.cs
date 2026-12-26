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
        ["Emulator"] = "Engine", ["PlatformTools"] = "Connection tools", ["SystemImage"] = "Android 14",
        ["dropHint"] = "Once Android is running, drop an APK file on this window to install it.",
        ["installing"] = "Installing", ["installed"] = "Installed", ["saved"] = "Saved", ["sent"] = "Sent",
        ["simNote"] = "A simulated SIM for testing. Calls and SMS never reach a real carrier.",
        ["number"] = "Number", ["message"] = "Message", ["sendSms"] = "Send SMS", ["call"] = "Call", ["hangup"] = "End call",
        ["network"] = "Network", ["signal"] = "Signal", ["battery"] = "Battery", ["location"] = "Location", ["apply"] = "Apply",
        ["net.full"] = "Full speed", ["net.4g"] = "4G", ["net.3g"] = "3G", ["net.edge"] = "EDGE", ["net.2g"] = "2G", ["net.off"] = "No connection",
        ["ram"] = "RAM for Android", ["cores"] = "Processor cores", ["gpu"] = "Graphics", ["watchdog"] = "Restart by itself if it hangs",
        ["quickboot"] = "Quick start (snapshot)", ["nextStart"] = "Takes effect the next time you start.",
        ["gpu.host"] = "PC's GPU", ["gpu.auto"] = "Automatic", ["gpu.swiftshader_indirect"] = "Without GPU",
        ["weight"] = "Weight", ["coresUnit"] = "cores", ["failed"] = "That did not work",
    };
}
