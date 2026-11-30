import AppKit
import XCTest
@testable import QNotchMac

final class ReducedMotionTests: XCTestCase {
    /// spec/ui-conventions.md, Motion: with reduced motion the shape changes at once, and only the
    /// content fades. A transition on the surface drew the old one out of place while the window resized.
    func testTheShapeChangesAtOnce() {
        let reduced = Motion.userReduced
        defer { Motion.userReduced = reduced }
        Motion.userReduced = true
        let view = NotchSurfaceView()
        view.configure(world: CGRect(x: 0, y: 0, width: 800, height: 500), integrated: true, band: 32)
        let collapsed = CGRect(x: 230, y: 468, width: 340, height: 32), open = CGRect(x: 56, y: 100, width: 688, height: 400)
        view.morph(to: collapsed, bottom: 11, top: 16, outlined: false, style: .none) {}
        for (rect, style) in [(open, NotchSurfaceView.Morph.open), (collapsed, .close), (open, .status)] {
            var settled = false
            view.morph(to: rect, bottom: 20, top: 16, outlined: true, style: style) { settled = true }
            XCTAssertTrue(settled)
            XCTAssertFalse(view.isMorphing)
            XCTAssertNil(view.world.layer?.animationKeys())
            XCTAssertEqual(view.visibleShapeBounds.width, rect.width, accuracy: 40)
        }
    }

    /// The fade starts when the view first shows; a start time set before it is drawn would use it up.
    func testTheArrivingContentFadesInFromItsFirstFrame() throws {
        let reduced = Motion.userReduced
        defer { Motion.userReduced = reduced }
        Motion.userReduced = true
        let view = NSView(frame: NSRect(x: 0, y: 0, width: 10, height: 10))
        view.wantsLayer = true
        Motion.enter(view, delay: 0.07, duration: 0.3, up: 10)
        let layer = try XCTUnwrap(view.layer)
        XCTAssertEqual(layer.animationKeys(), ["enter.opacity"])
        let fade = try XCTUnwrap(layer.animation(forKey: "enter.opacity"))
        XCTAssertEqual(fade.duration, 0.12)
        XCTAssertEqual(fade.beginTime, 0)
    }
}
