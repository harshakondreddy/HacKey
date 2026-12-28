import AppKit
import Foundation
import HackeyCore

@MainActor
final class OverlayManager {
    /// One window per display, made fresh for each mode session: a window reused across Spaces stays bound
    /// to where it was first shown, so it never appeared over a full-screen app.
    private var windows: [CGDirectDisplayID: OverlayWindow] = [:]

    /// Size of the letters in the badges (from the Label size setting).
    var labelFontSize: Double = 15
    /// nil follows the system.
    var appearance: NSAppearance?

    func show(targets: [HintTarget], focusedID: UUID?, mode: Mode, query: String) {
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let focusedPoint = targets.first(where: { $0.id == focusedID })?.point
            ?? CGPoint(x: NSEvent.mouseLocation.x, y: primaryHeight - NSEvent.mouseLocation.y)
        let screens = NSScreen.screens.compactMap { screen in
            (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID).map { ($0, screen) }
        }
        for (id, window) in windows where !screens.contains(where: { $0.0 == id }) {
            window.orderOut(nil)
            windows[id] = nil
        }
        // The typed text is shown once, on the screen being worked on.
        let quartz = screens.map { Geometry.quartzRect(fromCocoa: $0.1.frame, primaryHeight: primaryHeight) }
        let active = quartz.firstIndex { $0.contains(focusedPoint) } ?? 0
        for (index, (id, screen)) in screens.enumerated() {
            let window = windows[id] ?? OverlayWindow(screen: screen)
            windows[id] = window
            window.setFrame(screen.frame, display: false)
            window.update(origin: quartz[index].origin, fontSize: CGFloat(labelFontSize), appearance: appearance,
                          targets: targets.filter { quartz[index].contains($0.point) }, focusedID: focusedID, mode: mode,
                          query: index == active ? query : "")
            if !window.isVisible {
                window.orderFrontRegardless()
            }
        }
    }

    func hide() {
        for window in windows.values {
            window.orderOut(nil)
        }
        windows = [:]
    }
}

/// A non-activating panel: unlike a plain window, it may sit over another app's full-screen Space.
final class OverlayWindow: NSPanel {
    private let canvas = OverlayCanvasView()

    init(screen: NSScreen) {
        super.init(
            contentRect: screen.frame,
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )

        isFloatingPanel = true
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        // Above pop-up menus, or the labels of a right-click menu are hidden behind it. Set after isFloatingPanel.
        level = .screenSaver
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = true
        animationBehavior = .none
        collectionBehavior = [.canJoinAllSpaces, .canJoinAllApplications, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        contentView = canvas
    }

    /// AppKit would push a window at the very top of a screen down below the menu bar.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }

    func update(origin: CGPoint, fontSize: CGFloat, appearance: NSAppearance?, targets: [HintTarget], focusedID: UUID?, mode: Mode, query: String) {
        canvas.origin = origin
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
        // A soft green ring around the highlighted element itself (skipped for huge areas like a whole window).
        if let focused = targets.first(where: { $0.id == focusedID }), let frame = focused.elementFrame,
           frame.width * frame.height < bounds.width * bounds.height / 4 {
            let ring = CGRect(origin: convertFromGlobal(frame.origin), size: frame.size).insetBy(dx: -2, dy: -2)
            let path = NSBezierPath(roundedRect: ring, xRadius: 8, yRadius: 8)
            NSColor.systemGreen.withAlphaComponent(0.14).setFill()
            path.fill()
            NSColor.systemGreen.withAlphaComponent(0.95).setStroke()
            path.lineWidth = 2
            path.stroke()
        }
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
        for _ in 0..<4 {
            guard let other = placed.first(where: { $0.intersects(rect) }) else { break }
            // At the right edge there is no room to the right: step left instead.
            let right = other.maxX + 1
            let x = right + rect.width <= bounds.width ? right : other.minX - rect.width - 1
            rect = Geometry.badgeRect(anchor: CGPoint(x: x + rect.width / 2, y: rect.midY), size: rect.size, bounds: bounds.size)
        }
        placed.append(rect)

        // A fixed, light-gray badge (rather than yellow/black) reads clearly against both
        // light and dark app content without needing to track system appearance, and the
        // dark stroke keeps it visible even against near-white backgrounds.
        // A soft keycap: rounded corners, a faint top-to-bottom sheen and a small shadow.
        let radius = rect.height * 0.32
        let background = NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
        let base = isFocused ? NSColor.systemGreen : (isDark ? Self.lightBadge : Self.darkBadge)
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.4)
        shadow.shadowBlurRadius = 4
        shadow.shadowOffset = NSSize(width: 0, height: -1.5)
        shadow.set()
        base.setFill()
        background.fill()
        NSGraphicsContext.restoreGraphicsState()
        NSGradient(starting: NSColor.white.withAlphaComponent(isDark ? 0.45 : 0.18), ending: NSColor.white.withAlphaComponent(0))?.draw(in: background, angle: 90)
        (isDark ? NSColor.black : NSColor.white).withAlphaComponent(0.5).setStroke()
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


    /// Only what you have typed, in a pill at the bottom centre.
    private func drawHUD() {
        let text = query
        guard !text.isEmpty else { return }

        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: 16, weight: .medium),
            .foregroundColor: isDark ? NSColor.white : NSColor.black
        ]

        let size = text.size(withAttributes: attrs)
        let rect = NSRect(x: (bounds.width - size.width - 36) / 2, y: bounds.height - 84, width: size.width + 36, height: 38)
        let pill = NSBezierPath(roundedRect: rect, xRadius: rect.height / 2, yRadius: rect.height / 2)
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.35)
        shadow.shadowBlurRadius = 12
        shadow.shadowOffset = NSSize(width: 0, height: -3)
        shadow.set()
        (isDark ? NSColor(calibratedWhite: 0.12, alpha: 0.82) : NSColor(calibratedWhite: 0.97, alpha: 0.88)).setFill()
        pill.fill()
        NSGraphicsContext.restoreGraphicsState()
        (isDark ? NSColor.white : NSColor.black).withAlphaComponent(0.25).setStroke()
        pill.lineWidth = 1
        pill.stroke()

        text.draw(at: NSPoint(x: rect.minX + 18, y: rect.minY + (rect.height - size.height) / 2), withAttributes: attrs)
    }

    /// Top-left screen coordinates of this view's screen.
    var origin = CGPoint.zero

    private func convertFromGlobal(_ point: CGPoint) -> CGPoint {
        CGPoint(x: point.x - origin.x, y: point.y - origin.y)
    }
}
