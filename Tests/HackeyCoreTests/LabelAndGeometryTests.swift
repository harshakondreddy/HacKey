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

@Test func finderRowWithNameFieldKeepsOnlyTheField() {
    let row = CGRect(x: 484, y: 258, width: 716, height: 36)
    let name = CGRect(x: 548, y: 267, width: 117, height: 18)
    let sidebarRow = CGRect(x: 304, y: 644, width: 163, height: 40)
    let eject = CGRect(x: 433, y: 650, width: 14, height: 11)
    let kept = Geometry.indicesWithoutCoveringRows(
        frames: [row, name, sidebarRow, eject],
        roles: ["AXRow", "AXOpenableName", "AXRow", "AXButton"],
        inner: ["AXOpenableName"]
    )
    #expect(kept == [1, 2, 3])
}

@Test func buttonEchoingItsRowNameIsDropped() {
    let row = CGRect(x: 872, y: 486, width: 246, height: 40)
    let echo = CGRect(x: 886, y: 490, width: 56, height: 32)
    let details = CGRect(x: 1000, y: 490, width: 13, height: 13)
    let kept = Geometry.indicesWithoutEchoes(
        frames: [row, echo, details],
        roles: ["AXRow", "AXButton", "AXButton"],
        titles: ["Siri", "Siri", "Details for Siri"]
    )
    #expect(kept == [0, 2])
}

@Test(arguments: [
    ("Downloads", "dwnl", true), ("System Settings", "sysset", true), ("System Settings", "ss", true),
    ("Downloads", "zq", false), ("Show Tab Bar in Safari windows", "stic", false), ("Documents", "dcm", true), ("Downloads", "d", true), ("Documents", "x", false),
])
func fuzzyMatching(title: String, needle: String, matches: Bool) {
    #expect((Fuzzy.rank(title: title, needle: needle) != nil) == matches)
}

@Test func fuzzyPrefersCloserMatches() {
    let exact = Fuzzy.rank(title: "Save", needle: "save")!
    let word = Fuzzy.rank(title: "Quick Save", needle: "save")!
    let loose = Fuzzy.rank(title: "Sail every", needle: "save")!
    #expect(exact < word && word < loose)
}

@Test func finderColumnViewGroupAroundANameFieldIsDropped() {
    let group = CGRect(x: 527, y: 259, width: 190, height: 23)
    let name = CGRect(x: 547, y: 261, width: 117, height: 18)
    let icon = CGRect(x: 541, y: 310, width: 64, height: 64)
    let kept = Geometry.indicesWithoutCoveringRows(
        frames: [group, name, icon], roles: ["AXGroup", "AXOpenableName", "AXGroup"], inner: ["AXOpenableName"]
    )
    // The icon-view group has no name field inside it, so it stays.
    #expect(kept == [1, 2])
}

@Test func groupEchoingALinkIsDropped() {
    let points = [CGPoint(x: 10, y: 10), CGPoint(x: 10, y: 11), CGPoint(x: 80, y: 10)]
    let kinds = ["AXLink", "AXGroup", "AXGroup"]
    #expect(Geometry.withoutGroupEchoes(points: points, kinds: kinds, titles: ["Home", "Home", "Home"]) == [0, 2])
}

@Test func aPointUnderAnotherAppsWindowIsCovered() {
    let windows: [(pid: Int32, frame: CGRect)] = [
        (2, CGRect(x: 100, y: 0, width: 100, height: 100)),
        (1, CGRect(x: 0, y: 0, width: 150, height: 100)),
        (3, CGRect(x: 0, y: 0, width: 400, height: 400)),
    ]
    #expect(Geometry.isCovered(CGPoint(x: 120, y: 50), in: windows, app: 1))
    #expect(!Geometry.isCovered(CGPoint(x: 50, y: 50), in: windows, app: 1))
    // Outside every window of its own (and everything else): leave it.
    #expect(!Geometry.isCovered(CGPoint(x: 500, y: 500), in: windows, app: 1))
}

@Test func badgesStayOffTheContent() {
    let badge = CGSize(width: 22, height: 16)
    // A file name: the badge ends just inside its left edge.
    let row = Geometry.badgeAnchor(element: CGRect(x: 100, y: 0, width: 90, height: 18), badge: badge)
    #expect(row.x + badge.width / 2 == 105 && row.y == 9)
    // A calculator button: inside, below the digit.
    let button = Geometry.badgeAnchor(element: CGRect(x: 0, y: 0, width: 48, height: 48), badge: badge)
    #expect(button.x == 24 && button.y == 40)
    // A toolbar icon: half below it.
    #expect(Geometry.badgeAnchor(element: CGRect(x: 0, y: 0, width: 24, height: 20), badge: badge).y == 20)
}
