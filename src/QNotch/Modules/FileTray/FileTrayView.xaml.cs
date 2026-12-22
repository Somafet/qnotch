using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using QNotch.Core;
using QNotch.Shell;
using QNotch.Theme;

namespace QNotch.Modules.FileTray;

public partial class FileTrayView : UserControl
{
    readonly FileTrayService _svc;
    readonly FileTrayState _state;
    readonly IShell _shell;
    readonly PhoneShareService _share;
    IDisposable? _menuHold;
    Point? _dragStart;
    Window? _window;

    public FileTrayView(FileTrayService svc, FileTrayState state, IShell shell, PhoneShareService share)
    {
        _svc = svc;
        _state = state;
        _shell = shell;
        _share = share;
        DataContext = state;
        InitializeComponent();
        TransferHost.Child = ShareControls.Strip(svc.Context.Transfer);
        // The sharing view is built the first time it opens, keeping the tab factory cheap.
        if (state.Share.IsOpen) EnsureShareView();
        else state.Share.PropertyChanged += OnShareChanged;
        // Ctrl+V reaches the window only while the panel has the keyboard (an explicit summon); the tray never takes it.
        Loaded += (_, _) => { _window = Window.GetWindow(this); if (_window is not null) _window.PreviewKeyDown += OnWindowKey; };
        Unloaded += (_, _) => { if (_window is not null) _window.PreviewKeyDown -= OnWindowKey; _window = null; };
    }

    void OnShareChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PhoneShareState.IsOpen) || !_state.Share.IsOpen) return;
        _state.Share.PropertyChanged -= OnShareChanged;
        EnsureShareView();
    }

    void EnsureShareView() => ShareHost.Child ??= new PhoneShareView(_share, _state.Share);

    void OnShare(object sender, RoutedEventArgs e) { QNotch.Core.Analytics.Track("files", "share_open", "ui");  _share.Open(); }
    void OnShareBack(object sender, RoutedEventArgs e) { QNotch.Core.Analytics.Track("files", "share_close", "ui");  _share.Close(); }
    void OnShareStop(object sender, RoutedEventArgs e) { QNotch.Core.Analytics.Track("files", "share_stop", "ui");  _share.Stop(); }

    // ---------- drop target (events stay unhandled so the shell keeps its own drop logic) ----------

    void OnDrag(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) DropOverlay.Visibility = Visibility.Visible;
    }

    void OnDragLeave(object sender, DragEventArgs e) => DropOverlay.Visibility = Visibility.Collapsed;

    // ---------- drag out ----------

    void OnTileDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) is not null) return; // action buttons keep their clicks
        if (Item(sender) is not { } it) return;
        if (e.ClickCount == 2) { _dragStart = null; if (!it.IsMissing) _svc.Open(it); return; }
        _dragStart = e.GetPosition(this);
    }

    void OnTileMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        if (Item(sender) is not { IsMissing: false } it) return;
        // Copy and Link only: a drop target can never move the original out of its folder.
        var data = new DataObject(DataFormats.FileDrop, new[] { it.Path });
        using (_shell.HoldOpen()) DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Link);
    }

    void OnTileLeave(object sender, MouseEventArgs e) => _dragStart = null;

    // ---------- header actions ----------

    void OnAdd(object sender, RoutedEventArgs e)
    {
        QNotch.Core.Analytics.Track("files", "choose_files");
        var dlg = new OpenFileDialog { Multiselect = true, Title = L.T("filetray.add-files-to-the-tray") };
        bool ok;
        using (_shell.HoldOpen()) ok = dlg.ShowDialog() == true;
        if (ok) _svc.Add(dlg.FileNames);
    }

    void OnExportAll(object sender, RoutedEventArgs e) => ExportTo(_state.Items.ToArray());
    void OnClear(object sender, RoutedEventArgs e) => _svc.Clear();

    // ---------- per item actions (buttons and context menu share the handlers) ----------

    void OnOpen(object sender, RoutedEventArgs e) { if (Item(sender) is { IsMissing: false } it) _svc.Open(it); }
    void OnReveal(object sender, RoutedEventArgs e) { if (Item(sender) is { IsMissing: false } it) _svc.Reveal(it); }
    void OnExport(object sender, RoutedEventArgs e) { if (Item(sender) is { IsMissing: false } it) ExportTo([it]); }
    void OnShareOne(object sender, RoutedEventArgs e) { QNotch.Core.Analytics.Track("files", "share_open", "ui");  if (Item(sender) is { IsMissing: false, IsFolder: false } it) _share.OpenWith(it); }
    void OnRemove(object sender, RoutedEventArgs e) { if (Item(sender) is { } it) _svc.Remove(it); }

    void OnCopyPath(object sender, RoutedEventArgs e)
    { QNotch.Core.Analytics.Track("files", "copy_path", "ui");
        if (Item(sender) is not { } it) return;
        try { System.Windows.Clipboard.SetText(it.Path); _svc.SetStatus(L.T("filetray.path-copied")); }
        catch (Exception ex) { Log.Warn("FileTray: copy path failed", ex); _svc.SetStatus(L.T("filetray.could-not-copy-the-path")); }
    }

    void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        _menuHold ??= _shell.HoldOpen();
        if (sender is not ContextMenu menu) return;
        PreparePaste(menu);
        if (menu.Tag is MenuItem previous) menu.Items.Remove(previous);
        menu.Tag = null;
        if (menu.DataContext is not TrayItem { IsMissing: false, IsFolder: false } item || !File.Exists(item.Path)) return;
        var targets = _svc.Context.ShareRoutes.Items.SelectMany(r => r.File(item.Path)).ToArray();
        if (ShareControls.Menu(targets) is { } send)
        {
            menu.Tag = send;
            menu.Items.Insert(4, send);
        }
    }

    // ---------- paste (spec/file-tray.md) ----------

    /// <summary>Enables the menu's Paste item when the clipboard names files. Checked only as the menu opens.</summary>
    internal void PreparePaste(ContextMenu menu)
    {
        var has = _svc.ClipboardHasFiles();
        foreach (var item in menu.Items.OfType<MenuItem>())
            if (AutomationProperties.GetAutomationId(item) is "filetray-paste" or "filetray-paste-item") item.IsEnabled = has;
    }

    /// <summary>The tray background's menu (one Paste item); for the smoke check.</summary>
    internal ContextMenu PasteMenu => TrayArea.ContextMenu;

    void OnPaste(object sender, RoutedEventArgs e) => _svc.Paste();

    void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (TryPasteKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    /// <summary>Ctrl+V pastes while this tab shows the tray and the panel has the keyboard; a focused text field keeps its own paste.</summary>
    internal bool TryPasteKey(Key key, ModifierKeys mods)
    {
        if (key != Key.V || mods != ModifierKeys.Control) return false;
        if (!_shell.HasKeyboard || !IsVisible || _state.Share.IsOpen) return false;
        if (Keyboard.FocusedElement is TextBoxBase or PasswordBox) return false;
        _svc.Paste();
        return true;
    }
    void OnMenuClosed(object sender, RoutedEventArgs e) { _menuHold?.Dispose(); _menuHold = null; }

    void ExportTo(IReadOnlyList<TrayItem> items)
    {
        QNotch.Core.Analytics.Track("files", "export");
        if (items.Count == 0) return;
        var dlg = new OpenFolderDialog { Title = L.T("filetray.export-to-folder") };
        bool ok;
        using (_shell.HoldOpen()) ok = dlg.ShowDialog() == true;
        if (ok) _svc.Export(items, dlg.FolderName);
    }

    static TrayItem? Item(object sender) => (sender as FrameworkElement)?.DataContext as TrayItem;

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is T t) return t;
        return null;
    }
}
