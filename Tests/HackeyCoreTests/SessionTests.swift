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

/// Return needs something to act on: type the first item's name (the titles below all start with it).
private func typeName(_ session: inout Session, _ name: String = "save as") {
    for character in name { _ = session.handle(type(String(character))) }
}

@Test func clickModifiers() {
    var right = clicking()
    typeName(&right)
    #expect(right.handle(type("\r", .shift, code: KeyCode.returnKey)).effects.first == .click(index: 0, kind: .right))
    var command = clicking()
    typeName(&command)
    #expect(command.handle(type("\r", .command, code: KeyCode.returnKey)).effects.first == .click(index: 0, kind: .command))
    var icon = clicking(role: "AXGroup")
    typeName(&icon)
    #expect(icon.handle(enter).effects.first == .click(index: 0, kind: .double))
    var keypad = clicking()
    typeName(&keypad)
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

@Test func keystrokeOnlyModeIgnoresNamesAndClicksAtOnce() {
    var session = Session()
    session.settings.labelsOnlyMode = true
    _ = session.handle(clickKey)
    _ = session.load([Item(title: "Save", role: "AXButton", label: "a"), Item(title: "Open", role: "AXButton", label: "b")])
    // "s" would match the name "Save", but names are off; no label starts with "s".
    #expect(session.handle(type("s")).effects == [.render])
    #expect(session.visible.isEmpty)
    _ = session.handle(KeyPress(key: "\u{7f}", keyCode: KeyCode.delete))
    #expect(session.handle(type("b")).effects == [.click(index: 1, kind: .left), .hide])
}

@Test func keystrokeOnlyLabelTypedDuringScanClicksWhenResultsArrive() {
    var session = Session()
    session.settings.labelsOnlyMode = true
    _ = session.handle(clickKey)
    _ = session.handle(type("b"))
    let effects = session.load([Item(title: "Save", role: "AXButton", label: "a"), Item(title: "Open", role: "AXButton", label: "b")])
    #expect(effects.first == .click(index: 1, kind: .left))
}

@Test func continuousModeStaysActiveAndRescans() {
    var session = clicking(["Save", "Open"])
    session.settings.continuousMode = true
    for key in "open" { _ = session.handle(type(String(key))) }
    let response = session.handle(enter)
    #expect(response.effects == [.click(index: 1, kind: .left), .hide, .rescan(.click)])
    #expect(session.mode == .click)
    #expect(session.query.isEmpty)
    // Esc is the way out.
    #expect(session.handle(esc).effects == [.hide])
    #expect(session.mode == .idle)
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

@Test func finderNameFieldOpensWithDoubleClick() {
    var session = Session()
    _ = session.activate(.click)
    _ = session.load([Item(title: "Apps.app", role: Item.openableName, label: "a")])
    typeName(&session, "apps")
    let response = session.handle(KeyPress(key: "\r", keyCode: KeyCode.returnKey))
    #expect(response.effects.first == .click(index: 0, kind: .double))
}

@Test func returnPressedBeforeScanFinishesStillClicks() {
    var session = Session()
    _ = session.activate(.click)
    for key in "ab" { _ = session.handle(KeyPress(key: String(key), keyCode: 0)) }
    _ = session.handle(KeyPress(key: "\r", keyCode: KeyCode.returnKey))
    let effects = session.load([Item(title: "zzz", role: "AXButton", label: "a"), Item(title: "abc", role: "AXButton", label: "b")])
    #expect(effects.first == .click(index: 1, kind: .left))
}

@Test func typingABadgeLabelSelectsThatElement() {
    var session = Session()
    _ = session.activate(.click)
    _ = session.load([
        Item(title: "Du Not Match Me", role: "AXButton", label: "aa"),
        Item(title: "New Tab", role: "AXRadioButton", label: "du"),
    ])
    for key in "du" { _ = session.handle(KeyPress(key: String(key), keyCode: 0)) }
    // The element labelled "du" is first even though another title matches "du" as a name.
    #expect(session.focusedIndex == 1)
}

@Test func scrollKeyPresetsAndShiftSpeed() {
    var session = scrolling()
    let speed = session.settings.scrollSpeed
    #expect(session.handle(KeyPress(key: "", keyCode: 125)).effects == [.scroll(dx: 0, dy: -speed)])
    #expect(session.handle(KeyPress(key: "", keyCode: 125, modifiers: .shift)).effects == [.scroll(dx: 0, dy: -speed * 10)])
    #expect(session.handle(type("i")).effects == [])
    var settings = Settings()
    settings.scrollKeys = .ijkl
    var ijkl = Session(settings: settings)
    _ = ijkl.handle(scrollKey)
    _ = ijkl.load([Item(title: "a", role: "AXScrollArea", label: "0")])
    #expect(ijkl.handle(type("i")).effects == [.scroll(dx: 0, dy: speed)])
    #expect(ijkl.handle(type("j")).effects == [.scroll(dx: speed, dy: 0)])
    #expect(ijkl.handle(type("k")).effects == [.scroll(dx: 0, dy: -speed)])
    #expect(ijkl.handle(type("l")).effects == [.scroll(dx: -speed, dy: 0)])
}

private func autoSession(titles: [String]) -> Session {
    var settings = Settings()
    settings.returnToClick = false
    var session = Session(settings: settings)
    _ = session.handle(clickKey)
    _ = session.load(titles.enumerated().map { Item(title: $0.element, role: "AXButton", label: Labels.letters(count: titles.count)[$0.offset]) })
    return session
}

@Test func withoutReturnAUniqueNameClicksAfterThePause() {
    var session = autoSession(titles: ["Downloads", "Documents", "Desktop"])
    var effects = session.handle(type("d")).effects
    effects += session.handle(type("e")).effects
    effects += session.handle(type("s")).effects
    let versions = effects.compactMap { effect -> Int? in if case .autoClick(let v) = effect { v } else { nil } }
    #expect(versions.count == 3)
    // An older timer does nothing; the latest one clicks the single match.
    #expect(session.autoClick(version: versions[0]) == [])
    let latest = versions[2]
    #expect(session.visible == [2])
    #expect(session.autoClick(version: latest).first == .click(index: 2, kind: .left))
}

@Test func withoutReturnSeveralMatchesWaitForMoreTyping() {
    var session = autoSession(titles: ["Downloads", "Documents", "Desktop"])
    _ = session.handle(type("d"))
    let effects = session.handle(type("o")).effects // "do": two matches
    guard case .autoClick(let version)? = effects.last else { Issue.record("no timer"); return }
    #expect(session.autoClick(version: version) == [])
}

@Test func returnStillClicksAndShiftReturnRightClicksWithoutReturnToClick() {
    var session = autoSession(titles: ["Downloads", "Documents"])
    _ = session.handle(type("d"))
    #expect(session.handle(KeyPress(key: "", keyCode: KeyCode.returnKey, modifiers: .shift)).effects.first == .click(index: 0, kind: .right))
}

@Test func returnToClickOnNeverSchedulesAnAutoClick() {
    var session = Session()
    _ = session.handle(clickKey)
    _ = session.load([Item(title: "Downloads", role: "AXButton", label: "aa")])
    #expect(!session.handle(type("d")).effects.contains { if case .autoClick = $0 { true } else { false } })
}

@Test func returnWithNothingTypedDoesNotClickTheFirstLabel() {
    var session = Session()
    _ = session.handle(clickKey)
    _ = session.load([Item(title: "Apple", role: "AXMenuBarItem", label: "a"), Item(title: "File", role: "AXMenuBarItem", label: "s")])
    #expect(session.handle(KeyPress(key: "", keyCode: KeyCode.returnKey)).effects.isEmpty)
    // Tab chooses an element on purpose, so Return then clicks it.
    _ = session.handle(KeyPress(key: "", keyCode: KeyCode.tab))
    #expect(session.handle(KeyPress(key: "", keyCode: KeyCode.returnKey)).effects.first == .click(index: 1, kind: .left))
}


@Test func continuousModeLeavesAfterClickingATextField() {
    var session = Session()
    session.settings.continuousMode = true
    _ = session.activate(.click, canActivate: true)
    _ = session.load([Item(title: "Address and search bar", role: "AXTextField", label: "a"), Item(title: "Reload", role: "AXButton", label: "s")])
    for key in "address" { _ = session.handle(type(String(key))) }
    let response = session.handle(enter)
    // The click lands in the field, then HacKey steps aside (no rescan), so typing reaches the field.
    #expect(response.effects == [.click(index: 0, kind: .left), .hide])
    #expect(session.mode == .idle)
}
