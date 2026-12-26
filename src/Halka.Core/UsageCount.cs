// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Halka.Core;

/// <summary>
/// Tells the makers of Halka, once a day, that one more Halka is in use. It sends nothing until the person has said yes.
/// What it sends is all in <see cref="Body"/>. Aptabase receives it (https://aptabase.com) and works out the country from the address.
/// </summary>
public sealed class UsageCount(HalkaPaths paths, HttpClient http)
{
    // Not a secret: it only allows to add to the count.
    const string Key = "A-US-4298797338";
    const string Url = "https://us.aptabase.com/api/v0/event";

    // First line: on or off. Second line: the last day that was counted.
    string FilePath => Path.Combine(paths.Home, "usage.txt");

    string[] Read()
    {
        try { return File.Exists(FilePath) ? File.ReadAllLines(FilePath) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Null until the person has answered.</summary>
    public bool? Allowed => Read().FirstOrDefault()?.Trim() switch { "on" => true, "off" => false, _ => null };

    public void Allow(bool yes) => AtomicFile.Write(FilePath, (yes ? "on" : "off") + "\n" + Read().ElementAtOrDefault(1));

    public static string Body(string version, (string Name, string Version) system, string android, bool test, DateTimeOffset now) => new JsonObject
    {
        ["timestamp"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        // New each time, so that two days cannot be tied to the same person.
        ["sessionId"] = Guid.NewGuid().ToString(),
        ["eventName"] = "in_use",
        ["systemProps"] = new JsonObject
        {
            ["isDebug"] = test, ["osName"] = system.Name, ["osVersion"] = system.Version, ["appVersion"] = version, ["sdkVersion"] = "halka@1",
        },
        ["props"] = new JsonObject { ["android"] = android },
    }.ToJsonString();

    /// <summary>Only "10" or "11": the exact build would say more than is needed.</summary>
    public static string WindowsName(Version v) => v.Build >= 22000 ? "11" : "10";

    /// <returns>True when today was counted by this call.</returns>
    public async Task<bool> SendIfDueAsync(string version, bool test, DateTimeOffset now, CancellationToken ct = default)
    {
        var today = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Allowed != true || Read().ElementAtOrDefault(1) == today) return false;
        try
        {
            var android = AndroidImage.AndroidOf(HalkaConfig.Load(paths).Image ?? AndroidImage.Original) ?? "";
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var req = new HttpRequestMessage(HttpMethod.Post, Url)
            {
                Content = new StringContent(Body(version, Machine.System, android, test, now), Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("App-Key", Key);
            using var res = await http.SendAsync(req, limit.Token);
            // Aptabase answers "200" even when it drops the event, and says so in the text.
            if (!res.IsSuccessStatusCode || (await res.Content.ReadAsStringAsync(limit.Token)).Contains("\"error\"")) return false;
            // The person may have said no while it was on its way.
            if (Allowed == true) AtomicFile.Write(FilePath, "on\n" + today);
            return true;
        }
        // Counting must never get in the way of the emulator.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or HalkaException) { return false; }
    }
}
