import AppKit
import UniformTypeIdentifiers
import QNotchMacCore

protocol FileTrayDisplay: AnyObject { func reload() }

// MARK: - Home card

final class FileTrayCardView: NSView, FileTrayDisplay {
    private weak var module: FileTrayModule?
    private let count = line("", size: 12, weight: .medium, color: Palette.textSecondary)
    private let tiles = NSStackView()
    private let empty: NSView

    init(module: FileTrayModule) {
        self.module = module
        empty = column([line(L.t("filetray.drop-files-here"), size: 13, weight: .semibold, color: Palette.textPrimary),
                        line(L.t("filetray.files-stay-where-they-are"), size: 11, color: Palette.textTertiary)], spacing: 2)
        super.init(frame: .zero)
        tiles.orientation = .horizontal
        tiles.spacing = 8
        let stack = column([count, tiles, empty], spacing: 10)
        embed(stack, in: self, inset: 0)
        let open = NSClickGestureRecognizer(target: self, action: #selector(openTab))
        addGestureRecognizer(open)
        toolTip = L.t("filetray.open-the-files-tab.tip")
        setAccessibilityElement(true)
        setAccessibilityRole(.button)
        setAccessibilityLabel(L.t("filetray.file-tray-opens-the-files-tab"))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    @objc private func openTab() { module?.contextShell?.selectTab("files") }

    func reload() {
        guard let module else { return }
        let items = module.items
        let missing = items.filter(\.missing).count
        count.stringValue = FileTrayList.countText(items.count, missing: missing)
        count.textColor = missing > 0 ? Palette.status(.systemOrange) : Palette.textSecondary
        count.isHidden = items.isEmpty
        empty.isHidden = !items.isEmpty
        tiles.arrangedSubviews.forEach { $0.removeFromSuperview() }
        for item in items.prefix(4) {
            tiles.addArrangedSubview(ThumbnailView(image: module.thumbnail(for: item, size: 40), item: item, side: 40))
        }
    }
}

// MARK: - Files tab

final class FileTrayTabView: NSView, FileTrayDisplay, TabHeaderProviding {
    private(set) var tabHeaderActions: NSView = NSView()
    private weak var module: FileTrayModule?
    private let scroll = PanelScrollView()
    private let grid = FlippedStack()
    private let status = line("", size: 11, color: Palette.textTertiary)
    private let count = line("", size: 11, color: Palette.textTertiary)
    private var emptyView: NSView!
    private let transfer: TransferStrip
    private var buttons: [HoverButton] = []
    private var selected: URL?

    init(module: FileTrayModule) {
        self.module = module
        transfer = TransferStrip(module.transfers)
        super.init(frame: .zero)
        let add = HoverButton(L.t("filetray.add"), symbol: "plus", style: .plain, symbolSize: 12) { [weak module] in module?.addWithPanel() }
        let share = HoverButton(L.t("filetray.share"), symbol: "square.and.arrow.up", style: .plain, symbolSize: 12) { [weak self] in
            guard let self, let module = self.module else { return }
            module.share(self.targets, from: self.buttons[1])
        }
        let export = HoverButton(L.t("filetray.export"), symbol: "square.and.arrow.down.on.square", style: .plain, symbolSize: 12) { [weak self] in
            guard let self else { return }
            self.module?.export(self.targets)
        }
        let clear = HoverButton(L.t("filetray.clear"), symbol: "xmark", style: .plain, symbolSize: 11) { [weak module] in module?.clear() }
        share.toolTip = L.t("filetray.share-the-selected-file-or-all.tip")
        export.toolTip = L.t("filetray.copy-the-selected-file-or-all.tip")
        clear.toolTip = L.t("filetray.empty-the-tray-your-files-are.tip")
        buttons = [add, share, export, clear]
        tabHeaderActions = row([add, share, export, clear], spacing: 6)
        let header = row([count, status, spacer()], spacing: 8)
        grid.orientation = .vertical
        grid.alignment = .leading
        grid.spacing = 6
        scroll.documentView = grid
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        grid.translatesAutoresizingMaskIntoConstraints = false
        let stack = column([header, transfer, scroll], spacing: 10)
        transfer.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        embed(stack, in: self, inset: 0, fill: true)
        header.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        scroll.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        NSLayoutConstraint.activate([
            grid.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor),
            grid.trailingAnchor.constraint(equalTo: scroll.contentView.trailingAnchor),
            grid.topAnchor.constraint(equalTo: scroll.contentView.topAnchor)
        ])
        emptyView = placeholder(symbol: "tray.and.arrow.down", title: L.t("filetray.drop-files-on-the-notch"), detail: L.t("filetray.they-stay-where-they-are-the"),
                                action: (L.t("filetray.add-files"), { [weak module] in module?.addWithPanel() }))
        stack.addArrangedSubview(emptyView)
        emptyView.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    /// The selected file, or every file in the tray that still exists.
    private var targets: [URL] {
        guard let module else { return [] }
        if let selected, module.items.contains(where: { $0.url == selected }) { return [selected] }
        return module.items.filter { !$0.missing }.map(\.url)
    }

    func reload() {
        guard let module else { return }
        let items = module.items
        transfer.refresh()
        count.stringValue = items.isEmpty ? "" : FileTrayList.countText(items.count, missing: items.filter(\.missing).count)
        status.stringValue = module.status ?? ""
        emptyView.isHidden = !items.isEmpty
        scroll.isHidden = items.isEmpty
        buttons.dropFirst().forEach { $0.isHidden = items.isEmpty }
        if let selected, !items.contains(where: { $0.url == selected }) { self.selected = nil }
        grid.arrangedSubviews.forEach { $0.removeFromSuperview() }
        // Rows of four tiles.
        var index = 0
        while index < items.count {
            let tiles = items[index..<min(index + 4, items.count)].map { item -> NSView in
                FileTile(module: module, item: item, image: module.thumbnail(for: item, size: 56), selected: item.url == selected) { [weak self] url in
                    Analytics.record("files", "select"); self?.selected = self?.selected == url ? nil : url
                    self?.reload()
                }
            }
            let line = row(tiles, spacing: 6)
            line.alignment = .top
            grid.addArrangedSubview(line)
            index += 4
        }
    }

    override func keyDown(with event: NSEvent) {
        if event.charactersIgnoringModifiers == " ", let selected { module?.quickLook(selected) } else { super.keyDown(with: event) }
    }
    override var acceptsFirstResponder: Bool { true }

    // MARK: Paste (spec/file-tray.md, Paste)

    /// The tray's own menu, for a right-click outside a tile (also on the empty state): Paste.
    func trayMenu() -> NSMenu {
        let menu = NSMenu()
        menu.autoenablesItems = false
        if let module { menu.addItem(pasteMenuItem(module, id: "filetray-paste")) }
        return menu
    }

    override func menu(for event: NSEvent) -> NSMenu? {
        menuHold = module?.contextShell?.holdOpen()
        return trayMenu()
    }
    private var menuHold: AnyObject?
    override func didCloseMenu(_ menu: NSMenu, with event: NSEvent?) {
        super.didCloseMenu(menu, with: event)
        menuHold = nil
    }

    /// Cmd+V while this page is on screen and the panel has the keyboard. Key equivalents only
    /// reach the key window, and a hovered panel can never become key; the check stands anyway, so
    /// a hovered panel takes no paste. A focused text field keeps its own paste (Edit menu).
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let modifiers = event.modifierFlags.intersection([.command, .shift, .option, .control])
        guard modifiers == .command, event.charactersIgnoringModifiers?.lowercased() == "v", let module, module.tabShown,
              let panel = window as? NotchPanel, panel.keyboardAllowed, !isHiddenOrHasHiddenAncestor,
              !(panel.firstResponder is NSText) else { return super.performKeyEquivalent(with: event) }
        module.paste(keyboard: true)
        return true
    }
}

/// Paste in a tray or tile menu: enabled when the pasteboard names files (types only), with ⌘V shown.
private func pasteMenuItem(_ module: FileTrayModule, id: String) -> NSMenuItem {
    let item = ClosureMenuItem(title: L.t("filetray.paste")) { [weak module] in module?.paste(keyboard: false) }
    item.keyEquivalent = "v"
    item.keyEquivalentModifierMask = .command
    item.identifier = NSUserInterfaceItemIdentifier(id)
    item.isEnabled = module.canPaste
    return item
}

private final class FlippedStack: NSStackView {
    override var isFlipped: Bool { true }
}

/// A rounded thumbnail (Quick Look) or the file's Finder icon until it arrives.
private final class ThumbnailView: NSImageView {
    init(image: NSImage?, item: FileTrayModule.Item, side: CGFloat) {
        super.init(frame: .zero)
        // The type's icon until the Quick Look thumbnail arrives (also for missing files).
        self.image = image ?? NSWorkspace.shared.icon(for: UTType(filenameExtension: item.url.pathExtension) ?? (item.url.hasDirectoryPath ? .folder : .data))
        imageScaling = .scaleProportionallyUpOrDown
        wantsLayer = true
        layer?.cornerRadius = 8
        layer?.cornerCurve = .continuous
        layer?.masksToBounds = true
        alphaValue = item.missing ? 0.4 : 1
        size(self, width: side, height: side)
        toolTip = item.missing ? L.t("filetray.file-missing.tip", item.name) : item.name
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// A file in the Files tab: click selects, double-click opens, space previews, drag copies out,
/// and the context menu has everything else.
private final class FileTile: FillView, NSDraggingSource {
    private weak var module: FileTrayModule?
    private let item: FileTrayModule.Item
    private let select: (URL) -> Void
    private var tracking: NSTrackingArea?
    private var hovering = false
    private let selectedLook: Bool
    private var dragHold: AnyObject?
    private var downEvent: NSEvent?

    init(module: FileTrayModule, item: FileTrayModule.Item, image: NSImage?, selected: Bool, select: @escaping (URL) -> Void) {
        self.module = module
        self.item = item
        self.select = select
        selectedLook = selected
        super.init(fill: selected ? Palette.accentSoft : nil, stroke: selected ? Palette.accent : nil, radius: 10)
        let thumb = ThumbnailView(image: image, item: item, side: 56)
        let name = label(item.name, size: 11, color: item.missing ? Palette.textTertiary : Palette.textPrimary)
        name.alignment = .center
        name.maximumNumberOfLines = 2
        name.lineBreakMode = .byTruncatingMiddle
        name.preferredMaxLayoutWidth = 140
        let stack = column([thumb, name], spacing: 6, alignment: .centerX)
        if item.missing { stack.addArrangedSubview(line(L.t("filetray.missing"), size: 10, weight: .semibold, color: .systemOrange)) }
        if let sender = item.sender, !item.missing {
            let from = line(L.t("devices.from", sender), size: 10, color: Palette.textSecondary)
            from.widthAnchor.constraint(lessThanOrEqualToConstant: 140).isActive = true
            stack.addArrangedSubview(from)
        }
        embed(stack, in: self, inset: NSEdgeInsets(top: 8, left: 6, bottom: 8, right: 6), fill: true)
        size(self, width: 154)
        name.widthAnchor.constraint(lessThanOrEqualToConstant: 140).isActive = true
        menu = makeMenu()
        setAccessibilityElement(true)
        setAccessibilityRole(.button)
        setAccessibilityLabel(item.missing ? L.t("filetray.file-missing", item.name) : item.name)
        toolTip = item.url.path
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func accessibilityPerformPress() -> Bool { module?.open(item.url); return true }

    private func makeMenu() -> NSMenu {
        let menu = NSMenu()
        func add(_ title: String, _ enabled: Bool = true, _ action: @escaping () -> Void) {
            let entry = ClosureMenuItem(title: title, action: action)
            entry.isEnabled = enabled
            menu.addItem(entry)
        }
        let exists = !item.missing
        add(L.t("filetray.open"), exists) { [weak self] in guard let self else { return }; self.module?.open(self.item.url) }
        add(L.t("filetray.quick-look"), exists) { [weak self] in guard let self else { return }; self.module?.quickLook(self.item.url) }
        add(L.t("filetray.show-in-folder"), exists) { [weak self] in guard let self else { return }; self.module?.reveal([self.item.url]) }
        menu.addItem(.separator())
        add(L.t("filetray.share-menu"), exists) { [weak self] in guard let self else { return }; self.module?.share([self.item.url], from: self) }
        var directory: ObjCBool = false
        if exists, FileManager.default.fileExists(atPath: item.url.path, isDirectory: &directory), !directory.boolValue {
            module?.routes.addTargets(to: menu) { [url = item.url] in $0.sendFile(url) }
        }
        add(L.t("filetray.export-to-folder-menu"), exists) { [weak self] in guard let self else { return }; self.module?.export([self.item.url]) }
        add(L.t("filetray.copy-path")) { [weak self] in guard let self else { return }; self.module?.copyPath(self.item.url) }
        if let module { menu.addItem(pasteMenuItem(module, id: "filetray-paste-item")) }
        menu.addItem(.separator())
        add(L.t("filetray.remove-from-tray")) { [weak self] in guard let self else { return }; self.module?.remove(self.item) }
        menu.autoenablesItems = false
        return menu
    }

    override func menu(for event: NSEvent) -> NSMenu? {
        menuHold = module?.contextShell?.holdOpen()
        return makeMenu()
    }
    private var menuHold: AnyObject?
    override func didCloseMenu(_ menu: NSMenu, with event: NSEvent?) {
        super.didCloseMenu(menu, with: event)
        menuHold = nil
    }

    override func updateTrackingAreas() {
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        tracking = area
        addTrackingArea(area)
        super.updateTrackingAreas()
    }
    override func mouseEntered(with event: NSEvent) { if !selectedLook { setFill(Palette.control, animated: true) } }
    override func mouseExited(with event: NSEvent) { if !selectedLook { setFill(nil, animated: true) } }

    override func mouseDown(with event: NSEvent) {
        downEvent = event
        if event.clickCount == 2 { module?.open(item.url); downEvent = nil }
    }

    override func mouseUp(with event: NSEvent) {
        guard downEvent != nil else { return }
        downEvent = nil
        select(item.url)
        window?.makeFirstResponder(superview(of: FileTrayTabView.self))
    }

    override func mouseDragged(with event: NSEvent) {
        guard let down = downEvent, !item.missing else { return }
        let start = down.locationInWindow, now = event.locationInWindow
        guard hypot(now.x - start.x, now.y - start.y) > 4 else { return }
        downEvent = nil
        dragHold = module?.contextShell?.holdOpen()
        let dragging = NSDraggingItem(pasteboardWriter: item.url as NSURL)
        let icon = NSWorkspace.shared.icon(forFile: item.url.path)
        dragging.setDraggingFrame(NSRect(x: bounds.midX - 24, y: bounds.midY - 24, width: 48, height: 48), contents: icon)
        beginDraggingSession(with: [dragging], event: down, source: self)
    }

    /// Copy or link only: the drop target can never move the original.
    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation { [.copy, .link] }
    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint, operation: NSDragOperation) { dragHold = nil }

    private func superview<T: NSView>(of type: T.Type) -> T? {
        var view = superview
        while let current = view, !(current is T) { view = current.superview }
        return view as? T
    }
}

/// A menu item that runs a closure.
final class ClosureMenuItem: NSMenuItem {
    private let handler: () -> Void
    init(title: String, action: @escaping () -> Void) {
        handler = action
        super.init(title: title, action: #selector(run), keyEquivalent: "")
        target = self
    }
    required init(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func run() { handler() }
}
