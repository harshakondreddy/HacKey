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
    public static let semicolon: UInt16 = 41
    public static let quote: UInt16 = 39
    public static let grave: UInt16 = 50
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
    /// Other ordinary keys being held down, for shortcuts made of several keys.
    public let held: Set<UInt16>
    /// The character this key has on a Latin layout; labels are Latin letters, so they are typed by it.
    public let latin: String

    public init(key: String, keyCode: UInt16, modifiers: Modifiers = [], isRepeat: Bool = false, held: Set<UInt16> = [], latin: String? = nil) {
        self.key = key
        self.keyCode = keyCode
        self.modifiers = modifiers
        self.isRepeat = isRepeat
        self.held = held
        self.latin = latin ?? key
    }
}

public struct KeyCombo: Equatable, Sendable {
    public var key: String?
    public var keyCode: UInt16?
    public var modifiers: Modifiers
    /// Further keys held together with `keyCode`, such as the J in ⌘⇧K+J.
    public var extraKeyCodes: [UInt16]

    /// Ordinary (non-modifier) keys a shortcut may hold.
    public static let maxKeys = 3

    public init(key: String? = nil, keyCode: UInt16? = nil, modifiers: Modifiers, extraKeyCodes: [UInt16] = []) {
        self.key = key
        self.keyCode = keyCode
        self.modifiers = modifiers
        self.extraKeyCodes = extraKeyCodes
    }

    private var chord: Set<UInt16> { Set(extraKeyCodes + [keyCode].compactMap { $0 }) }

    /// `press` is the start of this several-key shortcut: more keys are still needed.
    public func isStarted(by press: KeyPress) -> Bool {
        guard !extraKeyCodes.isEmpty, press.modifiers == modifiers else { return false }
        return press.held.union([press.keyCode]).isStrictSubset(of: chord)
    }

    /// Two shortcuts clash when one would fire while typing the other.
    public func conflicts(with other: KeyCombo) -> Bool {
        guard modifiers == other.modifiers else { return false }
        if chord.isEmpty || other.chord.isEmpty { return key != nil && key?.lowercased() == other.key?.lowercased() }
        return chord.isSubset(of: other.chord) || other.chord.isSubset(of: chord)
    }

    /// Shortcuts every Mac app relies on; taking them over would be a trap.
    public var isReserved: Bool {
        guard extraKeyCodes.isEmpty, let keyCode else { return false }
        // ⌘ + Q W C V X Z A S Tab Space
        if modifiers == .command { return [12, 13, 8, 9, 7, 6, 0, 1, 48, 49].contains(keyCode) }
        return modifiers == [.command, .shift] && keyCode == 48
    }

    public func matches(_ press: KeyPress) -> Bool {
        guard press.modifiers == modifiers else { return false }
        if !extraKeyCodes.isEmpty { return press.held.union([press.keyCode]) == chord }
        if let keyCode { return press.keyCode == keyCode }
        if let key { return press.key == key.lowercased() }
        return false
    }

    /// Function-key codes: safe to use alone because they never type a character.
    private static let functionKeys: Set<UInt16> = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90]

    /// Any modifier (⇧, ⌥, ⌃ or ⌘) with a key, or a function key alone. A bare letter would hijack typing.
    /// Note ⇧+letter and ⌥+letter stop those characters being typed while HacKey is running.
    public var isSafeGlobalShortcut: Bool {
        guard keyCode != nil || !(key ?? "").isEmpty, !isReserved, chord.count <= Self.maxKeys else { return false }
        if !modifiers.isEmpty { return true }
        return extraKeyCodes.isEmpty && keyCode.map(Self.functionKeys.contains) == true
    }
}

extension KeyCombo {
    private static let keyNames: [UInt16: String] = [
        36: "↩", 48: "⇥", 49: "Space", 51: "⌫", 53: "⎋", 76: "⌅",
        123: "←", 124: "→", 125: "↓", 126: "↑",
        122: "F1", 120: "F2", 99: "F3", 118: "F4", 96: "F5", 97: "F6",
        98: "F7", 100: "F8", 101: "F9", 109: "F10", 103: "F11", 111: "F12",
    ]

    /// US-layout characters by key code, for combos stored without a `key`.
    private static let characters: [UInt16: String] = {
        let pairs: [(UInt16, String)] = [
            (0, "A"), (1, "S"), (2, "D"), (3, "F"), (4, "H"), (5, "G"), (6, "Z"), (7, "X"), (8, "C"), (9, "V"),
            (11, "B"), (12, "Q"), (13, "W"), (14, "E"), (15, "R"), (16, "Y"), (17, "T"), (31, "O"), (32, "U"),
            (34, "I"), (35, "P"), (39, "'"), (41, ";"), (37, "L"), (38, "J"), (40, "K"), (45, "N"), (46, "M"),
            (18, "1"), (19, "2"), (20, "3"), (21, "4"), (23, "5"), (22, "6"), (26, "7"), (28, "8"), (25, "9"), (29, "0"),
        ]
        return Dictionary(uniqueKeysWithValues: pairs)
    }()

    /// Menu-style text such as "⌃⌥⇧⌘K".
    public var display: String {
        let symbols: [(Modifiers, String)] = [(.control, "⌃"), (.option, "⌥"), (.shift, "⇧"), (.command, "⌘")]
        let prefix = symbols.filter { modifiers.contains($0.0) }.map(\.1).joined()
        let name = keyCode.flatMap { Self.keyNames[$0] } ?? key?.uppercased()
            ?? keyCode.flatMap { Self.characters[$0] } ?? "?"
        let extras = extraKeyCodes.map { Self.keyNames[$0] ?? Self.characters[$0] ?? "?" }
        return prefix + ([name] + extras).joined(separator: "+")
    }
}
