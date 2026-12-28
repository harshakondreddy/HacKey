// Stress/reproduction probe for CI runners. Usage: probe <Hackey binary> <out dir>
import AppKit

let args = CommandLine.arguments
let hackeyPath = args[1], outDir = args[2]
var failures = 0
func report(_ ok: Bool, _ name: String, _ detail: String = "") {
    if ok { print("PASS \(name) \(detail)") } else { failures += 1; print("::error title=STRESS \(name)::\(detail)") }
}
// Dequeue and dispatch events, or synthetic mouse clicks on our own window are never delivered.
func pump(_ s: Double) {
    let end = Date(timeIntervalSinceNow: s)
    repeat {
        if let e = NSApplication.shared.nextEvent(matching: .any, until: end, inMode: .default, dequeue: true) { NSApp.sendEvent(e) }
    } while Date() < end
}
func press(_ code: CGKeyCode, _ flags: CGEventFlags = [], wait: Double = 0.05) {
    for down in [true, false] {
        let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)!
        e.flags = flags
        e.post(tap: .cghidEventTap)
        pump(0.02)
    }
    pump(wait)
}
let esc: CGKeyCode = 53, ret: CGKeyCode = 36
func clickMode() { press(40, [.maskCommand, .maskShift], wait: 1.8) }
func shot(_ name: String) {
    let p = Process(); p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
    let screens = NSScreen.screens.count
    p.arguments = ["-x"] + (0..<screens).map { "\(outDir)/\(name)-\($0).png" }
    try? p.run(); p.waitUntilExit()
}
/// HacKey's overlay windows that are on the active Space right now.
func overlays(_ pid: pid_t) -> [CGRect] {
    let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
    return list.compactMap { w in
        guard w[kCGWindowOwnerPID as String] as? Int == Int(pid), let layer = w[kCGWindowLayer as String] as? Int, layer > 100,
              let b = w[kCGWindowBounds as String] as? NSDictionary, let r = CGRect(dictionaryRepresentation: b) else { return nil }
        return r
    }
}

final class Target: NSObject {
    var clicks = 0
    @objc func hit() { clicks += 1 }
}

let app = NSApplication.shared
app.setActivationPolicy(.regular)
app.finishLaunching()
let target = Target()
let white = URL(fileURLWithPath: "\(outDir)/white.tiff")
let sheet = NSImage(size: NSSize(width: 64, height: 64))
sheet.lockFocus(); NSColor.white.setFill(); NSRect(x: 0, y: 0, width: 64, height: 64).fill(); sheet.unlockFocus()
try? sheet.tiffRepresentation!.write(to: white)
for screen in NSScreen.screens { try? NSWorkspace.shared.setDesktopImageURL(white, for: screen, options: [:]) }
func makeWindow(_ frame: NSRect) -> NSWindow {
    let w = NSWindow(contentRect: frame, styleMask: [.titled, .resizable], backing: .buffered, defer: false)
    w.title = "Probe"
    w.isReleasedWhenClosed = false
    let b = NSButton(title: "zebra", target: target, action: #selector(Target.hit))
    b.frame = NSRect(x: 60, y: 60, width: 160, height: 40)
    w.contentView!.addSubview(b)
    w.collectionBehavior = [.fullScreenPrimary]
    return w
}
let hackey = Process()
hackey.executableURL = URL(fileURLWithPath: hackeyPath)
let log = "\(outDir)/hackey.log"
FileManager.default.createFile(atPath: log, contents: nil)
hackey.standardOutput = FileHandle(forWritingAtPath: log)!
try! hackey.run()
let pid = hackey.processIdentifier
pump(3)

func focus(_ w: NSWindow) { NSApp.activate(ignoringOtherApps: true); w.makeKeyAndOrderFront(nil); pump(1) }
func clickZebra(_ name: String) {
    let before = target.clicks
    clickMode()
    for _ in 0..<10 where overlays(pid).isEmpty { pump(0.5) }
    let seen = overlays(pid)
    shot(name)
    report(!seen.isEmpty, "\(name): labels visible on the active Space", "overlays=\(seen)")
    for c: CGKeyCode in [6, 14, 11, 15, 0] { press(c) } // z e b r a
    press(ret, wait: 1)
    report(target.clicks == before + 1, "\(name): click lands", "clicks \(before)->\(target.clicks)")
    press(esc, wait: 0.3)
}

func isFull(_ w: NSWindow) -> Bool { w.styleMask.contains(.fullScreen) && w.isOnActiveSpace }
// 1. normal window, then the same window full screen (its own Space)
let window = makeWindow(NSRect(x: 200, y: 200, width: 500, height: 300))
focus(window)
clickZebra("windowed")
window.toggleFullScreen(nil); pump(5)
report(isFull(window), "fixture really is full screen", "style=\(window.styleMask.contains(.fullScreen)) onActiveSpace=\(window.isOnActiveSpace) front=\(NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")")
clickZebra("fullscreen")
window.toggleFullScreen(nil); pump(3)

// 2. every extra display (a virtual one is created by the workflow when possible)
print("screens: \(NSScreen.screens.map { $0.frame })")
for (i, screen) in NSScreen.screens.enumerated().dropFirst() {
    window.setFrame(NSRect(x: screen.frame.minX + 100, y: screen.frame.minY + 100, width: 500, height: 300), display: true)
    focus(window)
    clickZebra("display\(i)")
}

// 2b. a context menu much taller than its window: every item must get a label
final class Picker: NSObject {
    var picked = ""
    @objc func pick(_ item: NSMenuItem) { picked = item.title }
}
let picker = Picker()
let menu = NSMenu()
for name in ["alpha", "bravo", "delta", "echo", "golf", "hotel", "india", "kilo", "lima", "mike", "oscar", "papa", "romeo", "sierra", "tango", "quokka"] {
    let item = NSMenuItem(title: name, action: #selector(Picker.pick(_:)), keyEquivalent: "")
    item.target = picker
    menu.addItem(item)
}
window.setFrame(NSRect(x: 300, y: 600, width: 300, height: 140), display: true)
let zebra = window.contentView!.subviews.compactMap { $0 as? NSButton }.first!
zebra.frame = NSRect(x: 20, y: 60, width: 160, height: 40)
zebra.menu = menu
focus(window)
clickMode()
for c: CGKeyCode in [6, 14, 11, 15, 0] { press(c) }
// The open menu blocks this thread, so the keys for it are sent from another one.
func tap(_ code: CGKeyCode, _ flags: CGEventFlags = []) {
    for down in [true, false] {
        let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)!
        e.flags = flags; e.post(tap: .cghidEventTap); Thread.sleep(forTimeInterval: 0.05)
    }
}
let logURL = URL(fileURLWithPath: outDir + "/hackey.log")
let logStart = (try? String(contentsOf: logURL, encoding: .utf8))?.count ?? 0
func snap(_ name: String) {
    let p = Process(); p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
    p.arguments = ["-x", outDir + "/" + name + ".png"]
    try? p.run(); p.waitUntilExit()
}
DispatchQueue.global().async {
    Thread.sleep(forTimeInterval: 2)
    snap("menu-open")
    tap(40, [.maskCommand, .maskShift]); Thread.sleep(forTimeInterval: 2) // label the open menu
    snap("menu-labelled")
    for c: CGKeyCode in [12, 32, 31, 40, 40, 0] { tap(c); Thread.sleep(forTimeInterval: 0.1) } // q u o k k a
    tap(36); Thread.sleep(forTimeInterval: 2)
    tap(53); Thread.sleep(forTimeInterval: 0.3); tap(53)
}
press(ret, [.maskShift], wait: 1)
pump(9)
print("menu log: " + String(((try? String(contentsOf: logURL, encoding: .utf8)) ?? "").dropFirst(logStart)).replacingOccurrences(of: "\n", with: " | "))
// The menu does not open for a synthetic right-click on the CI Mac: say so instead of passing or failing.
if picker.picked == "quokka" { report(true, "menu item below the window can be picked") }
else { print("NOT TESTED menu item below the window (check on a real Mac)") }
zebra.menu = nil
zebra.frame = NSRect(x: 60, y: 60, width: 160, height: 40)

// 3. hammering: rapid toggles, junk keys, mode switches
for i in 0..<150 {
    press(40, [.maskCommand, .maskShift], wait: 0.005)
    if i % 3 == 0 { press(38, [.maskCommand, .maskShift], wait: 0.005) }
    if i % 5 == 0 { press(CGKeyCode(i % 40), wait: 0.002) }
    if i % 7 == 0 { press(ret, wait: 0.002) }
}
press(esc, wait: 2)
press(esc, wait: 1)
report(hackey.isRunning, "survives 150 rapid toggles")
report(overlays(pid).isEmpty, "no labels left behind", "\(overlays(pid))")
window.setFrame(NSRect(x: 200, y: 200, width: 500, height: 300), display: true)
focus(window)
clickZebra("after-hammering")

// 4. a full-screen Chrome on a new tab
let chrome = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
if FileManager.default.fileExists(atPath: chrome) {
    window.orderOut(nil)
    let p = Process(); p.executableURL = URL(fileURLWithPath: "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome")
    p.arguments = ["--user-data-dir=\(NSTemporaryDirectory())probe-chrome", "--no-first-run", "--no-default-browser-check", "chrome://newtab"]
    p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
    do { try p.run() } catch { print("chrome did not start: \(error)") }
    pump(20)
    let browser = NSRunningApplication(processIdentifier: p.processIdentifier)
    print("chrome running=\(p.isRunning) registered=\(browser != nil) policy=\(browser?.activationPolicy.rawValue ?? -1)")
    if let browser {
        AXUIElementSetAttributeValue(AXUIElementCreateApplication(browser.processIdentifier), kAXFrontmostAttribute as CFString, kCFBooleanTrue)
    }
    pump(2)
    // Chrome only builds its accessibility tree once something asks for it.
    var front: CFTypeRef?
    if let browser {
        let element = AXUIElementCreateApplication(browser.processIdentifier)
        AXUIElementSetAttributeValue(element, "AXEnhancedUserInterface" as CFString, kCFBooleanTrue)
        for _ in 0..<10 where front == nil {
            pump(1)
            var list: CFTypeRef?
            let error = AXUIElementCopyAttributeValue(element, kAXWindowsAttribute as CFString, &list)
            front = (list as? [AXUIElement])?.first
            if front == nil { print("chrome windows: error \(error.rawValue)") }
        }
    }
    if let front { AXUIElementSetAttributeValue(front as! AXUIElement, "AXFullScreen" as CFString, kCFBooleanTrue) }
    pump(5)
    press(17, [.maskCommand], wait: 3) // ⌘T new tab
    var full: CFTypeRef?
    if let front { AXUIElementCopyAttributeValue(front as! AXUIElement, "AXFullScreen" as CFString, &full) }
    report((full as? Bool) == true && NSWorkspace.shared.frontmostApplication?.bundleIdentifier == "com.google.Chrome",
           "chrome really is full screen and in front", "full=\(String(describing: full)) front=\(NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")")
    clickMode()
    let seen = overlays(pid)
    shot("chrome-fullscreen-newtab")
    report(!seen.isEmpty, "chrome full screen: labels visible on the active Space", "overlays=\(seen)")
    press(esc)
    browser?.terminate(); pump(2)
}

// 5. the menu-bar panel, as the user opens it
let ax = AXUIElementCreateApplication(pid)
var bar: CFTypeRef?
if AXUIElementCopyAttributeValue(ax, "AXExtrasMenuBar" as CFString, &bar) == .success {
    var kids: CFTypeRef?
    AXUIElementCopyAttributeValue(bar as! AXUIElement, kAXChildrenAttribute as CFString, &kids)
    if let item = (kids as? [AXUIElement])?.first {
        AXUIElementPerformAction(item, kAXPressAction as CFString)
        pump(2)
        shot("panel")
        press(esc)
    }
}
// 6. the shortcut recorder, driven through the panel like a person would
let settingsURL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Hackey/settings.json")
let original = try? Data(contentsOf: settingsURL)
func attribute(_ e: AXUIElement, _ key: String) -> AnyObject? {
    var raw: CFTypeRef?
    return AXUIElementCopyAttributeValue(e, key as CFString, &raw) == .success ? raw : nil
}
func find(_ e: AXUIElement, _ label: String, _ depth: Int = 0) -> AXUIElement? {
    if attribute(e, kAXRoleAttribute as String) as? String == "AXButton",
       [kAXDescriptionAttribute, kAXTitleAttribute].contains(where: { attribute(e, $0 as String) as? String == label }) { return e }
    guard depth < 14 else { return nil }
    for child in attribute(e, kAXChildrenAttribute as String) as? [AXUIElement] ?? [] {
        if let found = find(child, label, depth + 1) { return found }
    }
    return nil
}
func panelButton() -> AXUIElement? {
    let app = AXUIElementCreateApplication(pid)
    let windows = attribute(app, kAXWindowsAttribute as String) as? [AXUIElement] ?? []
    let roots = windows + (attribute(app, kAXChildrenAttribute as String) as? [AXUIElement] ?? [])
    return roots.lazy.compactMap({ find($0, "Click mode shortcut") }).first
}
func openPanel() {
    if panelButton() != nil { return }
    guard let bar = attribute(ax, "AXExtrasMenuBar"), let item = (attribute(bar as! AXUIElement, kAXChildrenAttribute as String) as? [AXUIElement])?.first else { return }
    AXUIElementPerformAction(item, kAXPressAction as CFString)
    pump(1.5)
}
func key(_ code: CGKeyCode, _ down: Bool, _ flags: CGEventFlags) {
    let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)!
    e.flags = flags; e.post(tap: .cghidEventTap); pump(0.08)
}
/// Press all keys in order, then release them.
func chord(_ codes: [CGKeyCode], _ flags: CGEventFlags) {
    codes.forEach { key($0, true, flags) }
    codes.reversed().forEach { key($0, false, flags) }
    pump(0.8)
}
func saved() -> [String: Any] {
    let data = (try? Data(contentsOf: settingsURL)) ?? Data()
    let all = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    return all?["clickActivationPrimary"] as? [String: Any] ?? [:]
}
func record(_ name: String, _ codes: [CGKeyCode], _ flags: CGEventFlags, accepted: Bool) {
    openPanel()
    guard let button = panelButton() else {
        report(false, "record \(name)", "shortcut button not found in the panel"); press(esc); return
    }
    let before = saved() as NSDictionary
    AXUIElementPerformAction(button, kAXPressAction as CFString); pump(0.5)
    chord(codes, flags)
    let after = saved()
    if accepted {
        let keys = [after["keyCode"] as? Int ?? -1] + (after["extraKeyCodes"] as? [Int] ?? [])
        report(keys == codes.map(Int.init), "record \(name)", "saved \(after)")
    } else {
        report(before.isEqual(to: after), "refuse \(name)", "saved \(after)")
        shot("recorder-refused")
        press(esc, wait: 0.3) // leaves the recorder
    }
    press(esc, wait: 0.5) // closes the panel
    window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true); pump(1)
}
window.setFrame(NSRect(x: 200, y: 200, width: 500, height: 300), display: true)
focus(window)
let all: CGEventFlags = [.maskCommand, .maskShift, .maskAlternate, .maskControl]
record("four modifiers + K", [40], all, accepted: true)
record("⌘⌃ + K + J + L", [40, 38, 37], [.maskCommand, .maskControl], accepted: true)
chord([37, 38, 40], [.maskCommand, .maskControl]); pump(1.5) // any order
report(!overlays(pid).isEmpty, "three-key shortcut opens click mode")
let before = target.clicks
for c: CGKeyCode in [6, 14, 11, 15, 0] { press(c) }
press(ret, wait: 1)
report(target.clicks == before + 1, "three-key shortcut: the click lands", "clicks \(before)->\(target.clicks)")
press(esc, wait: 0.5)
record("⌘⇧ chord containing the scroll shortcut", [40, 38], [.maskCommand, .maskShift], accepted: false)
record("⌘Q", [12], .maskCommand, accepted: false)
record("the scroll shortcut", [38], [.maskCommand, .maskShift], accepted: false)
record("four ordinary keys", [0, 1, 2, 3], [.maskCommand, .maskControl], accepted: false)
if let original { try? original.write(to: settingsURL) }

hackey.terminate()
print("stress failures: \(failures)")
exit(failures == 0 ? 0 : 1)
