// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Halka.Core;

public enum SetupStage { Downloading, Verifying, Extracting, Done }
public sealed record SetupProgress(SetupStage Stage, SdkPackage Package, long Done, long Total);

public sealed class SdkManager(HalkaPaths paths, HttpClient http)
{
    public Task<string> FetchLicenseAsync(CancellationToken ct = default) => Fetch(SdkCatalog.RepositoryXml, SdkCatalog.ParseLicense, ct);

    async Task<T> Fetch<T>(string url, Func<string, T> parse, CancellationToken ct)
    {
        // The lists are small. Without a limit a connection that went silent would be waited for forever.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(100));
        try { return parse(await http.GetStringAsync(url, limit.Token)); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HalkaException("Google's download server did not answer in time. Check the internet and try again."); }
        // A hotel or company network may put its own page in between.
        catch (System.Xml.XmlException) { throw new HalkaException("Something else answered instead of Google's download server. Check the internet and try again."); }
        catch (HttpRequestException e) { throw new HalkaException($"Could not reach Google's download server: {e.Message}"); }
    }

    public Dictionary<string, string> Installed()
    {
        if (!File.Exists(paths.InstalledFile)) return [];
        try
        {
            var have = JsonSerializer.Deserialize(File.ReadAllText(paths.InstalledFile), HalkaJson.Default.DictionaryStringString) ?? [];
            // How the only image was called before versions could be chosen.
            if (have.Remove("SystemImage", out var v)) have.TryAdd(AndroidImage.Original, v);
            return have;
        }
        catch (JsonException) { return []; }
    }

    /// <summary>SHA-256 of the Android SDK license text the user accepted, or null.</summary>
    public string? AcceptedLicense
    {
        get => File.Exists(paths.LicenseFile) ? File.ReadAllText(paths.LicenseFile).Trim() : null;
        set => AtomicFile.Write(paths.LicenseFile, value ?? "");
    }

    public string FolderFor(SdkPackage p) => p.Image is not null ? paths.ImageFolder(p.Image)
        : Path.Combine(paths.Sdk, p.Part == SdkPart.Emulator ? "emulator" : "platform-tools");

    /// <summary>Every Android version Google offers for this PC, newest first.</summary>
    public async Task<List<AndroidImage>> ImagesAsync(CancellationToken ct = default)
    {
        var lists = await Task.WhenAll(SdkCatalog.ImageLists.Select(url => Fetch(url, xml => SdkCatalog.FindImages(xml, Machine.Os, url, Machine.Abi), ct)));
        return AndroidImage.Sort(lists.SelectMany(l => l));
    }

    public List<string> InstalledImages() => [.. Installed().Keys.Where(k => AndroidImage.IsValid(k) && paths.HasImage(k))];

    /// <summary>Deletes a downloaded Android version that no phone uses any more.</summary>
    public void RemoveImage(string id)
    {
        if (!InstalledImages().Contains(id)) throw new HalkaException($"{id} is not installed.");
        var devices = new DeviceManager(paths);
        var users = devices.List().Where(d => HalkaConfig.Load(paths.For(d)).Image == id && Directory.Exists(paths.For(d).AvdDir)).ToList();
        if (users.Count > 0) throw new HalkaException($"Still used by: {string.Join(", ", users)}. Delete or reset these devices first.");
        Directory.Delete(paths.ImageFolder(id), true);
        Remember(have => have.Remove(id));
    }

    void Remember(Action<Dictionary<string, string>> change)
    {
        var have = Installed();
        change(have);
        AtomicFile.Write(paths.InstalledFile, JsonSerializer.Serialize(have, HalkaJson.Default.DictionaryStringString));
    }

    async Task<SdkPackage[]> LatestEngineAsync(CancellationToken ct)
    {
        var os = Machine.Os;
        var main = await Fetch(SdkCatalog.RepositoryXml, x => x, ct);
        return [.. new[] { SdkPart.Emulator, SdkPart.PlatformTools }.Select(part => SdkCatalog.FindLatest(main, part, os, SdkCatalog.RepositoryXml, Machine.Arch)
            ?? throw new HalkaException($"Google's package list has no stable {part} for {os}."))];
    }

    /// <summary>The newest engine, and the newest build of each Android version that is installed.</summary>
    public async Task<SdkPackage[]> LatestAsync(CancellationToken ct = default)
    {
        var engine = LatestEngineAsync(ct);
        var images = await ImagesAsync(ct);
        var have = InstalledImages();
        return [.. await engine, .. images.Where(i => have.Contains(i.Id)).Select(i => i.Package)];
    }

    /// <summary>What still has to be downloaded for a phone with this image.</summary>
    public async Task<SdkPackage[]> SetupPackagesAsync(AndroidImage image, CancellationToken ct = default)
    {
        // Windows gets the engine this release was tested with, unless the chosen Android needs a newer one.
        var pinned = OperatingSystem.IsWindows() && !SdkCatalog.Older(SdkCatalog.PinnedWindows[0].Version, image.MinEngine);
        return Missing([image.Package, .. pinned ? SdkCatalog.PinnedWindows : await LatestEngineAsync(ct)]);
    }

    public SdkPackage[] Missing(IEnumerable<SdkPackage> wanted)
    {
        var have = Installed();
        return [.. wanted.Where(p => SdkCatalog.Older(have.GetValueOrDefault(p.Key), p.Version) || !Directory.Exists(FolderFor(p)))];
    }

    public async Task InstallAsync(IEnumerable<SdkPackage> packages,
        IProgress<SetupProgress>? progress = null, CancellationToken ct = default)
    {
        if (AcceptedLicense is null)
            throw new HalkaException("The Android SDK license has not been accepted. Run: halka setup");

        var list = packages.ToArray();
        // Files in use cannot be replaced; a brand-new Android version can be added at any time.
        if (list.Any(p => Directory.Exists(FolderFor(p))) && new DeviceManager(paths).Running().Count > 0)
            throw new HalkaException("Stop every device before updating: halka stop --all");
        // Zips and their unpacked contents exist side by side for a while.
        var need = list.Sum(p => p.Size) * 4;
        Directory.CreateDirectory(paths.Home);
        var free = new DriveInfo(paths.Home).AvailableFreeSpace;
        if (free < need)
            throw new HalkaException($"Not enough disk space: about {need / 1e9:0.#} GB is needed, {free / 1e9:0.#} GB is free.");

        foreach (var p in list)
        {
            var zip = Path.Combine(paths.Downloads, p.Sha1[..Math.Min(8, p.Sha1.Length)] + "-" + Path.GetFileName(new Uri(p.Url).LocalPath));
            await DownloadAsync(p, zip, progress, ct);
            await Task.Run(() => Extract(p, zip, progress, ct), ct);
            Remember(have => have[p.Key] = p.Version);
            File.Delete(zip);
        }
        if (list.Length > 0) progress?.Report(new(SetupStage.Done, list[^1], 1, 1));
    }

    internal async Task DownloadAsync(SdkPackage p, string zip, IProgress<SetupProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(paths.Downloads);
        if (File.Exists(zip) && await VerifyAsync(p, zip, progress, ct)) return;
        var part = zip + ".part";

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(p, part, progress, ct);
                break;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or TaskCanceledException)
            {
                if (attempt == 4) throw new HalkaException($"Download failed: {e.Message} Run setup again to resume.");
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
        if (!await VerifyAsync(p, part, progress, ct))
        {
            File.Delete(part);
            throw new HalkaException($"{p.Title}: checksum did not match Google's list. The file was deleted; run setup again.");
        }
        File.Move(part, zip, overwrite: true);
    }

    async Task DownloadOnceAsync(SdkPackage p, string part, IProgress<SetupProgress>? progress, CancellationToken ct)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > p.Size) { File.Delete(part); have = 0; }
        if (have == p.Size) return;

        using var req = new HttpRequestMessage(HttpMethod.Get, p.Url);
        if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.StatusCode != HttpStatusCode.PartialContent) have = 0;

        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        var buf = new byte[1 << 17];
        var tick = Environment.TickCount64;
        while (true)
        {
            // A stalled connection must not freeze setup; time out and resume instead.
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(TimeSpan.FromSeconds(30));
            var n = await src.ReadAsync(buf, stall.Token);
            if (n == 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            have += n;
            if (Environment.TickCount64 - tick < 100) continue;
            tick = Environment.TickCount64;
            progress?.Report(new(SetupStage.Downloading, p, have, p.Size));
        }
        if (have < p.Size) throw new IOException("the connection closed early.");
    }

    static async Task<bool> VerifyAsync(SdkPackage p, string file, IProgress<SetupProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new(SetupStage.Verifying, p, 0, p.Size));
        if (new FileInfo(file).Length != p.Size) return false;
        await using var s = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA1.HashDataAsync(s, ct)) == p.Sha1;
    }

    /// <summary>Unpacks next to the target and swaps it in, so a failure never leaves a half-installed engine.</summary>
    internal void Extract(SdkPackage p, string zip, IProgress<SetupProgress>? progress, CancellationToken ct)
    {
        var target = FolderFor(p);
        var staging = target + ".new";
        var old = target + ".old";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(zip))
        {
            long total = archive.Entries.Sum(e => e.Length), done = 0;
            foreach (var e in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                // Every Google archive wraps its files in a single top folder; drop it.
                var slash = e.FullName.IndexOf('/');
                var rel = slash < 0 ? e.FullName : e.FullName[(slash + 1)..];
                if (rel.Length == 0) continue;
                var dest = Path.GetFullPath(Path.Combine(staging, rel));
                if (!dest.StartsWith(root, StringComparison.Ordinal))
                    throw new HalkaException($"Refusing unsafe path in archive: {e.FullName}");
                if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var mode = (e.ExternalAttributes >> 16) & 0xFFFF;
                if (!OperatingSystem.IsWindows() && (mode & 0xF000) == 0xA000)
                {
                    using var r = new StreamReader(e.Open());
                    var link = r.ReadToEnd();
                    if (!Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dest)!, link)).StartsWith(root, StringComparison.Ordinal))
                        throw new HalkaException($"Refusing unsafe link in archive: {e.FullName}");
                    File.CreateSymbolicLink(dest, link);
                    continue;
                }
                e.ExtractToFile(dest, overwrite: true);
                done += e.Length;
                progress?.Report(new(SetupStage.Extracting, p, done, total));
            }
        }

        // adb stays in the background after the last phone is off, and Windows does not let go of a program that runs.
        if (target == Path.GetDirectoryName(paths.AdbExe) && File.Exists(paths.AdbExe))
            try { Shell.RunAsync(paths.AdbExe, ["kill-server"], TimeSpan.FromSeconds(10), ct: ct).GetAwaiter().GetResult(); Thread.Sleep(500); }
            catch (Exception e) when (e is HalkaException or System.ComponentModel.Win32Exception) { }
        if (Directory.Exists(old)) Directory.Delete(old, true);
        if (Directory.Exists(target)) Directory.Move(target, old);
        try { Directory.Move(staging, target); }
        catch
        {
            if (Directory.Exists(old) && !Directory.Exists(target)) Directory.Move(old, target);
            throw;
        }
        if (Directory.Exists(old)) Directory.Delete(old, true);
    }
}
