using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// The parts of the picture theme that shows (spec/picture-themes.md, Parts): which picture each has now. One for all displays; a <see cref="PartsLayer"/> per
/// pill draws them. A move has a timer that ends with it, and nothing else here runs by itself.
/// </summary>
internal sealed class ThemeParts
{
    readonly PillStates _states;
    Move?[] _moves = [];
    bool[,]?[] _shapes = [];

    public ThemeParts(PillStates states)
    {
        _states = states;
        states.Began += Begin;
    }

    public PictureTheme? Theme { get; private set; }
    public IReadOnlyList<ThemePart> Parts => Theme?.Parts ?? [];
    /// <summary>How far the parts reach out of the pill: past its left and right end, and below it.</summary>
    public (double Left, double Right, double Below) Hang { get; private set; }

    /// <summary>There are other parts now.</summary>
    public event Action? Changed;
    /// <summary>This part has another picture. The second value is false for a step of a move.</summary>
    public event Action<int, bool>? Repainted;

    /// <summary>Where any of a part's pictures has a visible pixel, per DIP of the part: its place in the panel is the same in every state.</summary>
    public bool[,] Shape(int part)
    {
        if (_shapes[part] is { } known) return known;
        var p = Parts[part];
        var shape = new bool[p.Width, p.Height];
        foreach (var name in p.Pictures.Values.Concat(p.Moves.Values.SelectMany(m => m.Select(s => s.Picture))).Distinct())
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

    /// <summary>The picture of a part now, if it has one.</summary>
    public ImageSource? Picture(int part) => Name(part) is { } name ? Theme!.Pictures[name].Image : null;
    string? Name(int part) => _moves[part]?.Picture ?? Parts[part].PictureOf(_states.State);

    public void Wear(PictureTheme? theme)
    {
        if (ReferenceEquals(theme, Theme)) return;
        foreach (var m in _moves) m?.Stop();
        Theme = theme;
        _moves = new Move?[Parts.Count];
        _shapes = new bool[,]?[Parts.Count];
        Hang = (Parts.Where(p => !p.FromEnd).Select(p => (double)-p.X).Append(0).Max(), Parts.Where(p => p.FromEnd).Select(p => (double)p.X + p.Width).Append(0).Max(),
            Parts.Select(p => p.Y + p.Height - NotchWindow.PillH).Append(0).Max());
        Changed?.Invoke();
    }

    void Begin(bool began, bool song)
    {
        for (var i = 0; i < Parts.Count; i++)
        {
            var moves = Parts[i].Moves;
            var steps = !Motion.Enabled ? null : song && moves.TryGetValue(PictureTheme.Song, out var s) ? s : began && moves.TryGetValue(_states.State, out var own) ? own : null;
            if (!began && steps is null) continue;
            _moves[i]?.Stop();
            _moves[i] = null;
            var part = i;
            if (steps is not null) _moves[i] = new Move(steps, over => { if (over) _moves[part] = null; Repainted?.Invoke(part, over); });
            Repainted?.Invoke(i, steps is null);
        }
    }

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
