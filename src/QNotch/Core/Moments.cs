namespace QNotch.Core;

/// <summary>
/// What happened in a module that a picture theme can play a sequence for (spec/picture-themes.md, Events): <c>charger-in</c>,
/// <c>agent-done</c>, <c>muted</c> and the rest. Modules raise them on the UI thread from what they already notice. Only the moments
/// the theme that shows has a sequence for go anywhere, so without one nothing here costs anything.
/// </summary>
public sealed class Moments
{
    IReadOnlySet<string> _wanted = new HashSet<string>();

    /// <summary>A moment the theme that shows has a sequence for.</summary>
    public event Action<string>? Happened;
    /// <summary>Another theme shows, which wants other moments.</summary>
    public event Action? WantedChanged;

    /// <summary>Whether the theme that shows has a sequence for this moment. A module may start watching something earlier for it.</summary>
    public bool Wants(string id) => _wanted.Contains(id);

    public void Raise(string id)
    {
        if (_wanted.Contains(id)) Happened?.Invoke(id);
    }

    internal IReadOnlySet<string> Wanted => _wanted;

    internal void Want(IReadOnlySet<string> ids)
    {
        if (_wanted.SetEquals(ids)) return;
        _wanted = ids;
        WantedChanged?.Invoke();
    }
}
