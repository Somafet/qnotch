using System.Reflection;
using System.Text.Json;

namespace QNotch.Core;

/// <summary>One step of a move: a picture, and how long it shows in milliseconds.</summary>
public sealed record MoveStep(string Picture, int Ms);

/// <summary>
/// A pet (spec/pets.md): its box, how it stands, its pictures and which one shows when. Data only; the app decides where it sits.
/// <see cref="Read(JsonElement, string)"/> checks all of it but the pixels, which <see cref="Prepare"/> decodes before it shows for the first time.
/// </summary>
/// <param name="Feet">How far below the top of the box it stands.</param>
/// <param name="PanelSize">Its size in the open panel, in percent.</param>
/// <param name="States">A picture per state (<see cref="PictureTheme.States"/>).</param>
/// <param name="Moves">Sequences for states and events (<see cref="Events"/>).</param>
/// <param name="Pointer">Pictures for where the pointer is in the open panel (<see cref="PointerKeys"/>).</param>
/// <param name="Follow">Pictures for following a slider or a dragged card (<see cref="FollowKeys"/>).</param>
/// <param name="Hours">A picture per local hour, in place of the one at rest.</param>
public sealed record Pet(string Name, int Width, int Height, int Feet, int PanelSize, IReadOnlyDictionary<string, ThemePicture> Pictures,
    IReadOnlyDictionary<string, string> States, IReadOnlyDictionary<string, IReadOnlyList<MoveStep>> Moves, IReadOnlyDictionary<string, string> Pointer,
    IReadOnlyDictionary<string, string> Follow, IReadOnlyList<string>? Hours, RecordPlan? Media)
{
    public const int LatestVersion = 1, MaxWidth = 112, MaxHeight = 62, MaxFeet = 56, MaxBelow = 12, MaxPanelSize = 200, MaxSteps = 16, MaxStepMs = 1000, MaxMoveMs = 3000;

    /// <summary>The move for another song while one plays.</summary>
    public const string Song = "song";
    /// <summary>What else can play a move (spec/pets.md, Events).</summary>
    public static readonly IReadOnlyList<string> Events = [Song, "panel-opened", "panel-closed", "edit-started", "edit-ended", "pointer-in", "pointer-out", "pointer-move",
        "click", "click-2", "click-3", "click-4", "click-5", "charger-in", "charger-out", "agent-done", "muted", "unmuted", "headphones-in", "headphones-out"];
    /// <summary>The pointer's pictures, in the order that settles a tie (spec/pets.md, Pointer).</summary>
    public static readonly IReadOnlyList<string> PointerKeys = ["pressed", "over", "left", "right", "above", "below", "above-left", "above-right", "below-left", "below-right"];
    public static readonly IReadOnlyList<string> FollowKeys = ["slider", "card"];
    /// <summary>An event that only the pointer on the pet brings.</summary>
    public static bool IsPointerEvent(string key) => key.StartsWith("pointer-", StringComparison.Ordinal) || key.StartsWith("click", StringComparison.Ordinal);

    /// <summary>How much larger it is in the open panel.</summary>
    public double PanelScale => PanelSize / 100.0;

    /// <summary>A specific state takes priority over the local hour, then the ordinary rest picture.</summary>
    public string? PictureOf(string state, int hour) =>
        state != "rest" && States.TryGetValue(state, out var own) ? own : Hours?[hour] ?? States.GetValueOrDefault("rest");

    /// <summary>The picture a tile shows: at rest, or the first one it has.</summary>
    public string TilePicture => States.TryGetValue("rest", out var rest) ? rest : States[PictureTheme.States.First(States.ContainsKey)];

    /// <summary>In the panel it takes the pointer on its visible pixels: it has a picture or a sequence for the pointer being on it.</summary>
    public bool TakesPointer => Pointer.ContainsKey("over") || Pointer.ContainsKey("pressed") || Moves.Keys.Any(IsPointerEvent);

    /// <summary>Every picture it can show, for the shape that takes the pointer.</summary>
    public IEnumerable<string> AllPictures => States.Values.Concat(Moves.Values.SelectMany(m => m.Select(s => s.Picture)))
        .Concat(Pointer.Values).Concat(Follow.Values).Concat(Hours ?? []).Concat(Media is null ? [] : new[] { Media.Arm }).Distinct();

    // ---------- reading ----------

    static readonly string[] Keys = ["version", "name", "width", "height", "feet", "panelSize", "pictures", "states", "moves", "pointer", "follow", "hours", "media"];

    /// <summary>One pet object. Throws <see cref="PackReader.Broken"/> at the first problem.</summary>
    internal static Pet Read(JsonElement root, string at)
    {
        var pet = new PackReader.Node(root, at).Object(Keys, "version", "name", "width", "height", "feet", "pictures", "states");
        pet["version"].Number(LatestVersion, LatestVersion);
        var name = ThemeFile.Text(pet["name"].Value) is { } n && ThemeFile.IsName(n) ? n : throw pet["name"].Broken();
        int width = pet["width"].Number(1, MaxWidth), height = pet["height"].Number(1, MaxHeight);
        var feet = pet["feet"].Number(Math.Max(1, height - MaxBelow), Math.Min(MaxFeet, height));
        var size = 100;
        if (pet.Has("panelSize"))
        {
            size = pet["panelSize"].Number(100, MaxPanelSize);
            // The box, its feet and what is below them keep their limits at that size too.
            if (width * size > MaxWidth * 100 || height * size > MaxHeight * 100 || feet * size > MaxFeet * 100 || (height - feet) * size > MaxBelow * 100) throw pet["panelSize"].Broken();
        }
        var pictures = PackReader.Pictures(pet["pictures"]);

        Dictionary<string, string> Named(string key, IReadOnlyList<string> keys)
        {
            var named = new Dictionary<string, string>();
            if (pet.Has(key))
                foreach (var (k, picture) in pet[key].Entries(1, keys.Count))
                    named[keys.Contains(k) ? k : throw picture.Broken()] = picture.NameIn(pictures);
            return named;
        }
        var states = Named("states", PictureTheme.States);
        var moves = new Dictionary<string, IReadOnlyList<MoveStep>>();
        if (pet.Has("moves"))
            foreach (var (key, move) in pet["moves"].Entries(1, PictureTheme.States.Count + Events.Count))
            {
                if (!Events.Contains(key) && !PictureTheme.States.Contains(key)) throw move.Broken();
                var steps = new List<MoveStep>();
                foreach (var step in move.Items(1, MaxSteps))
                {
                    var pair = step.Items(2, 2);
                    steps.Add(new(pair[0].NameIn(pictures), pair[1].Number(30, MaxStepMs)));
                }
                if (steps.Sum(s => s.Ms) > MaxMoveMs) throw move.Broken();
                moves[key] = steps;
            }
        var pointer = Named("pointer", PointerKeys);
        var follow = Named("follow", FollowKeys);
        var hours = pet.Has("hours") ? pet["hours"].Items(24, 24).Select(h => h.NameIn(pictures)).ToArray() : null;
        RecordPlan? media = null;
        if (pet.Has("media"))
        {
            if (hours is not null || pointer.Count != 0 || !states.ContainsKey("rest")) throw pet["media"].Broken();
            string[] keys = ["arm", "cover", "pivot", "angles"];
            media = PackReader.Record(pet["media"].Object(keys, keys), width, height, pictures);
        }
        return new(name, width, height, feet, size, pictures, states, moves, pointer, follow, hours, media);
    }

    static readonly Dictionary<string, Pet> Loaded = [];

    /// <summary>A pet that ships with the app, from the file in pets/ that both apps bundle: one entry of a collection's <c>pets</c>.</summary>
    public static Pet BuiltIn(string id)
    {
        if (Loaded.TryGetValue(id, out var known)) return known;
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("QNotch.Pets." + id + ".json") ?? throw new ArgumentException($"No built-in pet '{id}'");
        using var json = JsonDocument.Parse(source);
        return Loaded[id] = Read(json.RootElement, id);
    }

    // ---------- pixels ----------

    bool? _ready;

    /// <summary>Decodes every picture, once. False: this pet cannot show.</summary>
    public bool Prepare() => Prepare(out _);

    /// <param name="at">The first problem, as a place in the pet, for authors' tools only.</param>
    internal bool Prepare(out string? at)
    {
        at = null;
        if (_ready is { } known) return known;
        at = PackReader.Damaged(Pictures);
        _ready = at is null;
        if (at is not null) Release();
        return at is null;
    }

    /// <summary>Another pet shows: the decoded pictures go. They come back from the file's bytes when they are needed.</summary>
    public void Release()
    {
        foreach (var p in Pictures.Values) p.Release();
    }
}
