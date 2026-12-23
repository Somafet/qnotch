using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// The pet that shows (spec/pets.md): which picture it has now. One for all displays; a <see cref="PetLayer"/> per pill draws it. What the
/// pointer and following show is for the panel only. A sequence has a timer that ends with it, and a pet of the hours one to the next hour.
/// Without a pet nothing here does anything.
/// </summary>
internal sealed class PetState
{
    /// <summary>The longest pause between two clicks in a row.</summary>
    internal const int ClickRowMs = 500;

    readonly PillStates _states;
    readonly Dictionary<string, BitmapSource> _outlines = [];
    Color _ink;
    Move? _move;
    bool[,]? _shape;
    string? _pointer, _follow;
    (int Count, long At) _clicks;
    RecordPlayer? _player;
    DispatcherTimer? _hourChange;
    int _hour, _visibleLayers;

    public PetState(PillStates states, Moments? moments = null)
    {
        _states = states;
        Moments = moments ?? new();
        states.Began += Begin;
        Moments.Happened += Play;
    }

    public Pet? Pet { get; private set; }
    /// <summary>What the modules raise for the pet's sequences.</summary>
    public Moments Moments { get; }
    /// <summary>How far it hangs out below the pill, with its outline.</summary>
    public double Below => Pet is { } pet && pet.Height > NotchWindow.PillH ? pet.Height - NotchWindow.PillH + 1 : 0;
    /// <summary>It has something for the pointer in the panel: its pictures or its events.</summary>
    public bool WatchesPointer => Pet is { } pet && (pet.Pointer.Count > 0 || pet.TakesPointer);
    /// <summary>The clock for clicks in a row and for a song (checks set their own).</summary>
    internal Func<long> Now { get; set; } = () => Environment.TickCount64;
    internal Func<DateTime> LocalTime { get; set; } = () => DateTime.Now;

    /// <summary>There is another pet now, or none.</summary>
    public event Action? Changed;
    /// <summary>It has another picture. False for a step of a sequence.</summary>
    public event Action<bool>? Repainted;

    public void Wear(Pet? pet)
    {
        if (ReferenceEquals(pet, Pet)) return;
        _move?.Stop();
        _hourChange?.Stop();
        _player?.Dispose();
        (_move, _hourChange, _player, _shape, _pointer, _follow, _clicks) = (null, null, null, null, null, null, default);
        _outlines.Clear();
        Pet = pet;
        Moments.Want(pet?.Moves.Keys.Where(Pet.Events.Contains).ToHashSet() ?? []);
        if (pet?.Hours is not null)
        {
            _hourChange = new DispatcherTimer(DispatcherPriority.Background);
            _hourChange.Tick += (_, _) => RefreshHour();
            _hour = -1;
            RefreshHour();
        }
        if (pet?.Media is { } media)
            _player = new(_states, media, pet.Width, pet.Height, pet.Pictures[Name(true)!].Image, pet.Pictures[media.Arm].Image, () => Now()) { Running = _visibleLayers > 0 };
        Changed?.Invoke();
    }

    // ---------- which picture ----------

    string? Name(bool panel) => _move?.Picture ?? (panel ? _follow ?? _pointer : null) ?? Pet?.PictureOf(_states.State, _hour);

    /// <summary>The picture now, if there is one. <paramref name="panel"/>: drawn by the window with the panel, where the pointer and following count.</summary>
    public ImageSource? Picture(bool panel = true) => _player is not null ? _player.Image : Name(panel) is { } name ? Pet!.Pictures[name].Image : null;

    /// <summary>A line 1 wide around the picture's visible pixels, 1 larger than the box on every side (spec/pets.md, Outline). Made once per picture and color.</summary>
    public BitmapSource? Outline(Color ink, bool panel = true)
    {
        if (Name(panel) is not { } name) return null;
        if (_ink != ink) { _ink = ink; _outlines.Clear(); }
        return _outlines.TryGetValue(name, out var known) ? known : _outlines[name] = Around(Pet!.Pictures[name].Image, Pet.Width, Pet.Height, ink);
    }

    /// <summary>What a line at 25% looks like around a picture that is drawn in a box of this size, two pixels per unit.</summary>
    static BitmapSource Around(BitmapSource picture, int width, int height, Color ink)
    {
        const int Per = 2, R = Per;
        int w = picture.PixelWidth, h = picture.PixelHeight, across = width * Per, down = height * Per, pw = across + 2 * R, ph = down + 2 * R;
        var pixels = new byte[w * h * 4];
        picture.CopyPixels(pixels, w * 4, 0);
        var alpha = new byte[pw * ph];
        for (var y = 0; y < down; y++)
            for (var x = 0; x < across; x++)
            {
                int x0 = (int)((long)x * w / across), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / across)), y0 = (int)((long)y * h / down), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / down));
                long sum = 0;
                for (var sy = y0; sy < y1; sy++)
                    for (var sx = x0; sx < x1; sx++) sum += pixels[((long)sy * w + sx) * 4 + 3];
                alpha[(y + R) * pw + x + R] = (byte)(sum / ((x1 - x0) * (y1 - y0)));
            }
        var line = new byte[pw * ph * 4];
        for (var y = 0; y < ph; y++)
            for (var x = 0; x < pw; x++)
            {
                byte most = 0;
                for (var dy = -R; dy <= R; dy++)
                    for (var dx = -R; dx <= R; dx++)
                        if (dx * dx + dy * dy <= R * R && x + dx is var nx && y + dy is var ny && nx >= 0 && ny >= 0 && nx < pw && ny < ph) most = Math.Max(most, alpha[ny * pw + nx]);
                // Only outside: a see-through pixel of the picture keeps its color.
                var a = most / 255.0 * (255 - alpha[y * pw + x]) / 255 * 0.25;
                var i = (y * pw + x) * 4;
                (line[i], line[i + 1], line[i + 2], line[i + 3]) = ((byte)(ink.B * a), (byte)(ink.G * a), (byte)(ink.R * a), (byte)(255 * a));
            }
        var image = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, line, pw * 4);
        image.Freeze();
        return image;
    }

    /// <summary>Where any of its pictures has a visible pixel, per unit of the box: it takes the pointer on the same shape in every pose.</summary>
    public bool[,] Shape()
    {
        if (_shape is { } known) return known;
        var pet = Pet!;
        var shape = new bool[pet.Width, pet.Height];
        foreach (var name in pet.AllPictures)
        {
            BitmapSource picture = pet.Pictures[name].Image;
            int w = picture.PixelWidth, h = picture.PixelHeight, across = Math.Max(w, pet.Width), down = Math.Max(h, pet.Height);
            var pixels = new byte[w * h * 4];
            picture.CopyPixels(pixels, w * 4, 0);
            // A unit can have several pixels, and a pixel can be several units.
            for (var y = 0; y < down; y++)
                for (var x = 0; x < across; x++)
                    if (pixels[((long)y * h / down * w + (long)x * w / across) * 4 + 3] != 0) shape[(long)x * pet.Width / across, (long)y * pet.Height / down] = true;
        }
        return _shape = shape;
    }

    // ---------- sequences ----------

    void Begin(bool began, bool song)
    {
        if (Pet is not { } pet) return;
        var steps = !Motion.Enabled ? null : song && pet.Moves.TryGetValue(Pet.Song, out var s) ? s : began && pet.Moves.TryGetValue(_states.State, out var own) ? own : null;
        if (began || steps is not null) Start(steps);
    }

    /// <summary>Plays an event's sequence, if it has one (spec/pets.md, Events). A sequence ends the one that plays; <c>pointer-move</c> waits for none to play.</summary>
    public void Play(string evt)
    {
        if (!Motion.Enabled || Pet is null || !Pet.Moves.TryGetValue(evt, out var steps) || evt == "pointer-move" && _move is not null) return;
        Start(steps);
    }

    /// <summary>A click on it in the panel: the first one, or the next in a row, which plays the sequence of the most clicks it has up to that.</summary>
    public void Click()
    {
        var now = Now();
        var count = _clicks.Count > 0 && now - _clicks.At <= ClickRowMs ? Math.Min(_clicks.Count + 1, 5) : 1;
        _clicks = (count, now);
        for (var n = count; n >= 1; n--)
        {
            var evt = n == 1 ? "click" : $"click-{n}";
            if (Pet!.Moves.ContainsKey(evt)) { Play(evt); return; }
        }
    }

    /// <summary>The pointer's picture in the panel (a key of its <c>pointer</c>), or none.</summary>
    public void SetPointer(string? key) => Set(ref _pointer, key is null ? null : Pet?.Pointer.GetValueOrDefault(key));

    /// <summary>It follows a slider or a card (a key of its <c>follow</c>), or nothing.</summary>
    public void SetFollow(string? key) => Set(ref _follow, key is null ? null : Pet?.Follow.GetValueOrDefault(key));

    void Set(ref string? now, string? name)
    {
        if (now == name) return;
        now = name;
        if (_move is null) Repaint(true);
    }

    void Start(IReadOnlyList<MoveStep>? steps)
    {
        _move?.Stop();
        _move = steps is null ? null : new Move(steps, over => { if (over) _move = null; Repaint(over); });
        Repaint(steps is null);
    }

    void Repaint(bool settled)
    {
        if (_player is not null) _player.Picture = Pet!.Pictures[Name(true)!].Image;
        Repainted?.Invoke(settled);
    }

    // ---------- the hour, and what is out of sight ----------

    /// <summary>A pill shows it, or no longer. While none does, neither the hour nor a song is waited for.</summary>
    internal void LayerVisibilityChanged(bool visible)
    {
        _visibleLayers += visible ? 1 : -1;
        if (_visibleLayers == 0) _hourChange?.Stop();
        else if (_visibleLayers == 1 && visible) RefreshHour();
        if (_player is not null) _player.Running = _visibleLayers > 0;
    }

    /// <summary>Rechecks local time after sleep and clock changes as well as on the hour.</summary>
    internal void RefreshHour()
    {
        if (_hourChange is null) return;
        var now = LocalTime();
        var old = _hour;
        _hour = now.Hour;
        _hourChange.Stop();
        _hourChange.Interval = now.Date.AddHours(_hour + 1) - now + TimeSpan.FromMilliseconds(10);
        if (_visibleLayers > 0) _hourChange.Start();
        if (old < 0 || Pet!.PictureOf(_states.State, old) == Pet.PictureOf(_states.State, _hour) || _move is not null) return;
        Repaint(true);
    }

    // ---------- for checks ----------

    internal bool IsMoving => _move is not null;
    internal bool WaitingForHour => _hourChange is { IsEnabled: true };
    internal RecordPlayer? Player => _player;

    /// <summary>The listed direction nearest to the pointer's, seen from the pet's middle: by angle, then the one closer to horizontal, then the
    /// first in <see cref="Pet.PointerKeys"/> (spec/pets.md, Pointer). Null when it lists none.</summary>
    internal static string? Direction(IReadOnlyDictionary<string, string> pointer, Vector toPointer)
    {
        var angle = Math.Atan2(-toPointer.Y, toPointer.X) * 180 / Math.PI; // up the screen is positive
        string? best = null;
        double bestOff = double.MaxValue, bestTilt = double.MaxValue;
        foreach (var key in Pet.PointerKeys)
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
