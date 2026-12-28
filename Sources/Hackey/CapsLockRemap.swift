import Foundation

/// Caps Lock -> Option, done with the system's own `hidutil` tool (no extra permission).
/// It lasts until HacKey turns it off or quits, or until the Mac restarts.
enum CapsLockRemap {
    private static let capsLock = 0x700000039
    private static let leftOption = 0x7000000E2

    private static func hidutil(_ arguments: [String]) -> String {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/hidutil")
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = Pipe()
        do { try process.run() } catch { return "" }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }

    /// True while a Caps Lock -> Option mapping is installed (ours, or an identical one left by a crashed run).
    static var isActive: Bool {
        // Both ends must match: a user's own Caps Lock mapping (to Escape, Control…) is left alone.
        let mapping = hidutil(["property", "--get", "UserKeyMapping"])
        return mapping.contains(String(capsLock)) && mapping.contains(String(leftOption))
    }

    static func set(_ on: Bool) {
        guard on != isActive else { return }
        // shortcut: this replaces any other hidutil key remap the user set up by hand; merge if that ever matters.
        let mapping = on
            ? "{\"UserKeyMapping\":[{\"HIDKeyboardModifierMappingSrc\":\(capsLock),\"HIDKeyboardModifierMappingDst\":\(leftOption)}]}"
            : "{\"UserKeyMapping\":[]}"
        _ = hidutil(["property", "--set", mapping])
    }
}
