import AppKit
import XCTest
@testable import QNotchMac
@testable import QNotchMacCore

final class SettingsNavigationTests: XCTestCase {
    @MainActor
    func testToolbarNavigatesVisitsAndSkipsRemovedSections() async throws {
        _ = NSApplication.shared
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let store = SettingsStore(directory: directory)
        var general = GeneralSettings()
        general.disabledModules = ModuleList.all.map(\.id)
        XCTAssertTrue(store.save("general", general))
        let shell = ShellController(store: store, renderOnly: true)
        defer { shell.stop() }
        let sections = shell.registries.settingsSections
        sections.register(ViewContribution(id: "example", title: "Example", order: 0) {
            let view = NSView()
            size(view, height: 100)
            return view
        })
        let settings = SettingsController(shell: shell)
        let window = settings.window
        defer { window.close() }
        settings.prepare(page: "sounds")
        let root = try XCTUnwrap(window.contentView)
        let toolbar = try XCTUnwrap(window.toolbar)
        let back = try XCTUnwrap(toolbar.items.first { $0.itemIdentifier.rawValue == "settings-back" })
        let forward = try XCTUnwrap(toolbar.items.first { $0.itemIdentifier.rawValue == "settings-forward" })
        func click(_ item: NSToolbarItem) throws {
            XCTAssertTrue(item.isEnabled)
            XCTAssertTrue(NSApp.sendAction(try XCTUnwrap(item.action), to: item.target, from: item))
        }
        func key(_ character: String, code: UInt16? = nil, flags: NSEvent.ModifierFlags = .command) throws {
            let event = try XCTUnwrap(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags,
                timestamp: 0, windowNumber: window.windowNumber, context: nil, characters: character,
                charactersIgnoringModifiers: character, isARepeat: false, keyCode: code ?? (character == "[" ? 33 : 30)))
            XCTAssertTrue(window.performKeyEquivalent(with: event))
        }
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        func row(_ id: String) throws -> NSButton {
            try XCTUnwrap(descendants(root).first { $0.identifier?.rawValue == "settings-nav-" + id } as? NSButton)
        }
        XCTAssertEqual(window.toolbarStyle, .unified)
        XCTAssertEqual(settings.selected, "sounds")
        XCTAssertFalse(back.isEnabled)
        XCTAssertFalse(forward.isEnabled)
        try row("example").performClick(nil)
        root.layoutSubtreeIfNeeded()
        XCTAssertEqual(window.title, "Example")
        let sidebar = try XCTUnwrap(row("example").enclosingScrollView)
        let detail = try XCTUnwrap(descendants(root).compactMap { $0 as? NSScrollView }.first { $0 !== sidebar })
        let document = try XCTUnwrap(detail.documentView)
        let content = try XCTUnwrap(document.subviews.first)
        for viewport in [sidebar, detail] {
            XCTAssertEqual(viewport.convert(viewport.bounds, to: nil).maxY, window.contentLayoutRect.maxY - 8, accuracy: 1)
        }
        XCTAssertEqual(document.bounds.minY, content.convert(content.bounds, to: document).minY, accuracy: 1)
        XCTAssertNil(document.layer?.animation(forKey: "enter.opacity"))
        XCTAssertNil(document.layer?.animation(forKey: "enter.transform"))
        settings.prepare(page: "about")
        try click(back)
        XCTAssertEqual(settings.selected, "module.example")
        XCTAssertTrue(try row("example").isAccessibilitySelected())
        settings.select("module.example")
        try click(forward)
        XCTAssertEqual(settings.selected, "about")
        XCTAssertFalse(forward.isEnabled)
        try key("[")
        try key("è", code: 33, flags: [.command, .capsLock])
        XCTAssertEqual(settings.selected, "sounds")
        XCTAssertFalse(back.isEnabled)
        try key("]")
        XCTAssertEqual(settings.selected, "module.example")
        try row("hotkeys").performClick(nil)
        XCTAssertFalse(forward.isEnabled)
        sections.removeAll()
        settings.prepare(page: nil)
        try click(back)
        XCTAssertEqual(settings.selected, "sounds")
        XCTAssertFalse(back.isEnabled)
        try click(forward)
        XCTAssertEqual(settings.selected, "hotkeys")
    }
}
