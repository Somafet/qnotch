import AppKit
import XCTest
@testable import QNotchMac

// AppKit UI regressions use the project's XCTest baseline (Xcode 15 / Swift 5.9).
final class TabPageViewTests: XCTestCase {
    private final class Body: NSView, TabHeaderProviding, PanelKeyboardContent {
        let tabHeaderActions: NSView
        let action: HoverButton
        let scroll = NSScrollView()
        let document = FlippedView()
        var presses = 0
        var focused = false

        init() {
            action = HoverButton("Clear all", style: .plain, action: {})
            tabHeaderActions = row([action], spacing: 4)
            super.init(frame: .zero)
            action.handler = { [weak self] in self?.presses += 1 }
            scroll.documentView = document
            scroll.drawsBackground = false
            scroll.hasVerticalScroller = true
            embed(scroll, in: self, inset: 0, fill: true)
        }
        required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
        func focusKeyboard() { focused = true }
    }

    @MainActor
    func testActionsStayFixedAndPageKeepsAccessibleNameWithoutVisibleTitle() async throws {
        for width: CGFloat in [320, 664] {
            for title in ["Media", "Scheduled tasks", String(repeating: "長いタイトル — Long localized title ", count: 12)] {
                let body = Body()
                let page = TabPageView(id: "test", title: title, content: body)
                page.frame = NSRect(x: 0, y: 0, width: width, height: 308)
                page.layoutSubtreeIfNeeded()
                XCTAssertFalse(allViews(page).contains { ($0 as? NSTextField)?.stringValue == title }, "no visible page title")
                for height: CGFloat in [0, 44, 2000] {
                    body.document.frame = NSRect(x: 0, y: 0, width: width, height: height)
                    for hidden in [false, true] {
                        body.action.isHidden = hidden
                        body.scroll.isHidden = height == 0
                        body.scroll.contentView.scroll(to: NSPoint(x: 0, y: max(0, height - 100)))
                        page.layoutSubtreeIfNeeded()
                        // With its only action hidden the row collapses and the body moves up.
                        XCTAssertEqual(page.showsActionRow, !hidden)
                        XCTAssertEqual(page.header.frame.height, hidden ? 0 : 28)
                        XCTAssertEqual(page.bounds.maxY - page.header.frame.maxY, 0)
                        XCTAssertEqual(page.header.frame.minY - body.frame.maxY, hidden ? 0 : TabPageView.bodyGap)
                        XCTAssertEqual(body.frame.minX, 0)
                        XCTAssertEqual(body.frame.width, width)
                        if !hidden {
                            XCTAssertTrue(page.header.bounds.contains(body.tabHeaderActions.frame))
                            XCTAssertEqual(body.action.frame.height, 28)
                            XCTAssertEqual(body.action.convert(body.action.bounds, to: page.header).maxX, width)
                            body.action.performClick(nil)
                        }
                        XCTAssertTrue(page.isAccessibilityElement())
                        XCTAssertEqual(page.accessibilityRole(), .group)
                        XCTAssertEqual(page.accessibilityLabel(), title)
                        XCTAssertEqual(Outline.unnamedControls(in: Outline.text(for: page)), [])
                    }
                }
                XCTAssertEqual(body.presses, 3)
                page.focusKeyboard()
                XCTAssertTrue(body.focused, "The wrapper must forward Terminal's focus contract")
            }
        }
    }

    @MainActor
    func testTerminalAndTaildropShareCaptionBaselineAndBodyEdges() async throws {
        let previous = Runtime.diagnostics
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = previous }
        let session = TerminalModule()
        let terminal = TerminalTabView(module: session)
        let module = TaildropModule()
        module.showDemo(TaildropState(availability: .ready, targets: TaildropState.demo.targets))
        let taildrop = TaildropTabView(module: module)
        taildrop.reload()
        for tab in [terminal, taildrop] as [NSView] {
            tab.frame = NSRect(x: 0, y: 0, width: 664, height: 308)
            tab.layoutSubtreeIfNeeded()
        }
        let viewport = try XCTUnwrap(terminal.terminal.enclosingScrollView)
        let card = try XCTUnwrap(viewport.superview)
        XCTAssertEqual(viewport.frame, card.bounds.insetBy(dx: 6, dy: 6))
        XCTAssertEqual(session.screen.rows, Int((viewport.contentSize.height - 8) / TerminalCanvas.cellHeight))
        XCTAssertEqual(session.screen.columns, Int((viewport.contentSize.width - 12) / TerminalCanvas.cellWidth))
        let tile = try XCTUnwrap(allViews(taildrop).first { $0 is TaildropTile })
        let grid = try XCTUnwrap(tile.enclosingScrollView)
        let cardFrame = card.convert(card.bounds, to: terminal)
        let gridFrame = grid.convert(grid.bounds, to: taildrop)
        XCTAssertEqual(terminal.bounds.maxY - cardFrame.maxY, 28, accuracy: 0.5)
        XCTAssertEqual(cardFrame.maxY, gridFrame.maxY, accuracy: 0.5)
        XCTAssertEqual(cardFrame.minX, gridFrame.minX)
        XCTAssertEqual(cardFrame.maxX, gridFrame.maxX)
        func captionY(_ tab: NSView) throws -> CGFloat {
            let fields = allViews(tab).compactMap { $0 as? NSTextField }.filter { !$0.isHiddenOrHasHiddenAncestor }
            let top = try XCTUnwrap(fields.map { $0.convert($0.bounds, to: tab).midY }.max())
            return tab.bounds.maxY - top
        }
        XCTAssertEqual(try captionY(terminal), try captionY(taildrop), accuracy: 0.5)
    }

    private func allViews(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(allViews) }

    @MainActor
    func testBodyWithoutActionsStartsAtTopAndExceptionSurfaces() async {
        let body = NSView()
        let page = TabPageView(id: "timer", title: "Timer", content: body)
        page.frame = NSRect(x: 0, y: 0, width: 664, height: 308)
        page.layoutSubtreeIfNeeded()
        XCTAssertNil(page.actions)
        XCTAssertEqual(page.header.frame.height, 0)
        XCTAssertEqual(body.frame.height, 308, "content moves up into the freed title space")
        XCTAssertEqual(body.frame.maxY, page.bounds.maxY)
        XCTAssertEqual(page.accessibilityLabel(), "Timer")
        let search = SearchView { _ in [] }
        XCTAssertEqual(search.field.accessibilityLabel(), "Search QNotch")
        XCTAssertFalse(search.subviews.contains { $0 is TabPageView })
    }
}
