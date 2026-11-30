import AppKit
import QNotchMacCore

/// `all-displays`: the real shell on the connected displays.
enum AllDisplaysSmoke {
    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        guard NSScreen.screens.count > 1 else { return run.skip("all-displays", "one display") }
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("all-displays", message) }
        }
        /// Every display has one collapsed surface at its own top edge.
        func checkSurfaces(_ phase: String) throws {
            for screen in NSScreen.screens {
                let top = screen.frame.maxY - (shell.layout(for: screen).integratesTopBand ? 0 : screen.safeAreaInsets.top)
                let frames = [shell.panel.frame] + shell.satellites.values.filter { $0.panel.isVisible && $0.panel.alphaValue == 1 }.map(\.panel.frame)
                let here = frames.filter { abs($0.maxY - top) <= 0.5 && screen.frame.insetBy(dx: -0.5, dy: -0.5).contains($0) }
                try require(here.count == 1, "\(phase): \(here.count) surfaces on the display at \(screen.frame): \(frames)")
            }
        }
        let original = shell.general
        defer {
            shell.close(restoreFocus: false)
            shell.updateGeneral { $0 = original }
        }
        shell.close(restoreFocus: false)
        shell.endPeek()
        shell.updateGeneral { $0.allDisplays = true }
        try checkSurfaces("on")
        guard let satellite = shell.satellites.values.first, let left = shell.activeID else { throw NativeSmokeTest.Failure("all-displays", "No satellite") }
        _ = shell.peek(symbol: "bell", tint: .white, leading: "QNotch", trailing: "Every display", seconds: nil)
        try require(shell.satellites.values.allSatisfy { $0.status.peekLeft.superview != nil && !$0.status.peekLeft.isHidden }, "A peek did not show on every display")
        Motion.fromKeyboard { satellite.press() }
        try require(!shell.peekShown, "A peek shows while the panel is open")
        try require(shell.state.expanded && shell.activeID == satellite.displayID, "Pressing \(satellite.id) did not open the panel there")
        try require(shell.satellites[left] != nil && shell.satellites[satellite.displayID] == nil, "The panel left no surface behind, or moved onto one")
        Motion.fromKeyboard { shell.close(restoreFocus: false) }
        try checkSurfaces("moved")
        shell.updateGeneral { $0.allDisplays = false }
        try require(shell.satellites.isEmpty, "Satellites remained after turning the choice off")
        run.pass("all-displays")
    }
}
