import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif

/// Cocoa screen frames have a bottom-left origin; Accessibility and CGEvent use a
/// top-left origin on the primary display. Everything here is top-left ("Quartz").
public enum Geometry {
    public static func quartzRect(fromCocoa rect: CGRect, primaryHeight: CGFloat) -> CGRect {
        CGRect(x: rect.minX, y: primaryHeight - rect.maxY, width: rect.width, height: rect.height)
    }

    /// Where a badge of `size` is centred so that it hides as little of its element as possible.
    public static func badgeAnchor(element: CGRect, badge: CGSize) -> CGPoint {
        // A line of text (file name, menu item, list row): just left of where it starts.
        if element.width >= 80 && element.height <= 26 {
            return CGPoint(x: element.minX + 5 - badge.width / 2, y: element.midY)
        }
        // A large button, card or field: its top-left corner.
        if element.width >= 80 {
            return CGPoint(x: element.minX + 6, y: element.minY + min(element.height / 2, 14))
        }
        // A big enough button or icon: along its bottom edge, under the glyph. A small one: straddling that edge.
        let tall = element.height >= badge.height * 2 + 4
        return CGPoint(x: element.midX, y: tall ? element.maxY - badge.height / 2 : element.maxY)
    }

    /// Keeps a badge centred on `anchor` fully inside a view of `bounds` size.
    public static func badgeRect(anchor: CGPoint, size: CGSize, bounds: CGSize) -> CGRect {
        let x = min(max(anchor.x - size.width / 2, 0), max(bounds.width - size.width, 0))
        let y = min(max(anchor.y - size.height / 2, 0), max(bounds.height - size.height, 0))
        return CGRect(x: x, y: y, width: size.width, height: size.height)
    }

    /// Indices of `points` that are not within `tolerance` of an earlier point of
    /// the same kind.
    public static func uniqueIndices(points: [CGPoint], kinds: [String], tolerance: CGFloat = 3) -> [Int] {
        var kept: [Int] = []
        for index in points.indices {
            let duplicate = kept.contains {
                kinds[$0] == kinds[index]
                    && abs(points[$0].x - points[index].x) <= tolerance
                    && abs(points[$0].y - points[index].y) <= tolerance
            }
            if !duplicate { kept.append(index) }
        }
        return kept
    }

    /// Whether another app's window lies over `point`. `windows` run front to back.
    public static func isCovered(_ point: CGPoint, in windows: [(pid: Int32, frame: CGRect)], app: Int32) -> Bool {
        windows.first { $0.frame.contains(point) }.map { $0.pid != app } ?? false
    }

    /// Indices to keep after dropping an "AXGroup" that only repeats a same-named control at the same spot.
    public static func withoutGroupEchoes(points: [CGPoint], kinds: [String], titles: [String], tolerance: CGFloat = 3) -> [Int] {
        points.indices.filter { index in
            kinds[index] != "AXGroup" || !points.indices.contains { other in
                kinds[other] != "AXGroup" && titles[other] == titles[index]
                    && abs(points[other].x - points[index].x) <= tolerance
                    && abs(points[other].y - points[index].y) <= tolerance
            }
        }
    }

    /// Indices ordered top-to-bottom, then left-to-right, so labels are predictable.
    public static func readingOrder(_ points: [CGPoint], rowHeight: CGFloat = 12) -> [Int] {
        points.indices.sorted { lhs, rhs in
            let lhsRow = (points[lhs].y / rowHeight).rounded(.down)
            let rhsRow = (points[rhs].y / rowHeight).rounded(.down)
            return lhsRow != rhsRow ? lhsRow < rhsRow : points[lhs].x < points[rhs].x
        }
    }

    /// Indices to keep after dropping a covering row (or Finder column-view group) when a smaller target sits inside it.
    /// Finder list rows hold a name field that opens the file; labelling both gives two badges
    /// per file, and the row's centre lands in the Size column.
    public static func indicesWithoutCoveringRows(
        frames: [CGRect?], roles: [String], containers: Set<String> = ["AXRow", "AXGroup"], inner: Set<String>
    ) -> [Int] {
        frames.indices.filter { index in
            guard containers.contains(roles[index]), let rowFrame = frames[index] else { return true }
            return !frames.indices.contains { other in
                guard other != index, inner.contains(roles[other]), let frame = frames[other] else { return false }
                return rowFrame.contains(CGPoint(x: frame.midX, y: frame.midY))
            }
        }
    }

    /// Indices to keep after dropping a target that merely repeats the name of the row around it
    /// (System Settings sidebar: a "Siri" button inside the "Siri" row). Buttons with their own
    /// name, such as a row's "Details" button, are kept.
    public static func indicesWithoutEchoes(frames: [CGRect?], roles: [String], titles: [String]) -> [Int] {
        frames.indices.filter { index in
            let title = titles[index].lowercased()
            guard roles[index] != "AXRow", !title.isEmpty, let frame = frames[index] else { return true }
            let center = CGPoint(x: frame.midX, y: frame.midY)
            return !frames.indices.contains { row in
                guard roles[row] == "AXRow", let rowFrame = frames[row] else { return false }
                return rowFrame.contains(center) && titles[row].lowercased().hasPrefix(title)
            }
        }
    }
}
