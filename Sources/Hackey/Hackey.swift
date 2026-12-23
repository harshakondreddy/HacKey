import AppKit
import HackeyCore
import SwiftUI
import ApplicationServices
import Dispatch

@main
final class Hackey {
    static func main() {
        // Line-buffered, so a redirected log shows events as they happen.
        setvbuf(stdout, nil, _IOLBF, 0)
        let app = NSApplication.shared
        if let flag = CommandLine.arguments.firstIndex(of: "--write-iconset"), CommandLine.arguments.indices.contains(flag + 1) {
            try? AppIcon.writeIconset(to: URL(fileURLWithPath: CommandLine.arguments[flag + 1]))
            return
        }
        if let flag = CommandLine.arguments.firstIndex(of: "--write-icon-preview"), CommandLine.arguments.indices.contains(flag + 1) {
            try? AppIcon.writePreview(to: URL(fileURLWithPath: CommandLine.arguments[flag + 1]))
            return
        }
        if let flag = CommandLine.arguments.firstIndex(of: "--write-panel-preview"), CommandLine.arguments.indices.contains(flag + 1) {
            let on = CommandLine.arguments.contains("--arrows-on")
            MainActor.assumeIsolated { writePanelPreview(to: CommandLine.arguments[flag + 1], arrowsOn: on, dark: !CommandLine.arguments.contains("--light")) }
            return
        }
        if let flag = CommandLine.arguments.firstIndex(of: "--write-labels-preview"), CommandLine.arguments.indices.contains(flag + 1) {
            MainActor.assumeIsolated { writeLabelsPreview(to: CommandLine.arguments[flag + 1], dark: !CommandLine.arguments.contains("--light")) }
            return
        }
        // Debug aid: print what a scan finds in the frontmost app, then exit.
        if CommandLine.arguments.contains("--dump-targets") {
            AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.25)
            print("front app: \(NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")")
            let scanner = AXElementScanner()
            scanner.refreshScreens()
            let start = DispatchTime.now()
            let targets = scanner.scanClickableTargetsResult(maxCount: 676).targets
            let ms = (DispatchTime.now().uptimeNanoseconds - start.uptimeNanoseconds) / 1_000_000
            for t in targets {
                let f = t.elementFrame.map { "\(Int($0.minX)),\(Int($0.minY)) \(Int($0.width))x\(Int($0.height))" } ?? "-"
                print("\(t.label)\t\(t.role)\t'\(t.title.prefix(28))'\t[\(f)]\t\(hitCheck(t))")
            }
            print("\(targets.count) targets, \(scanner.nodesRead) nodes, \(ms)ms")
            return
        }
        if CommandLine.arguments.contains("--dump-scroll") {
            AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.25)
            print("front app: \(NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")")
            let scanner = AXElementScanner()
            scanner.refreshScreens()
            for t in scanner.scanScrollAreas() {
                let f = t.elementFrame.map { "\(Int($0.minX)),\(Int($0.minY)) \(Int($0.width))x\(Int($0.height))" } ?? "-"
                print("\(t.label)\t\(t.role)\t[\(f)]")
            }
            return
        }
        let delegate = AppDelegate()
        app.setActivationPolicy(.accessory)
        app.delegate = delegate
        app.run()
    }
}

/// Where would a click at the target's point land? "ok" when that is the target or inside it.
private func hitCheck(_ target: HintTarget) -> String {
    var hit: AXUIElement?
    guard AXUIElementCopyElementAtPosition(AXUIElementCreateSystemWide(), Float(target.point.x), Float(target.point.y), &hit) == .success,
          var node = hit else { return "no-hit" }
    func text(_ e: AXUIElement, _ k: String) -> String {
        var r: CFTypeRef?
        return AXUIElementCopyAttributeValue(e, k as CFString, &r) == .success ? (r as? String ?? "") : ""
    }
    let landed = "\(text(node, "AXRole")) '\(text(node, "AXTitle").prefix(18))'"
    for _ in 0..<8 {
        if CFEqual(node, target.axElement) { return "ok" }
        var parent: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, "AXParent" as CFString, &parent) == .success, let up = parent else { break }
        node = up as! AXUIElement
    }
    return "MISMATCH -> \(landed)"
}


/// Renders the menu-bar panel to a PNG, so its layout can be checked without a screenshot permission.
@MainActor
private func writePanelPreview(to path: String, arrowsOn: Bool, dark: Bool) {
    let model = PanelModel(coordinator: HackeyCoordinator())
    model.refresh(frontApp: ("com.example", "Slack"))
    if arrowsOn { model.settings.arrowLayerEnabled = true }
    let host = NSHostingView(rootView: PanelView(model: model, quit: {}).background(Color(nsColor: .windowBackgroundColor)))
    host.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
    host.frame = NSRect(origin: .zero, size: host.fittingSize)
    host.layoutSubtreeIfNeeded()
    guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
    host.cacheDisplay(in: host.bounds, to: rep)
    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
}


/// Draws HacKey's real label overlay over a mock window, for the README (no screen capture needed).
@MainActor
private func writeLabelsPreview(to path: String, dark: Bool) {
    let size = NSSize(width: 760, height: 420)
    let canvas = OverlayCanvasView(frame: NSRect(origin: .zero, size: size))
    let system = AXUIElementCreateSystemWide()
    let items: [(String, CGRect)] = [
        ("Back", CGRect(x: 24, y: 60, width: 100, height: 28)), ("Forward", CGRect(x: 132, y: 60, width: 100, height: 28)),
        ("Reload", CGRect(x: 240, y: 60, width: 100, height: 28)), ("Search", CGRect(x: 360, y: 60, width: 370, height: 28)),
        ("Downloads", CGRect(x: 24, y: 120, width: 190, height: 30)), ("Documents", CGRect(x: 24, y: 156, width: 190, height: 30)),
        ("Desktop", CGRect(x: 24, y: 192, width: 190, height: 30)), ("Applications", CGRect(x: 24, y: 228, width: 190, height: 30)),
        ("Share", CGRect(x: 250, y: 130, width: 120, height: 34)), ("New Folder", CGRect(x: 380, y: 130, width: 130, height: 34)),
        ("Settings", CGRect(x: 520, y: 130, width: 120, height: 34)), ("Save", CGRect(x: 600, y: 360, width: 120, height: 34)),
    ]
    let labels = Labels.letters(count: items.count)
    canvas.targets = items.enumerated().map { index, item in
        HintTarget(axElement: system, point: CGPoint(x: item.1.midX, y: item.1.midY), title: item.0, role: "AXButton", label: labels[index], elementFrame: item.1)
    }
    canvas.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
    canvas.focusedID = canvas.targets[4].id
    canvas.mode = .click
    canvas.query = "downl"
    canvas.totalTargetCount = items.count
    guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(size.width) * 2, pixelsHigh: Int(size.height) * 2, bitsPerSample: 8,
                                     samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
          let context = NSGraphicsContext(bitmapImageRep: rep) else { return }
    rep.size = size
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = context
    context.cgContext.scaleBy(x: 2, y: 2)
    NSColor(calibratedWhite: dark ? 0.16 : 0.97, alpha: 1).setFill()
    NSRect(origin: .zero, size: size).fill()
    // A mock window: every item is a plain rounded box with its name; the badges on top are HacKey's real ones.
    for item in items {
        NSColor(calibratedWhite: dark ? 0.27 : 0.88, alpha: 1).setFill()
        NSBezierPath(roundedRect: NSRect(x: item.1.minX, y: size.height - item.1.maxY, width: item.1.width, height: item.1.height), xRadius: 6, yRadius: 6).fill()
        let text = NSAttributedString(string: item.0, attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor(calibratedWhite: dark ? 0.8 : 0.2, alpha: 1)])
        text.draw(at: NSPoint(x: item.1.minX + 30, y: size.height - item.1.midY - 7))
    }
    canvas.displayIgnoringOpacity(canvas.bounds, in: context)
    NSGraphicsContext.restoreGraphicsState()
    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
}
