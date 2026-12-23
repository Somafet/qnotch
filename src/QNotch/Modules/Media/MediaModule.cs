using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Media;

/// <summary>
/// Now playing from Windows media sessions. The provider (thread pool, event driven) posts typed events; this class applies them
/// to <see cref="MediaState"/> on the UI thread and interpolates the progress locally at 1 Hz only while the panel shows Home or
/// Media. While collapsed there is no module timer. A theme can use the same timeline for its progress indicator.
/// </summary>
public sealed class MediaModule : INotchModule, ICadenceAware
{
    ModuleContext _ctx = null!;
    readonly MediaState _m;
    MediaProvider _provider = null!;
    DispatcherTimer _ticker = null!;
    bool _fast, _canSeekCap;
    double _rate = 1;

    readonly Action<ImageSource?> _show;

    public MediaModule()
    {
        _m = new MediaState(this);
        _show = ShowArtwork;
    }

    public void Initialize(ModuleContext ctx)
    {
        _ctx = ctx;
        _provider = new MediaProvider(ctx.Bus);
        _ticker = new DispatcherTimer(DispatcherPriority.Background, ctx.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) => RefreshProgress();

        ctx.Tabs.Register(new TabDescriptor("media", L.T("media.name"), Glyphs.Music, 10, () => new MediaTab(_m, ctx.Shell), () => !_m.HasSession));
        ctx.Cards.Register(new CardDescriptor("media", L.T("media.now-playing"), 20, () => new MediaCard(_m, ctx.Shell), DefaultSize: CardSize.Medium));
        ctx.Segments.Register(new SegmentDescriptor("media.pill", SegmentSlot.PillLeft, 10, () => MediaSegments.Pill(_m)));
        ctx.Segments.Register(new SegmentDescriptor("media.glance", SegmentSlot.Glance, 10, () => MediaSegments.Glance(_m)));
        ctx.Segments.Register(new SegmentDescriptor("media.game", SegmentSlot.GameBar, 10, () => MediaSegments.Game(_m),
            L.T("media.now-playing"), L.T("media.title-and-artist-only-while-something")));

        ctx.Bus.Subscribe<MediaUnavailable>(_ => { Clear(); _m.IsAvailable = false; _m.IsReady = true; });
        ctx.Bus.Subscribe<MediaSessions>(Apply);
        ctx.Bus.Subscribe<MediaProps>(Apply);
        ctx.Bus.Subscribe<MediaPlayback>(Apply);
        ctx.Bus.Subscribe<MediaTimeline>(Apply);

        _m.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MediaState.HasSession) or nameof(MediaState.IsPlaying) or nameof(MediaState.HasTimeline)) UpdateTicker();
            if (e.PropertyName is nameof(MediaState.HasSession) or nameof(MediaState.IsPlaying) or nameof(MediaState.Title) or nameof(MediaState.Artist) or nameof(MediaState.AppName)) SetStates();
            if (e.PropertyName is nameof(MediaState.HasSession) or nameof(MediaState.IsPlaying) or nameof(MediaState.Artwork)) RefreshProgress();
            if (e.PropertyName is nameof(MediaState.IsPlaying)) FollowProgress();
        };
        // A pet that plays the song needs its position with the panel closed too.
        void FollowProgress() => _provider.SetPill(_m.IsPlaying && _playing.Watched);
        _playing.WatchedChanged += FollowProgress;
        ctx.States.Register(_playing);
        ctx.States.Register(_paused);
        ctx.Shell.TabChanged += _ => UpdateTicker();

        if (ctx.Settings.ReadOnly) { SeedDemo(); return; } // snapshot run: demo track, never touch the OS media sessions
        _provider.Start();
    }

    readonly PillValue<PillPlayback> _playing = new("playing", "media.pill", Glyphs.Music);
    readonly PillState _paused = new("paused", "media.pill", Glyphs.Pause);
    (string Title, string Artist) _song;

    void SetStates()
    {
        var text = _m.Title.Length > 0 ? _m.Title : _m.AppName;
        var playing = _m.HasSession && _m.IsPlaying;
        _playing.Set(playing, text);
        _paused.Set(_m.HasSession && !playing, text);
        if (!playing || _m.Title.Length == 0 || _song == (_m.Title, _m.Artist)) return;
        _song = (_m.Title, _m.Artist);
        _playing.Renew();
    }

    void SetArtwork()
    {
        var playing = _m.HasSession && _m.IsPlaying;
        var rate = playing && _m.HasTimeline && _m.Duration > TimeSpan.Zero ? _rate / _m.Duration.TotalSeconds : 0;
        _playing.SetValue(_m.HasSession ? new(_m.Artwork, playing, _m.Progress, rate, rate > 0 ? Environment.TickCount64 : 0, _show) : default);
    }

    void ShowArtwork(ImageSource? picture) => _m.ThemedArtwork = picture;

    void SeedDemo()
    {
        _m.IsAvailable = _m.IsReady = _m.HasTimeline = true;
        _m.Title = "Midnight City";
        _m.Artist = "M83";
        _m.IsPlaying = true;
        _m.Position = TimeSpan.FromSeconds(72);
        _m.Duration = TimeSpan.FromSeconds(243);
        _m.LastTimelineUpdate = DateTimeOffset.Now;
        _rate = 0; // frozen at 1:12 so snapshots are stable
        _m.AppName = "Spotify";
        _m.Sessions.Add(new("spotify", "Spotify", "Spotify"));
        _m.Sessions.Add(new("ytm", "YouTube Music", "YouTube Music"));
        _m.Sessions.Add(new("chrome", "Chrome", "Chrome"));
        _m.SelectedSessionId = "spotify";
        _m.HasSession = true;
        RefreshProgress();
    }

    public void SetCadence(Cadence cadence)
    {
        _fast = cadence == Cadence.Fast;
        _provider.SetFast(_fast);
        if (_fast) RefreshProgress(); // interpolates from the last known timeline, so the first frame is already right
        UpdateTicker();
    }

    // ---------- transport commands, called by MediaState (UI thread) ----------

    public void PlayPause() { QNotch.Core.Analytics.Track("media", "play_pause", "ui");  SetPlaying(!_m.IsPlaying); _provider.PlayPause(); } // optimistic, corrected by the next playback event
    public void Next() { QNotch.Core.Analytics.Track("media", "next", "ui");  _provider.Next(); }
    public void Previous() { QNotch.Core.Analytics.Track("media", "previous", "ui");  _provider.Previous(); }
    public void SelectSession(string sessionId) { QNotch.Core.Analytics.Track("media", "select_session", "ui");  _provider.Select(sessionId); }

    public void Seek(TimeSpan position)
    { QNotch.Core.Analytics.Track("media", "seek", "ui");
        _m.Position = position;
        _m.LastTimelineUpdate = DateTimeOffset.Now;
        RefreshProgress();
        _provider.Seek(position);
    }

    // ---------- apply events (UI thread) ----------

    void Apply(MediaSessions e)
    {
        _m.IsAvailable = true;
        _m.IsReady = true;
        SyncSessions(e.List);
        _m.SelectedSessionId = e.SelectedId;
        if (e.SelectedId is null) Clear();
        _m.HasSession = e.SelectedId is not null;
    }

    void Apply(MediaProps e)
    {
        _m.Title = e.Title;
        _m.Artist = e.Artist;
        _m.Album = e.Album;
        _m.AppName = e.App;
        _m.Artwork = e.Artwork;
    }

    void Apply(MediaPlayback e)
    {
        SetPlaying(e.Playing);
        _m.CanPlayPause = e.CanPlayPause;
        _m.CanNext = e.CanNext;
        _m.CanPrevious = e.CanPrevious;
        _canSeekCap = e.CanSeek;
        _rate = e.Rate > 0 ? e.Rate : 1;
        _m.CanSeek = _canSeekCap && _m.HasTimeline;
        RefreshProgress();
    }

    void Apply(MediaTimeline e)
    {
        _m.Position = e.Position;
        _m.Duration = e.Duration;
        _m.LastTimelineUpdate = e.Updated;
        _m.HasTimeline = e.Duration > TimeSpan.Zero;
        _m.CanSeek = _canSeekCap && _m.HasTimeline;
        RefreshProgress();
    }

    /// <summary>Back to the empty defaults so a closed player does not keep its artwork alive.</summary>
    void Clear()
    {
        _m.HasSession = false;
        _m.IsPlaying = false;
        _m.Title = _m.Artist = _m.Album = _m.AppName = "";
        _m.Artwork = null;
        _m.Position = _m.Duration = TimeSpan.Zero;
        _m.HasTimeline = _m.CanSeek = false;
        _canSeekCap = false;
        _m.SelectedSessionId = null;
        RefreshProgress();
    }

    void SyncSessions(IReadOnlyList<MediaSessionInfo> list)
    {
        var col = _m.Sessions;
        for (var i = 0; i < list.Count; i++)
        {
            if (i >= col.Count) col.Add(list[i]);
            else if (col[i] != list[i]) col[i] = list[i];
        }
        while (col.Count > list.Count) col.RemoveAt(col.Count - 1);
    }

    // ---------- local progress ----------

    /// <summary>The position now: the last reported one and the time since then, while it plays.</summary>
    TimeSpan PositionNow()
    {
        var pos = _m.Position;
        if (_m.IsPlaying)
        {
            var dt = DateTimeOffset.Now - _m.LastTimelineUpdate;
            if (dt > TimeSpan.Zero) pos += dt * _rate;
        }
        return pos > _m.Duration ? _m.Duration : pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
    }

    /// <summary>Playing and pausing go on from the position that shows. The player reports its own a moment later, or not at all.</summary>
    void SetPlaying(bool playing)
    {
        if (playing == _m.IsPlaying) return;
        if (_m.HasTimeline) (_m.Position, _m.LastTimelineUpdate) = (PositionNow(), DateTimeOffset.Now);
        _m.IsPlaying = playing;
    }

    void RefreshProgress()
    {
        if (!_m.HasSession || !_m.HasTimeline)
        {
            _m.Progress = 0;
            SetArtwork();
            _m.ElapsedText = _m.DurationText = "0:00";
            return;
        }
        TimeSpan pos = PositionNow(), dur = _m.Duration;
        _m.Progress = pos / dur;
        SetArtwork();
        _m.ElapsedText = Fmt(pos);
        _m.DurationText = Fmt(dur);
    }

    void UpdateTicker()
    {
        var want = _fast && _m.HasSession && _m.IsPlaying && _m.HasTimeline && _ctx.Shell.ActiveTab is "home" or "media";
        if (want == _ticker.IsEnabled) return;
        if (want) { RefreshProgress(); _ticker.Start(); }
        else _ticker.Stop();
    }

    static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}
