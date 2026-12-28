// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>
/// Turns friendly words into commands for Android's own shell. Every line is parsed again by a shell on the
/// device, so anything typed by the user is either validated or quoted here.
/// </summary>
public static partial class DeviceCommands
{
    [GeneratedRegex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$")] private static partial Regex Package();
    [GeneratedRegex(@"^[A-Za-z0-9_.]+$")] private static partial Regex SettingName();

    public static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    public static string App(string p) => Package().IsMatch(p) ? p : throw new HalkaException($"'{p}' is not an app id such as com.example.app. See: halka apps");
    static bool OnOff(string v, string what) => v switch { "on" => true, "off" => false, _ => throw new HalkaException($"{what} must be on or off.") };
    static int Range(string v, int min, int max, string what) =>
        int.TryParse(v, out var n) && n >= min && n <= max ? n : throw new HalkaException($"{what} must be from {min} to {max}.");

    public static string Open(string app) => $"monkey -p {App(app)} -c android.intent.category.LAUNCHER 1";
    public static string Close(string app) => $"am force-stop {App(app)}";
    public static string Clear(string app) => $"pm clear {App(app)}";
    public static string Uninstall(string app) => $"pm uninstall {App(app)}";
    public static string Apps(bool all) => all ? "pm list packages" : "pm list packages -3";

    public static string Url(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out _) ? $"am start -a android.intent.action.VIEW -d {Quote(url)}"
            : throw new HalkaException("Give a full address such as https://example.com");

    public static string Tap(string x, string y) => $"input tap {Range(x, 0, 9999, "x")} {Range(y, 0, 9999, "y")}";
    public static string Swipe(string x1, string y1, string x2, string y2, string ms = "300") =>
        $"input swipe {Range(x1, 0, 9999, "x1")} {Range(y1, 0, 9999, "y1")} {Range(x2, 0, 9999, "x2")} {Range(y2, 0, 9999, "y2")} {Range(ms, 1, 60000, "ms")}";

    public static string Text(string text)
    {
        if (text.Length == 0) throw new HalkaException("There is no text to type.");
        if (text.Any(c => c is < ' ' or > '~')) throw new HalkaException("Android's input command can type only plain English characters.");
        return "input text " + Quote(text.Replace(" ", "%s"));
    }

    public static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>
    {
        ["back"] = "KEYCODE_BACK", ["home"] = "KEYCODE_HOME", ["recents"] = "KEYCODE_APP_SWITCH", ["power"] = "KEYCODE_POWER",
        ["wake"] = "KEYCODE_WAKEUP", ["sleep"] = "KEYCODE_SLEEP", ["menu"] = "KEYCODE_MENU", ["enter"] = "KEYCODE_ENTER",
        ["delete"] = "KEYCODE_DEL", ["tab"] = "KEYCODE_TAB", ["volume-up"] = "KEYCODE_VOLUME_UP", ["volume-down"] = "KEYCODE_VOLUME_DOWN",
        ["paste"] = "KEYCODE_PASTE", ["mute"] = "KEYCODE_VOLUME_MUTE", ["play"] = "KEYCODE_MEDIA_PLAY_PAUSE",
    };

    public static string Key(string name) => Keys.TryGetValue(name.ToLowerInvariant(), out var k)
        ? "input keyevent " + k : throw new HalkaException($"Key must be one of: {string.Join(", ", Keys.Keys)}");

    static string Word(bool on, string yes, string no) => on ? yes : no;
    public static string Wifi(string v) => "svc wifi " + Word(OnOff(v, "wifi"), "enable", "disable");
    public static string Data(string v) => "svc data " + Word(OnOff(v, "data"), "enable", "disable");
    public static string Bluetooth(string v) => "svc bluetooth " + Word(OnOff(v, "bluetooth"), "enable", "disable");
    public static string Airplane(string v) => "cmd connectivity airplane-mode " + Word(OnOff(v, "airplane"), "enable", "disable");
    public static string Dark(string v) => "cmd uimode night " + Word(OnOff(v, "dark"), "yes", "no");

    public static string Brightness(string percent)
    {
        var p = Range(percent, 0, 100, "Brightness");
        return $"settings put system screen_brightness_mode 0 && settings put system screen_brightness {Math.Max(1, p * 255 / 100)}";
    }

    public static string Rotate(string v) => v switch
    {
        "auto" => "settings put system accelerometer_rotation 1; " + Fixed("default"),
        "portrait" or "landscape" => $"settings put system accelerometer_rotation 0 && settings put system user_rotation {(v == "portrait" ? 0 : 1)} && {Fixed("enabled")}",
        _ => throw new HalkaException("Rotate must be auto, portrait or landscape."),
    };

    // The home screen and many apps insist on portrait; this lets the chosen side win. Its name changed between versions.
    static string Fixed(string v) => $"(cmd window fixed-to-user-rotation {v} || cmd window set-fix-to-user-rotation {v}) > /dev/null 2>&1; true";

    public static string Volume(string percent) =>
        $"cmd media_session volume --stream 3 --set {(int)Math.Round(Range(percent, 0, 100, "Volume") * 15 / 100.0)}";

    [GeneratedRegex(@"^[A-Za-z0-9.-]+:[0-9]{1,5}$")] private static partial Regex HostPort();
    public static string Proxy(string v) => v == "off" ? "settings put global http_proxy :0"
        : HostPort().IsMatch(v) ? "settings put global http_proxy " + v : throw new HalkaException("Proxy must be host:port, or off.");

    /// <summary>Takes only what <see cref="DnsControl.Parse"/> let through.</summary>
    public static string Dns(string host) => DnsControl.Parse(host) is var h && h == DnsControl.Off
        ? "settings put global private_dns_mode opportunistic; settings delete global private_dns_specifier"
        : $"settings put global private_dns_specifier {h} && settings put global private_dns_mode hostname";

    /// <summary>
    /// A slow computer can make Android say that it does not answer itself, with "Close app" and "Wait". The message stays
    /// for ever and covers the home screen, so this presses "Wait", found by its name in every language.
    /// </summary>
    public const string PressWait = "if dumpsys window | grep mCurrentFocus | grep -q 'Not Responding: '; then f=/data/local/tmp/halka-ui.xml; "
        + "uiautomator dump $f > /dev/null 2>&1; set -- $(sed -n 's/.*aerr_wait\"[^>]*bounds=\"\\[\\([0-9]*\\),\\([0-9]*\\)\\]\\[\\([0-9]*\\),\\([0-9]*\\)\\]\".*/\\1 \\2 \\3 \\4/p' $f); "
        + "rm -f $f; [ $# = 4 ] && input tap $((($1 + $3) / 2)) $((($2 + $4) / 2)); fi";

    [GeneratedRegex(@"^[A-Za-z]+(/[A-Za-z0-9_+-]+)+$")] private static partial Regex Zone();
    /// <summary>A phone on a desk turns its screen off after a minute; here that would only look like a black, broken window.</summary>
    public const string StayAwake = "svc power stayon true; settings put system screen_off_timeout 2147483647; input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard";

    public static bool IsZone(string v) => Zone().IsMatch(v);

    /// <summary>
    /// WebRTC (video calls in web pages) uses UDP, which goes around a proxy and shows the PC's real address. Chrome reads its
    /// options from this file only while it is marked as the app being debugged; that needs no root.
    /// </summary>
    public static string WebRtc(bool proxiedOnly) => "pm path com.android.chrome > /dev/null 2>&1 || exit 0; " + (proxiedOnly
        ? $"echo '_ {ChromeFlags}' > {ChromeFile} && chmod 644 {ChromeFile} && am set-debug-app --persistent com.android.chrome && am force-stop com.android.chrome"
        : $"rm -f {ChromeFile}; am clear-debug-app; am force-stop com.android.chrome");
    const string ChromeFile = "/data/local/tmp/chrome-command-line";
    const string ChromeFlags = "--force-webrtc-ip-handling-policy=disable_non_proxied_udp --webrtc-ip-handling-policy=disable_non_proxied_udp";

    // A busy Android can take the better part of a minute, and may answer long after the change, so look at the zone and
    // not at the answer. It is asked again every ten seconds in case the first request got lost.
    public static string TimeZone(string v) => Zone().IsMatch(v)
        ? $"i=0; while [ $i -lt 160 ]; do [ $((i % 40)) = 0 ] && {{ cmd alarm set-timezone {v} < /dev/null > /dev/null 2>&1 & }}; [ \"$(getprop persist.sys.timezone)\" = {v} ] && exit 0; sleep 0.25; i=$((i+1)); done; echo 'the time zone did not change'; exit 1"
        : throw new HalkaException("Give a time zone such as Asia/Dhaka.");

    public static string FontSize(string v) =>
        double.TryParse(v, CultureInfo.InvariantCulture, out var d) && d is >= 0.5 and <= 2
            ? string.Create(CultureInfo.InvariantCulture, $"settings put system font_scale {d}") : throw new HalkaException("Font size must be from 0.5 to 2.");

    /// <summary>Any Android setting: list, get, set or reset in the system, secure or global table.</summary>
    public static string Setting(string[] a)
    {
        const string usage = "Usage: halka setting <list|get|set|reset> <system|secure|global> [name] [value]";
        if (a.Length < 2 || a[1] is not ("system" or "secure" or "global")) throw new HalkaException(usage);
        string Name() => a.Length > 2 && SettingName().IsMatch(a[2]) ? a[2] : throw new HalkaException(usage);
        return (a[0], a.Length) switch
        {
            ("list", 2) => $"settings list {a[1]}",
            ("get", 3) => $"settings get {a[1]} {Name()}",
            ("set", 4) => $"settings put {a[1]} {Name()} {Quote(a[3])}",
            ("reset", 3) => $"settings delete {a[1]} {Name()}",
            _ => throw new HalkaException(usage),
        };
    }
}
