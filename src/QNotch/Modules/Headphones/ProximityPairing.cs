namespace QNotch.Modules.Headphones;

/// <summary>One pod's or the case's battery: a level 0..100 in steps of 10, or null when unknown.</summary>
internal readonly record struct Part(int? Level, bool Charging);

/// <summary>
/// An AirPods proximity-pairing broadcast, parsed (spec/headphones.md, Broadcast layout). Left and right come from the sender flag,
/// never from byte position alone. Written from the published layout, not copied from any decoder.
/// </summary>
internal sealed record ProximityBroadcast(int ModelId, bool LeftSends, Part Left, Part Right, Part Case, bool LeftInEar, bool RightInEar,
    bool BothInCase, bool LidOpen)
{
    /// <summary>A pod is in the case: the lid bit means something only then. Out of the case the bit reads "open" (seen in captures).</summary>
    public bool InCase => BothInCase || Left.Charging || Right.Charging;
}

internal static class ProximityPairing
{
    public const ushort AppleCompanyId = 0x004C;
    public const byte MessageType = 0x07, Length = 0x19;

    /// <summary>Model ids that make a paired Apple headset <c>airpods</c>. The name shown is always the OS device name.</summary>
    public static readonly IReadOnlySet<int> Models = new HashSet<int>
    {
        0x2002, 0x200F, 0x2013, 0x2019, 0x201B, 0x2030, 0x2036, // AirPods
        0x200E, 0x2014, 0x2024, 0x2027,                         // AirPods Pro
        0x200A, 0x201F, 0x202D,                                 // AirPods Max
        0x2003, 0x2005, 0x2006, 0x2012,                         // Beats with the same broadcast
    };

    /// <summary>The payload after Apple's company id; null unless it is exactly 27 bytes, type 0x07, length 0x19.</summary>
    public static ProximityBroadcast? Parse(ReadOnlySpan<byte> p)
    {
        if (p.Length != 27 || p[0] != MessageType || p[1] != Length) return null;
        var model = p[3] | (p[4] << 8);
        var status = p[5];
        var leftSends = (status & 0x20) != 0;
        bool senderInEar = (status & 0x02) != 0, otherInEar = (status & 0x08) != 0, bothInCase = (status & 0x04) != 0;
        var senderLevel = Level(p[6] & 0x0F);
        var otherLevel = Level(p[6] >> 4);
        var caseLevel = Level(p[7] & 0x0F);
        bool senderCharging = (p[7] & 0x10) != 0, otherCharging = (p[7] & 0x20) != 0, caseCharging = (p[7] & 0x40) != 0;
        var lidOpen = (p[8] & 0x08) == 0;

        var sender = new Part(senderLevel, senderCharging);
        var other = new Part(otherLevel, otherCharging);
        // A charging pod is in the case, whatever its in-ear bit says.
        senderInEar &= !senderCharging;
        otherInEar &= !otherCharging;
        return leftSends
            ? new(model, true, sender, other, new Part(caseLevel, caseCharging), senderInEar, otherInEar, bothInCase, lidOpen)
            : new(model, false, other, sender, new Part(caseLevel, caseCharging), otherInEar, senderInEar, bothInCase, lidOpen);
    }

    /// <summary>0 to 10 are tens of percent; 11 to 15 mean unknown.</summary>
    static int? Level(int v) => v <= 10 ? v * 10 : null;

    /// <summary>The Bluetooth product id in a hardware id like <c>BTHENUM\{…}_VID&amp;0001004c_PID&amp;2014</c>, when its vendor is Apple.</summary>
    public static int? AppleProductId(string hardwareId)
    {
        var at = hardwareId.IndexOf("_VID&", StringComparison.OrdinalIgnoreCase);
        if (at < 0 || hardwareId.Length < at + 5 + 8 + 5 + 4) return null;
        var vid = hardwareId.AsSpan(at + 5, 8); // vendor id source (0001: Bluetooth SIG) and the vendor id
        if (!vid.Equals("0001004c", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = hardwareId.AsSpan(at + 13);
        if (!rest.StartsWith("_PID&", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(rest.Slice(5, 4), System.Globalization.NumberStyles.HexNumber, null, out var pid) ? pid : null;
    }
}

/// <summary>
/// Which broadcast is yours (spec/headphones.md). A broadcast can count when its model is a paired AirPods' product id and its signal is
/// at least <see cref="Threshold"/> (never -127, Windows' "no reading"). Among the senders of that model that passed in the last
/// 10 seconds, the one with the strongest signal wins: only its broadcasts are used. A sender counts with the strongest signal it had in
/// the window, so its own signal dipping for a moment does not hold back its newer state; on equal signals the sender heard most recently
/// wins. Knows nothing of the payload. One thread.
/// </summary>
internal sealed class BroadcastGate
{
    public const int Threshold = -70, NoReading = -127;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    readonly record struct Heard(short Rssi, DateTime At);
    readonly Dictionary<int, Dictionary<ulong, List<Heard>>> _models = [];

    /// <summary>Records a broadcast and returns whether it is to be used: it passed, and its sender is the strongest of its model now.</summary>
    public bool Accept(int model, ulong sender, short rssi, DateTime now, IReadOnlySet<int> pairedModels)
    {
        if (rssi == NoReading || rssi < Threshold || !pairedModels.Contains(model)) return false;
        if (!_models.TryGetValue(model, out var senders)) _models[model] = senders = [];
        if (!senders.TryGetValue(sender, out var heard)) senders[sender] = heard = [];
        heard.Add(new(rssi, now));
        return Winner(model, now) == sender;
    }

    /// <summary>The sender of this model with the strongest signal in the last 10 seconds, or null when none passed.</summary>
    public ulong? Winner(int model, DateTime now)
    {
        if (!_models.TryGetValue(model, out var senders)) return null;
        ulong? best = null;
        var bestRssi = short.MinValue;
        var bestLast = DateTime.MinValue;
        foreach (var (sender, heard) in senders.ToList())
        {
            heard.RemoveAll(h => now - h.At > Window);
            if (heard.Count == 0) { senders.Remove(sender); continue; }
            var strongest = heard.Max(h => h.Rssi);
            var last = heard[^1].At;
            // Equal strongest signals: the sender that sent most recently wins.
            if (best is null || strongest > bestRssi || strongest == bestRssi && last > bestLast) (best, bestRssi, bestLast) = (sender, strongest, last);
        }
        return best;
    }

    public void Clear() => _models.Clear();
}
