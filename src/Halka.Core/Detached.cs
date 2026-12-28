// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Halka.Core;

/// <summary>
/// Starts programs that outlive Halka. Their output goes straight into a file, and they get none of our own handles:
/// otherwise a terminal pipe such as "halka start | more" would stay open until Android is turned off.
/// </summary>
static class Detached
{
    public static Process Start(string exe, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string? logFile)
    {
        var folder = Path.GetDirectoryName(exe)!;
        if (OperatingSystem.IsWindows()) return StartWindows(exe, args, env, logFile ?? "NUL", folder);

        // "exec" keeps the process id, so what is started here is the program itself.
        var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var a in (string[])["-c", "log=$1; shift; exec \"$@\" > \"$log\" 2>&1 < /dev/null", "sh", logFile ?? "/dev/null", exe, .. args]) psi.ArgumentList.Add(a);
        foreach (var (k, v) in env) psi.Environment[k] = v;
        var p = Process.Start(psi) ?? throw new HalkaException($"Could not start {exe}");
        // Until "exec" has happened the process is still called "sh", and would not be recognised as ours.
        try { for (var i = 0; i < 200 && !p.HasExited && Process.GetProcessById(p.Id) is { ProcessName: "sh" }; i++) Thread.Sleep(10); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        return p;
    }

    /// <summary>Quotes one argument the way Windows programs take it apart again.</summary>
    internal static string Quote(string a)
    {
        if (a.Length > 0 && a.AsSpan().IndexOfAny(" \t\"") < 0) return a;
        var sb = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in a)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    static Process StartWindows(string exe, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string log, string folder)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) all[(string)e.Key] = (string?)e.Value ?? "";
        foreach (var (k, v) in env) all[k] = v;
        var block = string.Concat(all.Select(e => $"{e.Key}={e.Value}\0")) + "\0";
        var line = new StringBuilder(string.Join(' ', new[] { exe }.Concat(args).Select(Quote)));

        var inherit = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
        var invalid = new IntPtr(-1);
        // Share read, write and delete, so that the log can be read and removed while the program runs.
        var output = CreateFileW(log, 0x40000000, 7, ref inherit, log == "NUL" ? 3u : 2u, 0, 0);
        if (output == invalid) throw new Win32Exception();
        var nothing = CreateFileW("NUL", 0x80000000, 7, ref inherit, 3, 0, 0);
        IntPtr list = 0, handles = 0, environment = 0, policy = 0;
        try
        {
            if (nothing == invalid) throw new Win32Exception();
            nint size = 0;
            InitializeProcThreadAttributeList(0, 2, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(list, 2, 0, ref size)) { var e = new Win32Exception(); Marshal.FreeHGlobal(list); list = 0; throw e; }
            handles = Marshal.AllocHGlobal(2 * IntPtr.Size);
            Marshal.WriteIntPtr(handles, output);
            Marshal.WriteIntPtr(handles, IntPtr.Size, nothing);
            const int HandleList = 0x20002;
            if (!UpdateProcThreadAttribute(list, 0, HandleList, handles, 2 * IntPtr.Size, 0, 0)) throw new Win32Exception();
            if (Machine.IsStoreCopy)
            {
                // What outlives Halka must not live inside its Store package, or Windows could not replace that by a newer one.
                const int DesktopAppPolicy = 0x20012, Outside = 1;
                policy = Marshal.AllocHGlobal(sizeof(int));
                Marshal.WriteInt32(policy, Outside);
                if (!UpdateProcThreadAttribute(list, 0, DesktopAppPolicy, policy, sizeof(int), 0, 0)) throw new Win32Exception();
            }
            environment = Marshal.StringToHGlobalUni(block);
            var start = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = 0x100, In = nothing, Out = output, Err = output, Attributes = list };
            // Extended startup info, Unicode environment, no console window, and a little less priority than the programs in
            // use, so that the PC stays quick while Android works hard. It begins to run only after .NET has taken hold of it:
            // a program as short as "adb start-server" could be over before that, and would then look like an error.
            const uint Flags = 0x00080000 | 0x00000400 | 0x08000000 | 0x00004000 | 0x00000004;
            if (!CreateProcessW(exe, line, 0, 0, true, Flags, environment, folder, ref start, out var p)) throw new Win32Exception();
            try
            {
                var process = Process.GetProcessById(p.Id);
                _ = process.SafeHandle;
                if (ResumeThread(p.Thread) == uint.MaxValue) throw new Win32Exception();
                return process;
            }
            catch { TerminateProcess(p.Process, 1); throw; }
            finally { CloseHandle(p.Thread); CloseHandle(p.Process); }
        }
        finally
        {
            CloseHandle(output);
            if (nothing != invalid) CloseHandle(nothing);
            if (list != 0) { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); }
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(policy);
            Marshal.FreeHGlobal(environment);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfoEx
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
        public short Show, Reserved2;
        public IntPtr Reserved3, In, Out, Err;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)] struct ProcessInformation { public IntPtr Process, Thread; public int Id, ThreadId; }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, ref SecurityAttributes security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool CreateProcessW(string app, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfoEx start, out ProcessInformation info);
    [DllImport("kernel32", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nint size);
    [DllImport("kernel32", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, nint attribute, IntPtr value, nint size, IntPtr previous, IntPtr returnSize);
    [DllImport("kernel32")] static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32", SetLastError = true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
}
