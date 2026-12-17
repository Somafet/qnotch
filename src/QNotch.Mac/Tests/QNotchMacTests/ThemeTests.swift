import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// Theme files and the selected style (spec/themes.md, Checks).
final class ThemeTests: XCTestCase {
    private let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    private var fixtures: URL { root.appendingPathComponent("tests/fixtures/themes") }
    private var directory = FileManager.default.temporaryDirectory
    private var shells: [ShellController] = []

    override func setUpWithError() throws {
        _ = NSApplication.shared
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-themes-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }
    override func tearDown() {
        shells.forEach { $0.stop() }
        shells = []
        Palette.style = nil
        Palette.accentOverride = nil
        Motion.userReduced = false
        try? FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: directory.path)
        try? FileManager.default.removeItem(at: directory)
    }

    private func cases(_ key: String) throws -> [[String: Any]] {
        let all = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: fixtures.appendingPathComponent("cases.json"))) as? [String: Any])
        return try XCTUnwrap(all[key] as? [[String: Any]])
    }
    private func fixture(_ file: String) -> URL { fixtures.appendingPathComponent(file) }

    private var custom: URL { directory.appendingPathComponent("custom.qnotchtheme") }
    private func saved() -> GeneralSettings { SettingsStore(directory: directory).load("general", default: GeneralSettings()) }

    /// A shell on this test's directory with no modules and one Home card.
    private func makeShell(_ change: (inout GeneralSettings) -> Void = { _ in }) -> ShellController {
        let store = SettingsStore(directory: directory)
        var settings = store.load("general", default: GeneralSettings())
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        change(&settings)
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        shell.registries.cards.register(ViewContribution(id: "fixture", title: "Fixture", order: 0) { NSView() })
        shells.append(shell)
        return shell
    }

    private func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }
    private func find(_ id: String, in view: NSView?) -> NSView? { views(in: view).first { $0.identifier?.rawValue == id } }

    // MARK: Files

    func testEveryFixtureReadsAsListed() throws {
        for entry in try cases("valid") {
            let file = try XCTUnwrap(entry["file"] as? String), expected = try XCTUnwrap(entry["theme"] as? [String: Any])
            let theme = try NotchTheme(contentsOf: fixture(file))
            XCTAssertEqual(theme.name, expected["name"] as? String, file)
            XCTAssertEqual(theme.opacity, expected["opacity"] as? Int, file)
            XCTAssertEqual([theme.top, theme.bottom, theme.card, theme.border, theme.accent].map(\.hex),
                           ["top", "bottom", "card", "border", "accent"].map { expected[$0] as? String ?? "" }, file)
            XCTAssertEqual(try NotchTheme(data: Data(theme.text.utf8)), theme, file + " round trip")
        }
        for entry in try cases("invalid") {
            let file = try XCTUnwrap(entry["file"] as? String)
            XCTAssertThrowsError(try NotchTheme(contentsOf: fixture(file)), file) { thrown in
                let error = thrown as? ThemeError
                XCTAssertEqual(error?.code, entry["error"] as? String, file)
                var field: String?
                if case .color(let key)? = error { field = key }
                XCTAssertEqual(field, entry["field"] as? String, file)
            }
        }
    }

    func testEveryFixtureFileIsListed() throws {
        let listed = try (cases("valid") + cases("invalid")).compactMap { $0["file"] as? String }
        let present = try ["valid", "invalid"].flatMap { folder in
            try FileManager.default.contentsOfDirectory(atPath: fixture(folder).path).filter { !$0.hasPrefix(".") }.map { folder + "/" + $0 }
        }
        XCTAssertEqual(listed.sorted(), present.sorted())
    }

    func testOnlyARegularFileIsRead() {
        for url in [directory, directory.appendingPathComponent("missing.qnotchtheme")] {
            XCTAssertThrowsError(try NotchTheme(contentsOf: url)) { XCTAssertEqual($0 as? ThemeError, .read) }
        }
    }

    func testBuiltInStylesAreTheSharedFiles() throws {
        XCTAssertEqual(Set(NotchTheme.builtIn.keys), ["midnight", "lagoon", "ember", "orchid", "graphite"])
        for (id, name) in [("midnight", "Midnight"), ("lagoon", "Lagoon"), ("ember", "Ember"), ("orchid", "Orchid"), ("graphite", "Graphite")] {
            let theme = try XCTUnwrap(NotchTheme.builtIn[id], id)
            let file = try String(contentsOf: root.appendingPathComponent("themes/\(id).json"), encoding: .utf8)
            XCTAssertEqual(theme.name, name)
            XCTAssertEqual(theme.text, file.replacingOccurrences(of: "\r\n", with: "\n"), id)
        }
    }

    // MARK: Saved selection

    func testSavedSelection() throws {
        for json in ["{}", #"{"style":"neon"}"#, #"{"style":"Midnight"}"#, #"{"style":3}"#] {
            let settings = try JSONDecoder().decode(GeneralSettings.self, from: Data(json.utf8))
            XCTAssertEqual(settings, GeneralSettings(), json)
            XCTAssertEqual(settings.style, "default", json)
        }
        for style in ["default", "midnight", "lagoon", "ember", "orchid", "graphite", "custom"] {
            var settings = GeneralSettings()
            settings.style = style
            XCTAssertEqual(try JSONDecoder().decode(GeneralSettings.self, from: JSONEncoder().encode(settings)).style, style)
        }
    }

    @MainActor
    func testMissingOrDamagedCustomFileStartsAsDefault() throws {
        XCTAssertEqual(makeShell { $0.style = "custom" }.style, "default")
        XCTAssertNil(Palette.style)
        let damaged = Data(#"{"version":1}"#.utf8)
        try damaged.write(to: custom)
        let shell = makeShell()
        XCTAssertEqual(shell.style, "default")
        XCTAssertNil(shell.customTheme)
        XCTAssertNil(shell.surface.gradient)
        XCTAssertEqual(try Data(contentsOf: custom), damaged, "The file stays")
    }

    @MainActor
    func testASavedStyleIsThereAtLaunch() throws {
        XCTAssertEqual(makeShell { $0.style = "lagoon" }.style, "lagoon")
        XCTAssertEqual(Palette.style, NotchTheme.builtIn["lagoon"])
        let theme = try NotchTheme(contentsOf: fixture("valid/plain.qnotchtheme"))
        try theme.write(to: custom)
        let shell = makeShell { $0.style = "custom" }
        XCTAssertEqual(shell.style, "custom")
        XCTAssertEqual(Palette.style, theme)
    }

    @MainActor
    func testDiagnosticRunsStartWithDefault() {
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = false }
        XCTAssertEqual(makeShell { $0.style = "ember" }.style, "default")
        XCTAssertNil(Palette.style)
    }

    @MainActor
    func testDiagnosticRunsLeaveTheCustomFileOut() throws {
        let theme = try NotchTheme(contentsOf: fixture("valid/darkest.qnotchtheme"))
        try theme.write(to: custom)
        let bytes = try Data(contentsOf: custom)
        do {
            Runtime.diagnostics = true
            defer { Runtime.diagnostics = false }
            let shell = makeShell { $0.style = "custom" }
            XCTAssertEqual(shell.style, "default")
            XCTAssertNil(shell.customTheme)
            XCTAssertNil(Palette.style)
            let settings = SettingsController(shell: shell, selected: "appearance")
            settings.select("appearance", animated: false)
            let page = try XCTUnwrap(settings.window.contentView)
            XCTAssertNotNil(find("style-default", in: page))
            XCTAssertNil(find("style-custom", in: page))
            let outline = Outline.text(for: page)
            XCTAssertFalse(outline.contains("style-custom"), outline)
            XCTAssertFalse(outline.contains(theme.name), outline)
        }
        XCTAssertEqual(try Data(contentsOf: custom), bytes, "The file stays")

        // The next regular launch has the saved Custom style again.
        let shell = makeShell()
        XCTAssertEqual(shell.style, "custom")
        XCTAssertEqual(shell.customTheme, theme)
        XCTAssertEqual(Palette.style, theme)
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        XCTAssertEqual((find("style-custom", in: settings.window.contentView) as? StyleTile)?.name, theme.name)
    }

    func testSetupCodesLeaveTheStyleAlone() throws {
        func snapshot(_ general: GeneralSettings) -> SetupCode.Snapshot {
            SetupCode.Snapshot(general: general, gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                               notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings())
        }
        var sender = GeneralSettings(), receiver = GeneralSettings()
        sender.accent = GeneralSettings.accents[2]
        let plain = SetupCode.export(snapshot(sender))
        sender.style = "midnight"
        XCTAssertEqual(SetupCode.export(snapshot(sender)), plain)
        receiver.style = "custom"
        let applied = try SetupCode.read(plain, current: snapshot(receiver), modules: []).result.general
        XCTAssertEqual(applied.style, "custom")
        XCTAssertEqual(applied.accent, sender.accent)
    }

    // MARK: Import and export

    @MainActor
    func testImportReplacesCustomAndAFailureChangesNothing() throws {
        let shell = makeShell { $0.accent = GeneralSettings.accents[0] }
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        func problem() -> String? {
            find("style-error", in: page).flatMap { $0.isHiddenOrHasHiddenAncestor ? nil : ($0 as? NSTextField)?.stringValue }
        }
        XCTAssertNil(find("style-custom", in: page))

        let first = try NotchTheme(contentsOf: fixture("valid/plain.qnotchtheme"))
        settings.importTheme(from: fixture("valid/other-spelling.qnotchtheme"))
        XCTAssertEqual(shell.style, "custom")
        XCTAssertEqual(saved().style, "custom")
        XCTAssertEqual(Palette.style, first)
        XCTAssertEqual(try String(contentsOf: custom, encoding: .utf8), first.text, "Custom is kept in the canonical form")
        XCTAssertNil(problem())
        XCTAssertEqual((find("style-custom", in: page) as? StyleTile)?.isChosen, true)

        func unchanged(_ what: String) {
            XCTAssertEqual(shell.style, "custom", what)
            XCTAssertEqual(saved().style, "custom", what)
            XCTAssertEqual(Palette.style, first, what)
            XCTAssertEqual(try? Data(contentsOf: custom), Data(first.text.utf8), what)
        }
        settings.importTheme(from: nil)
        unchanged("cancel")
        XCTAssertNil(problem())
        for (file, text) in [("invalid/empty.qnotchtheme", "This is not a QNotch theme."), ("invalid/size-8193.qnotchtheme", "This file is too large for a theme."),
                             ("invalid/color-accent-dim.qnotchtheme", "This theme has a color QNotch cannot use (accent)."),
                             ("missing.qnotchtheme", "Could not read this file.")] {
            settings.importTheme(from: fixture(file))
            unchanged(file)
            XCTAssertEqual(problem(), text)
        }
        // The data directory takes no new file, so neither the write nor the replace can happen.
        try FileManager.default.setAttributes([.posixPermissions: 0o555], ofItemAtPath: directory.path)
        settings.importTheme(from: fixture("valid/darkest.qnotchtheme"))
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: directory.path)
        unchanged("failed write")
        XCTAssertEqual(problem(), "Could not save this theme.")
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: directory.path).filter { $0.contains("qnotchtheme") }, ["custom.qnotchtheme"], "Nothing is left beside it")

        // The next choice takes the error away; Custom stays for later, and a new import replaces it.
        (find("style-default", in: page) as? StyleTile)?.performClick(nil)
        XCTAssertNil(problem())
        XCTAssertEqual(shell.style, "default")
        XCTAssertNotNil(find("style-custom", in: page))
        settings.importTheme(from: fixture("valid/darkest.qnotchtheme"))
        XCTAssertEqual(Palette.style?.name, "Pitch-Black 2")
        XCTAssertEqual((find("style-custom", in: page) as? StyleTile)?.name, "Pitch-Black 2")
        XCTAssertEqual(saved().accent, GeneralSettings.accents[0])
    }

    @MainActor
    func testExportWritesTheStyleOnScreen() throws {
        let shell = makeShell { $0.style = "orchid" }
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let file = directory.appendingPathComponent("QNotch Orchid.qnotchtheme")
        settings.exportTheme(to: nil)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
        settings.exportTheme(to: file)
        XCTAssertEqual(try NotchTheme(contentsOf: file), NotchTheme.builtIn["orchid"])
        settings.exportTheme(to: directory.appendingPathComponent("missing/theme.qnotchtheme"))
        XCTAssertEqual((find("style-error", in: settings.window.contentView) as? NSTextField)?.stringValue, "Could not export this theme.")
        XCTAssertEqual(shell.style, "orchid")
    }

    // MARK: Picker

    @MainActor
    func testTilesApplySaveAndGoBackToDefault() throws {
        let shell = makeShell { $0.accent = GeneralSettings.accents[3] }
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        let accentLabel = try XCTUnwrap(views(in: page).first { ($0 as? NSTextField)?.stringValue == "Accent color" })
        func colors() -> [NSColor] { [Palette.surface, Palette.card, Palette.raised, Palette.stroke, Palette.strokeStrong, Palette.outline, Palette.accent, Palette.accentHover, Palette.accentSoft] }
        let standard = colors()
        for style in NotchTheme.builtInStyles + ["default"] {
            let tile = try XCTUnwrap(find("style-" + style, in: page) as? StyleTile, style)
            tile.performClick(nil)
            XCTAssertEqual(shell.style, style)
            XCTAssertEqual(saved().style, style)
            XCTAssertEqual(saved().accent, GeneralSettings.accents[3])
            XCTAssertEqual(views(in: page).compactMap { $0 as? StyleTile }.filter(\.isChosen).map(\.style), [style])
            XCTAssertEqual(accentLabel.isHiddenOrHasHiddenAncestor, style != "default", style)
            XCTAssertEqual(find("style-export", in: page)?.isHidden, style == "default", style)
            XCTAssertTrue(find("style-" + style, in: page) === tile, "The page is not built again, so the focus stays")
        }
        XCTAssertEqual(colors(), standard)

        // The selected tile saves nothing.
        let file = directory.appendingPathComponent("general.json")
        try FileManager.default.removeItem(at: file)
        (find("style-default", in: page) as? StyleTile)?.performClick(nil)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
    }

    @MainActor
    func testPageOrderAndOutline() throws {
        let shell = makeShell { $0.style = "midnight" }
        try shell.importTheme(from: fixture("valid/plain.qnotchtheme"))
        shell.chooseStyle("midnight")
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let lines = Outline.text(for: try XCTUnwrap(settings.window.contentView)).split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
        let ids = ["style-export", "style-import", "style-default", "style-midnight", "style-lagoon", "style-ember", "style-orchid", "style-graphite", "style-custom"]
        let found = lines.compactMap { line in ids.first { line.contains("#" + $0) } }
        XCTAssertEqual(found, ids, lines.joined(separator: "\n"))
        let toggles = lines.filter { $0.hasPrefix("[Toggle]") && $0.contains("#style-") }
        XCTAssertEqual(toggles.filter { $0.contains("checked") }.count, 1, toggles.joined(separator: "\n"))
        XCTAssertTrue(toggles.contains { $0.contains("#style-midnight") && $0.contains("checked") })
        XCTAssertTrue(toggles.contains { $0.contains("\"Test, custom\"") })
    }

    @MainActor
    func testKeyboardMovesTheFocusAndChoosesWithSpaceOrReturn() throws {
        var chosen: [String] = []
        let picker = StylePicker(width: 460, choose: { chosen.append($0) }, importing: {}, exporting: {})
        picker.show("default", custom: NotchTheme.builtIn["ember"])
        picker.widthAnchor.constraint(equalToConstant: 460).isActive = true
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 300), styleMask: [.titled], backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        embed(picker, in: try XCTUnwrap(window.contentView))
        window.layoutIfNeeded()
        let tiles = try XCTUnwrap(views(in: picker).compactMap { $0 as? StyleTiles }.first)
        XCTAssertEqual(tiles.accessibilityRole(), .radioGroup)
        func press(_ key: String, _ code: UInt16, repeated: Bool = false) throws {
            let event = try XCTUnwrap(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: window.windowNumber, context: nil,
                                                       characters: key, charactersIgnoringModifiers: key, isARepeat: repeated, keyCode: code))
            window.firstResponder?.keyDown(with: event)
        }
        func focused() -> String? { (window.firstResponder as? StyleTile)?.style }
        XCTAssertEqual(tiles.tiles.filter(\.canBecomeKeyView).map(\.style), ["default"], "One tab stop: the selected tile")
        XCTAssertTrue(window.makeFirstResponder(tiles.tiles[0]))
        try press("\u{F702}", 123)
        XCTAssertEqual(focused(), "default", "No wrap-around")
        try press("\u{F703}", 124)
        XCTAssertEqual(focused(), "midnight")
        XCTAssertEqual(tiles.tiles.filter(\.canBecomeKeyView).map(\.style), ["midnight"])
        try press("\u{F701}", 125)
        XCTAssertEqual(focused(), "custom", "The tile below it: five in a line")
        try press("\u{F701}", 125)
        XCTAssertEqual(chosen, [], "An arrow only moves the focus")
        try press(" ", 49)
        try press(" ", 49, repeated: true)
        try press("\r", 36)
        XCTAssertEqual(chosen, ["custom", "custom"])
        XCTAssertEqual(focused(), "custom")

        let tile = try XCTUnwrap(tiles.tiles.first)
        XCTAssertEqual(tile.accessibilityRole(), .radioButton)
        XCTAssertEqual(tile.accessibilityLabel(), "Default")
        XCTAssertEqual(tile.accessibilityValue() as? Int, 1)
        XCTAssertTrue(tile.accessibilityPerformPress())
        XCTAssertEqual(chosen, ["custom", "custom", "default"], "One press, one choice")
        tile.isEnabled = false
        XCTAssertFalse(tile.accessibilityPerformPress())
        XCTAssertEqual(chosen, ["custom", "custom", "default"], "A disabled tile refuses the press")
        tile.isEnabled = true
        // Every tile lies inside the picker, so none is cut off.
        XCTAssertTrue(tiles.tiles.allSatisfy { picker.bounds.contains(picker.convert($0.bounds, from: $0)) })
    }

    // MARK: Surfaces

    @MainActor
    func testSurfacesUseTheStyle() throws {
        let shell = makeShell()
        let theme = try XCTUnwrap(NotchTheme.builtIn["midnight"])
        let opacity = NSWorkspace.shared.accessibilityDisplayShouldReduceTransparency ? 1 : CGFloat(theme.opacity) / 100
        let fill = [theme.top, theme.bottom].map { Palette.color($0, alpha: opacity).cgColor }
        for (layout, housing) in [(SnapshotViews.notchedDisplay, true), (SnapshotViews.virtualDisplay, false)] {
            try shell.withDiagnosticLayout(layout) {
                defer { shell.close(restoreFocus: false) }
                shell.chooseStyle("default")
                shell.open(keyboard: false, recordAction: false)
                // An open panel changes too.
                shell.chooseStyle("midnight")
                XCTAssertTrue(shell.state.expanded)
                let content = shell.panel.contentView
                XCTAssertTrue(views(in: content).contains { ($0 as? FillView)?.fill == Palette.color(theme.card) && ($0 as? FillView)?.stroke == Palette.color(theme.border) })
                XCTAssertEqual((find("tab-home", in: content) as? NSButton)?.contentTintColor, Palette.color(theme.accent))
                let gradient = try XCTUnwrap(shell.surface.gradient)
                XCTAssertEqual(gradient.fill.colors as? [CGColor], fill)
                XCTAssertEqual(shell.surface.housing, housing)
                XCTAssertEqual(gradient.housing.isHidden, !housing)

                // The gradient ends with the panel, and starts at its top or where the camera housing's black ends.
                let shape = shell.surface.local(shell.surface.shapeRect), height = gradient.fill.bounds.height
                XCTAssertEqual(gradient.fill.endPoint.y * height, shape.minY, accuracy: 0.01)
                XCTAssertEqual(gradient.fill.startPoint.y * height, shape.maxY - (housing ? shell.surface.band + 24 : 0), accuracy: 0.01)
                if housing {
                    XCTAssertEqual(gradient.housing.frame.maxY, shape.maxY, accuracy: 0.01)
                    XCTAssertEqual(gradient.housing.frame.height, shell.surface.band + 24, accuracy: 0.01)
                    let solid = try XCTUnwrap(gradient.housing.locations?[1])
                    XCTAssertEqual(CGFloat(solid.doubleValue) * gradient.housing.frame.height, shell.surface.band, accuracy: 0.01)
                }
                shell.chooseStyle("default")
                XCTAssertNil(shell.surface.gradient)
                XCTAssertFalse(views(in: shell.panel.contentView).contains { ($0 as? FillView)?.fill == Palette.color(theme.card) })
            }
        }
    }

    @MainActor
    func testASatelliteUsesTheStyle() throws {
        let shell = makeShell { $0.style = "ember" }
        let theme = try XCTUnwrap(NotchTheme.builtIn["ember"])
        let satellite = Satellite(shell: shell, displayID: 0, layout: SnapshotViews.virtualDisplay)
        defer { satellite.remove() }
        XCTAssertEqual((satellite.surface.gradient?.fill.colors as? [CGColor])?.first?.components, Palette.color(theme.top).cgColor.components)
        shell.chooseStyle("default")
        satellite.update(layout: SnapshotViews.virtualDisplay)
        XCTAssertNil(satellite.surface.gradient)
    }

    @MainActor
    func testSettingsAndExportsKeepDefaultColors() {
        let standard = [Palette.surface, Palette.card, Palette.stroke, Palette.accent]
        Palette.style = NotchTheme.builtIn["orchid"]
        XCTAssertNotEqual([Palette.surface, Palette.card, Palette.stroke, Palette.accent], standard)
        XCTAssertEqual(Palette.plain { [Palette.surface, Palette.card, Palette.stroke, Palette.accent] }, standard)
        XCTAssertFalse(Palette.isPlain)
    }
}
