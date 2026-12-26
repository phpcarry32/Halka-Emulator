// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Halka.Core;

namespace Halka.App;

/// <summary>Each phone shows its own photograph, so clones are easy to tell apart.</summary>
public static class Photos
{
    const int Count = 6;
    static readonly Dictionary<(int, int), Bitmap> Loaded = [];

    public static int IndexOf(string device)
    {
        if (device == HalkaPaths.DefaultDevice) return 1;
        var dash = device.LastIndexOf('-');
        // Numbered clones take turns; other names always land on the same picture.
        var n = int.TryParse(device[(dash + 1)..], out var number) ? number - 1 : device.Aggregate(7, (h, c) => (h * 31 + c) & 0xFFFFFF);
        return (n % Count + Count) % Count + 1;
    }

    public static Bitmap For(string device, int width)
    {
        var key = (IndexOf(device), width);
        if (Loaded.TryGetValue(key, out var b)) return b;
        using var s = AssetLoader.Open(new Uri($"avares://HalkaEmulator/Assets/Photos/{key.Item1}.jpg"));
        return Loaded[key] = Bitmap.DecodeToWidth(s, width);
    }
}
