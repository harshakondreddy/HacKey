public enum Mode: Sendable, Equatable {
    case idle, click, scroll
}

public enum ClickKind: Sendable, Equatable {
    case left, right, command, double
}

public struct Item: Sendable, Equatable {
    public let title: String
    public let role: String
    public let label: String

    public init(title: String, role: String, label: String) {
        self.title = title
        self.role = role
        self.label = label
    }
}

public enum Effect: Sendable, Equatable {
    /// Scan the frontmost window, then call `Session.load`.
    case scan(Mode)
    case render
    case hide
    case click(index: Int, kind: ClickKind)
    case focusScrollArea(index: Int)
    /// CoreGraphics convention: positive dy scrolls up, positive dx scrolls left.
    case scroll(dx: Int32, dy: Int32)
}

public struct Response: Sendable, Equatable {
    /// True if the key must not reach other apps.
    public var consumed: Bool
    public var effects: [Effect]

    public init(consumed: Bool, effects: [Effect] = []) {
        self.consumed = consumed
        self.effects = effects
    }
}

/// All keyboard behaviour, free of AppKit so it can be tested anywhere.
public struct Session: Sendable {
    public var settings: Settings
    public private(set) var mode: Mode = .idle
    public private(set) var items: [Item] = []
    /// Indices into `items` currently shown, best match first.
    public private(set) var visible: [Int] = []
    public private(set) var query = ""
    public private(set) var labelBuffer = ""
    private var focus = 0

    public init(settings: Settings = Settings()) {
        self.settings = settings
    }

    public var focusedIndex: Int? {
        visible.indices.contains(focus) ? visible[focus] : nil
    }

    /// `canActivate` is false when permission is missing or the app is ignored.
    /// Evaluated only for activation shortcuts: the check is too slow for every key.
    public mutating func handle(_ press: KeyPress, canActivate: @autoclosure () -> Bool = true) -> Response {
        if let target = activationMode(for: press) {
            if press.isRepeat { return Response(consumed: true) }
            if mode == target { return Response(consumed: true, effects: deactivate()) }
            return activate(target, canActivate: canActivate())
        }

        switch mode {
        case .idle: return Response(consumed: false)
        case .click: return handleClick(press)
        case .scroll: return handleScroll(press)
        }
    }

    /// Used by the menu bar as well as by shortcuts.
    public mutating func activate(_ target: Mode, canActivate: Bool = true) -> Response {
        guard canActivate, target != .idle else {
            return Response(consumed: false, effects: deactivate())
        }
        let hidden = deactivate()
        mode = target
        return Response(consumed: true, effects: hidden + [.scan(target)])
    }

    public mutating func load(_ newItems: [Item]) -> [Effect] {
        guard mode != .idle else { return [] }
        items = newItems
        applyQuery()
        if mode == .scroll, let index = focusedIndex {
            return [.focusScrollArea(index: index), .render]
        }
        return [.render]
    }

    @discardableResult
    public mutating func deactivate() -> [Effect] {
        let wasActive = mode != .idle
        mode = .idle
        items = []
        visible = []
        query = ""
        labelBuffer = ""
        focus = 0
        return wasActive ? [.hide] : []
    }

    private func activationMode(for press: KeyPress) -> Mode? {
        if settings.clickPrimary.matches(press) || settings.clickSecondary.matches(press) { return .click }
        if settings.scroll.matches(press) { return .scroll }
        return nil
    }

    /// Keys that behave the same in both modes. Returns nil if not one of them.
    private mutating func handleCommon(_ press: KeyPress) -> Response? {
        if press.keyCode == KeyCode.escape {
            return Response(consumed: true, effects: deactivate())
        }
        if press.keyCode == KeyCode.tab, press.modifiers.isSubset(of: .shift) {
            return moveFocus(by: press.modifiers.contains(.shift) ? -1 : 1)
        }
        if press.keyCode == KeyCode.y, press.modifiers == .control {
            return moveFocus(by: -1)
        }
        let isCommandClick = mode == .click && press.modifiers == .command
            && (press.keyCode == KeyCode.returnKey || press.keyCode == KeyCode.keypadEnter)
        // Never trap system shortcuts such as Cmd+Tab or Cmd+Q.
        if !press.modifiers.isDisjoint(with: [.command, .control]), !isCommandClick {
            return Response(consumed: false, effects: deactivate())
        }
        return nil
    }

    private mutating func handleClick(_ press: KeyPress) -> Response {
        if let response = handleCommon(press) { return response }

        switch press.keyCode {
        case KeyCode.returnKey, KeyCode.keypadEnter:
            guard let index = focusedIndex else { return Response(consumed: true) }
            return click(index, modifiers: press.modifiers)
        case KeyCode.delete:
            labelBuffer = ""
            guard !query.isEmpty else { return Response(consumed: true) }
            query.removeLast()
            applyQuery()
            return Response(consumed: true, effects: [.render])
        default:
            break
        }

        guard let character = press.key.first else { return Response(consumed: true) }

        if press.modifiers.contains(.option) {
            guard character.isLetter else { return Response(consumed: true) }
            labelBuffer.append(character)
            if let index = visible.first(where: { items[$0].label == labelBuffer }) {
                return click(index, modifiers: press.modifiers)
            }
            if let position = visible.firstIndex(where: { items[$0].label.hasPrefix(labelBuffer) }) {
                focus = position
                return Response(consumed: true, effects: [.render])
            }
            labelBuffer = ""
            return Response(consumed: true)
        }

        labelBuffer = ""
        let isQueryCharacter = character.isLetter || character.isNumber || " _-./".contains(character)
        guard !settings.labelsOnlyMode, isQueryCharacter else { return Response(consumed: true) }
        query.append(character)
        applyQuery()
        return Response(consumed: true, effects: [.render])
    }

    private mutating func handleScroll(_ press: KeyPress) -> Response {
        if let response = handleCommon(press) { return response }

        if let digit = Int(press.key) {
            guard visible.indices.contains(digit) else { return Response(consumed: true) }
            focus = digit
            return Response(consumed: true, effects: [.focusScrollArea(index: visible[digit]), .render])
        }

        let speed = settings.scrollSpeed
        let delta: (Int32, Int32)
        switch press.key {
        case "h": delta = (speed, 0)
        case "j": delta = (0, -speed)
        case "k": delta = (0, speed)
        case "l": delta = (-speed, 0)
        default: return Response(consumed: true)
        }
        return Response(consumed: true, effects: [.scroll(dx: delta.0, dy: delta.1)])
    }

    private mutating func click(_ index: Int, modifiers: Modifiers) -> Response {
        let kind: ClickKind
        if modifiers.contains(.shift) {
            kind = .right
        } else if modifiers.contains(.command) {
            kind = .command
        } else if items[index].role == "AXGroup" {
            kind = .double
        } else {
            kind = .left
        }
        // Click before hiding: the click effect needs the current targets.
        return Response(consumed: true, effects: [.click(index: index, kind: kind)] + deactivate())
    }

    private mutating func moveFocus(by delta: Int) -> Response {
        labelBuffer = ""
        guard !visible.isEmpty else { return Response(consumed: true) }
        focus = (focus + delta + visible.count) % visible.count
        var effects: [Effect] = [.render]
        if mode == .scroll, let index = focusedIndex {
            effects.insert(.focusScrollArea(index: index), at: 0)
        }
        return Response(consumed: true, effects: effects)
    }

    private mutating func applyQuery() {
        focus = 0
        let needle = query.lowercased()
        guard !needle.isEmpty, !settings.labelsOnlyMode else {
            visible = Array(items.indices)
            return
        }
        var ranked: [(rank: Int, index: Int)] = []
        for (index, item) in items.enumerated() {
            let title = item.title.lowercased()
            guard title.contains(needle) else { continue }
            ranked.append((title == needle ? 0 : title.hasPrefix(needle) ? 1 : 2, index))
        }
        visible = ranked.sorted { ($0.rank, $0.index) < ($1.rank, $1.index) }.map(\.index)
    }
}
