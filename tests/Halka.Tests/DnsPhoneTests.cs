// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Diagnostics;
using System.Text.Json;
using Halka.Core;

namespace Halka.Tests;

/// <summary>
/// A process called "emulator" and an adb that is a shell script. The script keeps Android's settings as files and runs what it
/// is given with its own "settings" and "ping". A server with "dead" in its name does not answer.
/// </summary>
sealed class FakePhone : IDisposable
{
    readonly TempHome _home = new();
    Process? _engine;
    public HalkaPaths Paths => _home.Paths;
    public EmulatorHost Host { get; }
    public DnsControl Dns { get; }
    string Folder => Path.GetDirectoryName(Paths.AdbExe)!;

    public FakePhone()
    {
        Host = new(Paths);
        Dns = new(Host) { Pause = TimeSpan.FromMilliseconds(50) };
        Directory.CreateDirectory(Path.Combine(Folder, "global"));
        Directory.CreateDirectory(Paths.AvdDir);
        Script(Paths.EmulatorExe, "read end");
        // "$HOOK" is what a test wants to happen just before a command.
        Script(Paths.AdbExe, """
            here=$(dirname "$0"); cd "$here"; shift 3
            echo "$*" >> calls
            [ -f hook ] && . ./hook
            [ "$1" = getprop ] && { echo 1; exit; }
            PATH="$PWD/bin:$PATH" exec sh -c "$*"
            """);
        Script(Path.Combine(Folder, "bin", "settings"), """
            f="global/$3"
            case $1 in
              get) if [ -f "$f" ]; then cat "$f"; else echo null; fi ;;
              put) echo "$4" > "$f" ;;
              delete) rm -f "$f"; echo "Deleted 1 rows" ;;
            esac
            """);
        Script(Path.Combine(Folder, "bin", "pm"), "exit 1");
        Script(Path.Combine(Folder, "bin", "ping"), """
            [ "$(cat global/private_dns_mode)" = hostname ] && grep -q dead global/private_dns_specifier && exit 2
            echo "PING x (1.2.3.4) 56(84) bytes of data."; exit 1
            """);
        TurnOn();
    }

    static void Script(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "#!/bin/sh\n" + text + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void TurnOn()
    {
        _engine = Process.Start(new ProcessStartInfo(Paths.EmulatorExe) { RedirectStandardInput = true, UseShellExecute = false })!;
        AtomicFile.Write(Paths.RunFile, JsonSerializer.Serialize(new RunInfo(_engine.Id, 5554, 8554, new DateTimeOffset(_engine.StartTime.ToUniversalTime()), true), HalkaJson.Default.RunInfo));
        Assert.True(SpinWait.SpinUntil(() => Host.Current() is not null, 5000));
    }

    public void TurnOff() { _engine?.Kill(true); _engine?.WaitForExit(); _engine?.Dispose(); _engine = null; }

    public int Engine => _engine!.Id;

    /// <summary>What Android says when it is up. The clock can be made to stand still.</summary>
    public const string Up = "case \"$*\" in *halka-ready*) echo ready; exit;; *uptime*) date +%s.%N; exit;; *mCurrentFocus*) echo 'mCurrentFocus=Window{1 u0 home}'; exit;; esac";

    /// <summary>From now on Halka itself can start an engine, which notes each start and ends after some seconds.</summary>
    public void LetStart(int seconds)
    {
        TurnOff();
        File.Delete(Paths.RunFile);
        const string image = "android-34;default;x86_64";
        Directory.CreateDirectory(Paths.ImageFolder(image));
        File.WriteAllText(Path.Combine(Paths.ImageFolder(image), "system.img"), "");
        HalkaConfig.Change(Paths, c => c with { Image = image });
        Script(Paths.EmulatorExe, $"echo x >> \"$(dirname \"$0\")/starts\"; sleep {seconds}; true");
    }

    public int Starts => File.Exists(Path.Combine(Path.GetDirectoryName(Paths.EmulatorExe)!, "starts")) ? File.ReadAllLines(Path.Combine(Path.GetDirectoryName(Paths.EmulatorExe)!, "starts")).Length : 0;

    /// <summary>Shell text that runs inside adb before each command. "$*" is that command.</summary>
    public void Hook(string? text)
    {
        var f = Path.Combine(Folder, "hook");
        if (text is null) File.Delete(f); else AtomicFile.Write(f, text + "\n");
    }

    public string? this[string setting]
    {
        get => File.Exists(Path.Combine(Folder, "global", setting)) ? File.ReadAllText(Path.Combine(Folder, "global", setting)).Trim() : null;
        set => File.WriteAllText(Path.Combine(Folder, "global", setting), value + "\n");
    }

    public string Private => $"{this["private_dns_mode"]} {this["private_dns_specifier"]}".Trim();
    public string? Chosen => HalkaConfig.Load(Paths).Dns;
    public int Calls => File.Exists(Path.Combine(Folder, "calls")) ? File.ReadAllLines(Path.Combine(Folder, "calls")).Length : 0;

    public void Dispose() { TurnOff(); _home.Dispose(); }
}

/// <summary>Only on Linux: a Mac and Windows name a process after the real program, not after a script.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute() { if (!OperatingSystem.IsLinux()) Skip = "The made-up phone needs Linux."; }
}

public class DnsPhoneTests
{
    const string Google = "hostname dns.google", Dead = "dead.example.com";

    [LinuxFact]
    public async Task Keeps_a_server_that_answers_and_not_one_that_does_not()
    {
        using var p = new FakePhone();
        Assert.True(await p.Dns.SetAsync("google"));
        Assert.Equal((Google, "dns.google", "dns.google"), (p.Private, p.Chosen, await p.Dns.GetAsync()));
        Assert.Contains("did not answer", (await Assert.ThrowsAsync<HalkaException>(() => p.Dns.SetAsync(Dead))).Message);
        Assert.Equal((Google, "dns.google"), (p.Private, p.Chosen));
        Assert.True(await p.Dns.SetAsync("off"));
        Assert.Equal(("opportunistic", "off"), (p.Private, p.Chosen));
        Assert.False(File.Exists(p.Paths.DnsTrialFile));
    }

    [LinuxFact]
    public async Task Off_inside_Android_stays_off()
    {
        using var p = new FakePhone();
        p["private_dns_mode"] = "off";
        await Assert.ThrowsAsync<HalkaException>(() => p.Dns.SetAsync(Dead));
        Assert.StartsWith("off", p.Private);
        Assert.Null(p.Chosen);
    }

    [LinuxFact]
    public async Task Ctrl_C_brings_the_earlier_server_back()
    {
        using var p = new FakePhone();
        p["private_dns_mode"] = "hostname"; p["private_dns_specifier"] = "dns.google";
        using var stop = new CancellationTokenSource();
        p.Hook("case \"$*\" in *ping*) touch asked; exec sleep 30;; esac");
        var set = p.Dns.SetAsync(Dead, stop.Token);
        Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => File.Exists(Path.Combine(Path.GetDirectoryName(p.Paths.AdbExe)!, "asked")), 20000)));
        Assert.Equal("hostname " + Dead, p.Private);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => set);
        Assert.Equal(Google, p.Private);
        Assert.Null(p.Chosen);
    }

    [LinuxFact]
    public async Task A_phone_that_vanishes_is_put_right_at_its_next_start()
    {
        using var p = new FakePhone();
        p["private_dns_mode"] = "off";
        p.Hook($"case \"$*\" in *ping*) kill -9 {p.Engine}; exit 1;; esac");
        Assert.Contains("turned off", (await Assert.ThrowsAsync<HalkaException>(() => p.Dns.SetAsync(Dead))).Message);
        Assert.Equal("hostname " + Dead, p.Private);
        p.Hook(null);
        p.TurnOn();
        Assert.False(await p.Dns.ApplyAsync());
        Assert.StartsWith("off", p.Private);
        Assert.Null(p.Chosen);
        Assert.False(File.Exists(p.Paths.DnsTrialFile));
    }

    [LinuxFact]
    public async Task What_a_killed_Halka_left_behind_is_not_taken_for_a_choice()
    {
        using var p = new FakePhone();
        p["private_dns_mode"] = "hostname"; p["private_dns_specifier"] = Dead;
        File.WriteAllText(p.Paths.DnsTrialFile, Dead + "\nhostname\ndns.google");
        File.WriteAllText(Path.Combine(p.Paths.RunDir, "halka.dns.lock"), "");
        await Assert.ThrowsAsync<HalkaException>(() => p.Dns.SetAsync("also-dead.example.com"));
        Assert.Equal(Google, p.Private);
        // Somebody chose another one inside Android since: that one stays.
        p["private_dns_specifier"] = "dns.quad9.net";
        File.WriteAllText(p.Paths.DnsTrialFile, Dead + "\nhostname\ndns.google");
        await p.Dns.ApplyAsync();
        Assert.Equal("hostname dns.quad9.net", p.Private);
    }

    [LinuxFact]
    public async Task Two_changes_at_once_take_turns()
    {
        using var p = new FakePhone();
        var other = new DnsControl(new EmulatorHost(p.Paths)) { Pause = p.Dns.Pause };
        var dead = Assert.ThrowsAsync<HalkaException>(() => other.SetAsync(Dead));
        await Task.WhenAll(dead, p.Dns.SetAsync("quad9"));
        Assert.Equal(("hostname dns.quad9.net", "dns.quad9.net"), (p.Private, p.Chosen));
    }

    [LinuxFact]
    public async Task A_lost_command_is_given_again()
    {
        using var p = new FakePhone();
        p.Hook("case \"$*\" in *specifier\\ dns.google*) [ -f lost ] || { touch lost; exec sleep 60; };; esac");
        var t = Stopwatch.StartNew();
        Assert.True(await p.Dns.SetAsync("google"));
        Assert.Equal(Google, p.Private);
        Assert.True(t.Elapsed < TimeSpan.FromSeconds(25), t.Elapsed.ToString());
    }

    [LinuxFact]
    public async Task A_start_applies_only_what_was_chosen()
    {
        using var p = new FakePhone();
        p["private_dns_mode"] = "hostname"; p["private_dns_specifier"] = "dns.google";
        // Nothing chosen: Android is not asked, and nobody is waited for.
        using (File.Open(Path.Combine(p.Paths.RunDir, "halka.dns.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.False(await p.Dns.ApplyAsync());
        Assert.Equal((0, Google), (p.Calls, p.Private));
        p.TurnOff();
        Assert.False(await p.Dns.SetAsync(Dead));
        p.TurnOn();
        Assert.True(await p.Dns.ApplyAsync());
        Assert.Contains(Dead, (await Assert.ThrowsAsync<HalkaException>(() => p.Dns.TestAsync())).Message);
        // Android 8 has no Private DNS.
        (HalkaConfig.Load(p.Paths) with { Image = "android-26;default;x86_64" }).Save(p.Paths);
        Assert.False(await p.Dns.ApplyAsync());
        await Assert.ThrowsAsync<HalkaException>(() => p.Dns.SetAsync("google"));
    }

    [LinuxFact]
    public async Task A_proxy_removed_while_the_phone_is_off_goes_at_the_next_start()
    {
        using var p = new FakePhone();
        var proxy = new ProxyControl(p.Host);
        (HalkaConfig.Load(p.Paths) with { Proxy = "gate.example.com:8080" }).Save(p.Paths);
        p["http_proxy"] = "10.0.2.2:1";
        p.TurnOff();
        await proxy.SetAsync(null, true, true);
        p.TurnOn();
        p.Hook("case \"$*\" in *zone*|*chrome*) exit 0;; esac");
        await proxy.ApplyAsync();
        Assert.Equal(":0", p["http_proxy"]);
        var calls = p.Calls;
        await proxy.ApplyAsync();
        Assert.Equal(calls, p.Calls);
        // A snapshot from the time of the proxy.
        p["http_proxy"] = "10.0.2.2:1";
        await proxy.DropOldAsync();
        Assert.Equal(":0", p["http_proxy"]);
    }
}
