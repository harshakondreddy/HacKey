import AppKit
import Foundation
import HackeyCore

@MainActor
final class OverlayManager {
    private var windows: [NSScreen: OverlayWindow] = [:]

    /// Size of the letters in the badges (from the Label size setting).
    var labelFontSize: Double = 15
    /// nil follows the system.
    var appearance: NSAppearance?

    func show(targets: [HintTarget], focusedID: UUID?, mode: Mode, query: String) {
        ensureWindows()
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        for (screen, window) in windows {
            let screenFrame = Geometry.quartzRect(fromCocoa: screen.frame, primaryHeight: primaryHeight)
            window.update(fontSize: CGFloat(labelFontSize), appearance: appearance, targets: targets.filter { screenFrame.contains($0.point) }, focusedID: focusedID, mode: mode, query: query)
            if !window.isVisible {
                window.orderFrontRegardless()
            }
        }
    }

    func hide() {
        for window in windows.values {
            window.orderOut(nil)
        }
    }

    private func ensureWindows() {
        let current = Set(NSScreen.screens)
        for screen in Array(windows.keys) where !current.contains(screen) {
            windows.removeValue(forKey: screen)?.orderOut(nil)
        }
        for screen in current {
            if let window = windows[screen] {
                window.setFrame(screen.frame, display: false)
            } else {
                windows[screen] = OverlayWindow(screen: screen)
            }
        }
    }
}

final class OverlayWindow: NSWindow {
    private let canvas = OverlayCanvasView()

    init(screen: NSScreen) {
        super.init(
            contentRect: screen.frame,
            styleMask: .borderless,
            backing: .buffered,
            defer: false
        )

        // Above pop-up menus, or the labels of a right-click menu are hidden behind it.
        level = NSWindow.Level(rawValue: NSWindow.Level.popUpMenu.rawValue + 1)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = true
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        contentView = canvas
    }

    func update(fontSize: CGFloat, appearance: NSAppearance?, targets: [HintTarget], focusedID: UUID?, mode: Mode, query: String) {
        canvas.labelFontSize = fontSize
        canvas.appearance = appearance
        canvas.targets = targets
        canvas.focusedID = focusedID
        canvas.mode = mode
        canvas.query = query
        canvas.totalTargetCount = targets.count
        canvas.needsDisplay = true
    }
}

final class OverlayCanvasView: NSView {
    var targets: [HintTarget] = []
    var focusedID: UUID?
    var mode: Mode = .idle
    var query: String = ""
    var totalTargetCount: Int = 0
    var labelFontSize: CGFloat = 15
    /// Badges drawn this pass, so later ones can step aside instead of hiding them.
    private var placed: [CGRect] = []

    override var isFlipped: Bool {
        true
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.clear.setFill()
        dirtyRect.fill()

        placed = []
        for target in targets {
            drawLabel(for: target)
        }

        drawHUD()
    }

    private func drawLabel(for target: HintTarget) {
        let anchor = labelAnchorPoint(for: target)
        let text = target.label.uppercased()
        let isFocused = target.id == focusedID

        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: labelFontSize, weight: .bold),
            .foregroundColor: isFocused ? NSColor.black : (isDark ? NSColor.black : NSColor.white)
        ]

        let size = text.size(withAttributes: attrs)
        // Font size is fixed above. Padding is intentionally asymmetric: a bit more
        // horizontal breathing room so 2-letter labels (e.g. "AS", "DJ") don't look
        // cramped/thin, while vertical padding stays tight so the badge doesn't grow
        // into a big square around the text.
        let paddingX: CGFloat = labelFontSize * 0.32
        let paddingY: CGFloat = labelFontSize * 0.14
        let width = size.width + paddingX * 2
        let height = size.height + paddingY
        var rect = Geometry.badgeRect(anchor: anchor, size: CGSize(width: width, height: height), bounds: bounds.size)
        // Step sideways, never down: a badge pushed onto the next row looks like it belongs to that row.
        // shortcut: up to 4 steps; a very dense cluster can still overlap.
        for _ in 0..<4 where placed.contains(where: { $0.intersects(rect) }) {
            rect = Geometry.badgeRect(anchor: CGPoint(x: rect.midX + width + 1, y: rect.midY), size: rect.size, bounds: bounds.size)
        }
        placed.append(rect)

        // A fixed, light-gray badge (rather than yellow/black) reads clearly against both
        // light and dark app content without needing to track system appearance, and the
        // dark stroke keeps it visible even against near-white backgrounds.
        let background = NSBezierPath(roundedRect: rect, xRadius: 4, yRadius: 4)
        (isFocused ? NSColor.systemGreen : (isDark ? Self.lightBadge : Self.darkBadge)).setFill()
        background.fill()
        (isDark ? NSColor.black : NSColor.white).withAlphaComponent(0.55).setStroke()
        background.lineWidth = 1.0
        background.stroke()

        text.draw(at: NSPoint(x: rect.minX + paddingX, y: rect.minY + paddingY / 2), withAttributes: attrs)
    }

    /// Anchors the badge beside the element's label (instead of dead-center) so
    /// it doesn't cover the icon/text it's labeling. Falls back to the raw center point
    /// when the scanner couldn't determine the element's frame.
    private func labelAnchorPoint(for target: HintTarget) -> CGPoint {
        guard let frame = target.elementFrame else {
            return convertFromGlobal(target.point)
        }
        // The badge must sit unmistakably on its own element. Small controls (stacked tabs, toolbar
        // buttons) use the centre, since a corner is the boundary with the neighbour. Wide elements
        // use the start of their first line, next to the name; the far right edge can be 700pt away.
        let global = frame.width >= 80
            ? CGPoint(x: frame.minX + 6, y: frame.minY + min(frame.height / 2, 14))
            : CGPoint(x: frame.midX, y: frame.midY)
        return convertFromGlobal(global)
    }

    // Light gray, leaning toward white, with high contrast against both light and dark
    // backgrounds. The black outline (above) keeps it readable even on white content.
    // Light system appearance: dark badges with white letters; dark appearance: light badges with black letters.
    private static let lightBadge = NSColor(calibratedWhite: 0.88, alpha: 0.97)
    private static let darkBadge = NSColor(calibratedWhite: 0.14, alpha: 0.97)

    private var isDark: Bool { effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua }


    /// Only what you have typed; the mode name and target count are not shown.
    private func drawHUD() {
        let text = query
        guard !text.isEmpty else { return }

        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: 13, weight: .medium),
            .foregroundColor: NSColor.white
        ]

        let size = text.size(withAttributes: attrs)
        let rect = NSRect(x: 20, y: 20, width: size.width + 20, height: 28)
        let bg = NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8)
        NSColor.black.withAlphaComponent(0.75).setFill()
        bg.fill()

        text.draw(at: NSPoint(x: rect.minX + 10, y: rect.minY + 7), withAttributes: attrs)
    }

    private func convertFromGlobal(_ point: CGPoint) -> CGPoint {
        guard let screen = window?.screen else {
            return point
        }
        let primaryHeight = NSScreen.screens.first?.frame.height ?? screen.frame.height
        let origin = Geometry.quartzRect(fromCocoa: screen.frame, primaryHeight: primaryHeight).origin
        return CGPoint(x: point.x - origin.x, y: point.y - origin.y)
    }
}
