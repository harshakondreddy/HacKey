import Foundation

/// Letter keys that scroll in Scroll mode (the arrow keys always work too).
public enum ScrollKeys: String, CaseIterable, Sendable {
    case vim, ijkl, wasd

    /// up, left, down, right
    public var letters: [String] {
        switch self {
        case .vim: return ["k", "h", "j", "l"]
        case .ijkl: return ["i", "j", "k", "l"]
        case .wasd: return ["w", "a", "s", "d"]
        }
    }

    public var title: String {
        switch self {
        case .vim: return "H J K L (Vim)"
        case .ijkl: return "I J K L (arrow layout)"
        case .wasd: return "W A S D"
        }
    }
}

/// Modifier that, held with the arrow-layer letters, sends arrow keys.
public enum ArrowHold: String, CaseIterable, Sendable {
    case option, command, control

    public var modifier: Modifiers {
        switch self {
        case .option: return .option
        case .command: return .command
        case .control: return .control
        }
    }

    public var title: String { rawValue.capitalized }
}

/// Two modifiers that, held with the letters, scroll without entering Scroll mode.
public enum ScrollHold: String, CaseIterable, Sendable {
    case optionCommand, optionShift, controlOption, controlCommand, custom

    public var modifiers: Modifiers {
        switch self {
        case .optionCommand: return [.option, .command]
        case .optionShift: return [.option, .shift]
        case .controlOption: return [.control, .option]
        case .controlCommand: return [.control, .command]
        case .custom: return []
        }
    }

    public var title: String {
        switch self {
        case .optionCommand: return "⌥⌘"
        case .optionShift: return "⌥⇧"
        case .controlOption: return "⌃⌥"
        case .controlCommand: return "⌃⌘"
        case .custom: return "Custom"
        }
    }
}

/// Which look HacKey uses: the system's, or always light or dark (handy to preview both).
public enum AppearanceMode: String, CaseIterable, Sendable {
    case system, light, dark
    public var title: String { rawValue.capitalized }
}

/// How big the letters inside the label badges are.
public enum LabelSize: String, CaseIterable, Sendable {
    case small, medium, large

    public var fontSize: Double {
        switch self {
        case .small: return 11
        case .medium: return 15
        case .large: return 19
        }
    }

    public var title: String { rawValue.capitalized }
}

public struct Settings: Equatable, Sendable {
    public var clickPrimary = KeyCombo(keyCode: KeyCode.k, modifiers: [.command, .shift])
    public var clickSecondary = KeyCombo(keyCode: KeyCode.k, modifiers: [.command, .option])
    public var scroll = KeyCombo(keyCode: KeyCode.j, modifiers: [.command, .shift])
    /// True: typed letters only select badge labels (and a full label clicks at once). False: names are searched too.
    public var labelsOnlyMode = false
    /// True: stay in Click mode after a click and re-scan, until Esc.
    public var continuousMode = false
    /// True: Return clicks the chosen element. False: it clicks by itself once the match is clear (⇧Return still right-clicks).
    public var returnToClick = true
    /// Scroll mode is off unless turned on: scroll-while-typing covers everyday scrolling.
    public var scrollModeEnabled = false
    /// Tapping Option on its own opens (and closes) Click mode.
    public var optionTapClick = false
    public var scrollSpeed: Int32 = 42
    public var scrollKeys = ScrollKeys.vim
    /// Always-on arrow layer: hold `arrowHold` + the `arrowKeys` letters to send arrow keys while typing.
    public var arrowLayerEnabled = false
    public var arrowHold = ArrowHold.option
    public var arrowKeys = ScrollKeys.ijkl
    /// Always-on scrolling: hold `typingScrollHold` + the `typingScrollKeys` letters. ⇧ goes ten times faster.
    public var typingScrollEnabled = false
    public var typingScrollHold = ScrollHold.custom
    public var typingScrollKeys = ScrollKeys.ijkl
    /// The two shortcuts used when `typingScrollHold` is `.custom`.
    public var typingScrollUp = KeyCombo(keyCode: KeyCode.semicolon, modifiers: .option)
    public var typingScrollDown = KeyCombo(keyCode: KeyCode.quote, modifiers: .option)
    public var appearance = AppearanceMode.system
    public var labelSize = LabelSize.medium
    /// Remap Caps Lock to Option (system-wide, while HacKey runs) so Option is under the left little finger.
    public var capsLockAsOption = false
    public var maxTargets = 160
    public var ignoredBundleIDs: Set<String> = []

    public static let scrollSpeedRange: ClosedRange<Int32> = 1...1000
    public static let maxTargetsRange = 1...676

    public init() {}
}

/// The JSON file keeps its original key names. Every field is optional so one
/// missing or mistyped value does not discard the rest of the user's settings.
extension Settings: Codable {
    private enum CodingKeys: String, CodingKey {
        case clickPrimary = "clickActivationPrimary"
        case clickSecondary = "clickActivationSecondary"
        case scroll = "scrollActivation"
        case labelsOnlyMode, continuousMode, returnToClick, scrollModeEnabled, optionTapClick, scrollSpeed, scrollKeys, arrowLayerEnabled, arrowHold, arrowKeys, typingScrollEnabled, typingScrollHold, typingScrollKeys, typingScrollUp, typingScrollDown, appearance, labelSize, capsLockAsOption, maxTargets, ignoredBundleIDs
    }

    public init(from decoder: Decoder) throws {
        self.init()
        let values = try decoder.container(keyedBy: CodingKeys.self)
        func read<T: Decodable>(_ type: T.Type, _ key: CodingKeys) -> T? {
            (try? values.decodeIfPresent(type, forKey: key)) ?? nil
        }
        func combo(_ key: CodingKeys, _ fallback: KeyCombo) -> KeyCombo {
            guard let combo = read(StoredCombo.self, key)?.combo, combo.isSafeGlobalShortcut else {
                return fallback
            }
            return combo
        }
        clickPrimary = combo(.clickPrimary, clickPrimary)
        clickSecondary = combo(.clickSecondary, clickSecondary)
        scroll = combo(.scroll, scroll)
        // A hand-edited file with clashing shortcuts would make one mode unreachable.
        if scroll.conflicts(with: clickPrimary) || scroll.conflicts(with: clickSecondary) {
            (clickPrimary, clickSecondary, scroll) = (Settings().clickPrimary, Settings().clickSecondary, Settings().scroll)
        }
        labelsOnlyMode = read(Bool.self, .labelsOnlyMode) ?? labelsOnlyMode
        continuousMode = read(Bool.self, .continuousMode) ?? continuousMode
        returnToClick = read(Bool.self, .returnToClick) ?? returnToClick
        scrollModeEnabled = read(Bool.self, .scrollModeEnabled) ?? scrollModeEnabled
        optionTapClick = read(Bool.self, .optionTapClick) ?? optionTapClick
        scrollKeys = read(String.self, .scrollKeys).flatMap(ScrollKeys.init(rawValue:)) ?? scrollKeys
        arrowLayerEnabled = read(Bool.self, .arrowLayerEnabled) ?? arrowLayerEnabled
        arrowHold = read(String.self, .arrowHold).flatMap(ArrowHold.init(rawValue:)) ?? arrowHold
        arrowKeys = read(String.self, .arrowKeys).flatMap(ScrollKeys.init(rawValue:)) ?? arrowKeys
        typingScrollEnabled = read(Bool.self, .typingScrollEnabled) ?? typingScrollEnabled
        typingScrollHold = read(String.self, .typingScrollHold).flatMap(ScrollHold.init(rawValue:)) ?? typingScrollHold
        typingScrollKeys = read(String.self, .typingScrollKeys).flatMap(ScrollKeys.init(rawValue:)) ?? typingScrollKeys
        typingScrollUp = combo(.typingScrollUp, typingScrollUp)
        typingScrollDown = combo(.typingScrollDown, typingScrollDown)
        appearance = read(String.self, .appearance).flatMap(AppearanceMode.init(rawValue:)) ?? appearance
        labelSize = read(String.self, .labelSize).flatMap(LabelSize.init(rawValue:)) ?? labelSize
        capsLockAsOption = read(Bool.self, .capsLockAsOption) ?? capsLockAsOption
        if let speed = read(Int.self, .scrollSpeed) {
            scrollSpeed = Int32(clamping: speed).clamped(to: Self.scrollSpeedRange)
        }
        if let maximum = read(Int.self, .maxTargets) {
            maxTargets = maximum.clamped(to: Self.maxTargetsRange)
        }
        ignoredBundleIDs = Set(read([String].self, .ignoredBundleIDs) ?? [])
    }

    public func encode(to encoder: Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        try values.encode(StoredCombo(clickPrimary), forKey: .clickPrimary)
        try values.encode(StoredCombo(clickSecondary), forKey: .clickSecondary)
        try values.encode(StoredCombo(scroll), forKey: .scroll)
        try values.encode(labelsOnlyMode, forKey: .labelsOnlyMode)
        try values.encode(continuousMode, forKey: .continuousMode)
        try values.encode(returnToClick, forKey: .returnToClick)
        try values.encode(scrollModeEnabled, forKey: .scrollModeEnabled)
        try values.encode(optionTapClick, forKey: .optionTapClick)
        try values.encode(scrollSpeed, forKey: .scrollSpeed)
        try values.encode(scrollKeys.rawValue, forKey: .scrollKeys)
        try values.encode(arrowLayerEnabled, forKey: .arrowLayerEnabled)
        try values.encode(arrowHold.rawValue, forKey: .arrowHold)
        try values.encode(arrowKeys.rawValue, forKey: .arrowKeys)
        try values.encode(typingScrollEnabled, forKey: .typingScrollEnabled)
        try values.encode(typingScrollHold.rawValue, forKey: .typingScrollHold)
        try values.encode(typingScrollKeys.rawValue, forKey: .typingScrollKeys)
        try values.encode(StoredCombo(typingScrollUp), forKey: .typingScrollUp)
        try values.encode(StoredCombo(typingScrollDown), forKey: .typingScrollDown)
        try values.encode(appearance.rawValue, forKey: .appearance)
        try values.encode(labelSize.rawValue, forKey: .labelSize)
        try values.encode(capsLockAsOption, forKey: .capsLockAsOption)
        try values.encode(maxTargets, forKey: .maxTargets)
        try values.encode(ignoredBundleIDs.sorted(), forKey: .ignoredBundleIDs)
    }
}

private struct StoredCombo: Codable {
    var key: String?
    var keyCode: UInt16?
    var modifiers: [String]
    var extraKeyCodes: [UInt16]?

    private static let names: [(String, Modifiers)] = [
        ("command", .command), ("shift", .shift), ("option", .option), ("control", .control),
    ]

    init(_ combo: KeyCombo) {
        key = combo.key
        keyCode = combo.keyCode
        modifiers = Self.names.filter { combo.modifiers.contains($0.1) }.map(\.0)
        extraKeyCodes = combo.extraKeyCodes.isEmpty ? nil : combo.extraKeyCodes
    }

    var combo: KeyCombo {
        var flags: Modifiers = []
        for (name, flag) in Self.names where modifiers.contains(name) {
            flags.insert(flag)
        }
        return KeyCombo(key: key, keyCode: keyCode, modifiers: flags, extraKeyCodes: extraKeyCodes ?? [])
    }
}

extension Comparable {
    func clamped(to range: ClosedRange<Self>) -> Self {
        min(max(self, range.lowerBound), range.upperBound)
    }
}

extension Settings {
    /// CoreGraphics scroll step when `press` belongs to scroll-while-typing.
    public func typingScroll(for press: KeyPress) -> (dx: Int32, dy: Int32)? {
        if typingScrollEnabled, typingScrollHold == .custom {
            if typingScrollUp.matches(press) { return (0, scrollSpeed) }
            if typingScrollDown.matches(press) { return (0, -scrollSpeed) }
            return nil
        }
        // ⇧ means "faster", unless it is one of the two keys held.
        let shiftIsSpare = !typingScrollHold.modifiers.contains(.shift)
        let held = shiftIsSpare ? press.modifiers.subtracting(.shift) : press.modifiers
        guard typingScrollEnabled, held == typingScrollHold.modifiers,
              let direction = typingScrollKeys.letters.firstIndex(of: press.key) else { return nil }
        let step = shiftIsSpare && press.modifiers.contains(.shift) ? scrollSpeed * 10 : scrollSpeed
        return [(0, step), (step, 0), (0, -step), (-step, 0)][direction]
    }

    /// An activation shortcut on the same keys would win and leave that direction dead.
    public func typingScrollTakes(_ combo: KeyCombo) -> Bool {
        guard typingScrollEnabled, combo.extraKeyCodes.isEmpty, let code = combo.keyCode else { return false }
        if typingScrollHold == .custom { return combo.conflicts(with: typingScrollUp) || combo.conflicts(with: typingScrollDown) }
        let codes: [ScrollKeys: [UInt16]] = [.ijkl: [34, 38, 40, 37], .vim: [40, 4, 38, 37], .wasd: [13, 0, 1, 2]]
        let held = typingScrollHold.modifiers.contains(.shift) ? combo.modifiers : combo.modifiers.subtracting(.shift)
        return held == typingScrollHold.modifiers && codes[typingScrollKeys]!.contains(code)
    }

    /// Arrow-layer letters that scrolling takes over (with ⇧ or another modifier held), so they no longer act as arrows there.
    public var arrowKeysTakenByScroll: [String] {
        guard typingScrollEnabled, arrowLayerEnabled else { return [] }
        if typingScrollHold == .custom {
            let taken = [typingScrollUp, typingScrollDown].filter { $0.modifiers.contains(arrowHold.modifier) }
            return arrowKeys.letters.filter { letter in
                taken.contains { $0.matches(KeyPress(key: letter, keyCode: Self.letterCodes[letter]!, modifiers: $0.modifiers)) }
            }
        }
        guard typingScrollHold.modifiers.contains(arrowHold.modifier) else { return [] }
        return arrowKeys.letters.filter(typingScrollKeys.letters.contains)
    }

    private static let letterCodes: [String: UInt16] = ["a": 0, "s": 1, "d": 2, "h": 4, "w": 13, "i": 34, "j": 38, "k": 40, "l": 37]

    /// The arrow key (virtual key code) and the modifiers to keep when `press` belongs to the arrow layer.
    /// The hold modifier is consumed, so ⇧ still selects and ⌘ (with Option held) still jumps.
    public func arrowLayerOutput(for press: KeyPress) -> (keyCode: UInt16, modifiers: Modifiers)? {
        guard arrowLayerEnabled, press.modifiers.contains(arrowHold.modifier),
              let direction = arrowKeys.letters.firstIndex(of: press.key) else { return nil }
        return ([126, 123, 125, 124][direction], press.modifiers.subtracting(arrowHold.modifier))
    }
}

public enum SettingsFile {
    /// Missing file: writes defaults. Unreadable JSON: keeps a copy as
    /// `<name>.invalid` before writing defaults, so nothing is lost.
    public static func load(from url: URL) -> Settings {
        guard let data = try? Data(contentsOf: url) else {
            let defaults = Settings()
            if !FileManager.default.fileExists(atPath: url.path) { save(defaults, to: url) }
            return defaults
        }
        if let settings = try? JSONDecoder().decode(Settings.self, from: data) {
            return settings
        }
        let backup = url.appendingPathExtension("invalid")
        do {
            try data.write(to: backup, options: .atomic)
            save(Settings(), to: url)
        } catch {
            print("[Hackey] could not back up invalid settings: \(error)")
        }
        return Settings()
    }

    public static func save(_ settings: Settings, to url: URL) {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        do {
            try encoder.encode(settings).write(to: url, options: .atomic)
        } catch {
            print("[Hackey] could not save settings: \(error)")
        }
    }
}
