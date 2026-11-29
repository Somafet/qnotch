using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Core.Updates;

internal sealed partial class UpdateState : ObservableObject
{
    public required string CurrentVersion { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(CanUpdate), nameof(AvailableText))]
    string _availableVersion = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanUpdate))]
    bool _isBusy;

    [ObservableProperty] string _status = L.T("updates.automatic-checks-are-off-you-can");
    [ObservableProperty] int _downloadPercent;
    [ObservableProperty] bool _isDownloading;
    [ObservableProperty] bool _needsPreferenceChoice;

    public bool HasUpdate => AvailableVersion.Length > 0;
    public bool CanCheck => !IsBusy;
    public bool CanUpdate => HasUpdate && !IsBusy;
    public string AvailableText => QNotch.Core.L.T("updates.qnotch-is-available", AvailableVersion);
}
