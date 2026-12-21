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
        DisplayOptions.reduceTransparencyOverride = nil
        DisplayOptions.increaseContrastOverride = nil
        GlassBackdrop.isAvailable = GlassBackdrop.defaultAvailability
        try? FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: directory.path)
        try? FileManager.default.removeItem(at: directory)
    }

    private func cases(_ key: String, in folder: String = "") throws -> [[String: Any]] {
        let file = fixtures.appendingPathComponent(folder).appendingPathComponent("cases.json")
        let all = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: file)) as? [String: Any])
        return try XCTUnwrap(all[key] as? [[String: Any]])
    }
    private func fixture(_ file: String) -> URL { fixtures.appendingPathComponent(file) }
    private func pack(_ file: String) -> URL { fixtures.appendingPathComponent("packs").appendingPathComponent(file) }

    private var custom: URL { directory.appendingPathComponent("custom.qnotchtheme") }
    private var collection: URL { directory.appendingPathComponent("collection.qnotchpack") }

    /// The theme a fixture's `theme` object lists, by the same rules.
    private func listedTheme(_ expected: [String: Any], _ theme: NotchTheme, _ file: String) {
        XCTAssertEqual(theme.version, expected["version"] as? Int, file)
        XCTAssertEqual(theme.name, expected["name"] as? String, file)
        XCTAssertEqual(theme.opacity, expected["opacity"] as? Int, file)
        XCTAssertEqual([theme.top, theme.bottom, theme.card, theme.border, theme.accent].map(\.hex),
                       ["top", "bottom", "card", "border", "accent"].map { expected[$0] as? String ?? "" }, file)
        XCTAssertEqual(theme.glass.map { [$0.rimStart.hex, $0.rimEnd.hex, String($0.sheen), "glass"] },
                       expected["material"].map { _ in ["rimStart", "rimEnd", "sheen", "material"].map { "\(expected[$0] ?? "")" } }, file)
    }
    private func saved() -> GeneralSettings { SettingsStore(directory: directory).load("general", default: GeneralSettings()) }

    /// A shell on this test's directory with no modules and one Home card.
    private func makeShell(_ change: (inout GeneralSettings) -> Void = { _ in }) -> ShellController {
        seed(change)
        return launch()
    }

    /// Saves this test's settings (no modules, reduced motion) with `change`, as a regular run would have left them.
    private func seed(_ change: (inout GeneralSettings) -> Void = { _ in }) {
        let store = SettingsStore(directory: directory)
        var settings = store.load("general", default: GeneralSettings())
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        change(&settings)
        XCTAssertTrue(store.save("general", settings))
    }

    /// A shell on this test's directory with one Home card, from what is saved there now; nothing is written first.
    private func launch() -> ShellController {
        let shell = ShellController(store: SettingsStore(directory: directory), renderOnly: true)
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
            listedTheme(expected, theme, file)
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
        for folder in ["", "packs"] {
            let listed = try (cases("valid", in: folder) + cases("invalid", in: folder)).compactMap { $0["file"] as? String }
            let present = try ["valid", "invalid"].flatMap { kind in
                try FileManager.default.contentsOfDirectory(atPath: fixtures.appendingPathComponent(folder).appendingPathComponent(kind).path)
                    .filter { !$0.hasPrefix(".") }.map { kind + "/" + $0 }
            }
            XCTAssertEqual(listed.sorted(), present.sorted(), folder)
        }
    }

    func testEveryCollectionFixtureReadsAsListed() throws {
        for entry in try cases("valid", in: "packs") {
            let file = try XCTUnwrap(entry["file"] as? String), expected = try XCTUnwrap(entry["themes"] as? [[String: Any]])
            let collection = try ThemeCollection(contentsOf: pack(file))
            XCTAssertEqual(collection.themes.count, expected.count, file)
            for (theme, listed) in zip(collection.themes, expected) { listedTheme(listed, theme, file) }
            XCTAssertEqual(try ThemeCollection(data: Data(collection.text.utf8)), collection, file + " round trip")
        }
        for entry in try cases("invalid", in: "packs") {
            let file = try XCTUnwrap(entry["file"] as? String)
            XCTAssertThrowsError(try ThemeCollection(contentsOf: pack(file)), file) { XCTAssertEqual(($0 as? ThemeError)?.code, entry["error"] as? String, file) }
        }
        // The installed copy is canonical: writing the canonical fixture gives its own bytes.
        let one = try Data(contentsOf: pack("valid/one.qnotchpack"))
        XCTAssertEqual(Data(try ThemeCollection(data: one).text.utf8), one)
        XCTAssertThrowsError(try ThemeCollection(contentsOf: directory)) { XCTAssertEqual($0 as? ThemeError, .read) }
    }

    func testGlassValuesFollowTheSheen() throws {
        let frost = try XCTUnwrap(NotchTheme.builtIn["frost"]), glass = try XCTUnwrap(frost.glass)
        XCTAssertEqual(glass.rimAlpha, 0.35 + 0.65 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.glowAlpha, 0.25 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.pointerLight(at: 0), 0.3, accuracy: 1e-9)
        XCTAssertEqual(glass.pointerLight(at: 48), 0.15, accuracy: 1e-9)
        XCTAssertEqual(glass.pointerLight(at: 96), 0)
        XCTAssertEqual(glass.pointerLight(at: 400), 0)
        let inset = try XCTUnwrap(frost.insetOutline)
        XCTAssertEqual(inset.top, frost.border.mix(.black, 0.4))
        XCTAssertEqual(inset.bottom, frost.border.mix(glass.rimEnd, 0.2), "A gentle lower edge")
        XCTAssertNil(NotchTheme.builtIn["graphite"]?.insetOutline)
        let quiet = try NotchTheme(contentsOf: fixture("valid/glass-sheen-0.qnotchtheme")).glass
        XCTAssertEqual(quiet?.rimAlpha, 0.35)
        XCTAssertEqual(quiet?.glowAlpha, 0)

        // Reflection: the alphas at the centers, 1.25 times Wash and Highlight collapsed, and the falloff.
        XCTAssertEqual(glass.alpha(.wash), 0.20 + 0.40 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.alpha(.highlight), 0.14 + 0.30 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.alpha(.satin), 0.08 + 0.20 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.alpha(.wash, collapsed: true), 1.25 * glass.alpha(.wash), accuracy: 1e-9)
        XCTAssertEqual(glass.alpha(.highlight, collapsed: true), 1.25 * glass.alpha(.highlight), accuracy: 1e-9)
        XCTAssertEqual(glass.alpha(.satin, collapsed: true), glass.alpha(.satin), accuracy: 1e-9)
        XCTAssertEqual([glass.color(.wash), glass.color(.highlight), glass.color(.satin)], [glass.rimStart.bounded, glass.rimEnd.bounded, glass.rimStart.bounded])
        XCTAssertEqual(NotchTheme.Glass.falloff(0), 1)
        XCTAssertEqual(NotchTheme.Glass.falloff(0.5), 0.5, accuracy: 1e-9)
        XCTAssertEqual(NotchTheme.Glass.falloff(1), 0)
        XCTAssertEqual(NotchTheme.Glass.falloff(3), 0)
        // Wash at its center, the satin band's center line and edge, rising to the right at 60°.
        XCTAssertEqual(glass.reflection(x: 45, y: 0, width: 300, height: 100)[0].alpha, glass.alpha(.wash), accuracy: 1e-9)
        XCTAssertEqual(NotchTheme.Glass.distance(.satin, x: 120, y: 50, width: 300, height: 100), 0, accuracy: 1e-9)
        XCTAssertEqual(NotchTheme.Glass.distance(.satin, x: 120 + 15, y: 50 - 15 * 3.0.squareRoot(), width: 300, height: 100), 0, accuracy: 1e-9)
        let normal = NotchTheme.Glass.satinNormal
        XCTAssertEqual(NotchTheme.Glass.distance(.satin, x: 120 + 18 * normal.x, y: 50 + 18 * normal.y, width: 300, height: 100), 1, accuracy: 1e-9)

        // Edges: the catchlights reach `R = min(32, 0.5 × h)` and fall off squared; the bevel.
        XCTAssertEqual(glass.peak(.upper), 0.40 + 0.60 * 0.6, accuracy: 1e-9)
        XCTAssertEqual(glass.peak(.lower), 0.6 * glass.peak(.upper), accuracy: 1e-9)
        XCTAssertEqual(NotchTheme.Glass.catchlightRadius(height: 400), 32)
        XCTAssertEqual(NotchTheme.Glass.catchlightRadius(height: 32), 16)
        XCTAssertEqual(glass.catchlight(.upper, at: 16, height: 400), glass.peak(.upper) * 0.25, accuracy: 1e-9)
        XCTAssertEqual(glass.catchlight(.lower, at: 32, height: 400), 0)
        XCTAssertEqual(glass.color(.upper), .white)
        XCTAssertEqual(glass.color(.lower), glass.rimEnd.mix(.white, 0.6))
        XCTAssertEqual(glass.bevelColor, glass.rimEnd.mix(.white, 0.35))
        XCTAssertEqual(glass.bevelAlpha, 0.10 + 0.25 * 0.6, accuracy: 1e-9)
    }

    /// spec/themes.md, Checks: Readable light.
    func testReadableLightStaysUnderTheCap() throws {
        let cap = NotchTheme.Glass.cap
        XCTAssertEqual(cap.hex, "#44446A")
        func within(_ color: NotchTheme.Color) -> Bool { color.red <= 68 && color.green <= 68 && color.blue <= 106 }
        var glasses = NotchTheme.builtIn.values.compactMap(\.glass)
        var accents: [NotchTheme] = []
        for entry in try cases("valid") {
            let theme = try NotchTheme(contentsOf: fixture(entry["file"] as? String ?? ""))
            if let glass = theme.glass {
                glasses.append(glass)
                accents.append(theme)
            }
        }
        XCTAssertFalse(accents.isEmpty)
        for glass in glasses {
            XCTAssertTrue(within(glass.rimStart.bounded) && within(glass.rimEnd.bounded), "\(glass.rimStart.hex) \(glass.rimEnd.hex)")
        }
        XCTAssertEqual(NotchTheme.Color(red: 0xF4, green: 0xF9, blue: 0xFF).bounded.hex, "#434446", "Scaled toward black, keeping its hue")
        XCTAssertEqual(NotchTheme.Color(red: 0x20, green: 0, blue: 0xFF).bounded.blue, 106, "A channel of 0 sets no limit")
        // Text on the cap, and the glass accent of every fixture.
        XCTAssertGreaterThanOrEqual(NotchTheme.Color(red: 0xF4, green: 0xF4, blue: 0xF7).contrast(cap), 8.3)
        XCTAssertGreaterThanOrEqual(NotchTheme.Glass.secondaryText.contrast(cap), 5.1)
        XCTAssertGreaterThanOrEqual(NotchTheme.Glass.tertiaryText.contrast(cap), 3.3)
        for theme in accents + [try XCTUnwrap(NotchTheme.builtIn["frost"])] {
            let accent = try XCTUnwrap(theme.glassAccent)
            XCTAssertGreaterThanOrEqual(accent.contrast(cap), 4.5, theme.name)
            XCTAssertTrue((0...5).contains { theme.accent.mix(.white, Double($0) * 0.05) == accent }, "\(theme.name): lifted by at most 0.25")
            XCTAssertGreaterThan(NotchTheme.Color(red: 0x0B, green: 0x0B, blue: 0x0D).contrast(accent), 7)
        }
        XCTAssertEqual(NotchTheme.builtIn["frost"]?.glassAccent, NotchTheme.builtIn["frost"]?.accent, "Frost's accent is unchanged")
        // The darkest accent the file rules allow is lifted, by the least step that reads.
        let grey = NotchTheme.Color(red: 0xA2, green: 0xA1, blue: 0x9E), lifted = NotchTheme.lifted(grey)
        XCTAssertLessThan(grey.contrast(cap), 4.5)
        XCTAssertGreaterThanOrEqual(lifted.contrast(cap), 4.5)
        let step = try XCTUnwrap((1...5).first { grey.mix(.white, Double($0) * 0.05) == lifted })
        XCTAssertLessThan(grey.mix(.white, Double(step - 1) * 0.05).contrast(cap), 4.5)
        // The tint at sheen 100 and opacity 85 over white, with every light on it, stays within the cap; the center stays plain.
        let full = NotchTheme.Glass(rimStart: .white, rimEnd: .white, sheen: 100)
        let base = [52.0, 52, 80]
        for (width, height) in [(640.0, 400.0), (200.0, 32.0), (72.0, 44.0)] {
            for collapsed in [false, true] {
                for (x, y) in [(0.15, 0.0), (0.86, 0.3), (0.4, 0.5), (0.05, 0.05), (0.5, 0.95), (0.62, 0.6)] {
                    var pixel = base
                    for light in full.reflection(x: x * width, y: y * height, width: width, height: height, collapsed: collapsed) {
                        let color = [light.color.red, light.color.green, light.color.blue].map(Double.init)
                        pixel = (0..<3).map { pixel[$0] * (1 - light.alpha) + color[$0] * light.alpha }
                    }
                    XCTAssertTrue(pixel[0] <= 68.5 && pixel[1] <= 68.5 && pixel[2] <= 106.5, "\(x), \(y) of \(width)×\(height): \(pixel)")
                }
                let center = full.reflection(x: 0.62 * width, y: 0.6 * height, width: width, height: height, collapsed: collapsed)
                XCTAssertLessThan(1 - center.reduce(1) { $0 * (1 - $1.alpha) }, 0.10, "The center stays nearly plain")
            }
        }
    }

    func testOnlyARegularFileIsRead() {
        for url in [directory, directory.appendingPathComponent("missing.qnotchtheme")] {
            XCTAssertThrowsError(try NotchTheme(contentsOf: url)) { XCTAssertEqual($0 as? ThemeError, .read) }
        }
    }

    func testBuiltInStylesAreTheSharedFiles() throws {
        XCTAssertEqual(Set(NotchTheme.builtIn.keys), ["midnight", "lagoon", "ember", "orchid", "graphite", "frost"])
        for (id, name) in [("midnight", "Midnight"), ("lagoon", "Lagoon"), ("ember", "Ember"), ("orchid", "Orchid"), ("graphite", "Graphite"), ("frost", "Frost")] {
            let theme = try XCTUnwrap(NotchTheme.builtIn[id], id)
            let file = try String(contentsOf: root.appendingPathComponent("themes/\(id).json"), encoding: .utf8)
            XCTAssertEqual(theme.name, name)
            XCTAssertEqual(theme.text, file.replacingOccurrences(of: "\r\n", with: "\n"), id)
            XCTAssertEqual(theme.glass != nil, id == "frost", "Frost is the only glass built-in")
        }
    }

    // MARK: Saved selection

    func testSavedSelection() throws {
        for json in ["{}", #"{"style":"neon"}"#, #"{"style":"Midnight"}"#, #"{"style":3}"#, #"{"style":"pack-9"}"#, #"{"style":"pack-0"}"#, #"{"style":"Pack-1"}"#] {
            let settings = try JSONDecoder().decode(GeneralSettings.self, from: Data(json.utf8))
            XCTAssertEqual(settings, GeneralSettings(), json)
            XCTAssertEqual(settings.style, "default", json)
        }
        for style in ["default", "midnight", "lagoon", "ember", "orchid", "graphite", "frost", "custom", "pack-1", "pack-8"] {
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
    func testMissingDamagedOrShortCollectionStartsAsDefault() throws {
        XCTAssertEqual(makeShell { $0.style = "pack-1" }.style, "default")
        let damaged = try Data(contentsOf: pack("invalid/invalid-entry.qnotchpack"))
        try damaged.write(to: collection)
        let shell = makeShell()
        XCTAssertEqual(shell.style, "default")
        XCTAssertNil(shell.collection)
        XCTAssertNil(Palette.style)
        XCTAssertEqual(try Data(contentsOf: collection), damaged, "The file stays")

        // One theme: pack-1 is there at launch, pack-2 is beyond it.
        try Data(contentsOf: pack("valid/one.qnotchpack")).write(to: collection)
        let one = try ThemeCollection(contentsOf: collection)
        XCTAssertEqual(makeShell().style, "pack-1")
        XCTAssertEqual(Palette.style, one.themes[0])
        XCTAssertEqual(makeShell { $0.style = "pack-2" }.style, "default")
        XCTAssertNil(Palette.style)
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
        // Names no page text contains by chance, so finding one in the outline can only mean the file was read.
        let theme = try NotchTheme(data: Data(##"""
            {"version": 1, "name": "Qzxv Custom Sentinel", "top": "#201018", "bottom": "#080C10", "card": "#182028", "border": "#304050", "accent": "#80D0FF", "opacity": 95}
            """##.utf8))
        try theme.write(to: custom)
        let bytes = try Data(contentsOf: custom)
        // The eight-theme fixture (version 1 wrapper, glass entries) with every name replaced.
        var object = try XCTUnwrap(NotchTheme.object(Data(contentsOf: self.pack("valid/eight.qnotchpack"))) as? [String: Any])
        let names = (1...8).map { "Qzxv Sentinel \($0)" }
        var entries = try XCTUnwrap(object["themes"] as? [[String: Any]])
        XCTAssertEqual(entries.count, names.count)
        for index in entries.indices { entries[index]["name"] = names[index] }
        object["themes"] = entries
        let packBytes = try JSONSerialization.data(withJSONObject: object)
        try packBytes.write(to: collection)
        let pack = try ThemeCollection(contentsOf: collection)
        XCTAssertEqual(pack.themes.map(\.name), names)
        XCTAssertNotEqual(pack.themes[0], pack.themes[1])
        let sentinels = [theme.name] + pack.themes.map(\.name) + ["Qzxv", "Sentinel"]
        let expected: [String: NotchTheme] = ["custom": theme, "pack-2": pack.themes[1]]

        for choice in ["custom", "pack-2"] {
            seed { $0.style = choice }
            do {
                Runtime.diagnostics = true
                defer { Runtime.diagnostics = false }
                let shell = launch()
                XCTAssertEqual(shell.style, "default", choice)
                XCTAssertNil(shell.customTheme, choice)
                XCTAssertNil(shell.collection, choice)
                XCTAssertNil(Palette.style, choice)
                let settings = SettingsController(shell: shell, selected: "appearance")
                settings.select("appearance", animated: false)
                let page = try XCTUnwrap(settings.window.contentView)
                XCTAssertNotNil(find("style-default", in: page), choice)
                XCTAssertNotNil(find("style-frost", in: page), choice)
                XCTAssertNil(find("style-custom", in: page), choice)
                XCTAssertNil(find("style-pack-1", in: page), choice)
                XCTAssertNil(find("style-pack-2", in: page), choice)
                let outline = Outline.text(for: page)
                XCTAssertFalse(outline.contains("style-custom") || outline.contains("style-pack"), outline)
                for name in sentinels { XCTAssertFalse(outline.localizedCaseInsensitiveContains(name), "\(choice): \(name)") }
            }
            // The run wrote nothing: both files and the saved choice are as they were.
            XCTAssertEqual(try Data(contentsOf: custom), bytes, "\(choice): the Custom file stays")
            XCTAssertEqual(try Data(contentsOf: collection), packBytes, "\(choice): the collection stays")
            XCTAssertEqual(saved().style, choice, "The diagnostics run kept the saved choice")

            // The next regular launch, from what is saved and with nothing written first, has the saved style again.
            let want = try XCTUnwrap(expected[choice])
            let shell = launch()
            XCTAssertEqual(shell.style, choice)
            XCTAssertEqual(shell.customTheme, theme, choice)
            XCTAssertEqual(shell.collection, pack, choice)
            XCTAssertEqual(Palette.style, want, choice)
            let settings = SettingsController(shell: shell, selected: "appearance")
            settings.select("appearance", animated: false)
            let page = settings.window.contentView
            XCTAssertEqual((find("style-custom", in: page) as? StyleTile)?.name, theme.name, choice)
            XCTAssertEqual((find("style-pack-1", in: page) as? StyleTile)?.name, pack.themes[0].name, choice)
            XCTAssertEqual((find("style-pack-2", in: page) as? StyleTile)?.name, pack.themes[1].name, choice)
            XCTAssertEqual((find("style-" + choice, in: page) as? StyleTile)?.isChosen, true, choice)
        }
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
        receiver.style = "pack-3"
        XCTAssertEqual(try SetupCode.read(plain, current: snapshot(receiver), modules: []).result.general.style, "pack-3")
        sender.style = "pack-3"
        XCTAssertEqual(SetupCode.export(snapshot(sender)), plain)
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
                             ("invalid/glass-material-other.qnotchtheme", "This theme's material is not one QNotch can use."),
                             ("invalid/glass-sheen-101.qnotchtheme", "This theme's sheen must be a whole number from 0 to 100."),
                             ("invalid/glass-rim-alpha.qnotchtheme", "This theme has a color QNotch cannot use (rimEnd)."),
                             ("invalid/version-3.qnotchtheme", "This theme needs a newer version of QNotch."),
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

        // A glass file is Custom too, kept as version 2; a theme file read as a collection is not one.
        let glass = try NotchTheme(contentsOf: fixture("valid/glass-sheen-0.qnotchtheme"))
        settings.importTheme(from: fixture("valid/glass-sheen-0.qnotchtheme"))
        XCTAssertEqual(Palette.style, glass)
        XCTAssertNotNil(Palette.style?.glass)
        XCTAssertEqual(try String(contentsOf: custom, encoding: .utf8), glass.text)
        XCTAssertTrue(glass.text.contains("\"material\": \"glass\""))
        let renamed = directory.appendingPathComponent("theme.qnotchpack")
        try FileManager.default.copyItem(at: fixture("valid/glass.qnotchtheme"), to: renamed)
        settings.importTheme(from: renamed)
        XCTAssertEqual(problem(), "QNotch cannot use this theme collection.")
        XCTAssertEqual(Palette.style, glass)
        XCTAssertNil(shell.collection)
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

    @MainActor
    func testACollectionInstallsSelectsItsFirstThemeAndLeavesCustom() throws {
        let shell = makeShell()
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        func problem() -> String? {
            find("style-error", in: page).flatMap { $0.isHiddenOrHasHiddenAncestor ? nil : ($0 as? NSTextField)?.stringValue }
        }
        settings.importTheme(from: fixture("valid/plain.qnotchtheme"))
        let customBytes = try Data(contentsOf: custom)

        let eight = try ThemeCollection(contentsOf: pack("valid/eight.qnotchpack"))
        settings.importTheme(from: pack("valid/eight.qnotchpack"))
        XCTAssertNil(problem())
        XCTAssertEqual(shell.style, "pack-1")
        XCTAssertEqual(saved().style, "pack-1")
        XCTAssertEqual(Palette.style, eight.themes[0])
        XCTAssertEqual(shell.collection, eight)
        XCTAssertEqual(try String(contentsOf: collection, encoding: .utf8), eight.text, "The installed copy is canonical")
        XCTAssertEqual(try Data(contentsOf: custom), customBytes, "Custom stays")
        let tiles = views(in: page).compactMap { $0 as? StyleTile }
        XCTAssertEqual(tiles.map(\.style), ["default"] + NotchTheme.builtInStyles + (LiquidBackdrop.isAvailable ? ["liquid-glass"] : []) +
                       NotchTheme.collectionStyles + ["custom"])
        XCTAssertEqual(tiles.filter(\.isChosen).map(\.style), ["pack-1"])
        XCTAssertEqual(tiles.filter { $0.style.hasPrefix("pack-") }.map(\.name), eight.themes.map(\.name))
        XCTAssertEqual(tiles.first { $0.style == "pack-8" }?.accessibilityLabel(), "Arctic Night 24 Chars xx, custom")

        // A collection theme is chosen like any tile, and the extension is matched without case.
        (find("style-pack-3", in: page) as? StyleTile)?.performClick(nil)
        XCTAssertEqual(Palette.style, eight.themes[2])
        let upper = directory.appendingPathComponent("Upper.QNOTCHPACK")
        try FileManager.default.copyItem(at: pack("valid/one.qnotchpack"), to: upper)
        settings.importTheme(from: upper)
        let one = try ThemeCollection(contentsOf: upper)
        XCTAssertEqual(shell.style, "pack-1")
        XCTAssertEqual(Palette.style, one.themes[0])
        XCTAssertNil(find("style-pack-2", in: page), "A smaller collection takes its other tiles away")

        func unchanged(_ what: String) {
            XCTAssertEqual(shell.style, "pack-1", what)
            XCTAssertEqual(saved().style, "pack-1", what)
            XCTAssertEqual(Palette.style, one.themes[0], what)
            XCTAssertEqual(try? Data(contentsOf: collection), Data(one.text.utf8), what)
            XCTAssertEqual(try? Data(contentsOf: custom), customBytes, what)
        }
        settings.importTheme(from: nil)
        unchanged("cancel")
        for (file, text) in [("invalid/invalid-entry.qnotchpack", "QNotch cannot use this theme collection."), ("invalid/duplicate-names.qnotchpack", "QNotch cannot use this theme collection."),
                             ("invalid/size-65537.qnotchpack", "This file is too large for a theme."), ("missing.qnotchpack", "Could not read this file.")] {
            settings.importTheme(from: pack(file))
            unchanged(file)
            XCTAssertEqual(problem(), text)
        }
        try FileManager.default.setAttributes([.posixPermissions: 0o555], ofItemAtPath: directory.path)
        settings.importTheme(from: pack("valid/eight.qnotchpack"))
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: directory.path)
        unchanged("failed write")
        XCTAssertEqual(problem(), "Could not save this theme.")

        // Custom is still there to choose.
        (find("style-custom", in: page) as? StyleTile)?.performClick(nil)
        XCTAssertEqual(shell.style, "custom")
    }

    @MainActor
    func testACollectionThemeExportsAsAGlassFileThatImportsAsCustom() throws {
        let shell = makeShell()
        try shell.importTheme(from: pack("valid/eight.qnotchpack"))
        shell.chooseStyle("pack-2")
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let theme = try XCTUnwrap(shell.theme("pack-2"))
        let file = directory.appendingPathComponent("QNotch \(theme.name).qnotchtheme")
        settings.exportTheme(to: file)
        XCTAssertEqual(try String(contentsOf: file, encoding: .utf8), theme.text)
        XCTAssertTrue(theme.text.hasPrefix("{\n  \"version\": 2,\n"))
        settings.importTheme(from: file)
        XCTAssertEqual(shell.style, "custom")
        XCTAssertEqual(shell.customTheme, theme)
        XCTAssertEqual(shell.collection?.themes.count, 8, "The collection stays")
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
        try shell.importTheme(from: pack("valid/one.qnotchpack"))
        shell.chooseStyle("midnight")
        let settings = SettingsController(shell: shell, selected: "appearance")
        settings.select("appearance", animated: false)
        let lines = Outline.text(for: try XCTUnwrap(settings.window.contentView)).split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
        let ids = ["style-export", "style-import", "style-default", "style-midnight", "style-lagoon", "style-ember", "style-orchid", "style-graphite", "style-frost",
                   "style-pack-1", "style-custom"]
        let found = lines.compactMap { line in ids.first { line.contains("#" + $0) } }
        XCTAssertEqual(found, ids, lines.joined(separator: "\n"))
        let toggles = lines.filter { $0.hasPrefix("[Toggle]") && $0.contains("#style-") }
        XCTAssertEqual(toggles.filter { $0.contains("checked") }.count, 1, toggles.joined(separator: "\n"))
        XCTAssertTrue(toggles.contains { $0.contains("#style-midnight") && $0.contains("checked") })
        XCTAssertTrue(toggles.contains { $0.contains("\"Test, custom\"") })
        XCTAssertTrue(toggles.contains { $0.contains("#style-pack-1") && $0.contains("\"Ice, custom\"") })
        XCTAssertTrue(toggles.contains { $0.contains("#style-frost") && $0.contains("\"Frost\"") })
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
        XCTAssertEqual(focused(), "frost", "The tile below it: five in a line")
        try press("\u{F703}", 124)
        if LiquidBackdrop.isAvailable {
            XCTAssertEqual(focused(), "liquid-glass", "Liquid Glass comes right after Frost on macOS 26")
            try press("\u{F703}", 124)
        }
        XCTAssertEqual(focused(), "custom")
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
    func testFrostLightsTheOpenPanelsEdgeAndFallsBack() throws {
        let shell = makeShell { $0.style = "frost" }
        let theme = try XCTUnwrap(NotchTheme.builtIn["frost"]), glass = try XCTUnwrap(theme.glass)
        // The backdrop ships off until it is shown clipped on a Mac; on here to check the clip it would have.
        XCTAssertEqual(GlassBackdrop.defaultAvailability, ProcessInfo.processInfo.environment["QNOTCH_GLASS_BACKDROP"] == "1")
        GlassBackdrop.isAvailable = true
        DisplayOptions.reduceTransparencyOverride = false
        DisplayOptions.increaseContrastOverride = false
        shell.displayOptionsChanged()
        func insetCards() -> [FillView] { views(in: shell.panel.contentView).compactMap { $0 as? FillView }.filter { $0.insetOutline != nil } }
        for (layout, housing) in [(SnapshotViews.notchedDisplay, true), (SnapshotViews.virtualDisplay, false)] {
            try shell.withDiagnosticLayout(layout) {
                defer { shell.close(restoreFocus: false) }
                let surface = shell.surface
                // Collapsed: the tint, the reflection with Wash and Highlight 1.25 times as strong, the bevel and the backdrop;
                // the rim belongs to the open panel's outline.
                XCTAssertFalse(surface.outlined)
                XCTAssertFalse(surface.lightsPointer)
                XCTAssertNotNil(surface.glassBackdrop)
                let reflection = try XCTUnwrap(surface.gradient?.reflection)
                XCTAssertEqual(reflection.wash.opacity, 1)
                XCTAssertEqual(reflection.highlight.opacity, 1)
                try assertReflection(surface, glass)
                shell.open(keyboard: false, recordAction: false)
                shell.selectTab("home")
                XCTAssertTrue(surface.gradient?.reflection === reflection, "Built once per style, and moved with the shape")
                XCTAssertEqual(Double(reflection.wash.opacity), 0.8, accuracy: 1e-6)
                XCTAssertEqual(Double(reflection.highlight.opacity), 0.8, accuracy: 1e-6)
                XCTAssertEqual(reflection.satin.opacity, 1)
                try assertReflection(surface, glass)
                let edges = try XCTUnwrap(surface.edges)
                XCTAssertTrue(surface.outlined)
                XCTAssertNil(surface.outlineColor, "The rim takes the outline's place")
                XCTAssertEqual(edges.rimFill.colors as? [CGColor], [glass.rimStart, glass.rimEnd].map { Palette.color($0).cgColor })
                XCTAssertEqual(Double(edges.rim.opacity), glass.rimAlpha, accuracy: 0.001)
                XCTAssertEqual(Double(edges.glow.opacity), glass.glowAlpha, accuracy: 0.001)
                let shape = surface.local(surface.shapeRect), strip = housing ? surface.band : 0, height = edges.rimFill.bounds.height
                XCTAssertEqual(edges.rimFill.startPoint.y * height, shape.maxY - strip, accuracy: 0.01)
                XCTAssertEqual(edges.rimFill.endPoint.y * height, shape.minY, accuracy: 0.01)
                XCTAssertEqual(edges.layer.frame.maxY, housing ? shape.maxY - strip : height, accuracy: 0.01, "Nothing in the camera housing's strip")
                // The catchlights: at the outline points nearest the top-left (below the strip) and bottom-right corners.
                let edge = try XCTUnwrap(surface.edgePath)
                let catchlights = GlassEdges.catchlights(shape, edge: edge, band: housing ? surface.band : nil)
                XCTAssertEqual(catchlights.radius, min(32, 0.5 * (shape.height - strip)), accuracy: 0.01)
                let top = shape.maxY - strip, lowerCorner = CGPoint(x: shape.maxX, y: shape.minY)
                // Checked against Core Graphics' own stroke of the outline: on it, and nothing of it nearer the corner.
                for (point, corner, what) in [(catchlights.upper, CGPoint(x: shape.minX, y: top), "top-left"), (catchlights.lower, lowerCorner, "bottom-right")] {
                    XCTAssertNil(StyleSmoke.nearestProblem(point, on: edge, to: corner), "\(what), \(housing ? "housing" : "virtual")")
                }
                XCTAssertLessThanOrEqual(catchlights.upper.y, top + 0.01, "Not in the camera housing's strip")
                // The open panel's bottom-right corner is a circular arc of radius 26 less half the hairline, its side
                // `DisplayLayout.flare` further in beside a camera housing. The point of an arc nearest a point outside it is
                // on the line from the arc's center, the arc's radius short of that point; beside a housing that is further
                // from the corner across than up.
                let arc = PanelMetrics.bottomRadius - 0.5, side = 0.5 + (surface.integrated ? DisplayLayout.flare : 0)
                let center = CGPoint(x: shape.maxX - side - arc, y: shape.minY + 0.5 + arc)
                XCTAssertGreaterThan(catchlights.lower.x, center.x, "On the bottom-right arc")
                XCTAssertLessThan(catchlights.lower.y, center.y, "On the bottom-right arc")
                XCTAssertEqual(hypot(catchlights.lower.x - center.x, catchlights.lower.y - center.y), arc, accuracy: 0.08, "On the bottom-right arc")
                XCTAssertEqual(hypot(lowerCorner.x - catchlights.lower.x, lowerCorner.y - catchlights.lower.y),
                               hypot(lowerCorner.x - center.x, lowerCorner.y - center.y) - arc, accuracy: 0.08, "As near the corner as the outline comes")
                let size = edges.rimFill.bounds.size
                for (layer, center, kind) in [(edges.upperCatchlight, catchlights.upper, NotchTheme.Glass.Catchlight.upper), (edges.lowerCatchlight, catchlights.lower, .lower)] {
                    XCTAssertEqual(layer.type, .radial)
                    XCTAssertEqual(layer.startPoint.x * size.width, center.x, accuracy: 0.01)
                    XCTAssertEqual(layer.startPoint.y * size.height, center.y, accuracy: 0.01)
                    XCTAssertEqual((layer.endPoint.x - layer.startPoint.x) * size.width, catchlights.radius, accuracy: 0.01)
                    let colors = try XCTUnwrap(layer.colors as? [CGColor])
                    XCTAssertGreaterThanOrEqual(colors.count, 5)
                    XCTAssertEqual(Double(colors.first?.alpha ?? 0), glass.peak(kind), accuracy: 0.002)
                    XCTAssertEqual(colors.last?.alpha, 0)
                }
                // Glass text and accent.
                XCTAssertEqual(Palette.textSecondary, Palette.color(NotchTheme.Glass.secondaryText))
                XCTAssertEqual(Palette.textTertiary, Palette.color(NotchTheme.Glass.tertiaryText))
                XCTAssertEqual(Palette.accent, Palette.color(try XCTUnwrap(theme.glassAccent)))
                let backdrop = try XCTUnwrap(surface.glassBackdrop)
                XCTAssertEqual(backdrop.effect.blendingMode, .behindWindow)
                XCTAssertEqual(backdrop.effect.state, .active)
                XCTAssertEqual(backdrop.clip.path?.boundingBoxOfPath.minY ?? -1, shape.minY, accuracy: 0.01)
                if housing { XCTAssertEqual(backdrop.frame.maxY, shape.maxY - strip, accuracy: 0.01) }
                let card = try XCTUnwrap(insetCards().first, "Home's card is inset")
                let inset = try XCTUnwrap(theme.insetOutline)
                XCTAssertEqual(card.insetOutline?.colors as? [CGColor], [inset.top, inset.bottom].map { Palette.color($0).cgColor })
                XCTAssertEqual(card.layer?.borderWidth, 0)
                XCTAssertEqual(card.fill, Palette.color(theme.card))

                // The pointer light follows the pointer over the open panel, and is gone when it leaves. (These shells start
                // with Reduce motion on; the system's own setting leaves the light off whatever QNotch's says.)
                let point = NSPoint(x: shape.midX, y: shape.minY + 10)
                shell.updateGeneral { $0.reduceMotion = false }
                XCTAssertEqual(surface.lightsPointer, Motion.enabled)
                surface.pointerMoved(to: surface.world.convert(point, to: nil))
                XCTAssertEqual(edges.light.isHidden, !Motion.enabled)
                if Motion.enabled {
                    XCTAssertEqual(edges.light.position.x, point.x, accuracy: 0.01)
                    XCTAssertEqual(edges.light.position.y, point.y, accuracy: 0.01)
                    XCTAssertEqual(edges.light.bounds.width, 192)
                }
                surface.pointerMoved(to: nil)
                XCTAssertTrue(edges.light.isHidden)
                // Composited last, after both catchlights, inside the rim's mask and at full strength, not under the rim's alpha.
                let rimHolder = try XCTUnwrap(edges.light.superlayer)
                XCTAssertFalse(rimHolder === edges.rim, "Not attenuated by the rim's alpha")
                XCTAssertTrue(edges.rim.superlayer === rimHolder && edges.upperCatchlight.superlayer === rimHolder && edges.lowerCatchlight.superlayer === rimHolder)
                XCTAssertNotNil(rimHolder.mask, "Masked to the outline")
                XCTAssertEqual(rimHolder.opacity, 1)
                let order = rimHolder.sublayers ?? []
                let index = { (layer: CALayer) in order.firstIndex { $0 === layer } ?? -1 }
                XCTAssertTrue(order.last === edges.light, "The pointer light comes last")
                XCTAssertLessThan(index(edges.rim), index(edges.upperCatchlight))
                XCTAssertLessThan(index(edges.upperCatchlight), index(edges.light))
                XCTAssertLessThan(index(edges.lowerCatchlight), index(edges.light))
                XCTAssertEqual(Double((edges.light.colors as? [CGColor])?.first?.alpha ?? 0), glass.pointerPeak, accuracy: 0.002)

                // Under the drop screen: the tint, rim and bevel, with no reflection, glow or pointer light; all back after.
                surface.quietsLight = true
                XCTAssertTrue(reflection.wash.isHidden && reflection.highlight.isHidden && reflection.satin.isHidden)
                XCTAssertFalse(reflection.bevel.isHidden)
                XCTAssertFalse(edges.showsGlow)
                XCTAssertFalse(surface.lightsPointer)
                XCTAssertTrue(edges.light.isHidden)
                surface.quietsLight = false
                XCTAssertFalse(reflection.wash.isHidden || reflection.highlight.isHidden || reflection.satin.isHidden)
                XCTAssertTrue(edges.showsGlow)
                XCTAssertEqual(surface.lightsPointer, Motion.enabled)

                // Reduced motion: no pointer light; the rest stays.
                surface.pointerMoved(to: surface.world.convert(point, to: nil))
                shell.updateGeneral { $0.reduceMotion = true }
                XCTAssertFalse(surface.lightsPointer)
                XCTAssertTrue(edges.light.isHidden, "Turning Reduce motion on takes the light away at once")
                surface.pointerMoved(to: surface.world.convert(point, to: nil))
                XCTAssertTrue(edges.light.isHidden)
                XCTAssertNotNil(surface.edges)

                // Reduced transparency: no backdrop, the tint at 100; rim, glow and inset cards stay.
                DisplayOptions.reduceTransparencyOverride = true
                shell.displayOptionsChanged()
                XCTAssertNil(surface.glassBackdrop)
                XCTAssertNotNil(surface.edges)
                XCTAssertNotNil(surface.gradient?.reflection, "The reflection stays with reduced transparency")
                XCTAssertEqual((surface.gradient?.fill.colors as? [CGColor])?.map(\.alpha), [1, 1])
                XCTAssertFalse(insetCards().isEmpty)
                DisplayOptions.reduceTransparencyOverride = false

                // Increased contrast: the version 1 values at 100, outlined in the strong border, and nothing else.
                DisplayOptions.increaseContrastOverride = true
                shell.displayOptionsChanged()
                XCTAssertNil(surface.edges)
                XCTAssertNil(surface.glassBackdrop)
                XCTAssertNil(surface.gradient?.reflection)
                XCTAssertEqual(Palette.textSecondary, Palette.rgb(0xA1A1AD))
                XCTAssertEqual(Palette.textTertiary, Palette.rgb(0x6F6F7B))
                XCTAssertEqual(Palette.accent, Palette.color(theme.accent))
                XCTAssertEqual(surface.outlineColor, Palette.color(theme.border.mix(.white, 0.12)).cgColor)
                XCTAssertEqual((surface.gradient?.fill.colors as? [CGColor])?.map(\.alpha), [1, 1])
                XCTAssertTrue(insetCards().isEmpty)
                XCTAssertFalse(surface.lightsPointer)
                DisplayOptions.increaseContrastOverride = false
                shell.displayOptionsChanged()
                XCTAssertNotNil(surface.edges)
                XCTAssertNotNil(surface.glassBackdrop)
            }
        }
        // Without the backdrop the glass is its tint, rim, glow and inset cards.
        GlassBackdrop.isAvailable = false
        shell.displayOptionsChanged()
        XCTAssertNil(shell.surface.glassBackdrop)
        XCTAssertNotNil(shell.surface.edges)
        XCTAssertNotNil(shell.surface.gradient?.reflection)
        // A flat style and Default have none of it.
        for style in ["graphite", "default"] {
            shell.chooseStyle(style)
            XCTAssertNil(shell.surface.edges, style)
            XCTAssertNil(shell.surface.glassBackdrop, style)
            XCTAssertNil(shell.surface.gradient?.reflection, style)
            XCTAssertNotNil(shell.surface.outlineColor, style)
            XCTAssertEqual(Palette.textSecondary, Palette.rgb(0xA1A1AD), style)
            XCTAssertEqual(Palette.textTertiary, Palette.rgb(0x6F6F7B), style)
        }
    }

    /// The reflection's gradients for the surface's shape now (spec/themes.md, Reflection): over the tint, under the camera
    /// housing's black, each light's center and radii or band, its falloff in at least five stops, and the lower bevel.
    @MainActor
    private func assertReflection(_ surface: NotchSurfaceView, _ glass: NotchTheme.Glass, file: StaticString = #filePath, line: UInt = #line) throws {
        let gradient = try XCTUnwrap(surface.gradient, file: file, line: line), reflection = try XCTUnwrap(gradient.reflection, file: file, line: line)
        let sublayers = gradient.layer.sublayers ?? []
        let order = [gradient.fill, reflection.layer, gradient.housing].compactMap { layer in sublayers.firstIndex { $0 === layer } }
        XCTAssertEqual(order, order.sorted(), "Tint, then the reflection, then the housing's black", file: file, line: line)
        XCTAssertEqual(order.count, 3, file: file, line: line)
        let shape = surface.local(surface.shapeRect), band: CGFloat = surface.housing ? surface.band : 0
        let w = shape.width, h = max(1, shape.height - band), top = shape.maxY - band, size = reflection.wash.bounds.size
        func point(_ unit: CGPoint) -> CGPoint { CGPoint(x: unit.x * size.width, y: unit.y * size.height) }
        func assertNear(_ a: CGPoint, _ b: CGPoint, _ what: String) {
            XCTAssertEqual(a.x, b.x, accuracy: 0.01, what, file: file, line: line)
            XCTAssertEqual(a.y, b.y, accuracy: 0.01, what, file: file, line: line)
        }
        // Wash at (0.15 w, 0) with radii 0.60 w and 1.10 h; Highlight at (0.86 w, 0.30 h) with 0.32 w and 0.90 h.
        assertNear(point(reflection.wash.startPoint), CGPoint(x: shape.minX + 0.15 * w, y: top), "wash center")
        assertNear(point(reflection.wash.endPoint), CGPoint(x: shape.minX + 0.75 * w, y: top + 1.10 * h), "wash radii")
        assertNear(point(reflection.highlight.startPoint), CGPoint(x: shape.minX + 0.86 * w, y: top - 0.30 * h), "highlight center")
        assertNear(point(reflection.highlight.endPoint), CGPoint(x: shape.minX + 1.18 * w, y: top + 0.60 * h), "highlight radii")
        // The satin: across a band 0.12 w wide through (0.40 w, 0.50 h), rising to the right at 60°.
        let start = point(reflection.satin.startPoint), end = point(reflection.satin.endPoint)
        assertNear(CGPoint(x: (start.x + end.x) / 2, y: (start.y + end.y) / 2), CGPoint(x: shape.minX + 0.40 * w, y: top - 0.50 * h), "satin center")
        XCTAssertEqual(hypot(end.x - start.x, end.y - start.y), 0.12 * w, accuracy: 0.01, file: file, line: line)
        XCTAssertEqual(atan2(start.y - end.y, end.x - start.x) * 180 / .pi, 30, accuracy: 0.01, "Across a band at 60°, so 30° down", file: file, line: line)
        // The bevel: 3 tall at the bottom edge.
        assertNear(point(reflection.bevel.startPoint), CGPoint(x: shape.midX, y: shape.minY), "bevel start")
        assertNear(point(reflection.bevel.endPoint), CGPoint(x: shape.midX, y: shape.minY + 3), "bevel end")
        let bevel = try XCTUnwrap(reflection.bevel.colors as? [CGColor], file: file, line: line)
        XCTAssertEqual(Double(bevel.first?.alpha ?? 0), glass.bevelAlpha, accuracy: 0.002, file: file, line: line)
        XCTAssertEqual(bevel.last?.alpha, 0, file: file, line: line)
        for (light, kind) in [(reflection.wash, NotchTheme.Glass.Light.wash), (reflection.highlight, .highlight)] {
            let colors = try XCTUnwrap(light.colors as? [CGColor], file: file, line: line)
            XCTAssertGreaterThanOrEqual(colors.count, 5, file: file, line: line)
            XCTAssertEqual(light.type, .radial, file: file, line: line)
            XCTAssertEqual(Double(colors.first?.alpha ?? 0), glass.alpha(kind, collapsed: true), accuracy: 0.002, file: file, line: line)
            XCTAssertEqual(colors.first?.components?.prefix(3).map { Int(($0 * 255).rounded()) }, [glass.color(kind).red, glass.color(kind).green, glass.color(kind).blue], file: file, line: line)
            XCTAssertEqual(colors.last?.alpha, 0, file: file, line: line)
        }
        let satin = try XCTUnwrap(reflection.satin.colors as? [CGColor], file: file, line: line)
        XCTAssertGreaterThanOrEqual(satin.count, 5, file: file, line: line)
        XCTAssertEqual(Double(satin[satin.count / 2].alpha), glass.alpha(.satin), accuracy: 0.002, "The band is brightest on its center line", file: file, line: line)
        XCTAssertEqual(satin.first?.alpha, 0, file: file, line: line)
        XCTAssertEqual(satin.last?.alpha, 0, file: file, line: line)
    }

    @MainActor
    func testGlassAccentLiftsADarkAccentAndIncreasedContrastKeepsIt() throws {
        // The darkest accent the file rules allow: it needs the most lift.
        let text = """
        {"version": 2, "name": "Grey", "top": "#101418", "bottom": "#0A0C10", "card": "#161A24", "border": "#5A6074", "accent": "#A2A19E",
         "opacity": 90, "material": "glass", "rimStart": "#F4F9FF", "rimEnd": "#5D6B82", "sheen": 50}
        """
        let theme = try NotchTheme(data: Data(text.utf8))
        let lifted = try XCTUnwrap(theme.glassAccent)
        XCTAssertEqual(lifted, theme.accent.mix(.white, 0.25))
        DisplayOptions.increaseContrastOverride = false
        Palette.style = theme
        XCTAssertEqual(Palette.accent, Palette.color(lifted))
        XCTAssertEqual(Palette.accentHover, Palette.color(lifted.mix(.white, 0.18)))
        XCTAssertEqual(Palette.accentSoft, Palette.color(lifted).withAlphaComponent(0.24))
        DisplayOptions.increaseContrastOverride = true
        XCTAssertEqual(Palette.accent, Palette.color(theme.accent))
        XCTAssertEqual(Palette.textSecondary, Palette.rgb(0xA1A1AD))
        DisplayOptions.increaseContrastOverride = false
        XCTAssertEqual(Palette.plain { Palette.textSecondary }, Palette.rgb(0xA1A1AD), "Settings and the tour keep the dark palette's text")
        XCTAssertEqual(Palette.textSecondary, Palette.color(NotchTheme.Glass.secondaryText))
    }

    func testCatchlightsSitAtTheOutlinesCorners() {
        // A rounded rectangle: the points nearest its corners are the middles of the corner arcs.
        let rect = CGRect(x: 10, y: 20, width: 200, height: 100), radius: CGFloat = 20
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        let inset = radius * (1 - 1 / CGFloat(2).squareRoot())
        let upper = GlassEdges.nearest(on: path, to: CGPoint(x: rect.minX, y: rect.maxY))
        XCTAssertEqual(upper.x, rect.minX + inset, accuracy: 0.3)
        XCTAssertEqual(upper.y, rect.maxY - inset, accuracy: 0.3)
        let lower = GlassEdges.nearest(on: path, to: CGPoint(x: rect.maxX, y: rect.minY))
        XCTAssertEqual(lower.x, rect.maxX - inset, accuracy: 0.3)
        XCTAssertEqual(lower.y, rect.minY + inset, accuracy: 0.3)
        // Beside a camera housing the top-left one is where the left side meets the strip's lower edge.
        let catchlights = GlassEdges.catchlights(rect, edge: path, band: 40)
        XCTAssertEqual(catchlights.upper.x, rect.minX, accuracy: 0.01)
        XCTAssertEqual(catchlights.upper.y, rect.maxY - 40, accuracy: 0.01)
        XCTAssertEqual(catchlights.radius, 30, accuracy: 0.01, "R = min(32, 0.5 × h), h below the strip")
    }

    @MainActor
    func testGlassPreviewsDrawTheirRim() throws {
        let tile = StyleTile(style: "frost") {}
        tile.set(NotchTheme.builtIn["frost"], name: "Frost")
        let image = try XCTUnwrap(tile.bitmapImageRepForCachingDisplay(in: tile.bounds))
        tile.cacheDisplay(in: tile.bounds, to: image)
        // Flipped, so row 0 is the top. The top edge's middle is the rim, much lighter than the tint just inside it.
        let scale = CGFloat(image.pixelsHigh) / tile.bounds.height, x = image.pixelsWide / 2
        let rim = try XCTUnwrap(image.colorAt(x: x, y: Int((StyleTile.ring + 0.5) * scale)))
        let inside = try XCTUnwrap(image.colorAt(x: x, y: Int((StyleTile.ring + 5) * scale)))
        XCTAssertGreaterThan(rim.brightnessComponent, inside.brightnessComponent + 0.2)

        // The same values as a flat style draw no light: the reflection, the bevel and the catchlights show against them.
        let frost = try XCTUnwrap(NotchTheme.builtIn["frost"])
        let flat = try NotchTheme(data: Data("""
            {"version": 1, "name": "Frost", "top": "\(frost.top.hex)", "bottom": "\(frost.bottom.hex)", "card": "\(frost.card.hex)",
             "border": "\(frost.border.hex)", "accent": "\(frost.accent.hex)", "opacity": \(frost.opacity)}
            """.utf8))
        XCTAssertNil(flat.glass)
        let plainTile = StyleTile(style: "frost") {}
        plainTile.set(flat, name: "Frost")
        let plain = try XCTUnwrap(plainTile.bitmapImageRepForCachingDisplay(in: plainTile.bounds))
        plainTile.cacheDisplay(in: plainTile.bounds, to: plain)
        func pixel(_ rep: NSBitmapImageRep, _ x: CGFloat, _ y: CGFloat) throws -> NSColor {
            try XCTUnwrap(rep.colorAt(x: Int((StyleTile.ring + x) * scale), y: Int((StyleTile.ring + y) * scale))?.usingColorSpace(.sRGB))
        }
        let size = StyleTile.preview
        // Wash: the upper left, between the rim and the text bar.
        let wash = try pixel(image, 0.15 * size.width, 5), washPlain = try pixel(plain, 0.15 * size.width, 5)
        XCTAssertGreaterThan(wash.redComponent, washPlain.redComponent + 0.03, "Wash lights the upper left")
        // The lower bevel just above the bottom rim, in the middle.
        let bevel = try pixel(image, size.width / 2, size.height - 1.75), bevelPlain = try pixel(plain, size.width / 2, size.height - 1.75)
        XCTAssertGreaterThan(bevel.brightnessComponent, bevelPlain.brightnessComponent + 0.02, "The lower bevel")
        // The bottom-right catchlight is brighter than the rim in the middle of the bottom edge.
        let inset = 7.5 * (1 - 1 / CGFloat(2).squareRoot()) + 0.5
        let corner = try pixel(image, size.width - inset, size.height - inset), bottom = try pixel(image, size.width / 2, size.height - 0.5)
        XCTAssertGreaterThan(corner.brightnessComponent, bottom.brightnessComponent + 0.08, "The bottom-right catchlight")
    }

    /// The style check reads its glass pictures as the sRGB values they hold. CI's collapsed Frost tint is 44 47 56 @0.98 in
    /// the written PNG; read through NSBitmapImageRep and a conversion to sRGB it came out near 58 62 73.
    func testStylePicturesReadStraightSRGBFromTheTop() throws {
        let picture = try XCTUnwrap(StyleSmoke.Picture(width: 4, height: 3))
        let context = picture.context
        func fill(_ x: Int, _ y: Int, _ values: [CGFloat], _ alpha: CGFloat) {
            context.setFillColor(CGColor(srgbRed: values[0] / 255, green: values[1] / 255, blue: values[2] / 255, alpha: alpha))
            context.fill(CGRect(x: x, y: y, width: 1, height: 1))
        }
        // Drawing space starts at the bottom left; rows are read from the top. Each value stays within 1 after premultiplying.
        fill(0, 2, [44, 47, 56], 249 / 255)
        fill(3, 0, [30, 36, 48], 128 / 255)
        func expect(_ x: Int, _ y: Int, _ wanted: [Double], _ what: String) throws {
            let found = try XCTUnwrap(picture.pixel(x: x, y: y), what)
            XCTAssertEqual(found.count, 4, what)
            for (value, expected) in zip(found.prefix(3), wanted.prefix(3)) { XCTAssertEqual(value, expected, accuracy: 1, what) }
            XCTAssertEqual(found[3], wanted[3], accuracy: 0.005, what)
        }
        try expect(0, 0, [44, 47, 56, 249.0 / 255], "a dark, nearly opaque tint at the top left")
        try expect(3, 2, [30, 36, 48, 128.0 / 255], "a dark, half clear tint at the bottom right, unpremultiplied")
        try expect(3, 0, [0, 0, 0, 0], "a clear pixel at the top right")
        try expect(0, 2, [0, 0, 0, 0], "a clear pixel at the bottom left")
        for (x, y) in [(-1, 0), (0, -1), (4, 0), (0, 3)] { XCTAssertNil(picture.pixel(x: x, y: y), "\(x), \(y) is outside") }

        // The written image holds the same sRGB bytes.
        let image = try XCTUnwrap(picture.image)
        XCTAssertEqual(image.colorSpace?.name as String?, CGColorSpace.sRGB as String)
        XCTAssertEqual(image.bytesPerRow, context.bytesPerRow)
        let written = try XCTUnwrap(image.dataProvider?.data as Data?), canvas = try XCTUnwrap(context.data)
        XCTAssertEqual(written.prefix(3 * context.bytesPerRow), Data(bytes: canvas, count: 3 * context.bytesPerRow))
    }

    @MainActor
    func testASatelliteUsesTheStyle() throws {
        let shell = makeShell { $0.style = "ember" }
        let theme = try XCTUnwrap(NotchTheme.builtIn["ember"])
        let satellite = Satellite(shell: shell, displayID: 0, layout: SnapshotViews.virtualDisplay)
        defer { satellite.remove() }
        XCTAssertEqual((satellite.surface.gradient?.fill.colors as? [CGColor])?.first?.components, Palette.color(theme.top).cgColor.components)
        XCTAssertNil(satellite.surface.gradient?.reflection, "A flat style has no reflection")
        // Glass: a satellite is a collapsed surface, with Wash and Highlight 1.25 times as strong, and no rim.
        shell.chooseStyle("frost")
        satellite.update(layout: SnapshotViews.virtualDisplay)
        let reflection = try XCTUnwrap(satellite.surface.gradient?.reflection)
        XCTAssertEqual(reflection.wash.opacity, 1)
        XCTAssertEqual(reflection.highlight.opacity, 1)
        XCTAssertFalse(satellite.surface.outlined)
        try assertReflection(satellite.surface, try XCTUnwrap(NotchTheme.builtIn["frost"]?.glass))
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
