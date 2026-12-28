// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Runtime.InteropServices;

namespace Halka.Core;

/// <summary>What kind of computer this is, in the words of Google's package lists.</summary>
public static class Machine
{
    public static string Os => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macosx" : "linux";

    /// <summary>Macs with an Apple chip. They run the ARM build of Android, the others the x86 build.</summary>
    public static bool IsAppleChip { get; } = OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64;

    /// <summary>True for the copy from the Microsoft Store. The Store replaces it by itself, and nothing else may.</summary>
    public static bool IsStoreCopy { get; } = OperatingSystem.IsWindows() && HasPackage();

    static bool HasPackage()
    {
        const int NoPackage = 15700;
        var length = 0;
        try { return GetCurrentPackageFullName(ref length, null) != NoPackage; }
        catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    public static string Arch => IsAppleChip ? "aarch64" : "x64";
    public static string Abi => IsAppleChip ? "arm64-v8a" : "x86_64";

    /// <summary>Only what matters for counting and reports; the exact build would say more than is needed.</summary>
    public static (string Name, string Version) System => OperatingSystem.IsWindows() ? ("Windows", UsageCount.WindowsName(Environment.OSVersion.Version))
        : OperatingSystem.IsMacOS() ? ("macOS", Environment.OSVersion.Version.Major.ToString()) : ("Linux", "");
}
