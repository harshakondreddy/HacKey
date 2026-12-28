public enum Mode: Sendable, Equatable {
    case idle, click, scroll
}

public enum ClickKind: Sendable, Equatable {
    case left, right, command, double
}

public struct Item: Sendable, Equatable {
    /// Role given to a name field that supports AXOpen (a Finder file name): it needs a double-click.
    public static let openableName = "AXOpenableName"

    /// Roles you type into. Clicking one ends Click mode so the next keys go to the field.
    public static let textInputRoles: Set<String> = ["AXTextField", "AXTextArea", "AXComboBox", "AXSearchField"]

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
    /// Scan again shortly (the app needs a moment to react to the click); used by continuous mode.
    case rescan(Mode)
    case render
    case hide
    case click(index: Int, kind: ClickKind)
    case focusScrollArea(index: Int)
    /// CoreGraphics convention: positive dy scrolls up, positive dx scrolls left.
    case scroll(dx: Int32, dy: Int32)
    /// After a short pause, call `Session.autoClick(version:)` (used when Return is not needed to click).
    case autoClick(version: Int)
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
    /// `query` as the same keys would read on a Latin layout; badge labels are matched against this.
    private var latinQuery = ""
    private var focus = 0
    /// Bumped on every query change, so a pause timer from an older query does nothing.
    private var queryVersion = 0
    /// Tab / Ctrl+Y was used, so Return may click even with nothing typed.
    private var focusChosen = false
    /// False from activation until the scan results arrive.
    private var loaded = false
    /// A Return pressed before the scan finished; performed as soon as results arrive.
    private var pendingReturn: Modifiers?

    public init(settings: Settings = Settings()) {
        self.settings = settings
    }

    /// True when the labels may be swapped for fresh ones: nothing typed or chosen yet.
    public var canRefresh: Bool {
        mode == .click && loaded && query.isEmpty && labelBuffer.isEmpty && !focusChosen
    }

    /// The app, window or Space changed. Continuous Click mode labels the new one; anything else ends.
    public mutating func follow() -> [Effect] {
        guard settings.continuousMode, mode == .click else { return deactivate() }
        let hidden = deactivate()
        mode = .click
        return hidden + [.rescan(.click)]
    }

    /// The page moved under the badges: take them down and label it again.
    public mutating func relabel() -> [Effect] {
        guard mode == .click else { return [] }
        let hidden = deactivate()
        mode = .click
        return hidden + [.rescan(.click)]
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

        // The first keys of a several-key shortcut must not reach the app or the search.
        if ([settings.clickPrimary, settings.clickSecondary] + (settings.scrollModeEnabled ? [settings.scroll] : [])).contains(where: { $0.isStarted(by: press) }),
           mode != .idle || canActivate() {
            return Response(consumed: true)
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
        loaded = true
        // Nothing to pick: stay out of the way instead of silently swallowing every key.
        if newItems.isEmpty { return deactivate() }
        applyQuery()
        if mode == .click, let modifiers = pendingReturn {
            pendingReturn = nil
            if let index = focusedIndex { return click(index, modifiers: modifiers).effects }
        }
        pendingReturn = nil
        if mode == .click, settings.labelsOnlyMode, !query.isEmpty,
           let index = items.firstIndex(where: { $0.label == latinQuery }) {
            return click(index, modifiers: []).effects
        }
        if mode == .scroll, let index = focusedIndex {
            return [.focusScrollArea(index: index), .render]
        }
        return [.render] + autoClickTimer()
    }

    @discardableResult
    public mutating func deactivate() -> [Effect] {
        let wasActive = mode != .idle
        loaded = false
        pendingReturn = nil
        mode = .idle
        items = []
        visible = []
        query = ""
        latinQuery = ""
        labelBuffer = ""
        focus = 0
        focusChosen = false
        return wasActive ? [.hide] : []
    }

    private func activationMode(for press: KeyPress) -> Mode? {
        if settings.clickPrimary.matches(press) || settings.clickSecondary.matches(press) { return .click }
        if settings.scrollModeEnabled, settings.scroll.matches(press) { return .scroll }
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
        // Switching app, window, tab or Space keeps continuous mode going. Other shortcuts (⌘L, ⌘Space)
        // may open something to type into, so they still end it.
        let isSwitch = (press.modifiers.subtracting(.shift) == .command && (press.keyCode == KeyCode.tab || press.keyCode == KeyCode.grave))
            || (press.modifiers.subtracting(.shift) == .control && (press.keyCode == KeyCode.tab || (123...126).contains(press.keyCode)))
        if isSwitch, settings.continuousMode, mode == .click {
            return Response(consumed: false, effects: follow())
        }
        // Never trap system shortcuts such as Cmd+Tab or Cmd+Q.
        if !press.modifiers.isDisjoint(with: [.command, .control]), !isCommandClick {
            return Response(consumed: false, effects: deactivate())
        }
        return nil
    }

    private mutating func handleClick(_ press: KeyPress) -> Response {
        if let response = handleCommon(press) { return response }
        // A held key (often the shortcut's own letter) must not fill the search. Delete may repeat.
        if press.isRepeat, press.keyCode != KeyCode.delete { return Response(consumed: true) }

        switch press.keyCode {
        case KeyCode.returnKey, KeyCode.keypadEnter:
            // Nothing typed and nothing chosen with Tab: Return would click whatever label is first (the Apple menu).
            guard !query.isEmpty || focusChosen else { return Response(consumed: true) }
            // Scan still running: remember the Return instead of dropping it.
            if !loaded { pendingReturn = press.modifiers; return Response(consumed: true) }
            guard let index = focusedIndex else { return Response(consumed: true) }
            return click(index, modifiers: press.modifiers)
        case KeyCode.delete:
            labelBuffer = ""
            guard !query.isEmpty else { return Response(consumed: true) }
            query.removeLast()
            latinQuery.removeLast()
            pendingReturn = nil
            applyQuery()
            return Response(consumed: true, effects: [.render] + autoClickTimer())
        default:
            break
        }

        guard let character = press.key.first, let latin = press.latin.first else { return Response(consumed: true) }

        if press.modifiers.contains(.option) {
            guard latin.isLetter else { return Response(consumed: true) }
            labelBuffer.append(latin)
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
        // Labels are letters only, so labels-only mode ignores everything else.
        let isQueryCharacter = settings.labelsOnlyMode
            ? latin.isLetter
            : character.isLetter || character.isNumber || " _-./".contains(character)
        guard isQueryCharacter else { return Response(consumed: true) }
        query.append(settings.labelsOnlyMode ? latin : character)
        latinQuery.append(latin)
        applyQuery()
        // Keystroke-only: a complete label clicks at once, no Return needed.
        if settings.labelsOnlyMode, loaded, let index = items.firstIndex(where: { $0.label == latinQuery }) {
            return click(index, modifiers: press.modifiers)
        }
        return Response(consumed: true, effects: [.render] + autoClickTimer())
    }

    /// With "Press Return to click" off: ask for a callback once typing pauses.
    private mutating func autoClickTimer() -> [Effect] {
        queryVersion += 1
        guard !settings.returnToClick, !settings.labelsOnlyMode, loaded, !query.isEmpty else { return [] }
        return [.autoClick(version: queryVersion)]
    }

    /// Clicks what Return would click, but only when it is clear: one match left, or the typed letters are its label.
    public mutating func autoClick(version: Int) -> [Effect] {
        guard mode == .click, loaded, version == queryVersion, !query.isEmpty, let index = focusedIndex,
              visible.count == 1 || items[index].label == latinQuery else { return [] }
        return click(index, modifiers: []).effects
    }

    private mutating func handleScroll(_ press: KeyPress) -> Response {
        if let response = handleCommon(press) { return response }

        // Key codes of 0-9: AZERTY and others type symbols on the unshifted number row.
        let digitKeys: [UInt16] = [29, 18, 19, 20, 21, 23, 22, 26, 28, 25]
        if let digit = Int(press.key) ?? digitKeys.firstIndex(of: press.keyCode) {
            guard visible.indices.contains(digit) else { return Response(consumed: true) }
            focus = digit
            return Response(consumed: true, effects: [.focusScrollArea(index: visible[digit]), .render])
        }

        let speed = settings.scrollSpeed
        let delta: (Int32, Int32)
        // Arrow keys always work; ⇧ with a direction moves ten times as far (about half a page).
        let arrows: [UInt16: Int] = [126: 0, 123: 1, 125: 2, 124: 3]
        let direction = arrows[press.keyCode] ?? settings.scrollKeys.letters.firstIndex(of: press.key)
        guard let direction else { return Response(consumed: true) }
        let step = press.modifiers.contains(.shift) ? speed * 10 : speed
        switch direction {
        case 0: delta = (0, step)
        case 1: delta = (step, 0)
        case 2: delta = (0, -step)
        default: delta = (-step, 0)
        }
        return Response(consumed: true, effects: [.scroll(dx: delta.0, dy: delta.1)])
    }

    private mutating func click(_ index: Int, modifiers: Modifiers) -> Response {
        let kind: ClickKind
        if modifiers.contains(.shift) {
            kind = .right
        } else if modifiers.contains(.command) {
            kind = .command
        } else if items[index].role == "AXGroup" || items[index].role == Item.openableName {
            kind = .double
        } else {
            kind = .left
        }
        // Click before hiding: the click effect needs the current targets.
        // Continuous mode keeps going after a click, except into a text field: there you want to type.
        if settings.continuousMode, mode == .click, !Item.textInputRoles.contains(items[index].role) {
            let current = mode
            let hidden = deactivate()
            mode = current
            return Response(consumed: true, effects: [.click(index: index, kind: kind)] + hidden + [.rescan(current)])
        }
        return Response(consumed: true, effects: [.click(index: index, kind: kind)] + deactivate())
    }

    private mutating func moveFocus(by delta: Int) -> Response {
        labelBuffer = ""
        guard !visible.isEmpty else { return Response(consumed: true) }
        focusChosen = true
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
        guard !needle.isEmpty else {
            visible = Array(items.indices)
            return
        }
        // Typing a badge's letters picks that element first (as in Shortcat); names come next;
        // elements whose badge merely starts with the typed letters stay visible, last.
        var ranked: [(rank: Int, length: Int, index: Int)] = []
        for (index, item) in items.enumerated() {
            let label = item.label.lowercased()
            if label == latinQuery {
                ranked.append((-1, 0, index))
            } else if !settings.labelsOnlyMode, let rank = Fuzzy.rank(title: item.title, needle: needle) {
                ranked.append((rank, item.title.count, index))
            } else if label.hasPrefix(latinQuery) {
                ranked.append((6, 0, index))
            }
        }
        // Closer matches first; among equals the shorter name, then reading order.
        visible = ranked.sorted { ($0.rank, $0.length, $0.index) < ($1.rank, $1.length, $1.index) }.map(\.index)
    }
}
