// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Halka.Core;

public enum SdkPart { Emulator, PlatformTools, SystemImage }

public sealed record SdkPackage(SdkPart Part, string Version, string Url, long Size, string Sha1, string? Image = null)
{
    /// <summary>Under which name the installed version is remembered.</summary>
    public string Key => Image ?? Part.ToString();
    public string Title => Image is null ? Part == SdkPart.Emulator ? "Engine" : "Connection tools" : AndroidImage.TitleOf(Image);
}

/// <summary>Google's official package lists. Halka never redistributes these files.</summary>
public static class SdkCatalog
{
    public const string BaseUrl = "https://dl.google.com/android/repository/";
    public const string RepositoryXml = BaseUrl + "repository2-3.xml";
    public static readonly string[] ImageLists =
        [.. new[] { "google_apis_playstore", "google_apis", "android" }.Select(t => $"{BaseUrl}sys-img/{t}/sys-img2-3.xml")];
    public const string TermsUrl = "https://developer.android.com/studio/terms";
    public const string LicenseId = "android-sdk-license";

    /// <summary>Versions this Halka release was written against (Windows x64).</summary>
    public static readonly SdkPackage[] PinnedWindows =
    [
        new(SdkPart.Emulator, "37.3.10", BaseUrl + "emulator-windows_x64-16970787.zip", 456613348,
            "7599293267e61ce67423f87848ff8219da09258b"),
        new(SdkPart.PlatformTools, "37.0.3", BaseUrl + "platform-tools_r37.0.3-win.zip", 8188601,
            "7fea85bc18d0480bc81d3603952d666f49496e5a"),
    ];

    public static string HostOs =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macosx" : "linux";

    static IEnumerable<XElement> Named(XContainer c, string n) => c.Descendants().Where(e => e.Name.LocalName == n);
    static XElement? Child(XElement? e, string n) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == n);

    public static string ParseLicense(string xml)
    {
        var text = Named(XDocument.Parse(xml), "license")
            .FirstOrDefault(e => (string?)e.Attribute("id") == LicenseId)?.Value.Trim();
        return string.IsNullOrEmpty(text)
            ? throw new HalkaException("Google's package list did not contain the Android SDK license.") : text;
    }

    public static string LicenseHash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"))));

    /// <summary>Newest stable (channel-0) build of a package for one host OS, or null.</summary>
    public static SdkPackage? FindLatest(string xml, SdkPart part, string hostOs, string baseUrl)
    {
        var path = part == SdkPart.Emulator ? "emulator" : "platform-tools";
        return Best(Named(XDocument.Parse(xml), "remotePackage").Where(e => (string?)e.Attribute("path") == path), part, hostOs, baseUrl);
    }

    static SdkPackage? Best(IEnumerable<XElement> packages, SdkPart part, string hostOs, string baseUrl, string? image = null)
    {
        SdkPackage? best = null;
        Version? bestVersion = null;
        foreach (var pkg in packages)
        {
            if ((string?)Child(pkg, "channelRef")?.Attribute("ref") != "channel-0") continue;
            var rev = Child(pkg, "revision");
            if (rev is null || Child(rev, "preview") is not null) continue;
            int Part(string n) => int.TryParse(Child(rev, n)?.Value, out var v) ? v : 0;
            var version = new Version(Part("major"), Part("minor"), Part("micro"));
            if (bestVersion is not null && version <= bestVersion) continue;

            foreach (var a in Named(pkg, "archive"))
            {
                var os = Child(a, "host-os")?.Value;
                var arch = Child(a, "host-arch")?.Value;
                if (os is not null && os != hostOs) continue;
                if (arch is not null && arch != "x64") continue;
                var full = Child(a, "complete");
                var sum = Child(full, "checksum");
                if (full is null || sum is null || !long.TryParse(Child(full, "size")?.Value, out var size)) continue;
                if (((string?)sum.Attribute("type") ?? "sha1") != "sha1") continue;
                var url = new Uri(new Uri(baseUrl), Child(full, "url")!.Value);
                if (url.Scheme != "https" || url.Host != "dl.google.com") continue;
                best = new(part, image is not null ? version.Major.ToString() : version.ToString(),
                    url.ToString(), size, sum.Value.Trim().ToLowerInvariant(), image);
                bestVersion = version;
                break;
            }
        }
        return best;
    }

    /// <summary>All stable-channel Android versions for x86-64 that fall under the license Halka shows.</summary>
    public static List<AndroidImage> FindImages(string xml, string hostOs, string baseUrl)
    {
        var found = new List<AndroidImage>();
        foreach (var g in Named(XDocument.Parse(xml), "remotePackage").GroupBy(e => (string?)e.Attribute("path") ?? ""))
        {
            const string prefix = "system-images;";
            var id = g.Key.StartsWith(prefix, StringComparison.Ordinal) ? g.Key[prefix.Length..] : null;
            if (!AndroidImage.IsValid(id)) continue;
            var licensed = g.Where(e => (string?)Child(e, "uses-license")?.Attribute("ref") == LicenseId).ToList();
            if (Best(licensed, SdkPart.SystemImage, hostOs, baseUrl, id) is not { } package) continue;
            var min = Named(licensed[0], "dependency").FirstOrDefault(d => (string?)d.Attribute("path") == "emulator")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "min-revision");
            found.Add(new(id!, package, min is null ? "0" : string.Join('.', min.Elements().Select(e => e.Value.Trim()))));
        }
        return found;
    }

    /// <summary>True when version a is older than b. Google writes them with one to three numbers.</summary>
    public static bool Older(string? a, string b)
    {
        static Version V(string? s) => Version.TryParse(s is not null && !s.Contains('.') ? s + ".0" : s, out var v) ? v : new Version(0, 0);
        return V(a) < V(b);
    }
}
