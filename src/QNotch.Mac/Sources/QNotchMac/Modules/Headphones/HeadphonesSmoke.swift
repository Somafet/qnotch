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

        // A simulated connect shows the connected peek with a battery ring at the level, and no text.
        module.resetDemo(); shell.endPeek()
        module.simulateConnect(name: "WH-1000XM5", battery: 80)
        try expect(shell, "WH-1000XM5", "", "a simulated connect", gauge: PeekGauge(level: 80, charging: false))
        guard shell.status.peekRight.arrangedSubviews.contains(where: { $0 is BatteryRing }) else { throw Failure("a simulated connect drew no battery ring") }
        // One with no level says Connected, without a ring.
        module.resetDemo(); shell.endPeek()
        module.simulateConnect(name: "Headset", battery: nil)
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
        let counted = try module.feed(fixture: "case-open-left-sends", rssi: -60, sender: "smoke-far")
        guard !counted, !shell.peekShown else { throw Failure("a weaker same-model sender counted or showed a peek") }
        // ...and a stronger one does.
        _ = try module.feed(fixture: "case-open-left-sends", rssi: -40, sender: "smoke-far")
        try expect(shell, "AirPods Pro", parts, "the strongest same-model broadcast")
        run.pass("headphones-peek")
    }

    private static func expect(_ shell: ShellController, _ leading: String, _ trailing: String, _ what: String, gauge: PeekGauge? = nil) throws {
        guard shell.peekShown, let line = shell.peekLine else { throw Failure("\(what) showed no peek") }
        guard line.leading == leading, line.trailing == trailing, line.gauge == gauge else {
            throw Failure("\(what) showed \"\(line.leading)\" / \"\(line.trailing)\" / \(String(describing: line.gauge)), expected \"\(leading)\" / \"\(trailing)\" / \(String(describing: gauge))")
        }
    }
}
