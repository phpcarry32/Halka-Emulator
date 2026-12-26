// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>One of Google's official Android versions for this kind of PC.</summary>
public sealed partial record AndroidImage(string Id, SdkPackage Package, string MinEngine)
{
    /// <summary>What a new phone gets unless another version is chosen: Android 17 with Google Play.</summary>
    public static readonly string Recommended = "android-37.2;google_apis_playstore;" + Machine.Abi;
    /// <summary>What Halka used before versions could be chosen. Phones from that time keep it.</summary>
    public static readonly string Original = "android-34;default;" + Machine.Abi;

    public static readonly string[] Types = ["play", "google", "light"];

    // The id becomes a folder name, so nothing else may pass.
    [GeneratedRegex(@"^android-[A-Za-z0-9][A-Za-z0-9.-]*;[a-z0-9_]+;(x86_64|arm64-v8a)$")] private static partial Regex ValidId();
    public static bool IsValid(string? id) => id is not null && ValidId().IsMatch(id);
    static string[] Parts(string id) => IsValid(id) ? id.Split(';') : throw new HalkaException($"'{id}' is not an Android version id.");

    public static string FolderOf(string id) => Path.Combine(Parts(id));
    public static string PlatformOf(string id) => Parts(id)[0];
    public static string ApiOf(string id) => Parts(id)[0]["android-".Length..];
    public static string TagOf(string id) => Parts(id)[1];
    public static string AbiOf(string id) => Parts(id)[2];
    /// <summary>Images with 16 KB memory pages, which some older apps cannot run on.</summary>
    public static bool HasLargePages(string id) => TagOf(id).EndsWith("_ps16k", StringComparison.Ordinal);
    public static string TypeOf(string id) => TagOf(id).Replace("_ps16k", "") switch
    {
        "google_apis_playstore" => "play", "google_apis" => "google", _ => "light",
    };

    [GeneratedRegex(@"^(\d+)(?:\.(\d+))?(?:-ext(\d+))?(?:-beta(\d+))?$")] private static partial Regex ApiPattern();

    /// <summary>The number people know: API 37.2 is Android 17. Null for unnamed test builds.</summary>
    public static string? AndroidOf(string id)
    {
        var m = ApiPattern().Match(ApiOf(id));
        if (!m.Success) return null;
        return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) switch
        {
            21 => "5.0", 22 => "5.1", 23 => "6", 24 => "7.0", 25 => "7.1", 26 => "8.0", 27 => "8.1", 28 => "9", 29 => "10",
            30 => "11", 31 => "12", 32 => "12L", < 21 => null, <= 36 and var a => (a - 20).ToString(CultureInfo.InvariantCulture),
            var a => (a - 20).ToString(CultureInfo.InvariantCulture),
        };
    }

    public static bool IsBeta(string id) => ApiOf(id).Contains("-beta") || !ApiPattern().IsMatch(ApiOf(id));

    public static string TitleOf(string id)
    {
        if (!IsValid(id)) return "Android";
        var name = AndroidOf(id) is { } a ? $"Android {a}" : $"Android {ApiOf(id)}";
        return name + (IsBeta(id) ? " beta" : "") + TypeOf(id) switch { "play" => " with Google Play", "google" => " with Google services", _ => "" };
    }

    /// <summary>Tells apart entries that share a title.</summary>
    public string Detail => $"API {ApiOf(Id)}" + (HasLargePages(Id) ? ", 16 KB pages" : "");
    public string Title => TitleOf(Id);
    public string Size => Megabytes(Package.Size);
    public static string Megabytes(long bytes) => bytes >= 1_000_000_000
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1e9:0.0} GB") : string.Create(CultureInfo.InvariantCulture, $"{bytes / 1e6:0} MB");

    // Newest first; finished versions before betas of the same number, normal pages before 16 KB pages.
    (int, int, int, int) Rank
    {
        get
        {
            var m = ApiPattern().Match(ApiOf(Id));
            if (!m.Success) return (0, 0, 0, 0);
            int N(int g, int none) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : none;
            return (N(1, 0), N(2, 0), N(4, 999), N(3, 0));
        }
    }

    public static List<AndroidImage> Sort(IEnumerable<AndroidImage> images) =>
        [.. images.OrderByDescending(i => i.Rank).ThenBy(i => Array.IndexOf(Types, TypeOf(i.Id))).ThenBy(i => HasLargePages(i.Id)).ThenBy(i => i.Id, StringComparer.Ordinal)];

    /// <summary>Finds what somebody typed: an id, an API level such as 37.2, or an Android version such as 16.</summary>
    public static AndroidImage Find(IReadOnlyList<AndroidImage> images, string? version, string? type)
    {
        if (type is not null && !Types.Contains(type)) throw new HalkaException("The type must be play, google or light.");
        if (images.FirstOrDefault(i => i.Id == version) is { } exact) return exact;
        var match = images.Where(i => version is null ? !IsBeta(i.Id)
            : string.Equals(ApiOf(i.Id), version, StringComparison.OrdinalIgnoreCase) || string.Equals(AndroidOf(i.Id), version, StringComparison.OrdinalIgnoreCase)).ToList();
        if (match.Count == 0) throw new HalkaException($"Google offers no Android '{version}' for this computer. See: halka images");
        // Without a wish: Google Play when that version has it, and never a beta or 16 KB pages when there is a choice.
        var best = Sort(match).Where(i => type is null || TypeOf(i.Id) == type)
            .OrderBy(i => type is null ? Array.IndexOf(Types, TypeOf(i.Id)) : 0).ThenBy(i => IsBeta(i.Id)).ThenBy(i => HasLargePages(i.Id)).FirstOrDefault();
        return best ?? throw new HalkaException($"Android {version} is not offered as '{type}'. It comes as: {string.Join(", ", match.Select(i => TypeOf(i.Id)).Distinct())}");
    }
}
