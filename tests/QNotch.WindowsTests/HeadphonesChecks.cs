using System.IO;
using System.Text.Json;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Headphones;
using QNotch.Shell.Settings;

/// <summary>Headphones (spec/headphones.md): the broadcast parser against every shared fixture, which broadcasts count, and the text.</summary>
static class HeadphonesChecks
{
    public static void Parser()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../fixtures/headphones/proximity-pairing.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Require(cases.Count > 0, "no fixture cases");
        foreach (var c in cases)
        {
            var name = c.GetProperty("name").GetString()!;
            var b = ProximityPairing.Parse(Convert.FromHexString(c.GetProperty("payload").GetString()!));
            if (!c.GetProperty("valid").GetBoolean()) { Require(b is null, $"{name}: parsed an invalid payload"); continue; }
            Require(b is not null, $"{name}: did not parse");
            var e = c.GetProperty("expected");
            Require(b!.ModelId == Convert.ToInt32(e.GetProperty("modelId").GetString(), 16), $"{name}: model");
            Require(b.LeftSends == (e.GetProperty("sender").GetString() == "left"), $"{name}: sender");
            Pod(name + " left", b.Left, b.LeftInEar, e.GetProperty("left"));
            Pod(name + " right", b.Right, b.RightInEar, e.GetProperty("right"));
            Pod(name + " case", b.Case, null, e.GetProperty("case"));
            Require(b.BothInCase == e.GetProperty("bothInCase").GetBoolean(), $"{name}: both in case");
            Require(b.LidOpen == e.GetProperty("lidOpen").GetBoolean(), $"{name}: lid");
            // Every listed model id is one the feature counts as AirPods.
            Require(ProximityPairing.Models.Contains(b.ModelId), $"{name}: model not in the table");
        }
        Require(ProximityPairing.AppleProductId(@"BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&2014") == 0x2014, "product id");
        Require(ProximityPairing.AppleProductId(@"BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0df0") is null, "Sony is not Apple");
        Require(ProximityPairing.AppleProductId(@"BTHENUM\Dev_D4FB8EB1FF3F") is null, "no vendor");
        // The shared fixtures are embedded for the debug command and smoke check.
        Require(HeadphonesModule.Fixture(cases[0].GetProperty("name").GetString()!) is { Length: > 0 }, "the embedded fixtures");
    }

    static void Pod(string name, Part p, bool? inEar, JsonElement e)
    {
        var level = e.GetProperty("level");
        Require(p.Level == (level.ValueKind == JsonValueKind.Null ? null : level.GetInt32()), $"{name}: level {p.Level}");
        Require(p.Charging == e.GetProperty("charging").GetBoolean(), $"{name}: charging");
        if (inEar is not null) Require(inEar == e.GetProperty("inEar").GetBoolean(), $"{name}: in ear");
    }

    /// <summary>The selection alone, without the parser: same model, signals over time, the strongest sender in 10 seconds wins.</summary>
    public static void Gate()
    {
        const int Pro2 = 0x2014;
        var paired = new HashSet<int> { Pro2 };
        var t = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

        var g = new BroadcastGate();
        Require(!g.Accept(Pro2, 1, -127, t, paired), "-127 never passes");
        Require(!g.Accept(Pro2, 1, -71, t, paired), "below the threshold");
        Require(!g.Accept(0x200E, 1, -50, t, paired), "not a paired model");
        Require(g.Winner(Pro2, t) is null, "nothing passed yet");
        Require(g.Accept(Pro2, 1, -70, t, paired), "at the threshold");
        Require(g.Accept(Pro2, 2, -60, t.AddSeconds(1), paired), "a stronger sender wins");
        Require(!g.Accept(Pro2, 1, -65, t.AddSeconds(2), paired), "the weaker sender is ignored");
        // The winner's own signal dips: its strongest in the window still counts, so its newer state is used.
        Require(g.Accept(Pro2, 2, -69, t.AddSeconds(3), paired), "a dip does not hold back the winner");
        Require(g.Winner(Pro2, t.AddSeconds(3)) == 2, "winner");
        // A stranger's pair wins only when it is closer.
        Require(g.Accept(Pro2, 3, -40, t.AddSeconds(4), paired) && !g.Accept(Pro2, 2, -60, t.AddSeconds(5), paired), "closer wins");
        // Stale entries drop out after 10 seconds: sender 3 was last heard at +4 s.
        Require(g.Winner(Pro2, t.AddSeconds(14)) == 3, "still within 10 s");
        Require(g.Accept(Pro2, 2, -62, t.AddSeconds(14.5), paired), "sender 3 dropped out");
        Require(g.Winner(Pro2, t.AddSeconds(30)) is null, "everyone dropped out");
        Require(g.Accept(Pro2, 4, -68, t.AddSeconds(31), paired), "a new sender after a quiet window");
        // Equal strongest signals: the sender heard most recently wins, whatever its address.
        Require(g.Accept(Pro2, 9, -55, t.AddSeconds(32), paired), "first at -55");
        Require(g.Accept(Pro2, 5, -55, t.AddSeconds(33), paired), "a later sender at the same signal wins");
        Require(g.Accept(Pro2, 9, -58, t.AddSeconds(34), paired) && g.Winner(Pro2, t.AddSeconds(34)) == 9, "then the first again, heard last");
    }

    public static void Text()
    {
        var now = DateTime.UtcNow;
        var b = new ProximityBroadcast(0x2014, true, new(80, false), new(70, false), new(40, true), true, true, false, false);
        Require(HeadphonesText.Line("AirPods Pro", HeadphonesText.PeekParts(b)) == "AirPods Pro · L 80% · R 70% · Case ⚡40%", "case line");
        Require(HeadphonesText.PeekParts(b with { Right = new(null, false) }) == "L 80% · Case ⚡40%", "unknown parts are left out");
        Require(HeadphonesText.PeekParts(b with { Left = new(null, false), Right = new(null, false), Case = new(null, false) }) == "", "all unknown");
        Require(HeadphonesText.Line("AirPods Pro", "") == "AirPods Pro", "just the name");
        Require(HeadphonesText.CardParts(b with { Case = new(null, true) })!.Select(p => p.Text).SequenceEqual(["L 80%", "R 70%", "Case --"]), "card parts");
        Require(HeadphonesText.CardParts(b with { Left = new(null, false), Right = new(null, false), Case = new(null, false) }) is null, "no part known: no parts line");
        Require(HeadphonesText.CardParts(b with { Left = new(null, false) })!.Select(p => p.InEar).SequenceEqual([false, true, false]), "in-ear dot only after a known level");

        var generic = new Headset(1) { Name = "WH-1000XM5", Connected = true };
        Require(HeadphonesText.ConnectedTrailing(generic, now) is ("Connected", null), "unknown battery reads Connected, no ring");
        generic.OsBattery = 80;
        Require(HeadphonesText.ConnectedTrailing(generic, now) is ("", { Level: 80, Charging: false, Name: "Battery 80%" }), "a level is a ring");
        generic.OsBattery = null;
        Require(HeadphonesText.Row(generic, now).Trailing == "--", "unknown level is --, never 0%");
        generic.OsBattery = 0;
        Require(HeadphonesText.Row(generic, now).Trailing == "0%", "0 is a level");
        generic.Connected = false;
        Require(HeadphonesText.Row(generic, now).Trailing == "Not connected" && generic.Battery(now) is null, "no stale level");

        var pods = new Headset(2) { Name = "AirPods Pro", ProductId = 0x2014, Connected = true, Broadcast = b with { Left = new(30, false), Right = new(10, true) }, BroadcastAt = now };
        Require(pods.IsAirPods && pods.Battery(now) == 10 && pods.Charging(now), "AirPods battery is the lower pod; case never counts");
        Require(HeadphonesText.ConnectedTrailing(pods, now) is ("", { Level: 10, Charging: true, Name: "Battery 10%, charging" }), "a charging ring says so");
        Require(pods.Live(now + Headset.Fresh) is null, "a broadcast shows for 2 minutes");
        Require(HeadphonesText.ConnectedTrailing(pods, now) is ("", { Level: 10, Charging: true }), "AirPods ring: the lower pod, charging when it charges");
        Require(HeadphonesText.CaseTrailing(pods, now) == "L 30% · R ⚡10% · Case ⚡40%", "the case-open peek keeps the parts line");

        // AirPods card row: nothing trailing the name; the parts, else the OS level when connected, else Connected, else Not connected.
        var row = HeadphonesText.Row(pods, now);
        Require(row.Trailing is null && row.Parts!.Select(p => p.Text).SequenceEqual(["L 30%", "R ⚡10%", "Case ⚡40%"]), "AirPods row with parts");
        var later = now + Headset.Fresh;
        pods.OsBattery = 60;
        Require(HeadphonesText.Row(pods, later) is { Trailing: null, Parts: null, Detail: "60%" }, "no broadcast: the OS level");
        pods.OsBattery = null;
        Require(HeadphonesText.Row(pods, later).Detail == "Connected", "no level: Connected");
        pods.Connected = false;
        Require(HeadphonesText.Row(pods, later).Detail == "Not connected", "not connected");

        // Settings: defaults, and the three fields travel in setup codes.
        var s = new HeadphonesSettings();
        Require(s.ShowConnected && !s.ShowCase && s.LowBattery, "defaults");
        var info = ModuleList.All.Single(m => m.Id == "headphones");
        Require(info.DefaultEnabled && info.Shared!.Fields.SequenceEqual(["ShowConnected", "ShowCase", "LowBattery"]), "module entry");
        Require(ModuleList.TourGroups[0].Ids is [.., "volume", "headphones"], "tour group");
        foreach (var target in new[] { "headphones", "headphones_show_connected", "headphones_show_case", "headphones_low_battery" })
            Require(AnalyticsCatalog.Targets.Contains(target), target);
        Require(AnalyticsCatalog.Allows("headphones", "open_bluetooth_settings"), "action");
    }

    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
