import AppKit
import Quartz
import QNotchMacCore

/// `hide-from-capture` (spec/screen-capture.md#checks): the General switch excludes every window the
/// notch shows from capture, including one made afterwards and the File tray's Quick Look preview,
/// and never the Settings window. The default (off) is covered by the unit tests.
enum HideFromCaptureSmoke {
    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("hide-from-capture", message) }
        }
        func find(_ id: String, in view: NSView?) -> NSView? {
            guard let view else { return nil }
            if view.identifier?.rawValue == id { return view }
            return view.subviews.lazy.compactMap { find(id, in: $0) }.first
        }
        let original = shell.general
        defer { shell.updateGeneral { $0 = original } }
        let settings = shell.makeSettings()
        settings.select("general", animated: false)
        guard let toggle = find("hide-from-capture", in: settings.window.contentView) as? ActionSwitch else {
            throw NativeSmokeTest.Failure("hide-from-capture", "Missing Settings control hide-from-capture")
        }
        // A second display shows satellites, so they are covered too.
        if NSScreen.screens.count > 1 {
            shell.updateGeneral { $0.allDisplays = true }
            try require(!shell.satellites.isEmpty, "All displays made no satellite to check")
        }
        func covered() -> [NotchPanel] { [shell.panel] + shell.satellites.values.map(\.panel) }

        // The File tray's Quick Look preview, made (not shown, so focus is untouched) before the switch.
        let preview = QLPreviewPanel.shared()
        toggle.state = .on
        toggle.changed(true)
        try require(shell.general.hideFromCapture, "The switch did not save the setting")
        let open = covered()
        try require(open.allSatisfy { $0.sharingType == .none }, "A notch window is still captured: \(open.map { $0.sharingType.rawValue })")
        let later = NotchSurface()
        try require(later.panel.sharingType == .none, "A notch window opened afterwards is captured")
        try require(preview?.sharingType == NSWindow.SharingType.none, "The Quick Look preview did not follow the setting")
        try require(settings.window.sharingType != .none, "The Settings window was hidden from capture")

        toggle.state = .off
        toggle.changed(false)
        try require(!shell.general.hideFromCapture, "The switch did not turn the setting off")
        try require((covered() + [later.panel]).allSatisfy { $0.sharingType == .readOnly }, "A notch window did not return to the default")
        try require(preview?.sharingType == NSWindow.SharingType.readOnly, "The Quick Look preview stayed hidden with the setting off")
        run.log("hide-from-capture", ["notch_windows=\(open.count + 1)", "quick_look_preview=\(preview != nil)"])
        run.pass("hide-from-capture")
    }
}
