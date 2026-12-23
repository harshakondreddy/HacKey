public struct Modifiers: OptionSet, Sendable, Hashable {
    public let rawValue: UInt8
    public init(rawValue: UInt8) { self.rawValue = rawValue }

    public static let command = Modifiers(rawValue: 1 << 0)
    public static let shift = Modifiers(rawValue: 1 << 1)
    public static let option = Modifiers(rawValue: 1 << 2)
    public static let control = Modifiers(rawValue: 1 << 3)
}

/// macOS virtual key codes. Used for non-text keys because the characters an
/// event carries change with Shift and Control.
public enum KeyCode {
    public static let y: UInt16 = 16
    public static let returnKey: UInt16 = 36
    public static let j: UInt16 = 38
    public static let k: UInt16 = 40
    public static let tab: UInt16 = 48
    public static let delete: UInt16 = 51
    public static let escape: UInt16 = 53
    public static let keypadEnter: UInt16 = 76
}

public struct KeyPress: Sendable {
    /// Lowercased characters, ignoring modifiers.
    public let key: String
    public let keyCode: UInt16
    public let modifiers: Modifiers
    public let isRepeat: Bool

    public init(key: String, keyCode: UInt16, modifiers: Modifiers = [], isRepeat: Bool = false) {
        self.key = key
        self.keyCode = keyCode
        self.modifiers = modifiers
        self.isRepeat = isRepeat
    }
}

public struct KeyCombo: Equatable, Sendable {
    public var key: String?
    public var keyCode: UInt16?
    public var modifiers: Modifiers

    public init(key: String? = nil, keyCode: UInt16? = nil, modifiers: Modifiers) {
        self.key = key
        self.keyCode = keyCode
        self.modifiers = modifiers
    }

    public func matches(_ press: KeyPress) -> Bool {
        guard press.modifiers == modifiers else { return false }
        if let keyCode { return press.keyCode == keyCode }
        if let key { return press.key == key.lowercased() }
        return false
    }

    /// A global shortcut without Command, Control or Option would hijack typing.
    public var isSafeGlobalShortcut: Bool {
        (keyCode != nil || !(key ?? "").isEmpty)
            && !modifiers.isDisjoint(with: [.command, .control, .option])
    }
}
