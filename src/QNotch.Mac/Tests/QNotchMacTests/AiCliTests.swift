import XCTest
@testable import QNotchMac

final class AiCliTests: XCTestCase {
    /// A CLI that cannot run exits before its request is written. Without the guard in `send`, SIGPIPE
    /// ends the whole test run here, as it would QNotch.
    func testRequestToACliThatAlreadyExitedIsDropped() throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/true")
        let input = Pipe(), output = Pipe()
        process.standardInput = input
        process.standardOutput = output
        try process.run()
        process.waitUntilExit()
        AiModule.send("{}\n", to: input)
        XCTAssertTrue(output.fileHandleForReading.availableData.isEmpty)
    }

    func testRequestReachesARunningCli() throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/cat")
        let input = Pipe(), output = Pipe()
        process.standardInput = input
        process.standardOutput = output
        try process.run()
        defer { process.terminate() }
        AiModule.send("{}\n", to: input)
        XCTAssertEqual(output.fileHandleForReading.availableData, Data("{}\n".utf8))
    }
}
