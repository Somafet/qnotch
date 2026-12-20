using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Theme.Liquid;

/// <summary>How liquid glass is doing, for its line in Settings: <c>on</c>, <c>starting</c>, or why it does not show
/// (spec/themes.md, Liquid Glass (Windows)). UI thread only.</summary>
internal sealed partial class LiquidStatus : ObservableObject
{
    public static LiquidStatus Current { get; } = new();
    [ObservableProperty] string _state = "off";

    /// <summary>It is wanted but cannot show on this PC now, so Frost stands in and Settings says why. Not while it starts, hides or makes room for a game.</summary>
    public bool IsFallback => State is "transparency" or "contrast" or "border" or "failed" or "exclusion" or "os";
}
