// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Halka.Core;

/// <summary>One touch, key or typed text. X and Y run from 0 to 1, so it fits any screen size.</summary>
public sealed record InputEvent
{
    /// <summary>Milliseconds since the previous event of a macro.</summary>
    public int Wait { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public bool Down { get; init; }
    public int Finger { get; init; }
    public string? Key { get; init; }
    public string? Text { get; init; }

    /// <summary>The engine types only what an English keyboard has. Other letters reach Android through its clipboard.</summary>
    public bool NeedsPaste() => Text is not null && Text.Any(c => c is < ' ' or > '~');

    public Task SendAsync(ScreenClient s, int width, int height, CancellationToken ct = default) =>
        Key is not null ? s.KeyAsync(Key, ct)
        : Text is not null ? s.TextAsync(Text, ct)
        : s.TouchAsync((int)Math.Clamp(X * width, 0, width - 1), (int)Math.Clamp(Y * height, 0, height - 1), Down, Finger, ct);
}

/// <summary>Recorded input, kept as one readable JSON file per macro and usable on every device.</summary>
public sealed partial class Macros(HalkaPaths paths)
{
    [GeneratedRegex("^[A-Za-z0-9 _-]{1,40}$")] private static partial Regex ValidName();
    string Dir => Path.Combine(paths.Home, "macros");
    string FileOf(string name) => ValidName().IsMatch(name) ? Path.Combine(Dir, name + ".json")
        : throw new HalkaException("A macro name may use letters, digits, spaces, - and _.");

    public List<string> List() => Directory.Exists(Dir)
        ? [.. Directory.GetFiles(Dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order()] : [];

    public void Save(string name, List<InputEvent> events) =>
        AtomicFile.Write(FileOf(name), JsonSerializer.Serialize(events, HalkaJson.Default.ListInputEvent));

    public List<InputEvent> Load(string name)
    {
        var f = FileOf(name);
        if (!File.Exists(f)) throw new HalkaException($"There is no macro called '{name}'.");
        try { return JsonSerializer.Deserialize(File.ReadAllText(f), HalkaJson.Default.ListInputEvent) ?? []; }
        catch (JsonException) { throw new HalkaException($"The macro '{name}' is damaged."); }
    }

    public void Delete(string name)
    {
        var f = FileOf(name);
        if (!File.Exists(f)) throw new HalkaException($"There is no macro called '{name}'.");
        File.Delete(f);
    }

    public static async Task PlayAsync(List<InputEvent> events, int times, Func<InputEvent, Task> send, CancellationToken ct)
    {
        if (times is < 1 or > 100000) throw new HalkaException("Repeat must be from 1 to 100000.");
        for (var i = 0; i < times; i++)
            foreach (var e in events)
            {
                await Task.Delay(Math.Clamp(e.Wait, 0, 600000), ct);
                await send(e);
            }
    }
}

public sealed class MacroRecorder
{
    readonly List<InputEvent> _events = [];
    long _last = Environment.TickCount64;

    public void Add(InputEvent e, long? now = null)
    {
        var t = now ?? Environment.TickCount64;
        // Waiting before the first touch is not part of the macro.
        _events.Add(e with { Wait = _events.Count == 0 ? 0 : (int)(t - _last) });
        _last = t;
    }

    public List<InputEvent> Finish() => [.. _events];
}

/// <summary>Keyboard keys that press a spot on the screen, saved for each device.</summary>
public sealed class KeyMap(HalkaPaths paths)
{
    string FilePath => Path.Combine(paths.Home, "keymaps", paths.Device + ".json");

    public Dictionary<string, double[]> Load()
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            var d = JsonSerializer.Deserialize(File.ReadAllText(FilePath), HalkaJson.Default.DictionaryStringDoubleArray) ?? [];
            return d.Where(k => k.Value is { Length: 2 }).ToDictionary(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException) { throw new HalkaException($"The key map is damaged: {FilePath}"); }
    }

    public void Set(string key, double x, double y)
    {
        if (!(x is >= 0 and <= 1 && y is >= 0 and <= 1)) throw new HalkaException("The spot must be from 0 to 1, for example 0.5 0.9");
        if (key.Length is 0 or > 20 || !key.All(char.IsLetterOrDigit)) throw new HalkaException("Give a key name such as W, Space or D1.");
        var d = Load();
        d[key] = [Math.Round(x, 4), Math.Round(y, 4)];
        Save(d);
    }

    public bool Remove(string key)
    {
        var d = Load();
        if (!d.Remove(key)) return false;
        Save(d);
        return true;
    }

    void Save(Dictionary<string, double[]> d) => AtomicFile.Write(FilePath, JsonSerializer.Serialize(d, HalkaJson.Default.DictionaryStringDoubleArray));
}

/// <summary>Points of a GPX track, spaced so that one step takes one second at the wanted speed.</summary>
public static class GpsRoute
{
    public static List<(double Lat, double Lon)> Read(string gpx, double kmh)
    {
        if (kmh is < 1 or > 1000) throw new HalkaException("Speed must be from 1 to 1000 km/h.");
        List<(double Lat, double Lon)> raw;
        try
        {
            raw = [.. XDocument.Parse(gpx).Descendants().Where(e => e.Name.LocalName is "trkpt" or "rtept" or "wpt")
                .Select(e => (double.Parse(e.Attribute("lat")!.Value, CultureInfo.InvariantCulture), double.Parse(e.Attribute("lon")!.Value, CultureInfo.InvariantCulture)))];
        }
        catch (Exception e) when (e is System.Xml.XmlException or FormatException or NullReferenceException) { throw new HalkaException("This is not a readable GPX file."); }
        if (raw.Count == 0) throw new HalkaException("The GPX file has no points.");
        var step = kmh / 3.6;
        var points = new List<(double, double)> { raw[0] };
        for (var i = 1; i < raw.Count; i++)
        {
            var (a, b) = (raw[i - 1], raw[i]);
            var n = Math.Max(1, (int)Math.Round(Meters(a, b) / step));
            for (var k = 1; k <= n; k++) points.Add((a.Lat + (b.Lat - a.Lat) * k / n, a.Lon + (b.Lon - a.Lon) * k / n));
        }
        return points;
    }

    public static double Meters((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        static double Rad(double d) => d * Math.PI / 180;
        double dLat = Rad(b.Lat - a.Lat), dLon = Rad(b.Lon - a.Lon);
        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * 6371000 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
