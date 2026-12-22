import AppKit
import XCTest
import QNotchMacCore
@testable import QNotchMac

final class DevicesSettingsTests: XCTestCase {
    private func views(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }

    private func settings(_ check: (DevicesModule, DevicesSettingsView, NSWindow) throws -> Void) rethrows {
        let previous = Runtime.diagnostics
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = previous }
        let module = DevicesModule(discovery: DeviceDiscoveryTests.Fake())
        module.initialize(ModuleContext(settings: .init(directory: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)),
                                        registries: ModuleRegistries(), shell: nil))
        defer { module.stop() }
        let page = DevicesSettingsView(module: module)
        let window = SettingsWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 900), styleMask: [.borderless], backing: .buffered, defer: true)
        embed(page, in: window.contentView!, inset: 20)
        window.contentView?.layoutSubtreeIfNeeded()
        try check(module, page, window)
    }

    func testSettingsLinkOnlyAdjustsLowContrastColors() {
        let link = Palette.rgb(0x0068DA), background = Palette.rgb(0xECECEC)
        let ink = NSColor.black.withAlphaComponent(0.85)
        let adjusted = rgb(HoverButton.settingsLink(link, background: background, ink: ink))
        XCTAssertGreaterThanOrEqual(adjusted.contrast(rgb(background)), 4.5)
        XCTAssertEqual(adjusted.red, 0, accuracy: 3)
        XCTAssertEqual(adjusted.green, 104, accuracy: 3)
        XCTAssertEqual(adjusted.blue, 218, accuracy: 3)
        XCTAssertEqual(HoverButton.settingsLink(link, background: .white, ink: ink), link)
    }

    func testSettingsColorsTrackAppearance() throws {
        try settings { module, page, window in
            module.demo(code: false)
            let link = try XCTUnwrap(views(page).first { $0.identifier?.rawValue == "devices-address-show" } as? NSButton)
            let primary = HoverButton("Add", style: .accent) {}
            window.contentView?.addSubview(primary)
            XCTAssertEqual(link.font?.pointSize, 13)
            for name in [NSAppearance.Name.aqua, .darkAqua] {
                window.appearance = NSAppearance(named: name)
                window.contentView?.layoutSubtreeIfNeeded()
                window.effectiveAppearance.performAsCurrentDrawingAppearance {
                    guard let foreground = link.attributedTitle.attribute(.foregroundColor, at: 0, effectiveRange: nil) as? NSColor,
                          let accent = primary.layer?.backgroundColor.flatMap(NSColor.init(cgColor:)),
                          let title = primary.attributedTitle.attribute(.foregroundColor, at: 0, effectiveRange: nil) as? NSColor
                    else { return XCTFail("Missing Settings colors") }
                    let link = rgb(.linkColor), background = rgb(.windowBackgroundColor)
                    if link.contrast(background) >= 4.5 { XCTAssertEqual(rgb(foreground), link) }
                    XCTAssertGreaterThanOrEqual(rgb(foreground).contrast(background), 4.5)
                    XCTAssertEqual(rgb(accent), rgb(.controlAccentColor))
                    XCTAssertGreaterThanOrEqual(rgb(title).contrast(rgb(accent)), 4.5)
                }
            }
        }
    }

    private func rgb(_ color: NSColor) -> NotchTheme.Color {
        let c = color.usingColorSpace(.sRGB)!
        return .init(red: Int((c.redComponent * 255).rounded()), green: Int((c.greenComponent * 255).rounded()),
                     blue: Int((c.blueComponent * 255).rounded()))
    }

    func testAdvancedTitleTogglesInPlace() throws {
        try settings { _, page, window in
            let add = try XCTUnwrap(views(page).first { $0.identifier?.rawValue == "devices-add" })
            let row = try XCTUnwrap(views(page).first { $0.accessibilityLabel() == "Advanced" && $0 is NSButton })
            XCTAssertFalse(row.isAccessibilityExpanded())
            let point = row.convert(NSPoint(x: 40, y: row.bounds.midY), to: window.contentView)
            let button = try XCTUnwrap(window.contentView?.hitTest(point) as? NSButton)
            button.performClick(nil)
            XCTAssertEqual(button.identifier?.rawValue, "devices-advanced")
            XCTAssertEqual(button.accessibilityRole(), .disclosureTriangle)
            XCTAssertTrue(button.isAccessibilityExpanded())
            XCTAssertTrue(add.isDescendant(of: page))
            XCTAssertTrue(window.firstResponder === button)
        }
    }

    func testDisclosureTracksHeightAndReverses() throws {
        try settings { _, page, window in
            let row = try XCTUnwrap(views(page).compactMap { $0 as? SettingsDisclosure }.first)
            let previous = Motion.userReduced
            defer { Motion.userReduced = previous }
            Motion.userReduced = false
            guard Motion.enabled else { throw XCTSkip("System Reduce Motion is on") }
            func sample(_ duration: TimeInterval) -> [(CGFloat, CGFloat)] {
                var samples: [(CGFloat, CGFloat)] = []
                let start = CACurrentMediaTime()
                repeat {
                    window.contentView?.layoutSubtreeIfNeeded()
                    samples.append((row.section.frame.height, row.angle))
                    RunLoop.main.run(until: Date().addingTimeInterval(1.0 / 120))
                } while CACurrentMediaTime() - start < duration
                return samples
            }
            row.sendAction(row.action, to: row.target)
            let open = sample(0.23)
            let full = row.section.frame.height
            XCTAssertGreaterThan(full, 0)
            XCTAssertEqual(row.angle, 90)
            XCTAssertGreaterThan(open.filter { $0.1 > 0 && $0.1 < 90 }.count, 2)
            for (height, angle) in open {
                XCTAssertEqual(height, full * angle / 90, accuracy: 1)
            }
            row.sendAction(row.action, to: row.target)
            let closing = sample(0.08)
            let angle = row.angle
            XCTAssertGreaterThan(angle, 0)
            XCTAssertLessThan(angle, 90)
            row.sendAction(row.action, to: row.target)
            XCTAssertEqual(row.angle, angle)
            let reopening = sample(0.2)
            for (height, angle) in closing + reopening {
                XCTAssertEqual(height, full * angle / 90, accuracy: 1)
            }
            XCTAssertEqual(row.angle, 90)
            page.reload()
            window.contentView?.layoutSubtreeIfNeeded()
            let restored = try XCTUnwrap(views(page).compactMap { $0 as? SettingsDisclosure }.first)
            XCTAssertEqual(restored.angle, 90)
            XCTAssertEqual(restored.section.frame.height, full)
        }
    }

    func testDisclosureKeyboardAndReducedMotion() throws {
        try settings { _, page, window in
            let row = try XCTUnwrap(views(page).compactMap { $0 as? SettingsDisclosure }.first)
            let previous = Motion.userReduced
            Motion.userReduced = true
            defer { Motion.userReduced = previous }
            for (key, code) in [(" ", 49), ("\r", 36)] {
                let event = try XCTUnwrap(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0,
                    windowNumber: window.windowNumber, context: nil, characters: key, charactersIgnoringModifiers: key,
                    isARepeat: false, keyCode: UInt16(code)))
                row.keyDown(with: event)
                XCTAssertEqual(row.angle, code == 49 ? 90 : 0)
                XCTAssertTrue(window.firstResponder === row)
                RunLoop.main.run(until: Date().addingTimeInterval(0.05))
                XCTAssertGreaterThan(row.section.alphaValue, 0)
                XCTAssertLessThan(row.section.alphaValue, 1)
                RunLoop.main.run(until: Date().addingTimeInterval(0.12))
                XCTAssertEqual(row.section.alphaValue, code == 49 ? 1 : 0)
            }
        }
    }
}
