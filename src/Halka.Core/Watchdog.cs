// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.Core;

public enum WatchdogAction { None, Restart, GiveUp }

/// <summary>
/// Decides when an unresponsive emulator should be restarted. Pure state machine: feed it the
/// result of each health probe and the current time.
/// </summary>
public sealed class WatchdogPolicy(int failuresToRestart = 3, int maxRestarts = 3, TimeSpan? window = null, bool started = false)
{
    readonly TimeSpan _window = window ?? TimeSpan.FromMinutes(10);
    readonly Queue<DateTimeOffset> _restarts = new();
    int _failures;
    bool _seenHealthy = started;
    DateTimeOffset? _bootStart;

    public static readonly TimeSpan BootLimit = TimeSpan.FromMinutes(10);

    public WatchdogAction Observe(bool healthy, DateTimeOffset now)
    {
        _bootStart ??= now;
        if (healthy) { _seenHealthy = true; _failures = 0; return WatchdogAction.None; }
        // A first boot is slow, so silence there is only a fault once the boot limit has passed.
        if (!_seenHealthy && now - _bootStart < BootLimit) return WatchdogAction.None;
        if (_seenHealthy && ++_failures < failuresToRestart) return WatchdogAction.None;

        while (_restarts.Count > 0 && now - _restarts.Peek() > _window) _restarts.Dequeue();
        if (_restarts.Count >= maxRestarts) return WatchdogAction.GiveUp;
        _restarts.Enqueue(now);
        _failures = 0;
        _seenHealthy = false;
        _bootStart = now;
        return WatchdogAction.Restart;
    }
}
