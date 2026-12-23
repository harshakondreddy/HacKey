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
}
