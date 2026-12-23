public enum Labels {
    static let alphabet = Array("asdfjklghqwertyuiopzxcvbnm")

    /// Fixed-width labels, so no label is a prefix of another.
    public static func letters(count: Int) -> [String] {
        guard count > 0 else { return [] }
        let base = alphabet.count
        var width = 1
        var capacity = base
        while capacity < count {
            width += 1
            capacity *= base
        }
        return (0..<count).map { value in
            var remaining = value
            var chars = [Character](repeating: alphabet[0], count: width)
            for position in stride(from: width - 1, through: 0, by: -1) {
                chars[position] = alphabet[remaining % base]
                remaining /= base
            }
            return String(chars)
        }
    }

    /// Single digits for scroll areas; at most ten are addressable.
    public static func digits(count: Int) -> [String] {
        (0..<min(max(count, 0), 10)).map { String($0) }
    }
}
