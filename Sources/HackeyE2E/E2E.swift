// End-to-end test: opens a fixture window, launches Hackey, drives it with real
// keyboard events and checks what happened to the window.
// Usage: HackeyE2E <path to Hackey binary>
import AppKit

final class FlippedView: NSView {
    override var isFlipped: Bool { true }
}

@MainActor
final class Fixture: NSObject {
    let window = NSWindow(contentRect: NSRect(x: 100, y: 100, width: 600, height: 500),
                          styleMask: [.titled], backing: .buffered, defer: false)
    let field = NSTextField(frame: NSRect(x: 20, y: 440, width: 300, height: 24))
    let scroll = NSScrollView(frame: NSRect(x: 20, y: 20, width: 400, height: 280))
    var clicks: [String] = []

    override init() {
        super.init()
        window.title = "HackeyFixture"
        let content = window.contentView!
        for (index, name) in ["apple", "banana", "cherry"].enumerated() {
            let button = NSButton(title: name, target: self, action: #selector(clicked(_:)))
            button.frame = NSRect(x: 20 + index * 140, y: 360, width: 120, height: 32)
            content.addSubview(button)
        }
        content.addSubview(field)
        scroll.hasVerticalScroller = true
        scroll.hasHorizontalScroller = true
        scroll.documentView = FlippedView(frame: NSRect(x: 0, y: 0, width: 3000, height: 3000))
        content.addSubview(scroll)
        window.center()
    }

    @objc func clicked(_ sender: NSButton) {
        clicks.append(sender.title)
    }

    func reset() {
        clicks = []
        field.stringValue = ""
        window.makeFirstResponder(field)
        scroll.contentView.scroll(to: NSPoint(x: 500, y: 500))
        scroll.reflectScrolledClipView(scroll.contentView)
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }
}

let codes: [Character: CGKeyCode] = ["a": 0, "b": 11, "e": 14, "h": 4, "j": 38, "k": 40, "l": 37, "n": 45, "q": 12, "x": 7]
let escapeKey: CGKeyCode = 53, returnKey: CGKeyCode = 36

// Not named pause: `pause()` would resolve to the C function, which never returns.
func settle(_ seconds: Double = 0.3) {
    Thread.sleep(forTimeInterval: seconds)
}

func press(_ code: CGKeyCode, _ flags: CGEventFlags = []) {
    for down in [true, false] {
        let event = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)!
        event.flags = flags
        event.post(tap: .cghidEventTap)
        settle(0.03)
    }
    settle(0.1)
}

func type(_ text: String) {
    for character in text { press(codes[character]!) }
}

func onMain<T: Sendable>(_ body: @MainActor () -> T) -> T {
    DispatchQueue.main.sync { MainActor.assumeIsolated { body() } }
}

@main
struct E2E {
    static func main() {
        setvbuf(stdout, nil, _IOLBF, 0)
        guard CommandLine.arguments.count == 2 else {
            print("usage: HackeyE2E <Hackey binary>")
            exit(2)
        }
        // Without permission the keys go nowhere; ask and stop instead of failing every check.
        guard AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary) else {
            print("::error::no Accessibility permission, see README.md")
            // The request is asynchronous; exiting at once would drop it.
            NSApplication.shared.finishLaunching()
            RunLoop.main.run(until: Date(timeIntervalSinceNow: 3))
            exit(3)
        }
        let path = CommandLine.arguments[1]
        let application = NSApplication.shared
        application.setActivationPolicy(.regular)
        let fixture = Fixture()
        DispatchQueue.global().async { @Sendable in drive(fixture, hackeyPath: path) }
        application.run()
    }
}

func drive(_ fixture: Fixture, hackeyPath: String) {
    var failures: [String] = []
    // Scroll mode is off by default; switch it on for its checks, then put the settings back.
    let settings = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("Hackey/settings.json")
    let original = try? Data(contentsOf: settings)
    var values = original.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
    values["scrollModeEnabled"] = true
    try? FileManager.default.createDirectory(at: settings.deletingLastPathComponent(), withIntermediateDirectories: true)
    try? JSONSerialization.data(withJSONObject: values).write(to: settings)
    let hackey = Process()
    hackey.executableURL = URL(fileURLWithPath: hackeyPath)
    do {
        try hackey.run()
    } catch {
        print("::error::could not launch Hackey: \(error)")
        exit(1)
    }
    // The fixture takes a while to become the front app on a busy CI machine.
    settle(5)

    func check(_ name: String, _ body: () -> String?) {
        onMain { fixture.reset() }
        settle(0.7)
        let failure = body()
        press(escapeKey)
        if let failure {
            failures.append(name)
            print("::error title=E2E \(name)::\(failure)")
        } else {
            print("PASS \(name)")
        }
    }
    func clickMode() { press(40, [.maskCommand, .maskShift]); settle(1.5) }
    func scrollMode() { press(38, [.maskCommand, .maskShift]); settle(1.5) }
    func text() -> String { onMain { fixture.field.currentEditor()?.string ?? fixture.field.stringValue } }
    func clicks() -> [String] { onMain { fixture.clicks } }
    func offset() -> NSPoint { onMain { fixture.scroll.contentView.bounds.origin } }

    check("harness can type") {
        type("x")
        return text() == "x" ? nil : "field=\(text()); synthetic keys are not reaching the fixture"
    }
    check("search and Return clicks the match") {
        clickMode(); type("banana"); press(returnKey); settle(1)
        return clicks() == ["banana"] ? nil : "clicks=\(clicks()) field=\(text())"
    }
    check("keys are blocked while active") {
        clickMode(); type("q"); settle()
        return text().isEmpty ? nil : "leaked: \(text())"
    }
    check("Escape returns the keyboard") {
        clickMode(); press(escapeKey); type("x"); settle()
        return text() == "x" ? nil : "field=\(text())"
    }
    check("scroll down and up") {
        let start = offset()
        scrollMode(); type("j"); settle(1)
        let down = offset()
        type("kk"); settle(1)
        let up = offset()
        return down.y > start.y && up.y < down.y ? nil : "start=\(start) afterJ=\(down) afterKK=\(up)"
    }
    check("scroll right and left") {
        let start = offset()
        scrollMode(); type("l"); settle(1)
        let right = offset()
        type("hh"); settle(1)
        let left = offset()
        return right.x > start.x && left.x < right.x ? nil : "start=\(start) afterL=\(right) afterHH=\(left)"
    }

    hackey.terminate()
    if let original { try? original.write(to: settings) } else { try? FileManager.default.removeItem(at: settings) }
    print(failures.isEmpty ? "All end-to-end tests passed" : "Failed: \(failures)")
    exit(failures.isEmpty ? 0 : 1)
}
