using DockSleep.Core;
using System;
using System.Collections.Generic;
using System.Linq;

// Dependency-free test runner (no NuGet needed): `dotnet run --project tests/DockSleep.Core.Tests`.
var tests = new List<(string Name, Action Body)>
{
    ("docked -> lid does nothing, no countdown", () =>
    {
        var (c, clock, _) = make();
        c.SetLidOpen(false); c.SetDocked(true);
        eq(LidPolicy.DoNothing, c.DesiredLidPolicy);
        eq(false, c.CountdownActive);
    }),
    ("undock with lid shut -> sleeps after exactly 5 min", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(true); c.SetLidOpen(false);
        c.SetDocked(false);
        eq(true, c.CountdownActive);
        eq(LidPolicy.Unchanged, c.DesiredLidPolicy);
        clock.Advance(TimeSpan.FromMinutes(4.9)); eq(0, slept());
        clock.Advance(TimeSpan.FromMinutes(0.2)); eq(1, slept());
        eq(false, c.CountdownActive);
    }),
    ("re-dock during countdown cancels", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(true); c.SetLidOpen(false); c.SetDocked(false);
        clock.Advance(TimeSpan.FromMinutes(3));
        c.SetDocked(true);
        clock.Advance(TimeSpan.FromMinutes(10));
        eq(0, slept());
    }),
    ("opening lid during countdown cancels and restores lid action", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(true); c.SetLidOpen(false); c.SetDocked(false);
        clock.Advance(TimeSpan.FromMinutes(1));
        c.SetLidOpen(true);
        eq(LidPolicy.Original, c.DesiredLidPolicy);
        clock.Advance(TimeSpan.FromMinutes(10));
        eq(0, slept());
    }),
    ("re-dock then undock again restarts the full delay", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(true); c.SetLidOpen(false); c.SetDocked(false);
        clock.Advance(TimeSpan.FromMinutes(4));
        c.SetDocked(true); c.SetDocked(false);
        clock.Advance(TimeSpan.FromMinutes(4)); eq(0, slept());
        clock.Advance(TimeSpan.FromMinutes(1.1)); eq(1, slept());
    }),
    ("resume while still undocked+shut counts down again", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(false); c.SetLidOpen(false);
        clock.Advance(TimeSpan.FromMinutes(5)); eq(1, slept());
        c.OnSuspending();
        c.OnResumed();
        eq(true, c.CountdownActive);
        clock.Advance(TimeSpan.FromMinutes(5)); eq(2, slept());
    }),
    ("suspend from elsewhere cancels pending countdown", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(false); c.SetLidOpen(false);
        c.OnSuspending();
        clock.Advance(TimeSpan.FromMinutes(10));
        eq(0, slept());
    }),
    ("unknown state never changes lid policy", () =>
    {
        var (c, _, _) = make();
        eq(LidPolicy.Unchanged, c.DesiredLidPolicy);
        c.SetLidOpen(true);
        eq(LidPolicy.Unchanged, c.DesiredLidPolicy);
    }),
    ("changing delay mid-countdown restarts with new delay", () =>
    {
        var (c, clock, slept) = make();
        c.SetDocked(false); c.SetLidOpen(false);
        clock.Advance(TimeSpan.FromMinutes(2));
        c.Delay = TimeSpan.FromMinutes(1);
        clock.Advance(TimeSpan.FromSeconds(59)); eq(0, slept());
        clock.Advance(TimeSpan.FromSeconds(2)); eq(1, slept());
    }),
    ("SleepDueUtc reflects the deadline", () =>
    {
        var (c, clock, _) = make();
        var start = clock.UtcNow;
        c.SetDocked(false); c.SetLidOpen(false);
        eq(start + TimeSpan.FromMinutes(5), c.SleepDueUtc);
        c.SetLidOpen(true);
        eq((DateTime?)null, c.SleepDueUtc);
    }),
};

int failed = 0;
foreach (var (name, body) in tests)
{
    try { body(); Console.WriteLine($"PASS  {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL  {name}: {ex.Message}"); }
}
Console.WriteLine($"{tests.Count - failed}/{tests.Count} passed");
return failed == 0 ? 0 : 1;

static (SleepController, FakeScheduler, Func<int>) make()
{
    var clock = new FakeScheduler();
    var c = new SleepController(clock, TimeSpan.FromMinutes(5));
    int count = 0;
    c.SleepRequested += () => count++;
    return (c, clock, () => count);
}

static void eq<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"expected {expected?.ToString() ?? "null"}, got {actual?.ToString() ?? "null"}");
}

sealed class FakeScheduler : IScheduler
{
    readonly List<(DateTime Due, Action Action, Handle Handle)> _items = new();
    public DateTime UtcNow { get; private set; } = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var h = new Handle();
        _items.Add((UtcNow + delay, action, h));
        return h;
    }

    public void Advance(TimeSpan by)
    {
        var target = UtcNow + by;
        while (true)
        {
            var next = _items.Where(i => !i.Handle.Cancelled && i.Due <= target).OrderBy(i => i.Due).FirstOrDefault();
            if (next.Action == null) break;
            _items.Remove(next);
            UtcNow = next.Due;
            next.Action();
        }
        UtcNow = target;
    }

    sealed class Handle : IDisposable { public bool Cancelled; public void Dispose() => Cancelled = true; }
}
