import AppKit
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
            MainActor.assumeIsolated { writePanelPreview(to: CommandLine.arguments[flag + 1], arrowsOn: on) }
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
private func writePanelPreview(to path: String, arrowsOn: Bool) {
    let model = PanelModel(coordinator: HackeyCoordinator())
    model.refresh(frontApp: ("com.example", "Slack"))
    if arrowsOn { model.settings.arrowLayerEnabled = true }
    let host = NSHostingView(rootView: PanelView(model: model, quit: {}).background(Color(nsColor: .windowBackgroundColor)))
    host.frame = NSRect(origin: .zero, size: host.fittingSize)
    host.layoutSubtreeIfNeeded()
    guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
    host.cacheDisplay(in: host.bounds, to: rep)
    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
}
