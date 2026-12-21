import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// Liquid Glass on the Mac (spec/themes.md, Liquid Glass (macOS)): the style, when it cannot show, storage and the colors
/// on the glass. What macOS draws is its own; these checks cover what QNotch decides around it.
final class LiquidGlassTests: XCTestCase {
    private var directory = FileManager.default.temporaryDirectory
    private var shells: [ShellController] = []

    override func setUpWithError() throws {
        _ = NSApplication.shared
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-liquid-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }
    override func tearDown() {
        shells.forEach { $0.stop() }
        shells = []
        Palette.style = nil
        Palette.liquid = nil
        Palette.accentOverride = nil
        Motion.userReduced = false
        DisplayOptions.reduceTransparencyOverride = nil
        DisplayOptions.increaseContrastOverride = nil
        try? FileManager.default.removeItem(at: directory)
    }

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
    private func saved() -> GeneralSettings { SettingsStore(directory: directory).load("general", default: GeneralSettings()) }
    private func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }
    private func find(_ id: String, in view: NSView?) -> NSView? { views(in: view).first { $0.identifier?.rawValue == id } }
    private func hex(_ color: NSColor?) -> String? {
        guard let color = color?.usingColorSpace(.sRGB) else { return nil }
        return String(format: "#%02X%02X%02X", Int(round(color.redComponent * 255)), Int(round(color.greenComponent * 255)), Int(round(color.blueComponent * 255)))
    }
    /// `color` as a view in `appearance` draws it.
    private func resolved(_ color: NSColor, in appearance: NSAppearance?) -> NSColor {
        var result = color
        (appearance ?? NSAppearance(named: .aqua)!).performAsCurrentDrawingAppearance { result = NSColor(cgColor: color.cgColor) ?? color }
        return result
    }

    // MARK: Core

    func testReasonsAreCheckedInTheirOrder() {
        XCTAssertNil(LiquidGlass.reason(available: true, reduceTransparency: false, increaseContrast: false, failed: false))
        XCTAssertEqual(LiquidGlass.reason(available: false, reduceTransparency: true, increaseContrast: true, failed: true), .os)
        XCTAssertEqual(LiquidGlass.reason(available: true, reduceTransparency: true, increaseContrast: true, failed: true), .transparency)
        XCTAssertEqual(LiquidGlass.reason(available: true, reduceTransparency: false, increaseContrast: true, failed: true), .contrast)
        XCTAssertEqual(LiquidGlass.reason(available: true, reduceTransparency: false, increaseContrast: false, failed: true), .failed)
        XCTAssertEqual(L.t(LiquidGlass.Reason.transparency.textID), "Reduce transparency is on, so Frost shows instead.")
        XCTAssertEqual(L.t(LiquidGlass.Reason.contrast.textID), "Increase contrast is on, so Frost shows instead.")
        XCTAssertEqual(L.t(LiquidGlass.Reason.failed.textID), "Liquid Glass could not start, so Frost shows instead.")
        XCTAssertEqual(LiquidGlass.Reason.os.textID, LiquidGlass.Reason.failed.textID)
    }

    func testTheSavedValueIsKnownAndOtherSpellingsAreDefault() throws {
        XCTAssertEqual(NotchTheme.knownStyle("liquid-glass"), "liquid-glass")
        for json in [#"{"style":"liquid-glass"}"#] {
            XCTAssertEqual(try JSONDecoder().decode(GeneralSettings.self, from: Data(json.utf8)).style, "liquid-glass")
        }
        for value in ["Liquid-Glass", "liquidglass", "LiquidGlass", "liquid_glass", "liquid"] {
            XCTAssertEqual(NotchTheme.knownStyle(value), "default", value)
        }
        XCTAssertNil(NotchTheme.collectionIndex("liquid-glass"))
        XCTAssertNil(NotchTheme.builtIn["liquid-glass"], "It is no theme file")
    }

    func testToneFollowsTheAppearanceName() {
        for name in [NSAppearance.Name.darkAqua, .vibrantDark, .accessibilityHighContrastDarkAqua, .accessibilityHighContrastVibrantDark] {
            XCTAssertEqual(LiquidGlass.Tone(appearanceName: name.rawValue), .dark, name.rawValue)
        }
        for name in [NSAppearance.Name.aqua, .vibrantLight, .accessibilityHighContrastAqua, .accessibilityHighContrastVibrantLight] {
            XCTAssertEqual(LiquidGlass.Tone(appearanceName: name.rawValue), .light, name.rawValue)
        }
    }

    /// The same colors as Windows (spec/themes.md, Readable): text, cards, controls and hairlines on each glass.
    func testColorsAreTheReadableTable() {
        let dark = LiquidGlass.colors(.dark), light = LiquidGlass.colors(.light)
        XCTAssertEqual(dark.text.map(\.hex), ["#FFFFFF", "#F1F2F4", "#EBECEE"])
        XCTAssertEqual(light.text.map(\.hex), ["#0A0A0C", "#1E1F23", "#292B30"])
        XCTAssertEqual([dark.accent.hex, dark.onAccent.hex, light.accent.hex, light.onAccent.hex], ["#F1F3F5", "#0B0B0D", "#1B1C1F", "#FFFFFF"])
        XCTAssertEqual([dark.card, dark.cardHover, light.card, light.cardHover], [0.05, 0.07, 0.30, 0.42])
        XCTAssertEqual([dark.control, dark.controlHover, dark.controlPressed], [0.05, 0.08, 0.11])
        XCTAssertEqual([light.control, light.controlHover, light.controlPressed], [0.05, 0.08, 0.12])
        XCTAssertEqual([dark.ink.hex, light.ink.hex], ["#FFFFFF", "#000000"])
        XCTAssertEqual([dark.hairline, light.hairline], [0.06, 0.05])
        XCTAssertEqual([dark.raised.hex, light.raised.hex], ["#1B1C1E", "#F1F2F4"])
        // Cards are white on both glasses: a lighter place, also on light glass.
        Palette.liquid = .light
        XCTAssertEqual(hex(resolved(Palette.card, in: NSAppearance(named: .aqua))), "#FFFFFF")
        XCTAssertEqual(resolved(Palette.card, in: NSAppearance(named: .aqua)).alphaComponent, 0.30, accuracy: 0.001)
    }

    /// Light glass draws near-black text, except on the black strip beside a camera housing, where dark glass's colors read.
    func testLightGlassKeepsWhiteTextOnTheStrip() {
        Palette.liquid = .light
        XCTAssertTrue(Palette.isLight)
        XCTAssertEqual(Palette.appearance?.name, .aqua)
        XCTAssertEqual(hex(resolved(Palette.textPrimary, in: NSAppearance(named: .aqua))), "#0A0A0C")
        XCTAssertEqual(hex(resolved(Palette.textTertiary, in: NSAppearance(named: .darkAqua))), "#292B30", "The system's dark mode does not change it")
        XCTAssertEqual(hex(resolved(Palette.textPrimary, in: Palette.onStrip)), "#FFFFFF")
        XCTAssertEqual(hex(resolved(Palette.textTertiary, in: Palette.onStrip)), "#EBECEE")
        XCTAssertEqual(hex(resolved(Palette.accent, in: Palette.onStrip)), "#F1F3F5")
        Palette.liquid = .dark
        XCTAssertFalse(Palette.isLight)
        XCTAssertEqual(hex(resolved(Palette.textPrimary, in: NSAppearance(named: .aqua))), "#FFFFFF")
        Palette.liquid = nil
        XCTAssertEqual(hex(resolved(Palette.textPrimary, in: NSAppearance(named: .aqua))), "#F4F4F7", "Default's text again")
    }

    // MARK: Shell

    @MainActor
    func testTheTileComesAfterFrostAndOneClickAppliesIt() throws {
        try XCTSkipUnless(LiquidBackdrop.isAvailable, "macOS 26 or later")
        let shell = makeShell { $0.style = "midnight" }
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        let order = views(in: page).compactMap { ($0 as? StyleTile)?.style }
        let frost = try XCTUnwrap(order.firstIndex(of: "frost"))
        XCTAssertEqual(order[frost + 1], "liquid-glass", order.joined(separator: ", "))
        let tile = try XCTUnwrap(find("style-liquid-glass", in: page) as? StyleTile)
        XCTAssertEqual(tile.accessibilityLabel(), "Liquid Glass")
        tile.performClick(nil)
        XCTAssertEqual(shell.style, "liquid-glass")
        XCTAssertEqual(saved().style, "liquid-glass")
        XCTAssertNotNil(Palette.liquid)
        XCTAssertNil(Palette.style, "No theme is painted with it")
        XCTAssertNil(shell.theme("liquid-glass"))
        XCTAssertEqual(find("style-export", in: page)?.isHidden, true, "Export is hidden while it is selected")
        XCTAssertFalse(shell.canExport)
        XCTAssertThrowsError(try shell.exportTheme(to: directory.appendingPathComponent("x.qnotchtheme")))
        XCTAssertEqual(find("liquid-glass-reason", in: page)?.isHidden ?? true, true)
        XCTAssertEqual(views(in: page).compactMap { $0 as? StyleTile }.filter(\.isChosen).map(\.style), ["liquid-glass"])

        // The surface wears the system's glass and nothing of its own.
        XCTAssertNotNil(shell.surface.liquidBackdrop)
        XCTAssertNil(shell.surface.gradient)
        XCTAssertNil(shell.surface.edges)
        XCTAssertNil(shell.surface.outlineColor)
        // Another tile takes it away again.
        (find("style-frost", in: page) as? StyleTile)?.performClick(nil)
        XCTAssertNil(Palette.liquid)
        XCTAssertNil(shell.surface.liquidBackdrop)
        XCTAssertEqual(Palette.style, NotchTheme.builtIn["frost"])
    }

    @MainActor
    func testFrostStandsInWithItsReasonAndTheStyleStays() throws {
        try XCTSkipUnless(LiquidBackdrop.isAvailable, "macOS 26 or later")
        DisplayOptions.reduceTransparencyOverride = false
        DisplayOptions.increaseContrastOverride = false
        let shell = makeShell { $0.style = "liquid-glass" }
        // The shell's own Settings, which it tells when a display option changes.
        let settings = shell.makeSettings()
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        func line() -> String? {
            find("liquid-glass-reason", in: page).flatMap { $0.isHiddenOrHasHiddenAncestor ? nil : ($0 as? NSTextField)?.stringValue }
        }
        XCTAssertNotNil(Palette.liquid)
        XCTAssertNil(line())
        for (transparency, contrast, text) in [(true, false, "Reduce transparency is on, so Frost shows instead."),
                                               (false, true, "Increase contrast is on, so Frost shows instead."),
                                               (true, true, "Reduce transparency is on, so Frost shows instead.")] {
            DisplayOptions.reduceTransparencyOverride = transparency
            DisplayOptions.increaseContrastOverride = contrast
            shell.displayOptionsChanged()
            XCTAssertNil(Palette.liquid, text)
            XCTAssertEqual(Palette.style, NotchTheme.builtIn["frost"], text)
            XCTAssertNil(shell.surface.liquidBackdrop, text)
            XCTAssertEqual(shell.style, "liquid-glass", "The style stays selected")
            XCTAssertEqual(saved().style, "liquid-glass")
            XCTAssertEqual(line(), text)
            XCTAssertEqual(find("style-export", in: page)?.isHidden, true, "Frost standing in is not exported")
            XCTAssertEqual(views(in: page).compactMap { $0 as? StyleTile }.filter(\.isChosen).map(\.style), ["liquid-glass"])
        }
        // It comes back by itself.
        DisplayOptions.reduceTransparencyOverride = false
        DisplayOptions.increaseContrastOverride = false
        shell.displayOptionsChanged()
        XCTAssertNotNil(Palette.liquid)
        XCTAssertNil(Palette.style)
        XCTAssertNotNil(shell.surface.liquidBackdrop)
        XCTAssertNil(line())

        shell.liquidFailed = true
        shell.displayOptionsChanged()
        XCTAssertEqual(line(), "Liquid Glass could not start, so Frost shows instead.")
        XCTAssertEqual(Palette.style, NotchTheme.builtIn["frost"])
    }

    @MainActor
    func testTheWingsBesideAHousingStandOnBlack() throws {
        try XCTSkipUnless(LiquidBackdrop.isAvailable, "macOS 26 or later")
        let shell = makeShell { $0.style = "liquid-glass" }
        shell.withDiagnosticLayout(SnapshotViews.notchedDisplay) {
            for stack in [shell.status.leading, shell.status.trailing] { XCTAssertEqual(stack.appearance?.name, .vibrantDark) }
        }
        shell.withDiagnosticLayout(SnapshotViews.virtualDisplay) {
            for stack in [shell.status.leading, shell.status.trailing] { XCTAssertNil(stack.appearance, "On the glass they follow it") }
        }
    }

    @MainActor
    func testDiagnosticRunsAndSetupCodesLeaveItOut() throws {
        Runtime.diagnostics = true
        let diagnostic = makeShell { $0.style = "liquid-glass" }
        Runtime.diagnostics = false
        XCTAssertEqual(diagnostic.style, "default")
        XCTAssertNil(Palette.liquid)
        XCTAssertNil(diagnostic.surface.liquidBackdrop)

        func snapshot(_ general: GeneralSettings) -> SetupCode.Snapshot {
            SetupCode.Snapshot(general: general, gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                               notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings())
        }
        var sender = GeneralSettings(), receiver = GeneralSettings()
        let plain = SetupCode.export(snapshot(sender))
        sender.style = "liquid-glass"
        XCTAssertEqual(SetupCode.export(snapshot(sender)), plain, "A setup code never carries it")
        receiver.style = "liquid-glass"
        XCTAssertEqual(try SetupCode.read(plain, current: snapshot(receiver), modules: []).result.general.style, "liquid-glass")
    }
}
