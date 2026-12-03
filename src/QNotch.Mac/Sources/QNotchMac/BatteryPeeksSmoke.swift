import AppKit
import QNotchMacCore

/// battery-peeks (spec/battery-peeks.md, Checks): on the stand-in battery, the starting reading
/// shows nothing; plugging in while charging shows "Charging" and becoming full nothing new;
/// unplugging shows "On battery"; 21% nothing, 20% "Battery low", 15% nothing, 10% "Battery low";
/// a plug-in that never charges shows "Plugged in" after the follow-up read; with a switch off its
/// peek is gone; without a battery the Battery settings group is hidden.
enum BatteryPeeksSmoke {
    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        guard let stats = shell.module(StatsModule.self) else { return run.skip("battery-peeks", "System stats is off") }
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("battery-peeks", message) }
        }
        func settingsIDs() -> [String] {
            func walk(_ view: NSView) -> [String] {
                (view.isHidden ? [] : [view.identifier?.rawValue].compactMap { $0 }) + view.subviews.flatMap(walk)
            }
            guard let section = shell.registries.settingsSections.items.first(where: { $0.id == "stats" }) else { return [] }
            return walk(section.makeView()).filter { $0.hasPrefix("stats-") }
        }
        let saved = stats.settings
        let battery = stats.battery
        shell.close(restoreFocus: false)
        shell.endPeek()
        defer {
            shell.endPeek()
            stats.set { $0 = saved }
            battery.simulate(BatteryWatch.standIn)
            shell.endPeek()
        }
        stats.set { $0.powerPeek = true; $0.lowBattery = true }

        /// Feeds one reading; `expect` is the peek's leading text, trailing text and tint, or nil for none.
        func step(_ name: String, _ percent: Int, external: Bool, charging: Bool = false, _ expect: (String, String, NSColor)?) throws {
            shell.endPeek()
            battery.simulate(PowerReading(percent: percent, external: external, charging: charging))
            guard let (leading, trailing, tint) = expect else {
                return try require(!shell.peekShown, "\(name) showed a peek: \(shell.peekLine.map { "\($0.leading) \($0.trailing)" } ?? "?")")
            }
            guard shell.peekShown, let line = shell.peekLine else { throw NativeSmokeTest.Failure("battery-peeks", "\(name) showed no peek") }
            try require(line.leading == leading && line.trailing == trailing && line.tint == tint,
                        "\(name) showed \(line.leading) · \(line.trailing) (\(line.tint)), not \(leading) · \(trailing)")
        }

        // With a battery the Battery group follows the wing switches.
        let ids = settingsIDs()
        try require(ids.suffix(2) == ["stats-power-peek", "stats-low-battery"], "The Battery group is not last in System stats: \(ids)")

        // 1. The starting reading shows nothing.
        battery.simulate(nil)
        try step("The starting reading", 80, external: false, nil)
        // 2. Plugged in while charging; then full on external power shows nothing new.
        try step("Plugging in", 80, external: true, charging: true, (L.t("stats.charging"), "80%", .systemGreen))
        try step("Becoming full", 100, external: true, charging: false, nil)
        // 3. Unplugged.
        try step("Unplugging", 100, external: false, (L.t("stats.on-battery"), "100%", Palette.textPrimary))
        // 4. The two thresholds, once each.
        try step("21%", 21, external: false, nil)
        try step("20%", 20, external: false, (L.t("stats.battery-low"), "20%", .systemOrange))
        try step("15%", 15, external: false, nil)
        try step("10%", 10, external: false, (L.t("stats.battery-low"), "10%", .systemRed))
        // 5. Each switch off removes its peek.
        stats.set { $0.powerPeek = false }
        try step("Plugging in with the switch off", 50, external: true, charging: true, nil)
        try step("Unplugging with the switch off", 50, external: false, nil)
        stats.set { $0.powerPeek = true; $0.lowBattery = false }
        try step("20% with the switch off", 20, external: false, nil)
        // Plugging in still works with only the warning off.
        try step("Plugging in again", 20, external: true, charging: true, (L.t("stats.charging"), "20%", .systemGreen))
        // A plug-in below 95% without charging waits one reading; when charging never starts (a charge
        // limit), the follow-up read 1.5 s later still shows Plugged in.
        try step("Unplugging before a held charge", 20, external: false, (L.t("stats.on-battery"), "20%", Palette.textPrimary))
        try step("Plugging in without charging", 20, external: true, charging: false, nil)
        RunLoop.main.run(until: Date().addingTimeInterval(StatsModule.pendingFollowUp + 0.4))
        guard shell.peekShown, let held = shell.peekLine, held.leading == L.t("stats.plugged-in"), held.trailing == "20%", held.tint == Palette.textPrimary else {
            throw NativeSmokeTest.Failure("battery-peeks", "The follow-up read did not show Plugged in: \(shell.peekLine.map { "\($0.leading) \($0.trailing)" } ?? "no peek")")
        }
        // 6. Without a battery the group is hidden.
        battery.simulate(nil)
        let without = settingsIDs()
        try require(!without.contains("stats-power-peek") && !without.contains("stats-low-battery"), "The Battery group shows without a battery: \(without)")
        run.pass("battery-peeks")
    }
}
