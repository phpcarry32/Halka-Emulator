using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Halka.Core;

public enum SdkPart { Emulator, PlatformTools, SystemImage }

public sealed record SdkPackage(SdkPart Part, string Version, string Url, long Size, string Sha1);

/// <summary>Google's official package lists. Halka never redistributes these files.</summary>
public static class SdkCatalog
{
    public const string BaseUrl = "https://dl.google.com/android/repository/";
    public const string RepositoryXml = BaseUrl + "repository2-3.xml";
    public const string SystemImageXml = BaseUrl + "sys-img/android/sys-img2-3.xml";
    public const string TermsUrl = "https://developer.android.com/studio/terms";
    public const string LicenseId = "android-sdk-license";

    /// <summary>Versions this Halka release was written against (Windows x64).</summary>
    public static readonly SdkPackage[] PinnedWindows =
    [
        new(SdkPart.Emulator, "37.3.10", BaseUrl + "emulator-windows_x64-16970787.zip", 456613348,
            "7599293267e61ce67423f87848ff8219da09258b"),
        new(SdkPart.PlatformTools, "37.0.3", BaseUrl + "platform-tools_r37.0.3-win.zip", 8188601,
            "7fea85bc18d0480bc81d3603952d666f49496e5a"),
        new(SdkPart.SystemImage, "4", BaseUrl + "sys-img/android/x86_64-34_r04.zip", 720747116,
            "5f6a249f9bc3b1b4c459b13ce2eb646c9680bed1"),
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
        var path = part switch
        {
            SdkPart.Emulator => "emulator",
            SdkPart.PlatformTools => "platform-tools",
            _ => "system-images;android-34;default;x86_64",
        };
        SdkPackage? best = null;
        Version? bestVersion = null;
        foreach (var pkg in Named(XDocument.Parse(xml), "remotePackage").Where(e => (string?)e.Attribute("path") == path))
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
                best = new(part, part == SdkPart.SystemImage ? version.Major.ToString() : version.ToString(),
                    url.ToString(), size, sum.Value.Trim().ToLowerInvariant());
                bestVersion = version;
                break;
            }
        }
        return best;
    }
}
