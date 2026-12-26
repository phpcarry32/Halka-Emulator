// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Avalonia.Media.Imaging;
using Halka.App;
using Halka.Core;

namespace Halka.Tests;

/// <summary>
/// Makes the window pictures of the README: the real window, showing screens that were captured from Android 17 running in Halka.
/// Runs only when HALKA_SCREENS (a folder with home.jpg and so on) and HALKA_SHOTS (where to write) are set.
/// </summary>
public class PagePictures
{
    static readonly string? Screens = Environment.GetEnvironmentVariable("HALKA_SCREENS");

    static Frame Load(string name)
    {
        using var b = SkiaSharp.SKBitmap.Decode(Path.Combine(Screens!, name + ".jpg")).Copy(SkiaSharp.SKColorType.Rgba8888);
        return new Frame(b.Width, b.Height, b.Bytes);
    }

    [Theory]
    [InlineData("home", null)]
    [InlineData("call", null)]
    [InlineData("quick", "tools")]
    [InlineData("call", "sim")]
    [InlineData("home", "devices")]
    [InlineData("settings", "settings")]
    public Task Window(string screen, string? panel)
    {
        if (Screens is null) return Task.CompletedTask;
        return UiTests.Render($"page-{screen}-{panel}", (vm, w) =>
        {
            // Taken once on black and once on white, the two together tell what is see-through.
            w.Background = Avalonia.Media.Brush.Parse(Environment.GetEnvironmentVariable("HALKA_BACK") ?? "#D5D9DF");
            vm.Phase = Phase.Running;
            vm.MemoryBytes = (long)(4.7 * (1 << 30)); // as measured with Google Play
            if (panel == "sim") vm.Number = "01700000000";
            if (panel == "devices") vm.SetImages([UiTests.Play, UiTests.Older]);
            if (panel is not null) vm.TogglePanelCommand.Execute(panel);
            w.Show(Load(screen));
        }, null, d => { d.Clone("halka"); d.Clone("halka"); d.Create("office", "android-34;default;x86_64"); });
    }
}
