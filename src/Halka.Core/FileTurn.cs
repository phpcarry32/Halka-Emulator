// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Diagnostics;

namespace Halka.Core;

/// <summary>A file that only one program at a time can hold. The system lets go of it when that program ends, however it ends.</summary>
static class FileTurn
{
    /// <summary>Only another holder is waited for. A disk that refuses to write would do so again and again, and the window would stand still.</summary>
    public static FileStream Wait(string file, TimeSpan limit, string busy)
    {
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(20))
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when (IsInUse(e)) { if (clock.Elapsed > limit) throw new HalkaException(busy); }
    }

    /// <summary>Windows' two errors for a file in use, then those of Linux and of the Mac.</summary>
    static bool IsInUse(IOException e) => e.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) or 11 or 35;
}
