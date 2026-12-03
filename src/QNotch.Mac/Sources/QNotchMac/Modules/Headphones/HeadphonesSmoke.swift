import AppKit
import QNotchMacCore

/// `headphones-peek` (spec/headphones.md, Diagnostics): the demo headsets through the same paths as
/// the debug channel. No Bluetooth: a diagnostics run never asks for access or scans.
enum HeadphonesSmoke {
    struct Failure: Error, CustomStringConvertible {
        let description: String
        init(_ description: String) { self.description = "headphones-peek: " + description }
    }

    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        guard let module = shell.module(HeadphonesModule.self) else { return run.skip("headphones-peek", "Headphones is off") }
        guard Runtime.diagnostics, !module.scanWanted else { throw Failure("a diagnostics run wants the Bluetooth scan") }
        shell.close(restoreFocus: false)
        defer { module.resetDemo(); shell.endPeek() }

        // A simulated connect shows the connected peek with the level.
        module.resetDemo(); shell.endPeek()
        _ = module.simulateConnect(name: "WH-1000XM5", battery: 80)
        try expect(shell, "WH-1000XM5", L.t("headphones.level", 80), "a simulated connect")
        // One with no level says Connected.
        module.resetDemo(); shell.endPeek()
        _ = module.simulateConnect(name: "Headset", battery: nil)
        try expect(shell, "Headset", L.t("headphones.connected"), "a connect without a level")

        // A broadcast with the lid open shows the case-open peek; the exact OS levels win, the charge comes from it.
        module.resetDemo(); shell.endPeek()
        _ = try module.feed(fixture: "case-open-left-sends", rssi: -50)
        let charging = HeadphonesText.charging
        let parts = [L.t("headphones.part.left", charging + L.t("headphones.level", 80)), L.t("headphones.part.right", charging + L.t("headphones.level", 70)),
                     L.t("headphones.part.case", L.t("headphones.level", 40))].joined(separator: " · ")
        try expect(shell, "AirPods Pro", parts, "a lid-open broadcast")

        // Too weak a signal shows nothing.
        module.resetDemo(); shell.endPeek()
        _ = try module.feed(fixture: "case-open-left-sends", rssi: Headphones.rssiThreshold - 10)
        guard !shell.peekShown else { throw Failure("a broadcast below the signal threshold showed a peek") }

        // Two same-model senders within 10 seconds: the stronger one's state shows. A weaker lid opening shows nothing...
        module.resetDemo(); shell.endPeek()
        _ = try module.feed(fixture: "in-ears-right-sends", rssi: -45, sender: "smoke-near")
        let events = try module.feed(fixture: "case-open-left-sends", rssi: -60, sender: "smoke-far")
        guard events.isEmpty, !shell.peekShown else { throw Failure("a weaker same-model sender showed a peek (\(events))") }
        // ...and a stronger one does.
        _ = try module.feed(fixture: "case-open-left-sends", rssi: -40, sender: "smoke-far")
        try expect(shell, "AirPods Pro", parts, "the strongest same-model broadcast")
        run.pass("headphones-peek")
    }

    private static func expect(_ shell: ShellController, _ leading: String, _ trailing: String, _ what: String) throws {
        guard shell.peekShown, let line = shell.peekLine else { throw Failure("\(what) showed no peek") }
        guard line.leading == leading, line.trailing == trailing else {
            throw Failure("\(what) showed \"\(line.leading)\" / \"\(line.trailing)\", expected \"\(leading)\" / \"\(trailing)\"")
        }
    }
}
