/// Forgiving name matching, so "dwnl" finds "Downloads" and "sysset" finds "System Settings".
public enum Fuzzy {
    /// Lower is better; nil means no match. Order: exact, prefix, a word starts with it,
    /// substring, then letters in order (needs two or more letters, or one stray letter would match everything).
    public static func rank(title: String, needle: String) -> Int? {
        let title = title.lowercased()
        let needle = needle.lowercased()
        guard !needle.isEmpty else { return 0 }
        if title == needle { return 0 }
        if title.hasPrefix(needle) { return 1 }
        let words = title.split(whereSeparator: { !$0.isLetter && !$0.isNumber })
        if words.contains(where: { $0.hasPrefix(needle) }) { return 2 }
        if title.contains(needle) { return 3 }
        guard needle.count >= 2 else { return nil }
        // Initials of the words ("sf" -> "Search Field") rank ahead of loose letters in order.
        if String(words.compactMap(\.first)).hasPrefix(needle) { return 4 }
        // Letters in order, but close together: "dwnl" in "Downloads" is a typo, while
        // "stic" spread over a long title is a coincidence and must not be clicked.
        var remaining = needle[...]
        var first: Int?
        for (offset, character) in title.enumerated() where character == remaining.first {
            first = first ?? offset
            remaining = remaining.dropFirst()
            if remaining.isEmpty { return offset - first! < needle.count * 2 ? 5 : nil }
        }
        return nil
    }
}
