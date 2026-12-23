// Draws the app icon: a dark rounded square with a yellow hint badge. Usage: make-icon <out.iconset dir>
import AppKit

let out = URL(fileURLWithPath: CommandLine.arguments[1])
try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)

func render(_ size: Int) -> Data {
    let image = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
        let inset = rect.width * 0.08
        let body = NSBezierPath(roundedRect: rect.insetBy(dx: inset, dy: inset), xRadius: rect.width * 0.22, yRadius: rect.width * 0.22)
        NSGradient(colors: [NSColor(calibratedWhite: 0.20, alpha: 1), NSColor(calibratedWhite: 0.08, alpha: 1)])?.draw(in: body, angle: -90)
        let badge = NSRect(x: rect.width * 0.22, y: rect.height * 0.36, width: rect.width * 0.56, height: rect.height * 0.28)
        let path = NSBezierPath(roundedRect: badge, xRadius: rect.width * 0.07, yRadius: rect.width * 0.07)
        NSColor(calibratedRed: 1, green: 0.84, blue: 0.2, alpha: 1).setFill()
        path.fill()
        let text = "HK" as NSString
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: rect.width * 0.2, weight: .heavy), .foregroundColor: NSColor.black,
        ]
        let measured = text.size(withAttributes: attributes)
        text.draw(at: NSPoint(x: badge.midX - measured.width / 2, y: badge.midY - measured.height / 2), withAttributes: attributes)
        return true
    }
    let bitmap = NSBitmapImageRep(data: image.tiffRepresentation!)!
    return bitmap.representation(using: .png, properties: [:])!
}

for base in [16, 32, 128, 256, 512] {
    try! render(base).write(to: out.appendingPathComponent("icon_\(base)x\(base).png"))
    try! render(base * 2).write(to: out.appendingPathComponent("icon_\(base)x\(base)@2x.png"))
}
