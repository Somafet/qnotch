using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using QNotch.Core;

namespace QNotch.Modules.Headphones;

/// <summary>Demo data, the <c>headphones-event</c> debug command and the <c>headphones-peek</c> smoke check (spec/headphones.md, Diagnostics).</summary>
public sealed partial class HeadphonesModule
{
    const string DemoAirPods = "AirPods Pro", DemoHeadset = "WH-1000XM5";
    const ulong DemoPodsAddress = 0xD0_00_00_00_00_01, DemoHeadsetAddress = 0xD0_00_00_00_00_02, FixtureAddress = 0xF0_00_00_00_00_01;
    static readonly ProximityBroadcast DemoBroadcast = new(0x2014, true, new(80, false), new(70, false), new(40, true), true, true, false, false);

    /// <summary>Read-only runs: AirPods Pro connected (left 80% in ear, right 70% in ear, case 40% charging), WH-1000XM5 not connected.</summary>
    void Demo()
    {
        _ready = true;
        SeedDemo();
        _ctx.Demos.Register(new DemoState("headphones.peek", "headphones-peek", 50, () =>
        {
            var h = _devices[DemoPodsAddress];
            var handle = _ctx.Shell.Peek(Content(h, PeekKind.Case, Text(h, PeekKind.Case, Now)), CasePeekMs);
            return () => handle?.Dispose();
        }, View: "peek-headphones"));
        // The connected peek of the demo AirPods: its ring at 70, the lower pod.
        _ctx.Demos.Register(new DemoState("headphones.peek-connected", "headphones-peek-connected", 51, () =>
        {
            var h = _devices[DemoPodsAddress];
            var handle = _ctx.Shell.Peek(Content(h, PeekKind.Connected, Text(h, PeekKind.Connected, Now)), CasePeekMs);
            return () => handle?.Dispose();
        }, View: "peek-headphones-connected"));
    }

    void SeedDemo()
    {
        _devices.Clear();
        _peeks.Clear();
        _gate.Clear();
        // A demo broadcast never goes stale: the run has no clock to wait for.
        _devices[DemoPodsAddress] = new Headset(DemoPodsAddress) { Name = DemoAirPods, Connected = true, ProductId = 0x2014, Broadcast = DemoBroadcast, BroadcastAt = DateTime.MaxValue, ConnectedAt = Now };
        _devices[DemoHeadsetAddress] = new Headset(DemoHeadsetAddress) { Name = DemoHeadset };
        Publish();
    }

    // ---------- debug channel ----------

    /// <summary><c>headphones-event --fixture NAME [--rssi N] [--address TEXT]</c> feeds one broadcast through the scan's path;
    /// <c>headphones-event --connected --name NAME [--battery N] [--product 0xHEX]</c> simulates a connect. The answer is
    /// <c>{ "counted": bool, "peek": { "leading", "trailing" } | null }</c>, with no <c>counted</c> for a connect.</summary>
    JsonObject DebugEvent(IReadOnlyDictionary<string, string> a)
    {
        if (a.TryGetValue("fixture", out var name))
        {
            var payload = Fixture(name) ?? throw new ArgumentException($"unknown fixture {name}");
            var rssi = a.TryGetValue("rssi", out var r) ? short.TryParse(r, CultureInfo.InvariantCulture, out var v) ? v : throw new ArgumentException("rssi must be a whole number") : (short)-50;
            var address = a.TryGetValue("address", out var ad) ? SenderAddress(ad) : FixtureAddress;
            var counted = Feed([(address, rssi, payload)]);
            return new JsonObject { ["counted"] = counted, ["peek"] = PeekJson() };
        }
        if (a.ContainsKey("connected"))
        {
            var label = a.TryGetValue("name", out var n) && n.Length > 0 ? n : throw new ArgumentException("missing arg name");
            int? battery = a.TryGetValue("battery", out var b) ? int.TryParse(b, out var lv) && lv is >= 0 and <= 100 ? lv : throw new ArgumentException("battery must be 0 to 100") : null;
            int? product = a.TryGetValue("product", out var p) ? Hex(p) is int pid ? pid : throw new ArgumentException("product must be hex, like 0x2014") : null;
            SimulateConnect(label, battery, product);
            return new JsonObject { ["peek"] = PeekJson() };
        }
        throw new ArgumentException("use --fixture NAME [--rssi N] [--address TEXT] or --connected --name NAME [--battery N] [--product 0xHEX]");
    }

    JsonObject? PeekJson() => CurrentPeek is { } p ? new JsonObject
    {
        ["leading"] = p.Leading, ["trailing"] = p.Trailing,
        ["gauge"] = p.Gauge is { } g ? new JsonObject { ["level"] = g.Level, ["charging"] = g.Charging } : null,
    } : null;

    static int? Hex(string s)
    {
        var t = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s;
        return int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Any text names a sender: the same text is the same sender (FNV-1a, stable across runs).</summary>
    static ulong SenderAddress(string text)
    {
        var h = 14695981039346656037UL;
        foreach (var c in text) { h ^= c; h *= 1099511628211UL; }
        return h;
    }

    void SimulateConnect(string name, int? battery, int? product)
    {
        var address = 0xE0_00_00_00_00_00UL | (uint)StringComparer.Ordinal.GetHashCode(name);
        OnInfo(new HeadsetInfo(address, name, false, product), simulated: true);
        OnInfo(new HeadsetInfo(address, name, true, product), simulated: true);
        OnBattery(address, battery);
    }

    /// <summary>A case of the shared fixture file (tests/fixtures/headphones/proximity-pairing.json, embedded), as payload bytes.</summary>
    internal static byte[]? Fixture(string name)
    {
        using var s = typeof(HeadphonesModule).Assembly.GetManifestResourceStream("QNotch.Fixtures.headphones.json");
        if (s is null) return null;
        using var doc = JsonDocument.Parse(s);
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            if (c.GetProperty("name").GetString() == name) return Convert.FromHexString(c.GetProperty("payload").GetString()!);
        return null;
    }

    // ---------- smoke check ----------

    public IEnumerable<SmokeCheck> SmokeChecks(SmokeContext ctx) => [new("headphones-peek", () => PeekCheck(ctx))];

    /// <summary>A simulated connect shows the connected peek; a lid-open fixture shows the case-open peek; of two senders of one model only the stronger counts.</summary>
    async Task<string?> PeekCheck(SmokeContext log)
    {
        if (_ctx.Shell.InGameMode) return "skip: game mode is on";
        _ctx.Shell.ClosePanel();
        await Task.Delay(600);
        var showCase = _set.ShowCase;
        _set.ShowCase = true; // in memory only: the run's settings are read-only
        try
        {
            ClearPeeks();
            SimulateConnect("Smoke headset", 80, null);
            log.Log($"connected: {CurrentPeek}");
            if (CurrentPeek is not { Leading: "Smoke headset", Trailing: "", Gauge: { Level: 80, Charging: false } })
                return $"the connected peek showed {CurrentPeek?.ToString() ?? "nothing"}, not \"Smoke headset\" with a ring at 80";
            ClearPeeks();
            SimulateConnect("Smoke headset 2", null, null);
            log.Log($"connected, battery unknown: {CurrentPeek}");
            if (CurrentPeek is not { Leading: "Smoke headset 2", Gauge: null } p || p.Trailing != L.T("headphones.connected"))
                return $"the connected peek showed {CurrentPeek?.ToString() ?? "nothing"}, not \"Smoke headset 2 · Connected\" without a ring";

            var open = Fixture("case-open-left-sends") ?? throw new InvalidOperationException("the embedded fixtures have no case-open-left-sends");
            SeedDemo();
            _devices[DemoPodsAddress].Broadcast = DemoBroadcast with { BothInCase = true, LidOpen = false };
            _devices[DemoPodsAddress].BroadcastAt = Now;
            ClearPeeks();
            Feed([(0xA1, -50, open)]);
            var expected = HeadphonesText.Line(DemoAirPods, HeadphonesText.PeekParts(ProximityPairing.Parse(open)!));
            log.Log($"case open: {ShownText()}");
            if (ShownText() != expected) return $"the case-open peek showed {ShownText() ?? "nothing"}, not \"{expected}\"";

            // Two senders of one model: the stronger one's state shows (pods in ears), the weaker one's open case does not.
            var inEars = Fixture("in-ears-right-sends") ?? throw new InvalidOperationException("the embedded fixtures have no in-ears-right-sends");
            SeedDemo();
            _devices[DemoPodsAddress].Broadcast = DemoBroadcast with { BothInCase = true, LidOpen = false };
            _devices[DemoPodsAddress].BroadcastAt = Now;
            ClearPeeks();
            Feed([(0xB1, -45, inEars), (0xC1, -60, open)]);
            log.Log($"two senders: {ShownText() ?? "nothing"}");
            if (ShownText() is { } shown) return $"a weaker AirPods of the same model showed \"{shown}\"";
            if (_devices[DemoPodsAddress].Broadcast != ProximityPairing.Parse(inEars)) return "the stronger sender's state was not used";
            return null;
        }
        finally
        {
            _set.ShowCase = showCase;
            ClearPeeks();
            SeedDemo();
        }
    }

    string? ShownText() => CurrentPeek is { } p ? HeadphonesText.Line(p.Leading, p.Trailing) : null;

    /// <summary>Ends this module's shown peek, so the next step starts from none.</summary>
    void ClearPeeks()
    {
        _current?.Handle.Dispose();
        _current = null;
        _peeks.Clear();
    }
}
