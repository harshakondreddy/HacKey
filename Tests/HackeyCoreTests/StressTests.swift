import Foundation
import Testing
@testable import HackeyCore

private let k: UInt16 = 40, j: UInt16 = 38, l: UInt16 = 37
private func press(_ key: String, _ code: UInt16, _ mods: Modifiers = [], held: Set<UInt16> = [], repeats: Bool = false, latin: String? = nil) -> KeyPress {
    KeyPress(key: key, keyCode: code, modifiers: mods, isRepeat: repeats, held: held, latin: latin)
}
private let items = [Item(title: "Back", role: "AXButton", label: "a"), Item(title: "Save", role: "AXButton", label: "s")]
private func active(_ settings: Settings = Settings()) -> Session {
    var session = Session(settings: settings)
    _ = session.activate(.click)
    _ = session.load(items)
    return session
}

@Test func severalKeyShortcutFiresOnlyWhenAllKeysAreHeldInAnyOrder() {
    var settings = Settings()
    settings.clickPrimary = KeyCombo(keyCode: k, modifiers: [.command, .shift, .option, .control], extraKeyCodes: [j, l])
    let mods: Modifiers = [.command, .shift, .option, .control]
    for order in [[k, j, l], [l, j, k], [j, k, l]] {
        var session = Session(settings: settings)
        var held: Set<UInt16> = []
        for code in order.dropLast() {
            #expect(session.handle(press("x", code, mods, held: held)).consumed)
            #expect(session.mode == .idle)
            held.insert(code)
        }
        _ = session.handle(press("x", order[2], mods, held: held))
        #expect(session.mode == .click)
    }
}

@Test func severalKeyShortcutDoesNotTakeKeysFromIgnoredApps() {
    var settings = Settings()
    settings.clickPrimary = KeyCombo(keyCode: k, modifiers: .command, extraKeyCodes: [j])
    var session = Session(settings: settings)
    #expect(!session.handle(press("k", k, .command), canActivate: false).consumed)
}

@Test func clashingAndSystemShortcutsAreRefused() {
    let plain = KeyCombo(keyCode: k, modifiers: [.command, .shift])
    #expect(plain.conflicts(with: KeyCombo(keyCode: j, modifiers: [.command, .shift], extraKeyCodes: [k])))
    #expect(!plain.conflicts(with: KeyCombo(keyCode: k, modifiers: .command)))
    #expect(!KeyCombo(keyCode: 12, modifiers: .command).isSafeGlobalShortcut)   // ⌘Q
    #expect(!KeyCombo(keyCode: 48, modifiers: .command).isSafeGlobalShortcut)   // ⌘Tab
    #expect(!KeyCombo(keyCode: k, modifiers: [], extraKeyCodes: [j]).isSafeGlobalShortcut)
    #expect(!KeyCombo(keyCode: k, modifiers: .command, extraKeyCodes: [j, l, 0]).isSafeGlobalShortcut)
    #expect(KeyCombo(keyCode: k, modifiers: [.command, .shift, .option, .control]).isSafeGlobalShortcut)
    #expect(KeyCombo(keyCode: k, modifiers: [.command, .shift], extraKeyCodes: [j]).display == "⇧⌘K+J")
}

@Test func severalKeyShortcutSurvivesSaving() throws {
    var settings = Settings()
    settings.clickPrimary = KeyCombo(keyCode: k, modifiers: [.command, .control], extraKeyCodes: [l])
    let saved = try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(settings))
    #expect(saved.clickPrimary == settings.clickPrimary)
}

@Test func heldShortcutKeyDoesNotFillTheSearch() {
    var session = active()
    #expect(session.handle(press("k", k, repeats: true)).consumed)
    #expect(session.query.isEmpty)
}

@Test func labelsCanBeTypedOnANonLatinLayout() {
    var settings = Settings()
    settings.labelsOnlyMode = true
    var session = active(settings)
    let response = session.handle(press("ы", 1, latin: "s"))
    #expect(response.effects.first == .click(index: 1, kind: .left))
}

@Test func anEmptyScanEndsTheMode() {
    var session = Session()
    _ = session.activate(.click)
    #expect(session.load([]) == [.hide])
    #expect(!session.handle(press("a", 0)).consumed)
}

@Test func deletingTheSearchCancelsAQueuedReturn() {
    var session = Session()
    _ = session.activate(.click)
    _ = session.handle(press("s", 1))
    _ = session.handle(press("\r", KeyCode.returnKey))
    _ = session.handle(press("", KeyCode.delete))
    #expect(!session.load(items).contains { if case .click = $0 { return true } else { return false } })
}

@Test func versionsCompareByNumber() {
    #expect(Version.isNewer("v0.10.0", than: "0.9.3"))
    #expect(Version.isNewer("0.3.4", than: "0.3.3"))
    #expect(!Version.isNewer("v0.3.3", than: "0.3.3"))
    #expect(!Version.isNewer("0.3", than: "0.3.1"))
}
