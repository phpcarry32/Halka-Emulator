// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>Builds validated console commands. Pure, so every rule is unit-tested.</summary>
public static partial class ConsoleCommands
{
    [GeneratedRegex(@"^\+?[0-9*#]{2,20}$")] private static partial Regex Phone();

    static string Number(string n)
    {
        n = n.Replace(" ", "").Replace("-", "");
        if (n.Length == 0) throw new HalkaException("Give a phone number, for example 01700000000.");
        return Phone().IsMatch(n) ? n : throw new HalkaException($"'{n}' is not a usable phone number.");
    }

    public static string Sms(string from, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new HalkaException("The message is empty.");
        // The console unescapes backslash sequences, so a literal backslash has to be doubled.
        text = text.Replace("\\", "\\\\").ReplaceLineEndings("\\n");
        return $"sms send {Number(from)} {text}";
    }

    public static string Call(string number) => "gsm call " + Number(number);
    public static string HangUp(string number) => "gsm cancel " + Number(number);

    /// <summary>User-facing network names mapped to (speed, delay) console profiles.</summary>
    public static readonly IReadOnlyDictionary<string, (string Speed, string Delay)> Networks =
        new Dictionary<string, (string, string)>
        {
            ["full"] = ("full", "none"),
            ["5g"] = ("5g", "none"),
            ["4g"] = ("lte", "none"),
            ["3g"] = ("umts", "umts"),
            ["edge"] = ("edge", "edge"),
            ["2g"] = ("gsm", "gprs"),
        };

    public static string[] Network(string name)
    {
        name = name.ToLowerInvariant();
        if (name == "off") return ["gsm data off", "gsm voice off"];
        if (!Networks.TryGetValue(name, out var n))
            throw new HalkaException($"Network must be one of: {string.Join(", ", Networks.Keys)}, off");
        return ["gsm voice on", "gsm data on", "network speed " + n.Speed, "network delay " + n.Delay];
    }

    public static string Signal(int bars) => bars is >= 0 and <= 4
        ? $"gsm signal-profile {bars}" : throw new HalkaException("Signal must be from 0 to 4.");

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")] private static partial Regex SnapshotName();
    public static string Snapshot(string action, string? name = null) => action switch
    {
        "list" => "avd snapshot list",
        "save" or "load" or "delete" when name is not null && SnapshotName().IsMatch(name) => $"avd snapshot {action} {name}",
        _ => throw new HalkaException("Use: halka snapshot <list|save|load|delete> [name]  (letters, digits, - and _)"),
    };

    /// <summary>Touches the simulated fingerprint sensor, for testing an app's fingerprint screen.</summary>
    public static string Finger(int id, bool down) => down ? $"finger touch {id}" : "finger remove";

    public static string Gps(double lat, double lon)
    {
        if (!(lat is >= -90 and <= 90 && lon is >= -180 and <= 180))
            throw new HalkaException("Latitude must be -90..90 and longitude -180..180.");
        // The console expects longitude first.
        return string.Create(CultureInfo.InvariantCulture, $"geo fix {lon} {lat}");
    }

    public static string[] Battery(int percent, bool? charging = null)
    {
        if (percent is < 0 or > 100) throw new HalkaException("Battery must be from 0 to 100.");
        return charging is null ? [$"power capacity {percent}"]
            : [$"power capacity {percent}", "power ac " + (charging.Value ? "on" : "off"),
               "power status " + (charging.Value ? "charging" : "discharging")];
    }
}
