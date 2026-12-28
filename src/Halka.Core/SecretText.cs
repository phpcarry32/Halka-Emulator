// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Halka.Core;

/// <summary>
/// Text that Windows encrypts for the user's account before it goes into a file. Older files with plain text are still read.
/// Elsewhere it stays plain, in a file of the user.
/// </summary>
public sealed class SecretText : JsonConverter<string>
{
    public const string Mark = "encrypted:";

    public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var s = reader.GetString();
        if (s?.StartsWith(Mark, StringComparison.Ordinal) != true || !OperatingSystem.IsWindows()) return s;
        // Of another account or PC: the mark stays, and ProxySpec then says that the proxy must be set again. Leaving the proxy
        // out without a word would send everything from the PC's own address.
        try { return Encoding.UTF8.GetString(Crypt(Convert.FromBase64String(s[Mark.Length..]), protect: false) ?? throw new FormatException()); }
        catch (FormatException) { return s; }
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (OperatingSystem.IsWindows() && !value.StartsWith(Mark, StringComparison.Ordinal) && Crypt(Encoding.UTF8.GetBytes(value), protect: true) is { } hidden)
            value = Mark + Convert.ToBase64String(hidden);
        writer.WriteStringValue(value);
    }

    static byte[]? Crypt(byte[] data, bool protect)
    {
        // Never show a window of Windows itself.
        const int Silent = 1;
        var memory = Marshal.AllocHGlobal(Math.Max(1, data.Length));
        try
        {
            Marshal.Copy(data, 0, memory, data.Length);
            var from = new Blob { Size = data.Length, Data = memory };
            if (!(protect ? CryptProtectData(ref from, null, 0, 0, 0, Silent, out var to) : CryptUnprotectData(ref from, 0, 0, 0, 0, Silent, out to))) return null;
            var result = new byte[to.Size];
            Marshal.Copy(to.Data, result, 0, to.Size);
            LocalFree(to.Data);
            return result;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CryptProtectData(ref Blob from, string? note, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob to);
    [DllImport("crypt32", SetLastError = true)]
    static extern bool CryptUnprotectData(ref Blob from, IntPtr note, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob to);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr memory);
}
