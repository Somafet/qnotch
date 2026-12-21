using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// The parts of the picture theme that shows (spec/picture-themes.md, Parts): which picture each has now. One for all displays; a <see cref="PartsLayer"/> per
/// pill draws them. What the pointer and following show is for the panel only. A sequence has a timer that ends with it.
/// Visible time and progress indicators share their next deadlines across displays.
/// </summary>
internal sealed partial class ThemeParts
{
    /// <summary>The longest pause between two clicks in a row.</summary>
    internal const int ClickRowMs = 500;

    readonly PillStates _states;
    Move?[] _moves = [];
    bool[,]?[] _shapes = [];
    string?[] _pointer = [], _follow = [];
    (int Count, long At)[] _clicks = [];

    public ThemeParts(PillStates states, Moments? moments = null)
    {
        _states = states;
        Moments = moments ?? new();
        states.Began += Begin;
        Moments.Happened += Play;
    }

    public PictureTheme? Theme { get; private set; }
    public IReadOnlyList<ThemePart> Parts => Theme?.Parts ?? [];
    /// <summary>What the modules raise for the parts' sequences.</summary>
    public Moments Moments { get; }
    /// <summary>How far the parts reach out of the pill: past its left and right end, and below it.</summary>
    public (double Left, double Right, double Below) Hang { get; private set; }
    /// <summary>A part has something for the pointer in the panel: its pictures or its events.</summary>
    public bool WatchesPointer { get; private set; }
    /// <summary>The clock for clicks in a row (checks set their own).</summary>
    internal Func<long> Now { get; set; } = () => Environment.TickCount64;

    /// <summary>There are other parts now.</summary>
    public event Action? Changed;
    /// <summary>This part has another picture. The second value is false for a step of a sequence.</summary>
    public event Action<int, bool>? Repainted;

    /// <summary>Where any of a part's pictures has a visible pixel, per DIP of the part: its place in the panel is the same in every state, and so is where it takes the pointer.</summary>
    public bool[,] Shape(int part)
    {
        if (_shapes[part] is { } known) return known;
        var p = Parts[part];
        var shape = new bool[p.Width, p.Height];
        foreach (var name in p.AllPictures)
        {
            BitmapSource picture = Theme!.Pictures[name].Image;
            int w = picture.PixelWidth, h = picture.PixelHeight, across = Math.Max(w, p.Width), down = Math.Max(h, p.Height);
            var pixels = new byte[w * h * 4];
            picture.CopyPixels(pixels, w * 4, 0);
            // A DIP can have several pixels, and a pixel can be several DIPs.
            for (var y = 0; y < down; y++)
                for (var x = 0; x < across; x++)
                    if (pixels[((long)y * h / down * w + (long)x * w / across) * 4 + 3] != 0) shape[(long)x * p.Width / across, (long)y * p.Height / down] = true;
        }
        return _shapes[part] = shape;
    }

    /// <summary>The picture of a part now, if it has one. <paramref name="panel"/>: drawn by the window with the panel, where the pointer and following count.</summary>
    public ImageSource? Picture(int part, bool panel = true) => _media?[part]?.Image ?? BasePicture(part, panel);

    ImageSource? BasePicture(int part, bool panel) => Name(part, panel) is { } name ? Theme!.Pictures[name].Image : null;

    string? Name(int part, bool panel)
    {
        if ((_moves[part]?.Picture ?? (panel ? _follow[part] ?? _pointer[part] : null)) is { } name) return name;
        return Parts[part].PictureOf(_states.State, _hour);
    }

    public void Wear(PictureTheme? theme)
    {
        if (ReferenceEquals(theme, Theme)) return;
        foreach (var m in _moves) m?.Stop();
        StopValues();
        Theme = theme;
        _moves = new Move?[Parts.Count];
        _shapes = new bool[,]?[Parts.Count];
        (_pointer, _follow, _clicks) = (new string?[Parts.Count], new string?[Parts.Count], new (int, long)[Parts.Count]);
        Hang = (Parts.Where(p => !p.FromEnd).Select(p => (double)-p.X).Append(0).Max(), Parts.Where(p => p.FromEnd).Select(p => (double)p.X + p.Width).Append(0).Max(),
            Parts.Select(p => p.Y + p.Height - NotchWindow.PillH).Append(0).Max());
        WatchesPointer = Parts.Any(p => p.Panel is not null && (p.Pointer.Count > 0 || p.TakesPointer));
        Moments.Want(Parts.SelectMany(p => p.Moves.Keys).Where(PictureTheme.Events.Contains).ToHashSet());
        FollowValues();
        Changed?.Invoke();
    }

    void Begin(bool began, bool song)
    {
        for (var i = 0; i < Parts.Count; i++)
        {
            var moves = Parts[i].Moves;
            var steps = !Motion.Enabled ? null : song && moves.TryGetValue(PictureTheme.Song, out var s) ? s : began && moves.TryGetValue(_states.State, out var own) ? own : null;
            if (!began && steps is null) continue;
            Start(i, steps);
        }
    }

    /// <summary>Plays an event's sequence on every part that has one (spec/picture-themes.md, Events).</summary>
    public void Play(string evt)
    {
        for (var i = 0; i < Parts.Count; i++) Play(i, evt);
    }

    /// <summary>Plays an event's sequence on one part, if it has one. A sequence ends the one that plays; <c>pointer-move</c> waits for none to play.</summary>
    public void Play(int part, string evt)
    {
        if (!Motion.Enabled || !Parts[part].Moves.TryGetValue(evt, out var steps) || evt == "pointer-move" && _moves[part] is not null) return;
        Start(part, steps);
    }

    /// <summary>A click on the part in the panel: the first one, or the next in a row, which plays the sequence of the most clicks it has up to that.</summary>
    public void Click(int part)
    {
        var now = Now();
        var (count, at) = _clicks[part];
        count = count > 0 && now - at <= ClickRowMs ? Math.Min(count + 1, 5) : 1;
        _clicks[part] = (count, now);
        for (var n = count; n >= 1; n--)
        {
            var evt = n == 1 ? "click" : $"click-{n}";
            if (Parts[part].Moves.ContainsKey(evt)) { Play(part, evt); return; }
        }
    }

    /// <summary>The pointer's picture of a part in the panel (a key of its <c>pointer</c>), or none.</summary>
    public void SetPointer(int part, string? key) => Set(_pointer, part, key is null ? null : Parts[part].Pointer.GetValueOrDefault(key));

    /// <summary>The part follows a slider or a card (a key of its <c>follow</c>), or nothing.</summary>
    public void SetFollow(int part, string? key) => Set(_follow, part, key is null ? null : Parts[part].Follow.GetValueOrDefault(key));

    void Set(string?[] names, int part, string? name)
    {
        if (names[part] == name) return;
        names[part] = name;
        if (_moves[part] is null) Repainted?.Invoke(part, true);
    }

    void Start(int part, IReadOnlyList<MoveStep>? steps)
    {
        _moves[part]?.Stop();
        _moves[part] = null;
        if (steps is not null) _moves[part] = new Move(steps, over => { if (over) _moves[part] = null; Repaint(part, over); });
        Repaint(part, steps is null);
    }

    void Repaint(int part, bool settled)
    {
        if (_media?[part] is { } media) media.Base.ImageSource = BasePicture(part, true);
        Repainted?.Invoke(part, settled);
    }

    /// <summary>The listed direction nearest to the pointer's, seen from the part's middle: by angle, then the one closer to horizontal, then the
    /// first in <see cref="PictureTheme.PointerKeys"/> (spec/picture-themes.md, Pointer). Null when the part lists none.</summary>
    internal static string? Direction(IReadOnlyDictionary<string, string> pointer, Vector toPointer)
    {
        var angle = Math.Atan2(-toPointer.Y, toPointer.X) * 180 / Math.PI; // up the screen is positive
        string? best = null;
        double bestOff = double.MaxValue, bestTilt = double.MaxValue;
        foreach (var key in PictureTheme.PointerKeys)
        {
            if (!pointer.ContainsKey(key) || !Angles.TryGetValue(key, out var a)) continue;
            var off = Math.Abs(((angle - a) % 360 + 540) % 360 - 180);
            var tilt = Math.Min(a % 180, 180 - a % 180);
            if (off < bestOff - 1e-6 || Math.Abs(off - bestOff) <= 1e-6 && tilt < bestTilt) (best, bestOff, bestTilt) = (key, off, tilt);
        }
        return best;
    }

    static readonly Dictionary<string, double> Angles = new()
    {
        ["right"] = 0, ["above-right"] = 45, ["above"] = 90, ["above-left"] = 135, ["left"] = 180, ["below-left"] = 225, ["below"] = 270, ["below-right"] = 315,
    };

    /// <summary>A sequence is being played (for checks).</summary>
    internal bool IsMoving => _moves.Any(m => m is not null);

    /// <summary>Plays steps one after the other. Its timer lives as long as it does.</summary>
    sealed class Move
    {
        readonly IReadOnlyList<MoveStep> _steps;
        readonly Action<bool> _stepped;
        readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
        int _at;

        public Move(IReadOnlyList<MoveStep> steps, Action<bool> stepped)
        {
            (_steps, _stepped) = (steps, stepped);
            _timer.Tick += (_, _) => Next();
            _timer.Interval = TimeSpan.FromMilliseconds(steps[0].Ms);
            _timer.Start();
        }

        public string Picture => _steps[_at].Picture;

        void Next()
        {
            if (_at + 1 == _steps.Count) { _timer.Stop(); _stepped(true); return; }
            _timer.Interval = TimeSpan.FromMilliseconds(_steps[++_at].Ms);
            _stepped(false);
        }

        public void Stop() => _timer.Stop();
    }
}
