import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif
import Testing
@testable import HackeyCore

@Test(arguments: [0, 1, 26, 27, 160, 676, 677])
func letterLabelsAreUniqueAndPrefixFree(count: Int) {
    let labels = Labels.letters(count: count)
    #expect(labels.count == count)
    #expect(Set(labels).count == count)
    #expect(Set(labels.map(\.count)).count <= 1)
}

@Test(arguments: [(-1, 0), (3, 3), (10, 10), (25, 10)])
func digitLabelsAreCappedAtTen(count: Int, expected: Int) {
    #expect(Set(Labels.digits(count: count)).count == expected)
}

@Test func secondaryScreenConversion() {
    // 1080-high primary; a 1440-high screen to the right, bottom edges aligned.
    let rect = Geometry.quartzRect(fromCocoa: CGRect(x: 1920, y: 0, width: 2560, height: 1440), primaryHeight: 1080)
    #expect(rect == CGRect(x: 1920, y: -360, width: 2560, height: 1440))
    #expect(rect.contains(CGPoint(x: 2000, y: -100)))
}

@Test func badgeStaysOnScreen() {
    let rect = Geometry.badgeRect(anchor: CGPoint(x: 100, y: 0), size: CGSize(width: 20, height: 14), bounds: CGSize(width: 100, height: 100))
    #expect(rect == CGRect(x: 80, y: 0, width: 20, height: 14))
}

@Test func nearbyDuplicatesCollapseAcrossBucketEdges() {
    let points = [CGPoint(x: 2.9, y: 5), CGPoint(x: 3.1, y: 5), CGPoint(x: 3.1, y: 5), CGPoint(x: 40, y: 5)]
    let kinds = ["AXButton", "AXButton", "AXLink", "AXButton"]
    #expect(Geometry.uniqueIndices(points: points, kinds: kinds) == [0, 2, 3])
}

@Test func readingOrder() {
    let points = [CGPoint(x: 50, y: 100), CGPoint(x: 90, y: 2), CGPoint(x: 10, y: 3)]
    #expect(Geometry.readingOrder(points) == [2, 1, 0])
}
