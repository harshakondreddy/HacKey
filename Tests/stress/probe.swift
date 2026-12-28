// Stress/reproduction probe for CI runners. Usage: probe <Hackey binary> <out dir>
import AppKit

let args = CommandLine.arguments
let hackeyPath = args[1], outDir = args[2]
var failures = 0
func report(_ ok: Bool, _ name: String, _ detail: String = "") {
    if ok { print("PASS \(name) \(detail)") } else { failures += 1; print("::error title=STRESS \(name)::\(detail)") }
}
func pump(_ s: Double) { RunLoop.main.run(until: Date(timeIntervalSinceNow: s)) }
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
    let seen = overlays(pid)
    shot(name)
    report(!seen.isEmpty, "\(name): labels visible on the active Space", "overlays=\(seen)")
    for c: CGKeyCode in [6, 14, 11, 15, 0] { press(c) } // z e b r a
    press(ret, wait: 1)
    report(target.clicks == before + 1, "\(name): click lands", "clicks \(before)->\(target.clicks)")
    press(esc, wait: 0.3)
}

// 1. normal window, then the same window full screen (its own Space)
let window = makeWindow(NSRect(x: 200, y: 200, width: 500, height: 300))
focus(window)
clickZebra("windowed")
window.toggleFullScreen(nil); pump(3)
clickZebra("fullscreen")
window.toggleFullScreen(nil); pump(3)

// 2. every extra display (a virtual one is created by the workflow when possible)
print("screens: \(NSScreen.screens.map { $0.frame })")
for (i, screen) in NSScreen.screens.enumerated().dropFirst() {
    window.setFrame(NSRect(x: screen.frame.minX + 100, y: screen.frame.minY + 100, width: 500, height: 300), display: true)
    focus(window)
    clickZebra("display\(i)")
}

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
    let p = Process(); p.executableURL = URL(fileURLWithPath: chrome)
    p.arguments = ["--user-data-dir=\(NSTemporaryDirectory())probe-chrome", "--no-first-run", "--no-default-browser-check", "--new-window", "chrome://newtab"]
    p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
    try? p.run(); pump(8)
    NSRunningApplication(processIdentifier: p.processIdentifier)?.activate(options: .activateIgnoringOtherApps); pump(2)
    press(3, [.maskCommand, .maskControl], wait: 4) // ⌃⌘F full screen
    press(17, [.maskCommand], wait: 3) // ⌘T new tab
    clickMode()
    let seen = overlays(p.processIdentifier == 0 ? 0 : pid)
    shot("chrome-fullscreen-newtab")
    report(!seen.isEmpty, "chrome full screen: labels visible on the active Space", "overlays=\(seen)")
    press(esc)
    p.terminate(); pump(2)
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
hackey.terminate()
print("stress failures: \(failures)")
exit(0)
