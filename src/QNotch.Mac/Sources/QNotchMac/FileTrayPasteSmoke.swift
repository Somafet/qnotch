import AppKit
import QNotchMacCore

/// filetray-paste (spec/file-tray.md, Identifiers and checks): with two demo files on a stand-in
/// pasteboard, the tray menu's Paste is enabled and adds both at the front with the add text; the
/// tile menu has Paste after Copy Path; with no files (also with a path as text) Paste is disabled
/// and Cmd+V leaves the tray as it was and says "No files on the clipboard"; Cmd+V on a panel
/// opened by hover pastes nothing. The user's general pasteboard is never read or written.
enum FileTrayPasteSmoke {
    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("filetray-paste", message) }
        }
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        func tabView() throws -> FileTrayTabView {
            shell.panel.contentView?.layoutSubtreeIfNeeded()
            guard let view = shell.panel.contentView.flatMap({ descendants($0).compactMap { $0 as? FileTrayTabView }.first { !$0.isHiddenOrHasHiddenAncestor } }) else {
                throw NativeSmokeTest.Failure("filetray-paste", "The Files tab is not on screen")
            }
            return view
        }
        func commandV() -> Bool {
            let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: ProcessInfo.processInfo.systemUptime,
                                         windowNumber: shell.panel.windowNumber, context: nil, characters: "v", charactersIgnoringModifiers: "v",
                                         isARepeat: false, keyCode: 9)!
            return shell.panel.performKeyEquivalent(with: event)
        }
        guard let tray = shell.module(FileTrayModule.self) else { return run.skip("filetray-paste", "File tray is off") }

        let pasteboard = NSPasteboard(name: NSPasteboard.Name("qnotch.smoke.filetray-paste.\(UUID().uuidString)"))
        let folder = shell.store.directory.appendingPathComponent("paste-sample", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let files = ["Pasted plan.txt", "Pasted photo.png"].map { folder.appendingPathComponent($0, isDirectory: false) }
        for file in files { try? Data("QNotch sample".utf8).write(to: file) }
        let paths = files.map(\.standardizedFileURL.path)
        func removeDemo() { for item in tray.items where paths.contains(item.url.path) { tray.remove(item) } }
        tray.pasteboard = pasteboard
        defer {
            tray.pasteboard = .general
            pasteboard.releaseGlobally()
            removeDemo()
            try? FileManager.default.removeItem(at: folder)
            shell.selectTab("home")
        }
        func putFiles() {
            pasteboard.clearContents()
            pasteboard.writeObjects(files.map { $0 as NSURL })
        }

        // Opened by hover: the panel never takes the keyboard, so Cmd+V pastes nothing.
        putFiles()
        shell.close(restoreFocus: false)
        shell.open(keyboard: false)
        shell.selectTab("files")
        _ = try tabView()
        let before = tray.items.map(\.url.path)
        try require(!shell.panel.canBecomeKey && !shell.panel.isKeyWindow && tray.tabShown, "The hovered Files tab is not set up (key=\(shell.panel.isKeyWindow))")
        _ = commandV()
        try require(tray.items.map(\.url.path) == before, "Cmd+V on a panel opened by hover pasted")

        // Summoned with the keyboard.
        shell.close(restoreFocus: false)
        shell.open(keyboard: true)
        shell.selectTab("files")
        defer { shell.close(restoreFocus: true) }
        var tab = try tabView()
        try require(shell.state.acceptsKeyboard && shell.panel.keyboardAllowed, "An explicit open did not give the panel the keyboard")

        // The tray menu: one item, Paste, enabled with files, showing ⌘V.
        let menu = tab.trayMenu()
        guard menu.items.count == 1, let paste = menu.items.first, paste.identifier?.rawValue == "filetray-paste" else {
            throw NativeSmokeTest.Failure("filetray-paste", "The tray menu is not just #filetray-paste: \(menu.items.map(\.title))")
        }
        try require(paste.title == L.t("filetray.paste") && paste.keyEquivalent == "v" && paste.keyEquivalentModifierMask == .command,
                    "Paste reads \(paste.title) with key \(paste.keyEquivalent)")
        try require(paste.isEnabled, "#filetray-paste is disabled with files on the pasteboard")
        menu.performActionForItem(at: 0)
        try require(Array(tray.items.prefix(2).map(\.url.path)) == paths, "Paste did not add both files at the front: \(tray.items.prefix(3).map(\.name))")
        try require(tray.status == L.p("filetray.added-files", 2), "Paste did not show the add text: \(tray.status ?? "none")")
        try require(pasteboard.types?.contains(.fileURL) == true, "Paste changed the pasteboard")

        // The tile menu: Paste right after Copy Path, before the separator and Remove from Tray.
        tray.reloadNow()
        tab = try tabView()
        guard let tileMenu = descendants(tab).compactMap(\.menu).first(where: { $0.items.contains { $0.identifier?.rawValue == "filetray-paste-item" } }) else {
            throw NativeSmokeTest.Failure("filetray-paste", "No tile menu has #filetray-paste-item")
        }
        let titles = tileMenu.items.map { $0.isSeparatorItem ? "-" : $0.title }
        guard let index = tileMenu.items.firstIndex(where: { $0.identifier?.rawValue == "filetray-paste-item" }), index > 0, index + 2 < titles.count,
              titles[index - 1] == L.t("filetray.copy-path"), titles[index + 1] == "-", titles[index + 2] == L.t("filetray.remove-from-tray"),
              tileMenu.items[index].keyEquivalent == "v" else {
            throw NativeSmokeTest.Failure("filetray-paste", "The tile menu's Paste is out of place: \(titles)")
        }

        // No files: a path as text is not a file. Paste is disabled; Cmd+V changes nothing and says so.
        removeDemo()
        pasteboard.clearContents()
        pasteboard.setString(files[0].path, forType: .string)
        try require(!tab.trayMenu().items[0].isEnabled, "#filetray-paste is enabled without files on the pasteboard")
        let unchanged = tray.items.map(\.url.path)
        try require(commandV(), "Cmd+V on the summoned Files tab was not taken")
        try require(tray.items.map(\.url.path) == unchanged, "Cmd+V without files changed the tray")
        try require(tray.status == L.t("filetray.no-files-on-the-clipboard"), "Cmd+V without files showed \(tray.status ?? "nothing")")
        run.pass("filetray-paste")
    }
}
