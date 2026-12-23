import Foundation
import Testing
@testable import HackeyCore

private func decode(_ json: String) throws -> Settings {
    try JSONDecoder().decode(Settings.self, from: Data(json.utf8))
}

private func temporaryFile() throws -> URL {
    let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    return directory.appendingPathComponent("settings.json")
}

@Test func roundTrip() throws {
    var settings = Settings()
    settings.scrollSpeed = 90
    settings.continuousMode = true
    settings.ignoredBundleIDs = ["a.b"]
    let data = try JSONEncoder().encode(settings)
    #expect(try JSONDecoder().decode(Settings.self, from: data) == settings)
}

@Test func missingAndWrongTypedFieldsFallBack() throws {
    let settings = try decode(#"{"labelsOnlyMode": true, "scrollSpeed": "fast"}"#)
    #expect(settings.labelsOnlyMode)
    #expect(settings.scrollSpeed == 42)
    #expect(settings.clickPrimary == Settings().clickPrimary)
}

@Test(arguments: [(-5, 1, 1), (0, 1, 1), (99999, 676, 1000)])
func numbersAreClamped(input: Int, targets: Int, speed: Int) throws {
    let settings = try decode(#"{"maxTargets": \#(input), "scrollSpeed": \#(input)}"#)
    #expect(settings.maxTargets == targets)
    #expect(settings.scrollSpeed == Int32(speed))
}

@Test func bareLetterIsRejectedButShiftOptionAndFunctionKeysAreAllowed() throws {
    let bare = try decode(#"{"clickActivationPrimary": {"keyCode": 0, "modifiers": []}}"#)
    #expect(bare.clickPrimary == Settings().clickPrimary)
    let shift = try decode(#"{"clickActivationPrimary": {"keyCode": 0, "modifiers": ["shift"]}}"#)
    #expect(shift.clickPrimary == KeyCombo(keyCode: 0, modifiers: .shift))
    #expect(KeyCombo(keyCode: 122, modifiers: []).isSafeGlobalShortcut)
}

@Test func missingFileWritesDefaults() throws {
    let url = try temporaryFile()
    #expect(SettingsFile.load(from: url) == Settings())
    #expect(FileManager.default.fileExists(atPath: url.path))
}

@Test func invalidFileIsBackedUpNotLost() throws {
    let url = try temporaryFile()
    try Data("{ broken".utf8).write(to: url)
    #expect(SettingsFile.load(from: url) == Settings())
    let backup = try String(contentsOf: url.appendingPathExtension("invalid"), encoding: .utf8)
    #expect(backup == "{ broken")
}

@Test func comboDisplay() {
    #expect(Settings().clickPrimary.display == "⇧⌘K")
    #expect(KeyCombo(keyCode: 49, modifiers: [.control, .option]).display == "⌃⌥Space")
}

@Test func arrowLayerMapsHoldPlusLettersToArrows() {
    var settings = Settings()
    #expect(settings.arrowLayerOutput(for: KeyPress(key: "j", keyCode: 38, modifiers: .option)) == nil) // off by default
    settings.arrowLayerEnabled = true
    let left = settings.arrowLayerOutput(for: KeyPress(key: "j", keyCode: 38, modifiers: .option))
    #expect(left?.keyCode == 123 && left?.modifiers == [])
    let select = settings.arrowLayerOutput(for: KeyPress(key: "i", keyCode: 34, modifiers: [.option, .shift]))
    #expect(select?.keyCode == 126 && select?.modifiers == .shift)
    #expect(settings.arrowLayerOutput(for: KeyPress(key: "j", keyCode: 38, modifiers: [])) == nil)
    settings.arrowHold = .command
    #expect(settings.arrowLayerOutput(for: KeyPress(key: "l", keyCode: 37, modifiers: .command))?.keyCode == 124)
    #expect(settings.arrowLayerOutput(for: KeyPress(key: "l", keyCode: 37, modifiers: .option)) == nil)
}

@Test func labelSizeAndCapsLockSurviveSavingAndAreOffOrMediumByDefault() throws {
    #expect(Settings().capsLockAsOption == false)
    #expect(Settings().labelSize == .medium)
    var settings = Settings()
    settings.labelSize = .large
    settings.capsLockAsOption = true
    let back = try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(settings))
    #expect(back.labelSize == .large && back.capsLockAsOption)
    // An old settings file without the new keys keeps the defaults.
    let old = try JSONDecoder().decode(Settings.self, from: Data("{}".utf8))
    #expect(old.labelSize == .medium && !old.capsLockAsOption)
    #expect(LabelSize.large.fontSize > LabelSize.medium.fontSize && LabelSize.medium.fontSize > LabelSize.small.fontSize)
}

@Test func appearanceDefaultsToSystemAndIsSaved() throws {
    #expect(Settings().appearance == .system)
    var settings = Settings()
    settings.appearance = .dark
    let back = try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(settings))
    #expect(back.appearance == .dark)
    #expect(try JSONDecoder().decode(Settings.self, from: Data("{}".utf8)).appearance == .system)
}
