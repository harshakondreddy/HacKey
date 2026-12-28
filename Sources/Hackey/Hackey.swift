import AppKit
import HackeyCore
import SwiftUI
import ApplicationServices
import ServiceManagement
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
        if let flag = CommandLine.arguments.firstIndex(of: "--write-design-concept"), CommandLine.arguments.indices.contains(flag + 1) {
            MainActor.assumeIsolated { writeDesignConcept(to: CommandLine.arguments[flag + 1], dark: !CommandLine.arguments.contains("--light")) }
            return
        }
        if let flag = CommandLine.arguments.firstIndex(of: "--write-social-preview"), CommandLine.arguments.indices.contains(flag + 1) {
            MainActor.assumeIsolated { writeSocialPreview(to: CommandLine.arguments[flag + 1]) }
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
        // Debug aid: what macOS says about "Open at login" for this copy of the app.
        if let flag = CommandLine.arguments.firstIndex(of: "--login-item") {
            let action = CommandLine.arguments.indices.contains(flag + 1) ? CommandLine.arguments[flag + 1] : "status"
            print("bundle: \(Bundle.main.bundlePath)")
            print("status before: \(SMAppService.mainApp.status.rawValue)")
            do {
                if action == "on" { try SMAppService.mainApp.register() }
                if action == "off" { try SMAppService.mainApp.unregister() }
            } catch {
                print("error: \(error)")
            }
            print("status after: \(SMAppService.mainApp.status.rawValue)")
            return
        }
        #if DEBUG
        if CommandLine.arguments.contains("--update-now") {
            app.setActivationPolicy(.accessory)
            Task { @MainActor in
                do {
                    let updater = Updater()
                    guard let release = try await updater.check() else { print("up to date"); exit(0) }
                    try await updater.install(release)
                } catch {
                    print("update failed: \(error.localizedDescription)")
                    exit(1)
                }
            }
            app.run()
            return
        }
        #endif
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
    if CommandLine.arguments.contains("--scroll-custom") {
        model.settings.typingScrollEnabled = true
        model.settings.typingScrollHold = .custom
    }
    if CommandLine.arguments.contains("--tall") { (model.contentHeight, model.maxContentHeight) = (1300, 1300) }
    let host = NSHostingView(rootView: PanelView(model: model, quit: {}))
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


/// A concept sketch of a glass-style redesign (not the shipped UI), for design discussion.
@MainActor
private func writeDesignConcept(to path: String, dark: Bool) {
    let view = DesignConceptView(dark: dark).frame(width: 1100, height: 640)
    let host = NSHostingView(rootView: view)
    host.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
    host.frame = NSRect(x: 0, y: 0, width: 1100, height: 640)
    host.layoutSubtreeIfNeeded()
    guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
    host.cacheDisplay(in: host.bounds, to: rep)
    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
}

private struct DesignConceptView: View {
    let dark: Bool

    private func glass(_ radius: CGFloat) -> some View {
        RoundedRectangle(cornerRadius: radius, style: .continuous)
            .fill(LinearGradient(colors: [.white.opacity(dark ? 0.16 : 0.55), .white.opacity(dark ? 0.06 : 0.25)], startPoint: .topLeading, endPoint: .bottomTrailing))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous)
                .strokeBorder(LinearGradient(colors: [.white.opacity(dark ? 0.35 : 0.8), .white.opacity(0.05)], startPoint: .topLeading, endPoint: .bottomTrailing), lineWidth: 1))
            .shadow(color: .black.opacity(dark ? 0.45 : 0.18), radius: 18, y: 8)
    }

    private func keycap(_ letter: String, focused: Bool = false) -> some View {
        Text(letter).font(.system(size: 17, weight: .bold, design: .rounded)).foregroundStyle(focused ? .black : (dark ? .white : .black))
            .frame(width: 28, height: 28)
            .background(RoundedRectangle(cornerRadius: 9, style: .continuous).fill(focused ? AnyShapeStyle(Color.green) : AnyShapeStyle(Color.white.opacity(dark ? 0.22 : 0.7))))
            .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).strokeBorder(.white.opacity(dark ? 0.4 : 0.9), lineWidth: 1))
            .shadow(color: .black.opacity(0.35), radius: 5, y: 2)
    }

    private func row(_ icon: String, _ title: String, on: Bool) -> some View {
        HStack(spacing: 10) {
            Image(systemName: icon).font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                .frame(width: 26, height: 26).background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color.accentColor.gradient))
            Text(title).font(.system(size: 13))
            Spacer()
            Capsule().fill(on ? Color.green : Color.gray.opacity(0.4)).frame(width: 38, height: 22)
                .overlay(Circle().fill(.white).padding(2).offset(x: on ? 8 : -8).shadow(radius: 1))
        }
    }

    var body: some View {
        ZStack {
            LinearGradient(colors: dark ? [Color(red: 0.10, green: 0.12, blue: 0.30), Color(red: 0.35, green: 0.12, blue: 0.40), Color(red: 0.05, green: 0.25, blue: 0.35)]
                                         : [Color(red: 0.70, green: 0.82, blue: 1.0), Color(red: 1.0, green: 0.80, blue: 0.85), Color(red: 0.75, green: 0.95, blue: 0.90)],
                           startPoint: .topLeading, endPoint: .bottomTrailing)
            Circle().fill(Color.pink.opacity(0.35)).frame(width: 380).blur(radius: 70).offset(x: 260, y: -120)
            Circle().fill(Color.cyan.opacity(0.30)).frame(width: 340).blur(radius: 70).offset(x: -300, y: 170)

            // A window with glass badges and a glass typed-text pill.
            ZStack(alignment: .topLeading) {
                glass(18)
                VStack(alignment: .leading, spacing: 18) {
                    HStack(spacing: 14) {
                        ForEach(["Back", "Forward", "Reload"], id: \.self) { Text($0).font(.system(size: 13)).padding(.horizontal, 14).padding(.vertical, 8).background(Capsule().fill(Color.white.opacity(dark ? 0.12 : 0.45))) }
                    }.padding(.leading, 34)
                    ForEach(Array(["Downloads", "Documents", "Desktop", "Applications"].enumerated()), id: \.offset) { i, name in
                        HStack(spacing: 12) {
                            keycap(["J", "K", "L", "G"][i], focused: i == 0)
                            Text(name).font(.system(size: 14))
                        }
                        .padding(.horizontal, 10).padding(.vertical, 6)
                        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(i == 0 ? Color.green.opacity(0.18) : .clear))
                        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(i == 0 ? Color.green.opacity(0.9) : .clear, lineWidth: 2))
                    }
                    Spacer()
                    HStack { Spacer()
                        Text("downl").font(.system(size: 15, weight: .medium, design: .monospaced)).padding(.horizontal, 18).padding(.vertical, 9)
                            .background(Capsule().fill(Color.white.opacity(dark ? 0.2 : 0.65))).overlay(Capsule().strokeBorder(.white.opacity(0.4)))
                        Spacer() }
                }.padding(22)
            }
            .frame(width: 500, height: 420).offset(x: -290, y: 0)

            // The settings panel as grouped glass cards with icons.
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 10) {
                    Image(nsImage: AppIcon.image(size: 36, template: false)).resizable().frame(width: 36, height: 36)
                    VStack(alignment: .leading) { Text("HacKey").font(.headline); Text("Click and scroll with the keyboard").font(.caption).foregroundStyle(.secondary) }
                }
                HStack(spacing: 0) {
                    ForEach(["System", "Light", "Dark"], id: \.self) { t in
                        Text(t).font(.system(size: 12, weight: t == "System" ? .semibold : .regular)).frame(maxWidth: .infinity).padding(.vertical, 6)
                            .background(t == "System" ? AnyShapeStyle(Color.white.opacity(dark ? 0.22 : 0.7)) : AnyShapeStyle(Color.clear), in: Capsule())
                    }
                }.padding(3).background(Capsule().fill(Color.white.opacity(dark ? 0.12 : 0.45)))
                VStack(spacing: 12) {
                    row("cursorarrow.click", "Search by name", on: true)
                    row("return", "Press Return to click", on: true)
                    row("repeat", "Continuous mode", on: false)
                }.padding(14).background(glass(14))
                VStack(spacing: 12) {
                    row("capslock", "Caps Lock works as Option", on: false)
                    row("textformat.size", "Label size: Medium", on: true)
                }.padding(14).background(glass(14))
                HStack(spacing: 8) { Circle().fill(.green).frame(width: 9, height: 9); Text("Accessibility allowed").font(.caption) }
                    .padding(.horizontal, 12).padding(.vertical, 7).background(Capsule().fill(Color.white.opacity(dark ? 0.12 : 0.45)))
            }
            .padding(18).frame(width: 340).background(glass(26)).offset(x: 345, y: 0)
        }
    }
}


/// The 1280x640 image GitHub shows when the repository is shared.
@MainActor
private func writeSocialPreview(to path: String) {
    let host = NSHostingView(rootView: SocialPreviewView().frame(width: 1280, height: 640))
    host.appearance = NSAppearance(named: .darkAqua)
    host.frame = NSRect(x: 0, y: 0, width: 1280, height: 640)
    host.layoutSubtreeIfNeeded()
    guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
    host.cacheDisplay(in: host.bounds, to: rep)
    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
}

private struct SocialPreviewView: View {
    private func key(_ letter: String, hot: Bool = false) -> some View {
        Text(letter).font(.system(size: 30, weight: .bold, design: .rounded)).foregroundStyle(.black)
            .frame(width: 52, height: 52)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(hot ? Color.green : Color(white: 0.9)))
            .shadow(color: .black.opacity(0.4), radius: 8, y: 4)
    }

    var body: some View {
        ZStack {
            LinearGradient(colors: [Color(red: 0.07, green: 0.08, blue: 0.20), Color(red: 0.30, green: 0.10, blue: 0.35)], startPoint: .topLeading, endPoint: .bottomTrailing)
            Circle().fill(Color.pink.opacity(0.25)).frame(width: 420).blur(radius: 80).offset(x: 380, y: -160)
            HStack(spacing: 60) {
                VStack(alignment: .leading, spacing: 18) {
                    Image(nsImage: AppIcon.image(size: 120, template: false)).resizable().frame(width: 120, height: 120)
                    Text("HacKey").font(.system(size: 84, weight: .bold, design: .rounded)).foregroundStyle(.white)
                    Text("Click and scroll any Mac app\nwithout leaving the keyboard.").font(.system(size: 32)).foregroundStyle(.white.opacity(0.8))
                    Text("Fuzzy search · Letter labels · Open source · One permission").font(.system(size: 22)).foregroundStyle(.white.opacity(0.55))
                }
                VStack(alignment: .leading, spacing: 16) {
                    ForEach(Array(["Downloads", "Documents", "Desktop", "Applications"].enumerated()), id: \.offset) { i, name in
                        HStack(spacing: 16) {
                            key(["J", "K", "L", "G"][i], hot: i == 0)
                            Text(name).font(.system(size: 30)).foregroundStyle(.white)
                        }
                        .padding(.horizontal, 18).padding(.vertical, 10)
                        .background(RoundedRectangle(cornerRadius: 18, style: .continuous).fill(Color.white.opacity(i == 0 ? 0.18 : 0.08)))
                        .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous).strokeBorder(i == 0 ? Color.green : Color.white.opacity(0.15), lineWidth: i == 0 ? 3 : 1))
                    }
                }
            }
            .padding(.horizontal, 70)
        }
    }
}
