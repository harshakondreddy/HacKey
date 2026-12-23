import Testing
@testable import HackeyCore

private let clickKey = KeyPress(key: "k", keyCode: KeyCode.k, modifiers: [.command, .shift])
private let scrollKey = KeyPress(key: "j", keyCode: KeyCode.j, modifiers: [.command, .shift])
private let esc = KeyPress(key: "\u{1b}", keyCode: KeyCode.escape)
private func type(_ key: String, _ modifiers: Modifiers = [], code: UInt16 = 0) -> KeyPress {
    KeyPress(key: key, keyCode: code, modifiers: modifiers)
}
private let enter = type("\r", code: KeyCode.returnKey)

private func clicking(_ titles: [String] = ["Save as", "Save", "Autosave", "Quit"], role: String = "AXButton") -> Session {
    var session = Session()
    _ = session.handle(clickKey)
    let labels = Labels.letters(count: titles.count)
    _ = session.load(titles.indices.map { Item(title: titles[$0], role: role, label: labels[$0]) })
    return session
}

private func scrolling(areas: Int = 3) -> Session {
    var session = Session()
    _ = session.handle(scrollKey)
    _ = session.load(Labels.digits(count: areas).map { Item(title: "area", role: "AXScrollArea", label: $0) })
    return session
}

@Test func idleKeysPassThrough() {
    var session = Session()
    #expect(session.handle(type("a")) == Response(consumed: false))
}

@Test func activationScansAndTogglesOff() {
    var session = Session()
    #expect(session.handle(clickKey) == Response(consumed: true, effects: [.scan(.click)]))
    #expect(session.handle(clickKey) == Response(consumed: true, effects: [.hide]))
    #expect(session.mode == .idle)
}

@Test func ordinaryKeysSkipThePermissionCheck() {
    var session = Session()
    var checks = 0
    func check() -> Bool { checks += 1; return true }
    _ = session.handle(KeyPress(key: "a", keyCode: 0, modifiers: [], isRepeat: false), canActivate: check())
    #expect(checks == 0)
}

@Test func blockedActivationPassesShortcutThrough() {
    var session = Session()
    #expect(!session.handle(clickKey, canActivate: false).consumed)
    #expect(session.mode == .idle)
}

@Test func switchingModeResetsState() {
    var session = clicking()
    _ = session.handle(type("s"))
    #expect(session.handle(scrollKey).effects == [.hide, .scan(.scroll)])
    #expect(session.query.isEmpty && session.items.isEmpty)
}

@Test func lateScanResultIsDroppedAfterEscape() {
    var session = Session()
    _ = session.handle(clickKey)
    _ = session.handle(esc)
    #expect(session.load([Item(title: "x", role: "AXButton", label: "a")]).isEmpty)
}

@Test func searchRanksExactThenPrefixThenSubstring() {
    var session = clicking()
    for key in ["s", "a", "v", "e"] { _ = session.handle(type(key)) }
    #expect(session.visible == [1, 0, 2])
    #expect(session.handle(enter).effects == [.click(index: 1, kind: .left), .hide])
}

@Test func repeatedLettersAreKept() {
    var session = clicking(["Access"])
    for key in ["c", "c"] { _ = session.handle(type(key)) }
    #expect(session.query == "cc")
}

@Test func deleteWidensSearch() {
    var session = clicking()
    for key in ["q", "u"] { _ = session.handle(type(key)) }
    #expect(session.visible == [3])
    for _ in 0..<2 { _ = session.handle(type("\u{7f}", code: KeyCode.delete)) }
    #expect(session.visible.count == 4)
}

@Test func enterWithNoMatchDoesNothing() {
    var session = clicking()
    _ = session.handle(type("z"))
    #expect(session.handle(enter) == Response(consumed: true))
    #expect(session.mode == .click)
}

@Test func optionLettersClickByLabel() {
    var session = clicking()
    let expected = session.items.firstIndex { $0.label == "d" }!
    #expect(session.handle(type("d", .option)).effects == [.click(index: expected, kind: .left), .hide])
}

@Test func twoLetterLabelNeedsBothLetters() {
    var session = clicking((0..<40).map { "item \($0)" })
    let label = session.items[30].label
    #expect(session.handle(type(String(label.first!), .option)).effects == [.render])
    #expect(session.handle(type(String(label.last!), .option)).effects.first == .click(index: 30, kind: .left))
}

@Test func clickModifiers() {
    var right = clicking()
    #expect(right.handle(type("\r", .shift, code: KeyCode.returnKey)).effects.first == .click(index: 0, kind: .right))
    var command = clicking()
    #expect(command.handle(type("\r", .command, code: KeyCode.returnKey)).effects.first == .click(index: 0, kind: .command))
    var icon = clicking(role: "AXGroup")
    #expect(icon.handle(enter).effects.first == .click(index: 0, kind: .double))
    var keypad = clicking()
    #expect(keypad.handle(type("\u{3}", code: KeyCode.keypadEnter)).effects.first == .click(index: 0, kind: .left))
}

@Test(arguments: [
    type("\u{19}", .shift, code: KeyCode.tab),
    type("y", .control, code: KeyCode.y),
    type("\u{19}", .control, code: KeyCode.y),
])
func backwardCycleKeys(press: KeyPress) {
    var session = clicking()
    #expect(session.handle(press).consumed)
    #expect(session.focusedIndex == 3)
}

@Test(arguments: [
    type("\t", .command, code: KeyCode.tab),
    type("q", .command),
    type("c", .control),
])
func systemShortcutsExitAndPassThrough(press: KeyPress) {
    var session = clicking()
    #expect(session.handle(press) == Response(consumed: false, effects: [.hide]))
    #expect(session.mode == .idle)
}

@Test func labelsOnlyModeIgnoresSearch() {
    var session = Session()
    session.settings.labelsOnlyMode = true
    _ = session.handle(clickKey)
    _ = session.load([Item(title: "Save", role: "AXButton", label: "a")])
    #expect(session.handle(type("z")) == Response(consumed: true))
    #expect(session.visible == [0])
}

@Test(arguments: zip(["h", "j", "k", "l"], [(42, 0), (0, -42), (0, 42), (-42, 0)]))
func scrollDirections(key: String, delta: (Int, Int)) {
    var session = scrolling()
    #expect(session.handle(type(key)).effects == [.scroll(dx: Int32(delta.0), dy: Int32(delta.1))])
}

@Test func scrollAreaSelectionMovesPointer() {
    var session = scrolling()
    #expect(session.handle(type("2")).effects == [.focusScrollArea(index: 2), .render])
    #expect(session.handle(type("7")) == Response(consumed: true))
    #expect(session.focusedIndex == 2)
}
