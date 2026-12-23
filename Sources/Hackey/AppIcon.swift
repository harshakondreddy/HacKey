import AppKit

/// The HacKey icon: a hand typing on a keyboard, with "HK" on the K key.
/// Drawn in code so there are no image files; `template` gives the one-colour menu bar version.
enum AppIcon {
    static func image(size: CGFloat, template: Bool) -> NSImage {
        let image = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            template ? drawTemplate(in: rect) : drawColour(in: rect)
            return true
        }
        image.isTemplate = template
        return image
    }

    /// Key rectangles of a small three-row keyboard inside `body`; the second row's fourth key is the K.
    private static func keys(in body: NSRect) -> (all: [NSRect], k: NSRect) {
        let pad = body.width * 0.05
        let gap = body.width * 0.025
        let area = body.insetBy(dx: pad, dy: pad)
        let rowHeight = (area.height - 2 * gap) / 3
        var all: [NSRect] = []
        var k = NSRect.zero
        for row in 0..<3 {
            let y = area.maxY - rowHeight * CGFloat(row + 1) - gap * CGFloat(row)
            // The bottom row is one long space bar between two short keys.
            let columns: [CGFloat] = row == 2 ? [1.3, 4.2, 1.3] : [1, 1, 1, 1, 1, 1]
            let total = columns.reduce(0, +)
            let unit = (area.width - gap * CGFloat(columns.count - 1)) / total
            var x = area.minX
            for (index, span) in columns.enumerated() {
                let key = NSRect(x: x, y: y, width: unit * span, height: rowHeight)
                all.append(key)
                if row == 1, index == 3 { k = key }
                x += key.width + gap
            }
        }
        return (all, k)
    }

    private static func hand(size: CGFloat, color: NSColor) -> NSImage? {
        guard let symbol = NSImage(systemSymbolName: "hand.point.up.fill", accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: size, weight: .regular)) else { return nil }
        let tinted = NSImage(size: symbol.size, flipped: false) { rect in
            symbol.draw(in: rect)
            color.set()
            rect.fill(using: .sourceIn)
            return true
        }
        return tinted
    }

    private static func drawColour(in rect: NSRect) {
        let s = rect.width
        let background = NSBezierPath(roundedRect: rect.insetBy(dx: s * 0.06, dy: s * 0.06), xRadius: s * 0.22, yRadius: s * 0.22)
        NSGradient(colors: [NSColor(calibratedWhite: 0.22, alpha: 1), NSColor(calibratedWhite: 0.07, alpha: 1)])?.draw(in: background, angle: -90)

        let body = NSRect(x: s * 0.15, y: s * 0.46, width: s * 0.70, height: s * 0.34)
        NSColor(calibratedWhite: 0.36, alpha: 1).setFill()
        NSBezierPath(roundedRect: body, xRadius: s * 0.05, yRadius: s * 0.05).fill()
        let layout = keys(in: body)
        for key in layout.all where key != layout.k {
            NSColor(calibratedWhite: 0.62, alpha: 1).setFill()
            NSBezierPath(roundedRect: key, xRadius: s * 0.012, yRadius: s * 0.012).fill()
        }
        NSColor(calibratedRed: 1, green: 0.84, blue: 0.2, alpha: 1).setFill()
        NSBezierPath(roundedRect: layout.k, xRadius: s * 0.015, yRadius: s * 0.015).fill()
        if s >= 64 {
            let text = "HK" as NSString
            let attributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.systemFont(ofSize: layout.k.height * 0.62, weight: .heavy), .foregroundColor: NSColor.black,
            ]
            let measured = text.size(withAttributes: attributes)
            text.draw(at: NSPoint(x: layout.k.midX - measured.width / 2, y: layout.k.midY - measured.height / 2), withAttributes: attributes)
        }
        // The fingertip lands on the K key.
        if let hand = hand(size: s * 0.42, color: .white) {
            let origin = NSPoint(x: layout.k.midX - hand.size.width * 0.42, y: layout.k.midY - hand.size.height * 1.0)
            NSShadow.drawShadowed(blur: s * 0.02) { hand.draw(at: origin, from: .zero, operation: .sourceOver, fraction: 1) }
        }
    }

    private static func drawTemplate(in rect: NSRect) {
        let s = rect.width
        // Outline of the keyboard, a row of keys, and the hand pointing up into it. Little else survives at 20pt.
        let body = NSRect(x: s * 0.05, y: s * 0.50, width: s * 0.90, height: s * 0.42)
        NSColor.black.setStroke()
        let outline = NSBezierPath(roundedRect: body.insetBy(dx: s * 0.03, dy: s * 0.03), xRadius: s * 0.1, yRadius: s * 0.1)
        outline.lineWidth = max(1, s * 0.07)
        outline.stroke()
        NSColor.black.setFill()
        let keyWidth = s * 0.10
        for index in 0..<5 {
            let x = s * 0.18 + CGFloat(index) * s * 0.16
            NSBezierPath(roundedRect: NSRect(x: x, y: s * 0.64, width: keyWidth, height: s * 0.10), xRadius: 0.5, yRadius: 0.5).fill()
        }
        if let hand = hand(size: s * 0.70, color: .black) {
            // A clear halo keeps the hand from merging with the outline.
            NSGraphicsContext.current?.cgContext.setBlendMode(.clear)
            let at = NSPoint(x: s * 0.62 - hand.size.width / 2, y: -s * 0.02)
            hand.draw(at: NSPoint(x: at.x - s * 0.03, y: at.y), from: .zero, operation: .destinationOut, fraction: 1)
            NSGraphicsContext.current?.cgContext.setBlendMode(.normal)
            hand.draw(at: at, from: .zero, operation: .sourceOver, fraction: 1)
        }
    }

    /// For checking the menu bar icon by eye: the template drawn large on white.
    static func writePreview(to url: URL) throws {
        let large = image(size: 180, template: true)
        let sheet = NSImage(size: NSSize(width: 180, height: 180), flipped: false) { rect in
            NSColor.white.setFill(); rect.fill(); large.draw(in: rect); return true
        }
        if let tiff = sheet.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
            try png.write(to: url)
        }
    }

    /// Writes the sizes `iconutil` needs.
    static func writeIconset(to directory: URL) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        for base in [16, 32, 128, 256, 512] {
            for scale in [1, 2] {
                let pixels = base * scale
                guard let tiff = image(size: CGFloat(pixels), template: false).tiffRepresentation,
                      let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) else { continue }
                try png.write(to: directory.appendingPathComponent("icon_\(base)x\(base)\(scale == 2 ? "@2x" : "").png"))
            }
        }
    }
}

private extension NSShadow {
    static func drawShadowed(blur: CGFloat, _ draw: () -> Void) {
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowBlurRadius = blur
        shadow.shadowOffset = NSSize(width: 0, height: -blur / 2)
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.5)
        shadow.set()
        draw()
        NSGraphicsContext.restoreGraphicsState()
    }
}
