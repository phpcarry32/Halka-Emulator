// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Halka.Core;

namespace Halka.App;

/// <summary>Asks once whether this Halka may be counted, and counts it once a day after a yes.</summary>
public sealed partial class UsageQuestion(HalkaPaths home) : ObservableObject
{
    static readonly HttpClient Http = new();
    readonly UsageCount _count = new(home, Http);

    [ObservableProperty] private bool _isAsking;

    /// <summary>Also changed with "halka usage on" and "halka usage off".</summary>
    public bool IsAllowed { get => _count.Allowed == true; set => Answer(value); }

    [RelayCommand] void Yes() => Answer(true);
    [RelayCommand] void No() => Answer(false);

    void Answer(bool yes)
    {
        try { _count.Allow(yes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        IsAsking = false;
        OnPropertyChanged(nameof(IsAllowed));
        if (yes) _ = SendAsync();
    }

    Task SendAsync() => _count.SendIfDueAsync(AppUpdater.Number, !AppUpdater.IsInstalled, DateTimeOffset.UtcNow);

    public async Task RunAsync()
    {
        IsAsking = _count.Allowed is null;
        while (true)
        {
            await SendAsync();
            await Task.Delay(TimeSpan.FromHours(1));
            if (_count.Allowed is not null) IsAsking = false;
            OnPropertyChanged(nameof(IsAllowed));
        }
    }
}
