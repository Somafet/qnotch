import AppKit
import XCTest
@testable import QNotchMac

/// Nothing in the AI apps views may have an ambiguous place: which tile takes the spare room would
/// then depend on the order the rest of the window was built in.
final class AiAppsLayoutTests: XCTestCase {
    private let module = AiModule()
    private var window: NSWindow!

    private func all(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(all) }

    /// The view in a window, because only there does AppKit report ambiguity.
    private func apps(_ count: Int, compact: Bool, host: (NSView) -> NSView) -> (root: NSView, view: AiAppsView) {
        let view = AiAppsView(module: module, compact: compact)
        view.show((0..<count).map { index in
            (AiModule.App(id: "app\(index)", name: "Calculator \(index)", url: URL(fileURLWithPath: "/System/Applications/Calculator.app"), custom: true),
             index < 2 ? index + 1 : nil)
        })
        let root = host(view)
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 700, height: 400), styleMask: .borderless, backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        window.contentView?.addSubview(root)
        root.layoutSubtreeIfNeeded()
        return (root, view)
    }

    private func check(_ root: NSView, _ name: String) {
        for view in all(root) where view !== root && !view.isHiddenOrHasHiddenAncestor && view.window != nil {
            XCTAssertFalse(view.hasAmbiguousLayout, "\(name): \(type(of: view)) \(view.frame)")
        }
    }

    private func tiles(_ view: NSView, in root: NSView) -> [NSRect] {
        all(view).filter { $0.accessibilityRole() == .button }.map { $0.convert($0.bounds, to: root) }
    }

    private func card(_ view: NSView) -> NSView {
        let card = CardView(title: "AI apps", content: view)
        card.frame = NSRect(x: 0, y: 0, width: 214, height: HomeView.rowHeight)
        return card
    }

    func testHomeCardTilesKeepTheirSizeAndPlace() {
        for count in 1...5 {
            let (root, view) = apps(count, compact: true, host: card)
            check(root, "\(count) apps")
            // At most four; the fourth fits only without spacing.
            let step: CGFloat = count < 4 ? 52 : 46
            XCTAssertEqual(tiles(view, in: root), (0..<min(count, 4)).map { NSRect(x: 14 + CGFloat($0) * step, y: 65, width: 46, height: 46) })
        }
    }

    func testHomeCardWithoutApps() throws {
        let (root, view) = apps(0, compact: true, host: card)
        check(root, "no apps")
        XCTAssertTrue(tiles(view, in: root).isEmpty)
        let text = try XCTUnwrap(all(view).first { $0 is NSTextField && !$0.isHiddenOrHasHiddenAncestor })
        XCTAssertEqual(text.alignmentRect(forFrame: text.convert(text.bounds, to: root)).minX, 14)
        XCTAssertEqual(text.convert(text.bounds, to: root).maxY, 111)
    }

    /// One view shown again with other apps, as a scan does.
    func testTilesAreRebuiltInPlace() {
        let (root, view) = apps(4, compact: true, host: card)
        view.show([])
        root.layoutSubtreeIfNeeded()
        check(root, "emptied")
        view.show([(AiModule.App(id: "a", name: "A", url: URL(fileURLWithPath: "/System/Applications/Calculator.app"), custom: true), 1)])
        root.layoutSubtreeIfNeeded()
        check(root, "one again")
        XCTAssertEqual(tiles(view, in: root), [NSRect(x: 14, y: 65, width: 46, height: 46)])
    }

    /// In the AI tab a tile is as wide as its name, never squeezed.
    func testTabTilesFitTheirNames() {
        for count in [0, 1, 2, 4, 6] {
            let (root, view) = apps(count, compact: false) { view in
                let root = NSView(frame: NSRect(x: 0, y: 0, width: 640, height: 300))
                embed(column([line("Apps"), view], spacing: 8), in: root, inset: 0)
                return root
            }
            check(root, "tab, \(count) apps")
            XCTAssertEqual(tiles(view, in: root).count, count)
            for text in all(view).compactMap({ $0 as? NSTextField }) where !text.isHiddenOrHasHiddenAncestor {
                XCTAssertGreaterThanOrEqual(text.frame.width, text.intrinsicContentSize.width - 1, text.stringValue)
            }
        }
    }
}
