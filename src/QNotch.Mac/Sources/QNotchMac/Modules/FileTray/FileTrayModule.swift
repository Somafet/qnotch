import AppKit
import QNotchMacCore
import QuickLookThumbnailing
import Quartz

/// Drop files on the notch to keep them within reach (Windows FileTrayModule). The tray keeps
/// references, never copies: files are saved as bookmarks, so they survive renames and moves,
/// and nothing ever modifies or deletes them. Export always copies. Share uses the system
/// picker, which includes AirDrop. Nothing runs while the panel is closed.
final class FileTrayModule: NSObject, NotchModule {
    struct Item: Equatable {
        var url: URL
        var bookmark: Data?
        var missing = false
        var sender: String?
        var name: String { FileManager.default.displayName(atPath: url.path) }
    }

    private var context: ModuleContext!
    private(set) var items: [Item] = []
    private(set) var status: String?
    private var statusTask: DispatchWorkItem?
    private let io = DispatchQueue(label: "qnotch.filetray", qos: .utility)
    private var thumbnails: [URL: NSImage] = [:]
    private var requested: Set<URL> = []
    private var panelOpen = false
    private var quickLookHold: AnyObject?
    private var quickLookURL: URL?
    private let views = NSHashTable<AnyObject>.weakObjects()
    /// Whether the Files tab is the page on screen in the open panel (keyboard paste only works there).
    private(set) var tabShown = false
    /// The pasteboard Paste reads: the general one, or a stand-in for the smoke check.
    var pasteboard: NSPasteboard = .general

    var transfers: TransferStatus { context.registries.transfers }
    var routes: Registry<ShareRoute> { context.registries.shareRoutes }
    var contextShell: ModuleShell? { context.shell }
    private var fileURL: URL { context.settings.directory.appendingPathComponent("filetray.json") }

    func initialize(_ context: ModuleContext) {
        self.context = context
        load()
        context.registries.fileInboxes.register(FileInbox(id: "files") { [weak self] url, sender in
            guard let self, self.items.count < FileTrayList.limit else { return }
            self.insert([url], sender: sender)
        })
        context.registries.cards.register(ViewContribution(id: "filetray", title: L.t("filetray.file-tray"), order: 80, symbol: "tray.full") { [unowned self] in
            self.track(FileTrayCardView(module: self))
        })
        context.registries.tabs.register(ViewContribution(id: "files", title: L.t("filetray.files"), order: 40, symbol: "tray.full") { [unowned self] in
            self.track(FileTrayTabView(module: self))
        })
        context.registries.searchSources.register(SearchSource(id: "filetray", order: 20) { [weak self] query in
            guard let self else { return [] }
            return self.items.filter { $0.name.localizedCaseInsensitiveContains(query) }.map { item in
                SearchHit(title: item.name, detail: L.t("filetray.file-tray-opens-it"), symbol: "doc") { [weak self] in
                    self?.open(item.url)
                    self?.context.shell?.closePanel()
                }
            }
        })
        context.registries.dropSources.register(DropSource(id: "files", title: L.t("filetray.file-tray"), glyph: "tray.full", order: 10) { [weak self] files in
            guard let self else { return [] }
            return [Self.dropTarget(files: files, trayPaths: Set(self.items.map(\.url.path))) { [weak self] urls in
                self?.add(urls)
                self?.context.shell?.selectTab("files")
            }]
        })
    }

    /// The drop screen's "Add to tray", disabled when every dragged item is already in the tray.
    /// Compares paths only: no file system access.
    static func dropTarget(files: [URL], trayPaths: Set<String>, drop: @escaping ([URL]) -> Void) -> DropTarget {
        let fresh = files.contains { !trayPaths.contains($0.standardizedFileURL.path) }
        return DropTarget(id: "add", title: L.t("filetray.add-to-tray"), subtitle: fresh ? L.t("filetray.keep-them-within-reach") : L.t("filetray.already-in-the-tray"),
                          glyph: "tray.and.arrow.down", enabled: fresh, drop: drop)
    }

    private func track<V: NSView & FileTrayDisplay>(_ view: V) -> NSView {
        views.add(view)
        view.reload()
        return view
    }

    func setVisibility(panel: Bool, activeTab: String) {
        tabShown = panel && activeTab == "files"
        if panel == panelOpen { return }
        panelOpen = panel
        if panel {
            checkMissing()
            refresh()
        } else {
            // Thumbnails are cheap to regenerate (Quick Look caches them); don't hold them while idle.
            thumbnails.removeAll()
            requested.removeAll()
        }
    }
    func systemDidWake() {}
    func stop() { statusTask?.cancel() }

    // MARK: List

    func add(_ urls: [URL]) { Analytics.record("files", "add"); insert(urls) }

    /// Puts files at the front of the tray (ones already in it move there), saves and shows the add text.
    private func insert(_ urls: [URL], sender: String? = nil) {
        let fresh = urls.map(\.standardizedFileURL)
        let paths = FileTrayList.adding(fresh.map(\.path), to: items.map(\.url.path))
        let known = Dictionary(items.map { ($0.url.path, $0) }, uniquingKeysWith: { first, _ in first })
        items = paths.map { path in
            if let item = known[path], !fresh.contains(where: { $0.path == path }) { return item }
            let url = URL(fileURLWithPath: path)
            return Item(url: url, bookmark: try? url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil), sender: sender ?? known[path]?.sender)
        }
        save()
        if sender == nil { show(urls.count == 1 ? L.t("filetray.added", FileManager.default.displayName(atPath: urls[0].path)) : L.p("filetray.added-files", urls.count)) }
        refresh()
    }

    // MARK: Paste (spec/file-tray.md, Paste)

    /// Whether the pasteboard names at least one file or folder. Looks at the types only, so it
    /// never reads the contents or raises the system's paste privacy prompt.
    var canPaste: Bool { pasteboard.types?.contains(.fileURL) == true }

    /// Adds the files copied in Finder, exactly as Add files does. Reads only file URLs and never
    /// writes the pasteboard. Without files, a keyboard paste says so; a menu paste (only offered
    /// with files) does nothing.
    func paste(keyboard: Bool) { Analytics.record("files", "paste");
        guard canPaste else {
            if keyboard { show(L.t("filetray.no-files-on-the-clipboard")) }
            return
        }
        // Nothing read although the types name files: the read failed or macOS denied access.
        let files = (pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []).filter(\.isFileURL)
        guard !files.isEmpty else {
            show(L.t("filetray.could-not-read-the-clipboard"))
            return
        }
        insert(files)
    }

    func remove(_ item: Item) { Analytics.record("files", "remove");
        items.removeAll { $0.url == item.url }
        save()
        refresh()
    }

    func clear() { Analytics.record("files", "clear");
        items.removeAll()
        save()
        show(L.t("filetray.tray-cleared-your-files-were-not"))
        refresh()
    }

    private func checkMissing() {
        let snapshot = items
        io.async { [weak self] in
            let missing = snapshot.map { !FileManager.default.fileExists(atPath: $0.url.path) }
            DispatchQueue.main.async {
                guard let self, self.items.map(\.url) == snapshot.map(\.url) else { return }
                var changed = false
                for index in self.items.indices where self.items[index].missing != missing[index] {
                    self.items[index].missing = missing[index]
                    changed = true
                }
                if changed { self.refresh() }
            }
        }
    }

    // MARK: Actions

    func open(_ url: URL) { Analytics.record("files", "open"); NSWorkspace.shared.open(url) }
    func reveal(_ urls: [URL]) { Analytics.record("files", "reveal"); NSWorkspace.shared.activateFileViewerSelecting(urls) }

    func copyPath(_ url: URL) { Analytics.record("files", "copy_path");
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(url.path, forType: .string)
        show(L.t("filetray.path-copied"))
    }

    /// The system share picker: AirDrop, Messages, Mail and the user's share extensions.
    func share(_ urls: [URL], from view: NSView) { Analytics.record("files", "share_start");
        guard !urls.isEmpty else { return }
        let hold = context.shell?.holdOpen()
        let picker = NSSharingServicePicker(items: urls)
        picker.delegate = self
        pickerHold = hold
        picker.show(relativeTo: view.bounds, of: view, preferredEdge: .minY)
    }
    private var pickerHold: AnyObject?

    /// Copies into a folder the user picks; names never overwrite ("name (2).ext").
    func export(_ urls: [URL]) { Analytics.record("files", "export");
        guard !urls.isEmpty else { return }
        let hold = context.shell?.holdOpen()
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.prompt = L.t("filetray.export")
        panel.message = L.p("filetray.choose-where-to-copy", urls.count)
        NSApp.activate(ignoringOtherApps: true)
        panel.begin { [weak self] response in
            _ = hold
            guard response == .OK, let folder = panel.url else { return }
            self?.io.async {
                var copied = 0
                for url in urls {
                    let name = FileTrayList.uniqueName(url.lastPathComponent) { FileManager.default.fileExists(atPath: folder.appendingPathComponent($0).path) }
                    if (try? FileManager.default.copyItem(at: url, to: folder.appendingPathComponent(name))) != nil { copied += 1 }
                }
                DispatchQueue.main.async {
                    self?.show(copied == urls.count ? L.p("filetray.copied-files-to", copied, folder.lastPathComponent)
                                                     : L.t("filetray.copied-of-some-files-could-not", copied, urls.count))
                }
            }
        }
    }

    func addWithPanel() { Analytics.record("files", "choose_files");
        let hold = context.shell?.holdOpen()
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = true
        panel.prompt = L.t("filetray.add")
        NSApp.activate(ignoringOtherApps: true)
        panel.begin { [weak self] response in
            _ = hold
            if response == .OK { self?.add(panel.urls) }
        }
    }

    func quickLook(_ url: URL) { Analytics.record("files", "quick_look");
        guard let panel = QLPreviewPanel.shared() else { return }
        quickLookURL = url
        quickLookHold = context.shell?.holdOpen()
        panel.dataSource = self
        panel.delegate = self
        // A preview opened from the notch follows Hide from screen sharing (spec/screen-capture.md).
        panel.sharingType = NotchPanel.sharing
        NSApp.activate(ignoringOtherApps: true)
        panel.reloadData()
        panel.makeKeyAndOrderFront(nil)
    }

    // MARK: Thumbnails

    func thumbnail(for item: Item, size: CGFloat) -> NSImage? {
        if let image = thumbnails[item.url] { return image }
        guard panelOpen, !item.missing, !requested.contains(item.url) else { return nil }
        requested.insert(item.url)
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let request = QLThumbnailGenerator.Request(fileAt: item.url, size: CGSize(width: 64, height: 64), scale: scale, representationTypes: .all)
        QLThumbnailGenerator.shared.generateBestRepresentation(for: request) { [weak self] thumbnail, _ in
            guard let image = thumbnail?.nsImage else { return }
            DispatchQueue.main.async {
                guard let self, self.panelOpen else { return }
                self.thumbnails[item.url] = image
                self.refresh()
            }
        }
        return nil
    }

    // MARK: Status, persistence

    private func show(_ text: String) {
        status = text
        statusTask?.cancel()
        let task = DispatchWorkItem { [weak self] in self?.status = nil; self?.refresh() }
        statusTask = task
        DispatchQueue.main.asyncAfter(deadline: .now() + 4, execute: task)
        refresh()
    }

    /// Coalesced: a burst of thumbnails or changes reloads the views once.
    private var refreshPending = false
    private func refresh() {
        guard !refreshPending else { return }
        refreshPending = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.refreshPending = false
            for case let view as FileTrayDisplay in self.views.allObjects { view.reload() }
        }
    }

    /// Smoke snapshots only: reload the views now.
    func reloadNow() {
        for index in items.indices { items[index].missing = !FileManager.default.fileExists(atPath: items[index].url.path) }
        for case let view as FileTrayDisplay in views.allObjects { view.reload() }
    }

    private struct Saved: Codable {
        struct Entry: Codable { var path: String; var bookmark: Data? }
        var items: [Entry]
    }

    private func load() {
        guard let data = try? Data(contentsOf: fileURL), data.count < 2_000_000,
              let saved = try? JSONDecoder().decode(Saved.self, from: data) else { return }
        var changed = false
        items = saved.items.prefix(FileTrayList.limit).map { entry in
            // A bookmark follows a renamed or moved file; the path is the fallback.
            if let bookmark = entry.bookmark {
                var stale = false
                if let url = try? URL(resolvingBookmarkData: bookmark, options: [.withoutUI, .withoutMounting], relativeTo: nil, bookmarkDataIsStale: &stale) {
                    if stale || url.path != entry.path { changed = true }
                    return Item(url: url, bookmark: stale ? try? url.bookmarkData() : bookmark)
                }
            }
            return Item(url: URL(fileURLWithPath: entry.path), bookmark: entry.bookmark)
        }
        if changed { save() }
    }

    private func save() {
        let saved = Saved(items: items.map { Saved.Entry(path: $0.url.path, bookmark: $0.bookmark) })
        let url = fileURL, directory = context.settings.directory
        io.async {
            guard let data = try? JSONEncoder().encode(saved) else { return }
            try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try? data.write(to: url, options: .atomic)
        }
    }
}

extension FileTrayModule: NSSharingServicePickerDelegate {
    func sharingServicePicker(_ picker: NSSharingServicePicker, didChoose service: NSSharingService?) {
        pickerHold = nil
    }
}

extension FileTrayModule: QLPreviewPanelDataSource, QLPreviewPanelDelegate {
    func numberOfPreviewItems(in panel: QLPreviewPanel!) -> Int { quickLookURL == nil ? 0 : 1 }
    func previewPanel(_ panel: QLPreviewPanel!, previewItemAt index: Int) -> QLPreviewItem! { quickLookURL as NSURL? }
    func windowWillClose(_ notification: Notification) { quickLookHold = nil; quickLookURL = nil }
}
