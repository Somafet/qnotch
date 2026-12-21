import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// A picture theme in the app (spec/picture-themes.md, Checks: Import, Load, States, Line, Parts, Frames, Idle).
final class PictureLookTests: XCTestCase {
    private let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    private var pictures: URL { root.appendingPathComponent("tests/fixtures/themes/pictures") }
    private var blocks: URL { pictures.appendingPathComponent("valid/blocks.qnotchpack") }
    private var directory = FileManager.default.temporaryDirectory
    private var shells: [ShellController] = []
    private var installed: URL { directory.appendingPathComponent(ThemeCollection.fileName) }

    override func setUpWithError() throws {
        _ = NSApplication.shared
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-pictures-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    override func tearDown() {
        shells.forEach { $0.stop() }
        shells = []
        Palette.style = nil
        Motion.userReduced = false
        DisplayOptions.increaseContrastOverride = nil
        try? FileManager.default.removeItem(at: directory)
    }

    /// A shell on this test's directory with no modules, from `change` saved first.
    private func launch(_ change: (inout GeneralSettings) -> Void = { _ in }) -> ShellController {
        let store = SettingsStore(directory: directory)
        var settings = store.load("general", default: GeneralSettings())
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        change(&settings)
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        shells.append(shell)
        return shell
    }

    private func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }

    // MARK: Import and load

    func testAPictureCollectionInstallsByteForByteAndShows() throws {
        let shell = launch()
        try shell.importTheme(from: blocks)
        XCTAssertEqual(try Data(contentsOf: installed), try Data(contentsOf: blocks), "the installed copy is not the picked file")
        XCTAssertEqual(shell.style, "pack-1")
        XCTAssertEqual(Palette.style?.name, "Blocks")
        XCTAssertNotNil(Palette.pictures)
        XCTAssertFalse(shell.canExport, "a picture theme cannot be exported as a theme file")
        XCTAssertThrowsError(try shell.exportTheme(to: directory.appendingPathComponent("out.qnotchtheme")))
        XCTAssertTrue(Palette.pictures?.pictures.values.allSatisfy(\.isDecoded) ?? false, "the theme that shows keeps its pictures decoded")
        // Another style: the pictures go.
        let pictures = try XCTUnwrap(Palette.pictures)
        shell.chooseStyle("midnight")
        XCTAssertNil(Palette.pictures)
        XCTAssertFalse(pictures.pictures.values.contains { $0.isDecoded })
        XCTAssertTrue(shell.canExport)
    }

    func testAnInvalidPictureCollectionChangesNothing() throws {
        let shell = launch()
        for file in ["picture-damaged", "bright-middle", "pressed-accent", "part-over-text"] {
            XCTAssertThrowsError(try shell.importTheme(from: pictures.appendingPathComponent("invalid/\(file).qnotchpack")), file) {
                XCTAssertEqual($0 as? ThemeError, .collection, file)
            }
            XCTAssertFalse(FileManager.default.fileExists(atPath: installed.path), file)
            XCTAssertEqual(shell.style, NotchTheme.defaultStyle, file)
        }
    }

    func testNothingIsReadAtLaunchWhileAnotherStyleIsSelected() throws {
        try FileManager.default.copyItem(at: blocks, to: installed)
        let shell = launch { $0.style = "midnight" }
        XCTAssertFalse(shell.collectionRead, "the collection was read at launch")
        XCTAssertEqual(shell.collection?.themes.first?.name, "Blocks", "Settings reads it when it shows the tiles")
        XCTAssertTrue(shell.collectionRead)
    }

    func testADamagedPictureInTheInstalledCopyStartsAsDefault() throws {
        // Whole chunks with no picture in them: read without the pixels, refused when it shows.
        try FileManager.default.copyItem(at: pictures.appendingPathComponent("invalid/picture-damaged.qnotchpack"), to: installed)
        let shell = launch { $0.style = "pack-1" }
        XCTAssertNil(Palette.style, "Default shows")
        XCTAssertEqual(shell.style, NotchTheme.defaultStyle)
        XCTAssertTrue(FileManager.default.fileExists(atPath: installed.path), "nothing is deleted")
    }

    // MARK: States

    func testTheFirstTrueStateInTheContractsOrderIsTheStateNow() {
        let registry = Registry<PillState>()
        var hidden: Set<String> = []
        let states = PillStates(registry: registry) { hidden }
        let made = ["playing", "timer", "cpu-high", "agent-waiting", PillStates.clockID].map { id -> PillState in
            registry.owner = id == "agent-waiting" ? "agents" : "other"
            let state = PillState(id, symbol: "circle")
            registry.register(state)
            return state
        }
        states.follow(true)
        XCTAssertEqual(states.state, PillStates.rest)
        XCTAssertFalse(states.text.isEmpty, "rest shows the date")
        made[0].set(true, "Teardrop")
        made[1].set(true, "18m")
        made[4].set(true, "10:24")
        spin()
        XCTAssertEqual(states.state, "timer", "a timer comes before a song")
        XCTAssertEqual(states.text, "18m")
        XCTAssertEqual(states.clock, "10:24")
        made[3].set(true, "api needs you")
        spin()
        XCTAssertEqual(states.state, "agent-waiting")
        // A hidden segment's state is never true.
        hidden = ["agents"]
        states.refresh()
        XCTAssertEqual(states.state, "timer")
        made[1].set(false)
        spin()
        XCTAssertEqual(states.state, "playing")
        var began: [(Bool, Bool)] = []
        states.began = { began.append(($0, $1)) }
        made[0].renew()
        spin()
        XCTAssertEqual(began.map { [$0.0, $0.1] }, [[false, true]], "another song")
        states.follow(false)
        made[0].set(false)
        spin()
        XCTAssertEqual(states.state, "playing", "nothing is read while no style follows the states")
    }

    // MARK: Line and parts

    func testTheLineShowsInPlaceOfTheSegmentsAndTheSegmentsComeBack() throws {
        try FileManager.default.copyItem(at: blocks, to: installed)
        let shell = launch { $0.style = "pack-1" }
        XCTAssertNotNil(shell.status.stateLine, "a picture theme with a line shows it")
        XCTAssertEqual(shell.status.room.end, 48)
        XCTAssertEqual(shell.surface.parts.count, 1)
        shell.chooseStyle(NotchTheme.defaultStyle)
        XCTAssertNil(shell.status.stateLine, "the segments are back with another style")
        XCTAssertEqual(shell.status.room.end, 0)
        XCTAssertEqual(shell.surface.parts.count, 0)
    }

    func testALongTitleIsCutAndTheStateStaysOnEveryPill() throws {
        Palette.style = try ThemeCollection(contentsOf: blocks).themes.first
        let registry = Registry<PillState>()
        let song = PillState("playing", symbol: "music.note"), clock = PillState(PillStates.clockID, symbol: "clock")
        [song, clock].forEach { registry.register($0) }
        clock.set(true, "10:24")
        let states = PillStates(registry: registry) { [] }
        states.follow(true)
        let strip = StatusStrip()
        strip.build(Registry<SegmentContribution>(), opacity: 1) { _ in }
        let line = try XCTUnwrap(strip.stateLine)
        let state = try XCTUnwrap(strip.trailing.arrangedSubviews.first as? SegmentSlotView)
        let pills: [(String, DisplayLayout?)] = [("beside a camera", SnapshotViews.notchedDisplay), ("floating", nil),
                                                 ("without a camera", SnapshotViews.virtualDisplay)]
        for (pill, layout) in pills {
            song.set(true, "Song")
            spin()
            line.show(states)
            _ = strip.measure(layout, hidden: [], peeking: false)
            XCTAssertFalse(state.isHidden, pill)
            let short = state.fittingSize.width
            song.set(true, String(repeating: "A long title ", count: 10))
            spin()
            line.show(states)
            _ = strip.measure(layout, hidden: [], peeking: false)
            XCTAssertFalse(state.isHidden, "\(pill): a long title took the state away")
            XCTAssertGreaterThan(state.fittingSize.width, max(short, 130), "\(pill): the title was cut more than it had to be")
            XCTAssertTrue(strip.trailing.arrangedSubviews.contains(state), "\(pill): the state left its side")
        }
    }

    func testSongsOfOneAlbumKeepTheCoverTheyShare() {
        let diagnostics = Runtime.diagnostics
        Runtime.diagnostics = true // no adapter and no players
        defer { Runtime.diagnostics = diagnostics }
        let media = MediaModule()
        media.initialize(ModuleContext(settings: SettingsStore(directory: directory), registries: ModuleRegistries(), shell: nil))
        defer { media.stop() }
        func song(_ id: String) -> NowPlaying {
            NowPlaying(source: nil, title: id, artist: "", album: "Album", playing: true, duration: 60, position: 0, positionAt: Date(), trackID: id)
        }
        let cover = NSImage(size: NSSize(width: 8, height: 8))
        media.adapterUpdated(.init(session: song("one"), artwork: .some(cover)))
        // The stream names the artwork only when it changes: nil is "as before", and .some(nil) is "none".
        media.adapterUpdated(.init(session: song("two"), artwork: nil))
        XCTAssertTrue(media.artwork(for: song("two")) === cover)
        media.adapterUpdated(.init(session: song("three"), artwork: .some(nil)))
        XCTAssertNil(media.artwork(for: song("three")))
    }

    func testAPartTakesThePictureOfItsStateAndAMoveEndsWithNoTimerLeft() throws {
        let theme = try XCTUnwrap(ThemeCollection(data: Data(contentsOf: blocks)).themes.first?.pictures)
        XCTAssertTrue(theme.prepare())
        let parts = PartsView(frame: NSRect(x: 0, y: 0, width: 400, height: 100))
        parts.show(theme)
        let block = theme.pictures["block"]?.image, up = theme.pictures["block-up"]?.image
        XCTAssertTrue(parts.at(0).picture as AnyObject? === block, "rest")
        parts.set(state: "timer-ended", began: true, song: false)
        XCTAssertTrue(parts.at(0).picture as AnyObject? === up, "its own picture")
        parts.set(state: "paused", began: true, song: false)
        XCTAssertTrue(parts.at(0).picture as AnyObject? === block, "a state that is not listed shows rest")
        // Another song plays its move, which ends with the state's picture and leaves no timer. Not where the system's
        // Reduce motion is on, as on CI's runner: there the reduced case below is the whole check.
        if Motion.enabled {
            parts.set(state: "playing", began: false, song: true)
            XCTAssertTrue(parts.isMoving)
            XCTAssertTrue(parts.at(0).picture as AnyObject? === up)
            let ended = expectation(description: "the move ends")
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { ended.fulfill() }
            wait(for: [ended], timeout: 2)
            XCTAssertFalse(parts.isMoving, "a timer is left after the move")
            XCTAssertTrue(parts.at(0).picture as AnyObject? === block)
        }
        // With reduced motion there are no moves: the state's picture shows at once.
        Motion.userReduced = true
        parts.set(state: "playing", began: false, song: true)
        XCTAssertFalse(parts.isMoving)
        XCTAssertTrue(parts.at(0).picture as AnyObject? === block)
        // Its place: from the pill's right end, down from its top.
        let pill = CGRect(x: 100, y: 0, width: 300, height: 38)
        parts.place(pill: pill, panel: nil, shown: true, spring: nil, fades: false)
        XCTAssertEqual(parts.at(0).frame, CGRect(x: 400 - 60, y: 38 - 6 - 44, width: 44, height: 44))
        parts.place(pill: pill, panel: nil, shown: false, spring: nil, fades: false)
        XCTAssertEqual(parts.at(0).opacity, 0, "shown on the game bar or the drop screen")
        // In the open panel: from its side and down from its top edge; without a place it is gone.
        let panel = CGRect(x: 0, y: -300, width: 400, height: 400)
        parts.place(pill: pill, panel: (panel, [CGPoint(x: -180, y: 70)]), shown: true, spring: nil, fades: false)
        XCTAssertEqual(parts.at(0).frame, CGRect(x: 220, y: 100 - 70 - 44, width: 44, height: 44))
        XCTAssertEqual(parts.at(0).opacity, 1)
        parts.place(pill: pill, panel: (panel, [nil]), shown: true, spring: nil, fades: false)
        XCTAssertEqual(parts.at(0).opacity, 0, "a part without a place shows in the panel")
    }

    /// Where a part stands in the panel (spec/picture-themes.md, In the panel), as the Windows checks have it.
    func testAPartStepsAsideToTheNearestFreePlace() throws {
        let theme = try XCTUnwrap(ThemeCollection(data: Data(contentsOf: blocks)).themes.first?.pictures)
        XCTAssertTrue(theme.prepare())
        // A picture that is clear at its sides, 2 of 44 at each: only its visible pixels count.
        var made = PartShape(width: 44, height: 44)
        for y in 0..<44 { for x in 2..<42 { made[x, y] = true } }
        theme.shapes[0] = made
        let shape = theme.shape(0)
        func empty(_ x: Int) -> Bool { !(0..<shape.height).contains { shape[x, $0] } }
        let clear = (0..<shape.width).prefix(while: empty).count, clearRight = (0..<shape.width).reversed().prefix(while: empty).count
        XCTAssertGreaterThan(clear, 0)
        XCTAssertGreaterThan(clearRight, 0)
        XCTAssertLessThan(clear + clearRight, shape.width / 2)
        let card = CardEdge(left: 12, right: 700 - 12, top: 90, title: .null)
        func at(_ header: [CGRect] = [], cards: [CardEdge]? = nil, title: CGRect = .null) -> CGPoint? {
            let cards = cards ?? [CardEdge(left: card.left, right: card.right, top: card.top, title: title)]
            return theme.spots(panelWidth: 700, cards: cards, header: header)[0]
        }
        XCTAssertEqual(at(), CGPoint(x: -180, y: 90 - 34), "a part in nothing's way stands at its own place")
        // Its own place is 520 to 564; a tab strip from 500 to 600 sends it left, to where its visible pixels clear the strip.
        let tabs = CGRect(x: 500, y: 60, width: 100, height: 30)
        let left = try XCTUnwrap(at([tabs]))
        XCTAssertEqual(left.x + 700, CGFloat(500 - 44 + clearRight))
        // One that would cover a strip from 530 rather goes right, the nearer side.
        let right = try XCTUnwrap(at([CGRect(x: 440, y: 60, width: 90, height: 30)]))
        XCTAssertEqual(right.x + 700, CGFloat(530 - clear))
        // The card's title counts too.
        XCTAssertNotEqual(at(title: CGRect(x: 530, y: 80, width: 40, height: 14)), CGPoint(x: -180, y: 56))
        XCTAssertNil(at(cards: []), "a part stands on no card")
        XCTAssertNil(at(cards: [CardEdge(left: 12, right: 688, top: 20, title: .null)]), "a part is above the panel's top edge")
        XCTAssertEqual(at(cards: [CardEdge(left: 12, right: 200, top: 90, title: .null)])?.x, CGFloat(200 - 1 - 22 - 700), "nearest place over a card")
    }

    /// The example with another place in the panel for its part.
    private func blocks(panel: [String: Any]) throws -> Data {
        var object = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: blocks)) as? [String: Any])
        var themes = try XCTUnwrap(object["themes"] as? [[String: Any]])
        var parts = try XCTUnwrap(themes[0]["parts"] as? [[String: Any]])
        parts[0]["panel"] = panel
        themes[0]["parts"] = parts
        object["themes"] = themes
        return try JSONSerialization.data(withJSONObject: object)
    }

    /// Where the edge has no room, a part with `inside` stands inside a card (spec/picture-themes.md, Inside a card).
    func testAPartStandsInsideACardWhereTheEdgeHasNoRoom() throws {
        let theme = try XCTUnwrap(ThemeCollection(data: blocks(panel: ["x": -180, "y": -34, "inside": 40])).themes.first?.pictures)
        XCTAssertTrue(theme.prepare())
        // Clear at its sides, 2 of 44 at each, as above.
        var made = PartShape(width: 44, height: 44)
        for y in 0..<44 { for x in 2..<42 { made[x, y] = true } }
        theme.shapes[0] = made
        XCTAssertEqual(made.bounds, CGRect(x: 2, y: 0, width: 40, height: 44))
        // A header over the whole band above the card: no place on its edge.
        let crowded = [CGRect(x: 0, y: 40, width: 700, height: 50)]
        func card(right: CGFloat = 688, bottom: CGFloat = 238, title: CGRect = .null, shows: [CGRect] = []) -> CardEdge {
            CardEdge(left: 12, right: right, top: 90, title: title, bottom: bottom, shows: { shows })
        }
        var inside: [Int?] = []
        func at(_ cards: [CardEdge], header: [CGRect] = crowded) -> CGPoint? {
            theme.spots(panelWidth: 700, cards: cards, header: header, inside: &inside)[0]
        }
        XCTAssertEqual(at([card()]), CGPoint(x: -180, y: 90 + 40), "inside, its top 40 below the card's edge, at its own x")
        XCTAssertEqual(inside, [520])
        // What the card shows at its own place sends it to the nearest place where its visible pixels clear it: right, the nearer side.
        inside = []
        let text = CGRect(x: 500, y: 120, width: 60, height: 20)
        XCTAssertEqual(at([card(shows: [text])]), CGPoint(x: 558 - 700, y: 130))
        // It keeps that place while it fits there, also when its own place is free again.
        XCTAssertEqual(at([card()]), CGPoint(x: 558 - 700, y: 130), "a part inside a card does not keep its place")
        XCTAssertTrue(theme.insideStillFits(panelWidth: 700, cards: [card()], spots: [CGPoint(x: -142, y: 130)], inside: inside))
        XCTAssertFalse(theme.insideStillFits(panelWidth: 700, cards: [card(shows: [CGRect(x: 590, y: 150, width: 20, height: 10)])],
                                             spots: [CGPoint(x: -142, y: 130)], inside: inside), "something the card shows now would be covered")
        XCTAssertFalse(theme.insideStillFits(panelWidth: 700, cards: [], spots: [CGPoint(x: -142, y: 130)], inside: inside), "the card went")
        // Back on the edge as soon as a place there fits.
        XCTAssertEqual(at([card()], header: []), CGPoint(x: -180, y: 90 - 34))
        XCTAssertEqual(inside, [nil])
        // 8 from the card's sides and bottom, counting only its visible pixels; its title counts too.
        XCTAssertEqual(at([card(right: 520 + 42 + 8)])?.x, -180)
        XCTAssertEqual(at([card(right: 520 + 42 + 7)])?.x, -181, "a part inside comes nearer than 8 to the card's side")
        inside = []
        XCTAssertEqual(at([card(bottom: 130 + 44 + 8)])?.y, 130)
        XCTAssertNil(at([card(bottom: 130 + 44 + 7)]), "a part inside comes nearer than 8 to the card's bottom")
        XCTAssertNil(at([card(bottom: .nan)]), "a card without a known bottom has no room inside")
        XCTAssertNotEqual(at([card(title: CGRect(x: 510, y: 125, width: 40, height: 10))])?.x, -180)
        // Without `inside` it is hidden, as before.
        let plain = try XCTUnwrap(ThemeCollection(data: Data(contentsOf: blocks)).themes.first?.pictures)
        XCTAssertTrue(plain.prepare())
        XCTAssertNil(plain.spots(panelWidth: 700, cards: [card()], header: crowded)[0])
    }

    /// In the app: the part stands inside a Home card where nothing shows, moves at once when the card's text grows under it,
    /// and keeps its new place when the panel opens again. A card's body begins below what a part on the edge reaches.
    func testAPartInsideAHomeCardMovesWhenItWouldCoverSomething() throws {
        // A place above the panel's top edge never fits on a card's edge.
        try blocks(panel: ["x": -180, "y": -300, "inside": 40]).write(to: installed)
        let shell = launch { $0.style = "pack-1" }
        let label = NSTextField(labelWithString: "x")
        label.lineBreakMode = .byTruncatingTail
        label.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        let body = NSView()
        label.translatesAutoresizingMaskIntoConstraints = false
        body.addSubview(label)
        NSLayoutConstraint.activate([label.leadingAnchor.constraint(equalTo: body.leadingAnchor), label.topAnchor.constraint(equalTo: body.topAnchor),
                                     label.trailingAnchor.constraint(lessThanOrEqualTo: body.trailingAnchor)])
        for (order, id) in ["one", "two", "three"].enumerated() {
            shell.registries.cards.register(ViewContribution(id: id, title: id.capitalized, order: order) { id == "three" ? body : NSView() })
        }
        let layout = SnapshotViews.notchedDisplay
        try shell.withDiagnosticLayout(layout) {
            defer { shell.close(restoreFocus: false) }
            let parts = shell.surface.parts
            shell.open(keyboard: false, recordAction: false)
            let content = shell.panel.contentView
            func world(_ v: NSView) -> CGRect { shell.surface.world.convert(v.bounds, from: v) }
            let cards = views(in: content).compactMap { $0 as? CardView }
            XCTAssertEqual(cards.count, 3)
            for card in cards {
                let body = try XCTUnwrap(card.content)
                XCTAssertGreaterThanOrEqual(world(card).maxY - world(body).maxY, CGFloat(PictureTheme.maxHang),
                                            "a part on the edge could cover what the body of \(card.identifier?.rawValue ?? "") shows")
            }
            let three = try XCTUnwrap(cards.first { $0.identifier?.rawValue == "card-three" })
            let panel = shell.surface.local(layout.surface(expanded: true))
            XCTAssertEqual(parts.at(0).frame.minX, panel.maxX - 180, accuracy: 0.6)
            XCTAssertEqual(parts.at(0).frame.maxY, world(three).maxY - 40, accuracy: 0.6, "the part is not 40 inside the card")
            XCTAssertGreaterThan(parts.at(0).opacity, 0)
            XCTAssertTrue(shell.watchesPartInside)
            // The text grows across the card, under the part: it goes at once, to the nearest place where nothing shows.
            label.stringValue = String(repeating: "A long line of text ", count: 8)
            RunLoop.current.run(until: Date().addingTimeInterval(0.1))
            XCTAssertLessThanOrEqual(parts.at(0).frame.maxX, world(three).minX, "the part stays over the text")
            XCTAssertEqual(parts.at(0).frame.maxY, world(three).maxY - 40, accuracy: 0.6)
            let moved = parts.at(0).frame
            // It keeps that place, also when the panel opens again and its own place is free.
            label.stringValue = "x"
            shell.close(restoreFocus: false)
            XCTAssertFalse(shell.watchesPartInside, "watched while the panel is closed")
            shell.open(keyboard: false, recordAction: false)
            XCTAssertEqual(parts.at(0).frame.minX, moved.minX, accuracy: 0.6, "a part inside a card does not keep its place")
        }
    }

    func testAPartMovesOntoAHomeCardAndBack() throws {
        try FileManager.default.copyItem(at: blocks, to: installed)
        let shell = launch { $0.style = "pack-1" }
        for (order, id) in ["one", "two", "three"].enumerated() {
            shell.registries.cards.register(ViewContribution(id: id, title: id.capitalized, order: order) { NSView() })
        }
        shell.registries.tabs.register(ViewContribution(id: "other", title: "Other", order: 0) { NSView() })
        let layout = SnapshotViews.notchedDisplay
        try shell.withDiagnosticLayout(layout) {
            defer { shell.close(restoreFocus: false) }
            let parts = shell.surface.parts
            func shows() -> Bool { parts.at(0).opacity > 0 }
            shell.open(keyboard: false, recordAction: false)
            let content = shell.panel.contentView
            let card = try XCTUnwrap(views(in: content).first { $0.identifier?.rawValue == "card-three" })
            let edge = shell.surface.world.convert(card.bounds, from: card).maxY
            let panel = shell.surface.local(layout.surface(expanded: true))
            XCTAssertEqual(parts.at(0).frame.minX, panel.maxX - 180, accuracy: 0.6)
            XCTAssertEqual(parts.at(0).frame.maxY, edge + 34, accuracy: 0.6, "the part does not stand on the card's top edge")
            XCTAssertTrue(shows())
            shell.selectTab("other")
            XCTAssertFalse(shows(), "the part stays on another tab")
            shell.selectTab("home")
            XCTAssertTrue(shows(), "the part does not come back with Home")
            shell.setEditing(true)
            XCTAssertFalse(shows(), "the part stays while the cards are edited")
            shell.setEditing(false)
            XCTAssertTrue(shows())
            shell.close(restoreFocus: false)
            let pill = layout.surface(expanded: false, wing: shell.wing)
            XCTAssertEqual(parts.at(0).frame.minX, shell.surface.local(pill).maxX - 60, accuracy: 0.6, "the part is not back on the pill")
            XCTAssertTrue(shows())
            // A hover that rests on what hangs out below the pill opens the panel; just below it, it does not.
            shell.completeHover(at: CGPoint(x: pill.maxX - 60 + 22, y: pill.maxY - 52))
            XCTAssertFalse(shell.state.expanded, "a hover beside the part opens the panel")
            shell.completeHover(at: CGPoint(x: pill.maxX - 60 + 22, y: pill.maxY - 44))
            XCTAssertTrue(shell.state.expanded, "a hover on a hanging part does not open the panel")
        }
    }

    // MARK: Frames

    func testAFrameKeepsItsCornersAndRepeatsWholeCopies() throws {
        // A 6 x 6 picture: red corners of 2 pixels, a green middle; slices of 1 point at scale 2.
        var rgba = [UInt8](repeating: 0, count: 6 * 6 * 4)
        for y in 0..<6 { for x in 0..<6 {
            let corner = (x < 2 || x >= 4) && (y < 2 || y >= 4)
            let i = (y * 6 + x) * 4
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = corner ? (255, 0, 0, 255) : (0, 255, 0, 255)
        } }
        let provider = try XCTUnwrap(CGDataProvider(data: Data(rgba) as CFData))
        let picture = try XCTUnwrap(CGImage(width: 6, height: 6, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: 24, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                            bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue), provider: provider, decode: nil,
                                            shouldInterpolate: false, intent: .defaultIntent))
        let frame = ThemeFrame(picture: "a", scale: 2, left: 1, top: 1, right: 1, bottom: 1, repeatAcross: true, repeatDown: false)
        func pixel(_ image: CGImage, _ x: Int, _ y: Int) -> [UInt8] {
            var out = [UInt8](repeating: 0, count: 4)
            let context = CGContext(data: &out, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                    bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            context.interpolationQuality = .none
            context.draw(image, in: CGRect(x: -x, y: -(image.height - 1 - y), width: image.width, height: image.height))
            return out
        }
        for (size, scale) in [(CGSize(width: 40, height: 20), CGFloat(2)), (CGSize(width: 13, height: 7), 1), (CGSize(width: 1, height: 1), 2)] {
            let image = try XCTUnwrap(FrameArt.image(frame, picture: picture, size: size, scale: scale))
            XCTAssertEqual([image.width, image.height], [Int(size.width * scale), Int(size.height * scale)], "\(size)")
            XCTAssertEqual(pixel(image, 0, 0), [255, 0, 0, 255], "the corner at \(size) x \(scale)")
            XCTAssertEqual(pixel(image, image.width - 1, image.height - 1), [255, 0, 0, 255], "the far corner at \(size) x \(scale)")
            if size.width > 2 { XCTAssertEqual(pixel(image, image.width / 2, image.height / 2), [0, 255, 0, 255], "the middle at \(size) x \(scale)") }
        }
        // Pressed: mixed toward black by 0.10, keeping the transparency.
        let pressed = try XCTUnwrap(FrameArt.image(frame, picture: picture, size: CGSize(width: 10, height: 10), scale: 1, tint: .pressed))
        XCTAssertEqual(pixel(pressed, 0, 0)[3], 255)
        XCTAssertLessThan(pixel(pressed, 0, 0)[0], 235)
    }

    func testFramesGoWithIncreaseContrastAndWithAnotherStyle() throws {
        try FileManager.default.copyItem(at: blocks, to: installed)
        _ = launch { $0.style = "pack-1" }
        XCTAssertNotNil(Palette.frame("card"))
        XCTAssertNil(Palette.frame("control"), "a frame that is missing is drawn as always")
        DisplayOptions.increaseContrastOverride = true
        XCTAssertNil(Palette.frame("card"), "no frames with Increase contrast")
        XCTAssertEqual(Palette.opacity(try XCTUnwrap(Palette.style)), 100)
        DisplayOptions.increaseContrastOverride = nil
        let card = CardView(title: nil, content: NSView())
        card.frame = NSRect(x: 0, y: 0, width: 200, height: 120)
        card.display()
        XCTAssertNotNil(card.layer?.contents, "a card wears the card frame")
        XCTAssertNil(card.layer?.backgroundColor)
        Palette.style = nil
        card.needsDisplay = true
        card.display()
        XCTAssertNil(card.layer?.contents, "the plain look is back with another style")
    }

    /// The fill of a bar, a slider's grip at its own size and the selected tab on the accent frame.
    func testTheFillTheGripAndTheSelectedTabWearTheirFrames() throws {
        try FileManager.default.copyItem(at: pictures.appendingPathComponent("valid/limits.qnotchpack"), to: installed)
        _ = launch { $0.style = "pack-1" }
        XCTAssertNotNil(Palette.frame("thumb"))
        func layers(_ view: NSView) -> [CALayer] { [view.layer].compactMap { $0 } + view.subviews.flatMap(layers) }
        let bar = ProgressBar()
        bar.frame = NSRect(x: 0, y: 0, width: 200, height: 4)
        bar.set(progress: 0.5, animated: false)
        bar.layoutSubtreeIfNeeded()
        bar.subviews.forEach { $0.display() }
        XCTAssertTrue(bar.subviews.contains { $0.layer?.contents != nil }, "the done part of a bar does not wear the fill frame")
        // Orange and red say something, so a usage bar keeps them over the track frame.
        for (percent, framed) in [(40.0, true), (74.9, true), (75, false), (90, false)] {
            let usage = UsageBar(percent: percent)
            usage.frame = NSRect(x: 0, y: 0, width: 200, height: 5)
            usage.layoutSubtreeIfNeeded()
            usage.display()
            let done = try XCTUnwrap(usage.subviews.first as? FillView)
            done.display()
            XCTAssertTrue(usage.isFramed, "at \(percent)% a usage bar does not wear the track frame")
            XCTAssertEqual(done.isFramed, framed, "the done part of a usage bar at \(percent)%")
            XCTAssertEqual(done.layer?.backgroundColor == nil, framed, "the color of a usage bar at \(percent)%")
        }
        let slider = LevelSlider(label: "Level")
        slider.frame = NSRect(x: 0, y: 0, width: 200, height: 18)
        slider.value = 50
        slider.layoutSubtreeIfNeeded()
        slider.subviews.forEach { $0.display() }
        // The grip is 14 wide; the picture of 4 pixels at scale 1 is 4 points, centered on it.
        let grip = try XCTUnwrap(slider.subviews.last?.layer?.sublayers?.first { $0.contents != nil }, "the grip does not wear the thumb frame")
        XCTAssertEqual(grip.frame, CGRect(x: 5, y: 5, width: 4, height: 4))
        let tabs = TabBar(items: [("home", "house", "Home"), ("other", "star", "Other")], selected: 0) { _ in }
        tabs.frame = NSRect(x: 0, y: 0, width: 120, height: 34)
        tabs.layoutSubtreeIfNeeded()
        tabs.subviews.forEach { $0.display() }
        let selected = try XCTUnwrap(tabs.subviews.compactMap { $0 as? HoverButton }.first { $0.identifier?.rawValue == "tab-home" })
        XCTAssertEqual(selected.contentTintColor, Palette.onAccent, "the selected tab's icon is not dark on the accent frame")
        XCTAssertTrue(tabs.subviews.contains { ($0 as? FillView)?.isFramed == true }, "the selected tab does not wear the accent frame")
        // A button draws its title into its layer: the frame is drawn under it, and stays after the title is drawn.
        let button = HoverButton("Choose", style: .plain) {}
        button.frame = NSRect(x: 0, y: 0, width: 120, height: 28)
        button.display()
        XCTAssertNotNil(button.frameImage, "a button does not wear the control frame")
        XCTAssertNil(button.layer?.backgroundColor)
    }

    /// Lays `view` out at this size in a window that never shows: only there does its frame bind its content, as in the panel.
    private func host(_ view: NSView, width: CGFloat, height: CGFloat) -> NSWindow {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: height), styleMask: .borderless, backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        view.frame = NSRect(x: 0, y: 0, width: width, height: height)
        window.contentView?.addSubview(view)
        window.contentView?.layoutSubtreeIfNeeded()
        return window
    }

    private func themes(_ file: String) throws -> [NotchTheme] {
        let themes = try ThemeCollection(contentsOf: pictures.appendingPathComponent("valid/\(file).qnotchpack")).themes
        for theme in themes { XCTAssertTrue(theme.pictures?.prepare() ?? true) }
        return themes
    }

    /// The AI tab's cards as they show with `style`: the provider with more to say first.
    private func usageCards(_ style: NotchTheme?, module: AiModule) throws -> (cards: [FillView], window: NSWindow) {
        Palette.style = style
        let tab = AiTabView(module: module)
        tab.reload()
        let window = host(tab, width: 664, height: 308)
        let cards = ["Claude Code", "Codex"].compactMap { name in
            views(in: tab).compactMap { $0 as? FillView }.first { $0.accessibilityRole() == .group && $0.accessibilityLabel() == name }
        }
        XCTAssertEqual(cards.count, 2)
        cards.forEach { $0.display() }
        return (cards, window)
    }

    private func usageModule() -> AiModule {
        let diagnostics = Runtime.diagnostics
        Runtime.diagnostics = true // two providers with sample readings, and no requests
        defer { Runtime.diagnostics = diagnostics }
        let module = AiModule()
        module.initialize(ModuleContext(settings: SettingsStore(directory: directory), registries: ModuleRegistries(), shell: nil))
        return module
    }

    /// The cards of the AI tab wear the card frame, clear its sides and let a level through, all as Home's cards do.
    func testUsageCardsWearTheCardFrameLikeHomeCards() throws {
        DisplayOptions.increaseContrastOverride = false
        let module = usageModule()
        defer { module.stop() }
        let wide = try themes("wide-card") // 28 and 24 at its sides; a version 4 and a version 3 entry
        for (style, left, right) in [(wide[0], 28.0, 24.0), (wide[1], 16, 16), (nil, 16, 16)] as [(NotchTheme?, CGFloat, CGFloat)] {
            let name = style.map { "version \($0.version)" } ?? "Default"
            let shown = try usageCards(style, module: module)
            for card in shown.cards {
                XCTAssertEqual(card.isFramed, style != nil, "\(name): the card frame")
                XCTAssertEqual(card.layer?.contents != nil, style != nil, "\(name): the card frame's picture")
                XCTAssertEqual(card.layer?.backgroundColor == nil, style != nil, "\(name): the plain fill")
                let content = try XCTUnwrap(card.subviews.first)
                let box = content.alignmentRect(forFrame: content.frame)
                XCTAssertEqual([box.minX, card.bounds.maxX - box.maxX], [left, right], "\(name): room at the sides")
                XCTAssertEqual([box.minY, card.bounds.maxY - box.maxY].sorted(), [12, 14], "\(name): room above and below")
                for view in views(in: content) where view !== content {
                    let edges = view.convert(view.alignmentRect(forFrame: view.bounds), to: card)
                    XCTAssertTrue(edges.minX >= left - 2.5 && edges.maxX <= card.bounds.maxX - right + 2.5, "\(name): \(type(of: view)) stands on the bevel")
                }
            }
        }
        // Over a pool both kinds of cards are see-through, unless the display has to be easier to read.
        let pool = try XCTUnwrap(themes("mixed-entries").first { $0.pictures?.level != nil })
        for contrast in [false, true] {
            DisplayOptions.increaseContrastOverride = contrast
            let shown = try usageCards(pool, module: module)
            let home = CardView(title: nil, content: NSView())
            home.frame = NSRect(x: 0, y: 0, width: 200, height: 120)
            home.display()
            let fill = try XCTUnwrap(home.layer?.backgroundColor)
            if !DisplayOptions.reduceTransparency { XCTAssertEqual(fill.alpha < 0.7, !contrast) }
            for card in shown.cards { XCTAssertEqual(card.layer?.backgroundColor, fill, "increased contrast \(contrast): not as see-through as a Home card") }
        }
    }

    /// A provider with little to say has a short card beside a tall one. Auto Layout picks any height where the layout leaves it
    /// open, so the weakest possible wish for a taller card shows whether it does.
    func testAUsageCardKeepsItsOwnHeightBesideATallerOne() throws {
        DisplayOptions.increaseContrastOverride = false
        let module = usageModule()
        defer { module.stop() }
        for style in try themes("wide-card") + themes("limits") + [nil] {
            let (cards, window) = try usageCards(style, module: module)
            let own = cards.map(\.fittingSize.height)
            for card in cards {
                XCTAssertFalse(card.hasAmbiguousLayout, "\(style?.name ?? "Default"): the height of \(card.accessibilityLabel() ?? "") is left open")
                let taller = card.heightAnchor.constraint(equalToConstant: 400)
                taller.priority = NSLayoutConstraint.Priority(1)
                taller.isActive = true
            }
            window.contentView?.layoutSubtreeIfNeeded()
            for (card, own) in zip(cards, own) { XCTAssertEqual(card.frame.height, own, accuracy: 0.5, "\(style?.name ?? "Default"): \(card.accessibilityLabel() ?? "") is stretched") }
            XCTAssertLessThan(own[1], own[0] - 20, "both cards have as much to say in this case")
        }
    }

    /// The lengths on the Timer card share a row that is too short for them evenly, with every number in full.
    func testPresetChipsShareAShortRowEvenly() throws {
        DisplayOptions.increaseContrastOverride = false
        let module = TimerModule(), registry = ModuleRegistries()
        module.initialize(ModuleContext(settings: SettingsStore(directory: directory), registries: registry, shell: nil))
        defer { module.stop() }
        func chips(in view: NSView) throws -> [HoverButton] {
            view.layoutSubtreeIfNeeded()
            let picker = try XCTUnwrap(views(in: view).first { $0 is ChipPicker })
            let chips = picker.subviews.compactMap { $0 as? HoverButton }.sorted { $0.frame.minX < $1.frame.minX }
            XCTAssertEqual(chips.count, TimerModule.presets.count)
            for chip in chips {
                chip.display()
                let room = chip.frameImage == nil ? chip.cell?.titleRect(forBounds: chip.bounds).width ?? 0 : chip.face.width
                XCTAssertGreaterThanOrEqual(room, ceil(chip.attributedTitle.size().width), "\(chip.text) is cut")
            }
            for (chip, next) in zip(chips, chips.dropFirst()) { XCTAssertEqual(next.frame.minX - chip.frame.maxX, 4, accuracy: 0.01) }
            XCTAssertLessThanOrEqual(picker.convert(try XCTUnwrap(chips.last).frame, to: view).maxX, view.bounds.maxX)
            return chips
        }
        let wide = try themes("wide-card")[0], framed = try themes("limits")[0]
        // A Home card is 213 wide. The same row in a frame of 26 at each side is 24 shorter.
        for (style, width) in [(nil, 213), (wide, 213), (framed, 213), (framed, 189)] as [(NotchTheme?, CGFloat)] {
            Palette.style = style
            let card = CardView(title: "Timer", content: try XCTUnwrap(registry.cards.items.first).makeView())
            let window = host(card, width: width, height: HomeView.rowHeight)
            defer { window.close() }
            for minutes in TimerModule.presets {
                module.choose(minutes: minutes)
                let widths = try chips(in: card).map(\.frame.width)
                XCTAssertLessThan(widths.reduce(0, +), 4 * 44, "the row is not too short in this case")
                for each in widths { XCTAssertEqual(each, widths[0], accuracy: 0.01, "\(style?.name ?? "Default") at \(width) with \(minutes): \(widths)") }
            }
        }
        // With room every chip has the width its text asks for.
        for style in [nil, framed] {
            Palette.style = style
            let tab = try XCTUnwrap(registry.tabs.items.first).makeView()
            let window = host(tab, width: 664, height: 308)
            defer { window.close() }
            for chip in try chips(in: tab) { XCTAssertEqual(chip.frame.width, max(44, chip.intrinsicContentSize.width), accuracy: 0.5, chip.text) }
        }
    }

    /// The tab strip stands clear of the edit button by at least what is between the buttons, and never moves for it.
    func testTheTabStripKeepsItsDistanceFromTheEditButton() throws {
        DisplayOptions.increaseContrastOverride = false
        let framed = try themes("limits")[0]
        func panel(_ style: NotchTheme?, tabs count: Int, selected: String, name: String) -> (view: PanelView, window: NSWindow) {
            Palette.style = style
            let tabs = ["home", "search"] + (2..<count).map { "tab-\($0)" }
            let view = PanelView(tabs: tabs.map { PanelView.Tab(id: $0, symbol: "star", title: $0) }, selected: selected, profile: (name, nil), pinned: false,
                                 select: { _ in }, togglePin: {}, openSettings: {}, toggleEdit: {}, reorderTabs: { _ in })
            return (view, host(view, width: 688, height: 330))
        }
        func texts(_ view: PanelView) -> [CGFloat] {
            views(in: view.header[0]).compactMap { $0 as? NSTextField }.suffix(2).map { min($0.frame.width, ceil($0.intrinsicContentSize.width)) }
        }
        // The columns of the header with something drawn, from the strip on.
        func drawn(_ view: PanelView) throws -> [ClosedRange<CGFloat>] {
            let image = try ShellController.image(of: view), scale = CGFloat(image.width) / view.bounds.width
            let bitmap = NSBitmapImageRep(cgImage: image), row = Int((view.isFlipped ? view.tabBar.frame.midY : view.bounds.maxY - view.tabBar.frame.midY) * scale) + 1
            var runs: [ClosedRange<CGFloat>] = []
            for x in Int(view.tabBar.frame.minX * scale)..<image.width where (bitmap.colorAt(x: x, y: row)?.alphaComponent ?? 0) > 0.02 {
                let at = CGFloat(x) / scale
                if let last = runs.last, at - last.upperBound <= 1 / scale + 0.001 { runs[runs.count - 1] = last.lowerBound...at } else { runs.append(at...at) }
            }
            return runs
        }
        for count in [5, 11, 13] {
            for name in ["Al", "Alexandra", "Alexandra Konstantina of Somewhere"] {
                let what = "\(count) tabs, a name of \(name.count)"
                let (home, window) = panel(framed, tabs: count, selected: "home", name: name), strip = home.tabBar.frame
                let runs = try drawn(home)
                XCTAssertEqual(runs.count, 4, "\(what): the strip, edit, pin and settings do not stand apart: \(runs)")
                if runs.count == 4 {
                    let gaps = zip(runs, runs.dropFirst()).map { $1.lowerBound - $0.upperBound }
                    XCTAssertGreaterThanOrEqual(gaps[0], max(gaps[1], gaps[2]), "\(what): \(gaps)")
                }
                XCTAssertEqual(strip.midX, home.bounds.midX, accuracy: 0.5, what)
                let tabs = home.tabBar.subviews.compactMap { $0 as? HoverButton }
                XCTAssertEqual(tabs.count, count)
                for tab in tabs {
                    XCTAssertEqual(tab.frame.width, tabs[0].frame.width, accuracy: 0.01, what)
                    XCTAssertTrue(home.tabBar.bounds.insetBy(dx: 2.9, dy: 0).contains(tab.frame), "\(what): a tab leaves the strip")
                }
                XCTAssertGreaterThanOrEqual(tabs[0].frame.width, 28, "\(what): the tabs are too narrow for their icons")
                if count == 5 { XCTAssertEqual(tabs[0].frame.width, 40, "\(what): narrower with room to spare") }
                // The same on a tab without the edit button, and while editing there.
                let (other, second) = panel(framed, tabs: count, selected: "search", name: name)
                XCTAssertEqual(other.tabBar.frame, strip, what)
                other.setEditing(true, onHome: false)
                other.layoutSubtreeIfNeeded()
                XCTAssertEqual(other.tabBar.frame, strip, what)
                // The name and the date keep at least what they have without frames.
                let (plain, third) = panel(nil, tabs: count, selected: "home", name: name)
                for (now, before) in zip(texts(home), texts(plain)) { XCTAssertGreaterThanOrEqual(now, before - 4, "\(what): the name or the date is cut more") }
                XCTAssertGreaterThanOrEqual(strip.minX - home.header[0].frame.maxX, 8 - 2.5, "\(what): the strip runs into the name")
                XCTAssertEqual(plain.tabBar.intrinsicContentSize.width, CGFloat(count * 42 + 4), "\(what): without frames the strip is as always")
                XCTAssertTrue(plain.tabBar.subviews.compactMap { $0 as? HoverButton }.allSatisfy { $0.frame.width == 40 }, what)
                [window, second, third].forEach { $0.close() }
            }
        }
    }

    private func spin() { RunLoop.main.run(until: Date().addingTimeInterval(0.05)) }
}
