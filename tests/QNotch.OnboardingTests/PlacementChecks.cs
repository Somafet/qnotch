using System.IO;
using System.Text.Json;
using QNotch.Core;
using QNotch.Shell;

/// <summary>
/// spec/notch-position.md as rules over generated title bars, window answers and drops, next to the hand-written examples in Program.cs.
/// The seeds are fixed, so every run checks the same cases, and a failure prints the case it found.
/// </summary>
internal static class PlacementChecks
{
    const double Step = 8;     // DIPs between samples, as TitleBarRoom takes them
    const double Spare = 8;    // spec: "with 8 DIPs to spare on each side"
    const int ConfirmMs = 150; // spec: "another check at least 150 ms later"
    const double Edge = 10000; // a saved spot flush with an edge

    /// <summary>The pill stays at an empty own spot, else takes the nearest point with room, else tucks at its own spot.</summary>
    public static void Room()
    {
        var random = new Generator(0x51AB_1E5E);
        int stayed = 0, moved = 0, tucked = 0;
        for (var i = 0; i < 4000; i++)
        {
            var empty = TitleBar(random);
            // Quarters and whole steps are exact in binary, so the comparisons below need no tolerance.
            var first = -(empty.Length - 1) / 2 * Step + random.Next(0, 3) / 4.0;
            var width = random.Next(10, 100) * 4;
            var max = Math.Max(0, (empty.Length * Step - width) / 2);
            var spot = random.Next(0, 9) switch { 0 => -Edge, 1 => Edge, 2 or 3 => 0, _ => random.Next(-(int)max * 4, (int)max * 4) / 4.0 };
            var choice = NotchPlacement.Room(empty, first, Step, spot, width, max);

            var own = Math.Clamp(spot, -max, max);
            var nearest = Nearest(empty, first, own, width, max);
            var ok = nearest is not { } distance ? choice == new RoomChoice(true, spot)
                : distance < 0.5 ? choice == new RoomChoice(false, spot) // a saved edge keeps its value
                : !choice.Tuck && Math.Abs(choice.X) <= max && Fits(empty, first, choice.X, width) && Math.Abs(choice.X - own) == distance;
            if (!ok)
                throw new Exception($"case {i}: {choice}, nearest room {nearest?.ToString() ?? "none"} away; first {first}, spot {spot}, width {width}, max {max}, " +
                    new string([.. empty.Select(e => e ? '.' : 'T')]));
            if (choice.Tuck) tucked++;
            else if (choice.X == spot) stayed++;
            else moved++;
        }
        // The generator must keep reaching every outcome, or the rules above hold for nothing.
        if (Math.Min(stayed, Math.Min(moved, tucked)) < 400) throw new Exception($"one-sided cases: {stayed} stayed, {moved} moved, {tucked} tucked");
    }

    /// <summary>Whatever windows answer, the pill moves exactly when the same new answer has held, uninterrupted, for 150 ms.</summary>
    public static void Confirm()
    {
        var random = new Generator(0xC0F1_2345);
        RoomChoice[] places = [new(false, 0), new(false, 300), new(true, 0)];
        int moves = 0, held = 0;
        for (var i = 0; i < 500; i++)
        {
            RoomChoice? placed = null, pending = null, last = null;
            long now = 1000, pendingAt = 0, since = 0;
            for (var answer = 0; answer < 40; answer++)
            {
                now += random.Next(0, 3) == 0 ? ConfirmMs : random.Next(1, 220);
                var choice = random.Next(0, 2) == 0 && last is { } same ? same : places[random.Next(0, places.Length - 1)];
                if (choice != last) (last, since) = (choice, now);
                var step = NotchPlacement.Confirm(choice, placed, pending, pendingAt, now);
                var expected = placed is null || choice == placed || now - since >= ConfirmMs;
                if (step == RoomStep.Apply != expected)
                    throw new Exception($"sequence {i}, answer {answer}: {step} for {choice} after {now - since} ms, pill at {placed}");
                if (placed is not null && choice != placed) { if (step == RoomStep.Apply) moves++; else held++; }
                // What TitleBarRoom keeps between answers.
                if (step == RoomStep.Apply) (placed, pending) = (choice, null);
                else if (step == RoomStep.Ask) (pending, pendingAt) = (choice, now);
            }
        }
        if (Math.Min(moves, held) < 1000) throw new Exception($"one-sided cases: {moves} moves, {held} held back");
    }

    /// <summary>The release cases both platforms share (NudgeTests reads the same file on the Mac).</summary>
    public static void Landing()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../fixtures/placement/landing-v1.json"));
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var cases = json.RootElement.GetProperty("cases").EnumerateArray().ToList();
        if (cases.Count == 0) throw new Exception("no shared landing cases");
        foreach (var c in cases)
        {
            var x = c.GetProperty("x").GetDouble();
            var expected = c.GetProperty("lands").GetString() switch
            {
                "center" => 0, "left" => -Edge, "right" => Edge, "stay" => x,
                var other => throw new Exception($"unknown landing {other}"),
            };
            var land = NotchNudge.Land(x, 0, c.GetProperty("max").GetDouble());
            if (land != expected) throw new Exception($"{c.GetProperty("name").GetString()}: {land}, expected {expected}");
        }
    }

    /// <summary>Alternating empty and taken stretches, from a 24 DIP gap to most of the display.</summary>
    static bool[] TitleBar(Generator random)
    {
        var samples = new List<bool>();
        var count = random.Next(80, 320);
        var longest = random.Next(0, 1) == 0 ? 20 : 120;
        for (var empty = random.Next(0, 1) == 0; samples.Count < count; empty = !empty)
            samples.AddRange(Enumerable.Repeat(empty, random.Next(1, longest)));
        return [.. samples.Take(count)];
    }

    /// <summary>Every sample under the pill and its spare room is empty, out to the sample at or past each end. Past the last sample is the
    /// display's edge, which needs no room.</summary>
    static bool Fits(bool[] empty, double first, double x, double width)
    {
        var from = (int)Math.Floor((x - width / 2 - Spare - first) / Step);
        var to = (int)Math.Ceiling((x + width / 2 + Spare - first) / Step);
        for (var i = Math.Clamp(from, 0, empty.Length - 1); i <= Math.Clamp(to, 0, empty.Length - 1); i++)
            if (!empty[i]) return false;
        return true;
    }

    /// <summary>How far the nearest point with room is from <paramref name="own"/>, by trying every place the answer can change: the own
    /// spot, the ends of the pill's range, and the pill's spare room touching a sample. Null when the pill fits nowhere.</summary>
    static double? Nearest(bool[] empty, double first, double own, double width, double max)
    {
        var reach = width / 2 + Spare;
        return Enumerable.Range(0, empty.Length).SelectMany(i => new[] { first + i * Step - reach, first + i * Step + reach })
            .Concat([own, -max, max])
            .Where(x => Math.Abs(x) <= max && Fits(empty, first, x, width))
            .Select(x => (double?)Math.Abs(x - own)).Min();
    }

    /// <summary>xorshift32: the same numbers on every machine and .NET version.</summary>
    sealed class Generator(uint seed)
    {
        uint _state = seed;

        /// <summary>A number from <paramref name="min"/> to <paramref name="max"/>, both included.</summary>
        public int Next(int min, int max)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return min + (int)(_state % (uint)(max - min + 1));
        }
    }
}
