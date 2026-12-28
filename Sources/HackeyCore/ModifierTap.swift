import Foundation

/// Recognises a modifier pressed and released on its own: no other key, modifier or click in between.
public struct ModifierTap: Sendable {
    public static let maxSeconds = 0.4
    private let key: Modifiers
    private var since: Double?
    private var held: Modifiers = []

    public init(_ key: Modifiers = .option) { self.key = key }

    /// Call on every modifier change. True when a clean tap just ended.
    public mutating func change(to modifiers: Modifiers, at time: Double) -> Bool {
        defer { held = modifiers }
        if held.isEmpty, modifiers == key {
            since = time
            return false
        }
        defer { since = nil }
        guard modifiers.isEmpty, held == key, let start = since else { return false }
        return time - start <= Self.maxSeconds
    }

    /// A key, click or scroll happened: whatever is held is part of a combination.
    public mutating func interrupt() { since = nil }
}
