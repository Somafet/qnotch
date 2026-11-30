import Darwin

/// libproc reports CPU times and process start in Mach ticks, not nanoseconds (one tick is 125/3 ns on Apple silicon).
public enum MachTime {
    private static let secondsPerTick: Double = {
        var timebase = mach_timebase_info_data_t()
        precondition(mach_timebase_info(&timebase) == KERN_SUCCESS, "mach_timebase_info failed")
        return Double(timebase.numer) / Double(timebase.denom) / 1_000_000_000
    }()
    public static func seconds(_ ticks: UInt64) -> Double { Double(ticks) * secondsPerTick }
}
