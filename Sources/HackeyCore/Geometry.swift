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
