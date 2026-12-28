import AppKit
@preconcurrency import ApplicationServices
import CoreGraphics
import Dispatch
import Foundation
import HackeyCore

enum ScanIntensity {
    case fast
    case full
}

struct ClickScanResult {
    let targets: [HintTarget]
    let focusedFrame: CGRect?
}

/// Every method that reads or changes scanner state runs on `queue`, one at a time.
final class AXElementScanner: @unchecked Sendable {
    let queue = DispatchQueue(label: "hackey.scan", qos: .userInteractive)
    /// Screen frames in top-left coordinates. NSScreen is main-thread only, so it is read there.
    var quartzScreens: [CGRect] = []
    /// Nodes read by the last scan; printed by --dump-targets.
    var nodesRead = 0
    /// The newest scan asked for. Older ones still waiting in the queue are skipped, or a burst of
    /// shortcut presses would leave HacKey busy for a minute. Set from the main thread.
    private let wantedLock = NSLock()
    private var wanted = 0
    func want(_ scan: Int) { wantedLock.lock(); wanted = scan; wantedLock.unlock() }
    func isWanted(_ scan: Int) -> Bool { wantedLock.lock(); defer { wantedLock.unlock() }; return wanted == scan }
    /// Set for the scan that follows a right-click.
    var menuExpected = false
    private static let openMenuItem = "AXOpenMenuItem"
    private let countLock = NSLock()

    /// Running apps that may own a menu-bar icon, and the Dock. Read on the main thread with the screens.
    var systemPIDs: [pid_t] = []
    var dockPID: pid_t?
    /// Processes that had no menu-bar icons when last asked. shortcut: an app that adds an icon later is missed until it relaunches.
    private var noStatusIcons: Set<pid_t> = []

    /// Fills the cache above off the critical path, so the first real scan is as fast as later ones.
    func warmUp(frontmost app: NSRunningApplication) {
        _ = systemTargets(frontmost: app)
    }

    /// Chromium/Electron apps build their accessibility tree only after being asked, and take a moment.
    /// Asking as soon as the app comes forward means the first scan already finds everything.
    func prepare(_ app: NSRunningApplication) {
        noteChromium(app)
        guard let id = app.bundleIdentifier, chromiumBundles.contains(id) else { return }
        enableManualAccessibility(on: AXUIElementCreateApplication(app.processIdentifier), bundleID: id)
    }

    func isChromium(_ app: NSRunningApplication) -> Bool {
        noteChromium(app)
        return app.bundleIdentifier.map { chromiumBundles.contains($0) } ?? false
    }

    /// What only the main thread may read, handed to the scan queue.
    struct Screens: Sendable {
        let frames: [CGRect]
        let systemPIDs: [pid_t]
        let dockPID: pid_t?
    }

    @MainActor
    static func currentScreens() -> Screens {
        let apps = NSWorkspace.shared.runningApplications
        let systemPIDs = apps.filter { $0.activationPolicy != .prohibited || $0.bundleIdentifier == "com.apple.controlcenter" }
            .map(\.processIdentifier)
        let dockPID = apps.first { $0.bundleIdentifier == "com.apple.dock" }?.processIdentifier
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let frames = NSScreen.screens.map { Geometry.quartzRect(fromCocoa: $0.frame, primaryHeight: primaryHeight) }
        return Screens(frames: frames, systemPIDs: systemPIDs, dockPID: dockPID)
    }

    func apply(_ screens: Screens) {
        quartzScreens = screens.frames
        systemPIDs = screens.systemPIDs
        dockPID = screens.dockPID
        // Process ids are reused; forget the dead ones.
        noStatusIcons.formIntersection(screens.systemPIDs)
    }

    /// For the command-line dumps, which run on the main thread with nothing else scanning.
    @MainActor func refreshScreens() { apply(Self.currentScreens()) }

    /// Everything one traversal step needs, read in a single IPC round trip instead of ~12.
    typealias RawTarget = (AXUIElement, CGPoint, String, String, CGRect?)

    private struct Node {
        var role: String?
        var rect: CGRect?
        var title = ""
        var children: [AXUIElement] = []
    }

    private static let nodeKeys: [String] = [
        kAXRoleAttribute, kAXPositionAttribute, kAXSizeAttribute,
        kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute,
        kAXChildrenAttribute, "AXVisibleChildren", "AXContents", "AXRows", "AXSelectedChildren", "AXTabs",
    ]
    /// Long lists expose thousands of rows; their visible rows are all that can be clicked.
    private let virtualizedRoles: Set<String> = ["AXTable", "AXOutline", "AXList", "AXBrowser"]

    private func readNode(_ element: AXUIElement) -> Node? {
        var raw: CFArray?
        guard AXUIElementCopyMultipleAttributeValues(element, Self.nodeKeys as CFArray, [], &raw) == .success,
              let values = raw as? [AnyObject], values.count == Self.nodeKeys.count else {
            return nil
        }
        func axValue(_ index: Int) -> AXValue? {
            let value = values[index]
            return CFGetTypeID(value) == AXValueGetTypeID() ? (value as! AXValue) : nil
        }
        var node = Node()
        node.role = normalizeRole(values[0] as? String)
        var origin = CGPoint.zero, size = CGSize.zero
        if let position = axValue(1), let dimensions = axValue(2),
           AXValueGetType(position) == .cgPoint, AXValueGetValue(position, .cgPoint, &origin),
           AXValueGetType(dimensions) == .cgSize, AXValueGetValue(dimensions, .cgSize, &size) {
            node.rect = CGRect(origin: origin, size: size)
        }
        node.title = [3, 4, 5].lazy.compactMap { values[$0] as? String }.first { !$0.isEmpty } ?? ""

        func elements(_ index: Int) -> [AXUIElement] { values[index] as? [AXUIElement] ?? [] }
        let visible = elements(7)
        if let role = node.role, virtualizedRoles.contains(role), !visible.isEmpty {
            node.children = visible
        } else {
            var seen = Set<CFHashCode>()
            node.children = (6..<values.count).flatMap(elements).filter { seen.insert(CFHash($0)).inserted }
        }
        return node
    }

    private let childAttributeKeys: [String] = [
        kAXChildrenAttribute as String,
        "AXVisibleChildren",
        "AXContents",
        "AXRows",
        "AXSelectedChildren",
        "AXTabs"
    ]

    /// Roles that are pure containers and never actionable themselves. Skipping the
    /// AXUIElementCopyActionNames IPC call entirely for these (instead of calling it
    /// unconditionally on every node) is one of the biggest wins for scan speed on
    /// deep trees like Finder's list view with hundreds of rows.
    private let containerRolesToSkip: Set<String> = [
        "AXMenuBarItem",
        "AXWindow",
        "AXApplication",
        "AXScrollArea",
        "AXWebArea",
        "AXGroup",
        "AXUnknown"
    ]

    /// Roles that are clickable even when the app under-reports AXPress. AXRow and
    /// AXDisclosureTriangle matter most: Finder, Mail and Xcode lists are built from them.
    /// AXCell is excluded: it sits on top of its row and would stack a second badge.
    private let clickableByRole: Set<String> = [
        "AXButton", "AXLink", "AXCheckBox", "AXRadioButton", "AXPopUpButton", "AXComboBox",
        "AXMenuItem", "AXTab", "AXRow", "AXDisclosureTriangle",
        "AXTextField", "AXMenuButton", "AXSlider", "AXIncrementor", "AXColorWell", "AXSegmentedControl",
    ]

    private let searchPredicatePreferredBundles: Set<String> = [
        "com.microsoft.teams2",
        "com.microsoft.edgemac",
        "com.google.Chrome",
        "com.brave.Browser",
        "company.thebrowser.Browser",
        "com.operasoftware.Opera",
        "com.github.wez.wezterm",
        "com.tinyspeck.slackmacgap",
        "com.spotify.client",
        "com.microsoft.VSCode"
    ]

    /// Re-reads an element's CURRENT on-screen position directly from the live
    /// AXUIElement (fresh AXPosition/AXSize), instead of trusting the point captured
    /// at scan time. Coordinate-based clicks (used whenever kAXPressAction isn't
    /// supported, e.g. many web AXRow/AXCell targets) MUST use this right before
    /// clicking - anything can shift a page's layout between when the overlay was
    /// scanned and when the user actually presses Enter/a label (scrolling, lazy
    /// content loading, a hover/expand animation, even just typing a longer search
    /// query while looking at the results) and a stale point silently clicks
    /// whatever now happens to sit at that old pixel instead of the intended element.
    /// Runs the element's own action when it has one. That cannot land on a neighbour the way a
    /// click at the element's centre can (overlapping views, wrapped links, stale layout).
    func perform(_ action: String, on element: AXUIElement) -> Bool {
        guard copyActionNames(element).contains(action) else { return false }
        let result = AXUIElementPerformAction(element, action as CFString)
        // A timeout means the app got the request and is busy (opening a menu or dialog): clicking too would undo it.
        return result == .success || result == .cannotComplete
    }

    func currentPoint(for element: AXUIElement) -> CGPoint? {
        centerPoint(of: element)
    }

    func scanClickableTargetsResult(maxCount: Int, intensity: ScanIntensity = .fast) -> ClickScanResult {
        guard let app = NSWorkspace.shared.frontmostApplication else {
            return ClickScanResult(targets: [], focusedFrame: nil)
        }
        return scanClickableTargetsResult(for: app, maxCount: maxCount, intensity: intensity)
    }

    func scanClickableTargets(for app: NSRunningApplication, maxCount: Int, intensity: ScanIntensity = .fast) -> [HintTarget] {
        return scanClickableTargetsResult(for: app, maxCount: maxCount, intensity: intensity).targets
    }

    func scanClickableTargetsResult(for app: NSRunningApplication, maxCount: Int, intensity: ScanIntensity = .fast) -> ClickScanResult {
        noteChromium(app)
        let bundleID = app.bundleIdentifier ?? ""
        let preferSearchPredicate = shouldUseSearchPredicateFallback(bundleID: bundleID)
        let includeDiscoveredAttributes = intensity == .full
        // Modern Electron/Chromium apps (Teams, Slack, VS Code) often nest their real
        // content many AXGroup layers deep before reaching the AXWebArea (or the actual
        // AXButton/AXRow elements) that we care about. A too-shallow depth limit meant
        // the search-predicate fallback below never even got a chance to fire because we
        // gave up walking the tree before reaching it. The 700ms deadline + hardLimit
        // still bound worst-case latency, so it's safe to go deeper.
        let maxDepth = intensity == .full ? 14 : 12
        let hardLimit = intensity == .full ? maxCount * 10 : maxCount * 4
        // Hard wall-clock budget so scan latency stays consistent regardless of how many
        // off-screen rows a big list (e.g. Applications folder) happens to expose via AX.
        // Kept generous enough that real window content isn't cut off before it's reached.
        let deadline = DispatchTime.now() + .milliseconds(intensity == .full ? 1500 : 700)

        let appElement = AXUIElementCreateApplication(app.processIdentifier)
        let open = popupMenuItems(of: app.processIdentifier, element: appElement)
        if !open.isEmpty {
            let items = open.map { ($0.0, $0.1, $0.2, "AXMenuItem", $0.4) }
            return ClickScanResult(targets: label(items), focusedFrame: nil)
        }
        enableManualAccessibility(on: appElement, bundleID: bundleID)
        let windows = copyArrayAttribute(appElement, key: kAXWindowsAttribute as String)
        let realWindows = windows.filter { !isDesktopLikeWindow($0) }

        var roots: [AXUIElement] = []
        var focusedFrame: CGRect?
        if let focusedWindow = copyElementAttribute(appElement, key: kAXFocusedWindowAttribute as String),
           !isDesktopLikeWindow(focusedWindow) {
            roots.append(focusedWindow)
            focusedFrame = frame(of: focusedWindow)
        }

        if let mainWindow = copyElementAttribute(appElement, key: kAXMainWindowAttribute as String),
           !isDesktopLikeWindow(mainWindow),
           !roots.contains(where: { CFEqual($0, mainWindow) }) {
            roots.append(mainWindow)
            if focusedFrame == nil {
                focusedFrame = frame(of: mainWindow)
            }
        }

        if roots.isEmpty {
            roots = realWindows
        }

        if focusedFrame == nil {
            focusedFrame = realWindows.compactMap { frame(of: $0) }.max(by: { lhs, rhs in
                (lhs.width * lhs.height) < (rhs.width * rhs.height)
            })
        }

        if focusedFrame == nil {
            focusedFrame = cgWindowFrame(for: app.processIdentifier)
        }

        // No window (a Dock-only or window-less app): the menu bar and Dock are still reachable.
        guard focusedFrame != nil else {
            return ClickScanResult(targets: label(systemTargets(frontmost: app)), focusedFrame: nil)
        }

        var rawTargets: [(AXUIElement, CGPoint, String, String, CGRect?)] = []
        // Expand a little beyond the visible window bounds so edge-anchored controls
        // (e.g. scrollbars, resize handles) aren't pruned, while still skipping the vast
        // majority of off-screen rows in huge scrollable lists.
        let clipFrame = focusedFrame?.insetBy(dx: -40, dy: -40)

        for root in roots {
            scanChildren(
                root,
                parentRole: nil,
                depth: 0,
                maxDepth: maxDepth,
                rawTargets: &rawTargets,
                hardLimit: hardLimit,
                preferSearchPredicate: preferSearchPredicate,
                includeDiscoveredAttributes: includeDiscoveredAttributes,
                clipFrame: clipFrame,
                deadline: deadline
            )
            if rawTargets.count >= hardLimit {
                break
            }
        }

        let deduped = dedupe(rawTargets)
        let kept = Geometry.indicesWithoutCoveringRows(
            frames: deduped.map { $0.4 }, roles: deduped.map { $0.3 }, inner: [Item.openableName]
        )
        let afterRows = kept.map { deduped[$0] }
        let withoutRows = Geometry.indicesWithoutEchoes(
            frames: afterRows.map { $0.4 }, roles: afterRows.map { $0.3 }, titles: afterRows.map { $0.2 }
        ).map { afterRows[$0] }
        let menus = withoutRows.filter { $0.3 == Self.openMenuItem }
        let filtered = filterByFocusedWindowIfAvailable(withoutRows.filter { $0.3 != Self.openMenuItem }, focusedFrame: focusedFrame)
        let qualityFiltered = filterLowValueContainerTargets(filtered)
        let frameFiltered = filterByElementFrameQuality(qualityFiltered, focusedFrame: focusedFrame)
        // Keep the highest-priority targets, then label them in reading order.
        // Something above the top edge (a full-screen app's hidden toolbar) or scrolled off every screen cannot be seen.
        let screens = quartzScreens
        let visibleOnly = (menus + frameFiltered).filter { target in screens.isEmpty || screens.contains { $0.contains(target.1) } }
        // A floating window of another app can sit on the front window; a label there would click that window instead.
        let above = coveringWindows(onScreenWindows(), app: app.processIdentifier)
        let uncovered = visibleOnly.filter {
            $0.3 == Self.openMenuItem || !Geometry.isCovered($0.1, in: above, app: app.processIdentifier)
        }
        let prioritized = Array(uncovered.prefix(max(maxCount, 0)))
        var everything = prioritized + systemTargets(frontmost: app)
        // An open menu (a right-click menu, or one from the menu bar) takes the keyboard: label only its items,
        // not the page behind it, and skip the separator lines.
        // Web pages often use menu-item roles for ordinary navigation, so those only count right after a right-click.
        let menuItems = everything.filter {
            ($0.3 == Self.openMenuItem || (menuExpected && $0.3 == "AXMenuItem")) && !($0.2.isEmpty && ($0.4?.height ?? 0) < 14)
        }
        if !menuItems.isEmpty { everything = menuItems }
        everything = everything.map { ($0.0, $0.1, $0.2, $0.3 == Self.openMenuItem ? "AXMenuItem" : $0.3, $0.4) }
        let mappedTargets = label(everything)
        return ClickScanResult(targets: mappedTargets, focusedFrame: focusedFrame)
    }

    /// Reading order, then letters. Shared by window targets and system targets.
    private func label(_ list: [RawTarget]) -> [HintTarget] {
        let single = Geometry.withoutGroupEchoes(points: list.map { $0.1 }, kinds: list.map { $0.3 }, titles: list.map { $0.2 }).map { list[$0] }
        let unique = Geometry.uniqueIndices(points: single.map { $0.1 }, kinds: single.map { $0.3 }).map { single[$0] }
        let ordered = Geometry.readingOrder(unique.map { $0.1 }).map { unique[$0] }
        return zip(ordered, Labels.letters(count: ordered.count)).map { item, label in
            HintTarget(axElement: item.0, point: item.1, title: item.2, role: item.3, label: label, elementFrame: item.4)
        }
    }

    /// Menu bar, menu-bar status icons (Wi-Fi, battery, clock, other apps' icons) and Dock icons.
    /// Shortcat only reaches the frontmost app's windows and menus; these make the whole screen usable.
    private func systemTargets(frontmost app: NSRunningApplication) -> [RawTarget] {
        let screens = quartzScreens
        func onScreen(_ target: RawTarget) -> Bool {
            screens.contains { $0.contains(target.1) }
        }
        func items(in container: AXUIElement?, role: String) -> [RawTarget] {
            guard let container, let node = readNode(container) else { return [] }
            return node.children.compactMap { child in
                guard let item = readNode(child), let rect = item.rect, rect.width > 4, rect.height > 4 else { return nil }
                return (child, CGPoint(x: rect.midX, y: rect.midY), item.title, role, rect)
            }
        }

        var found = items(in: copyElementAttribute(AXUIElementCreateApplication(app.processIdentifier), key: kAXMenuBarAttribute as String), role: "AXMenuBarItem")

        // Status icons live in each owning app's extras menu bar; asking every app at once keeps it quick.
        // Most processes never have a menu-bar icon; after the first look, skip them.
        let pids = systemPIDs.filter { !noStatusIcons.contains($0) }
        let slots = UnsafeMutablePointer<[RawTarget]>.allocate(capacity: pids.count)
        slots.initialize(repeating: [], count: pids.count)
        nonisolated(unsafe) let output = slots
        let none = UnsafeMutablePointer<Bool>.allocate(capacity: pids.count)
        none.initialize(repeating: false, count: pids.count)
        nonisolated(unsafe) let lacks = none
        DispatchQueue.concurrentPerform(iterations: pids.count) { index in
            let element = AXUIElementCreateApplication(pids[index])
            var raw: CFTypeRef?
            let result = AXUIElementCopyAttributeValue(element, "AXExtrasMenuBar" as CFString, &raw)
            // A busy app times out; only a definite answer is remembered.
            lacks[index] = result == .noValue || result == .attributeUnsupported
            guard result == .success, let value = raw, CFGetTypeID(value) == AXUIElementGetTypeID() else { return }
            output[index] = items(in: (value as! AXUIElement), role: "AXMenuBarItem")
        }
        for index in 0..<pids.count {
            found += slots[index]
            if none[index] { noStatusIcons.insert(pids[index]) }
        }
        none.deallocate()
        slots.deinitialize(count: pids.count)
        slots.deallocate()

        // A menu that is open (from the menu bar or a status icon) lists its items under its bar item.
        for bar in found where bar.3 == "AXMenuBarItem" { found += openMenuItems(under: bar.0, depth: 0) }

        if let dock = dockPID {
            let list = copyArrayAttribute(AXUIElementCreateApplication(dock), key: kAXChildrenAttribute as String).first
            found += items(in: list, role: "AXDockItem")
        }
        // An auto-hidden Dock reports positions off screen; skip those. A hidden menu bar (full screen) does not,
        // so its items count only while the menu bar's own window is showing.
        let bars = onScreenWindows().filter { $0.layer == Int(CGWindowLevelForKey(.mainMenuWindow)) }.map(\.frame)
        return found.filter { target in
            onScreen(target) && (target.3 != "AXMenuBarItem" || bars.contains { $0.contains(target.1) })
        }
    }

    /// Items of the menu hanging off `owner`, but only when it is open: a closed menu has no visible children.
    private func openMenuItems(under owner: AXUIElement, depth: Int) -> [RawTarget] {
        var result: [RawTarget] = []
        for menu in copyArrayAttribute(owner, key: kAXChildrenAttribute as String) {
            let visible = copyArrayAttribute(menu, key: "AXVisibleChildren")
            guard !visible.isEmpty else { continue }
            for entry in visible {
                guard let node = readNode(entry), node.role == "AXMenuItem", let rect = node.rect, rect.width > 4, rect.height > 4 else { continue }
                result.append((entry, CGPoint(x: rect.midX, y: rect.midY), node.title, Self.openMenuItem, rect))
                if depth < 3 { result += openMenuItems(under: entry, depth: depth + 1) } // an open submenu
            }
        }
        return result
    }

    func diagnosticsSummary(maxCount: Int) -> String {
        guard let app = NSWorkspace.shared.frontmostApplication else {
            return "Clickable targets: 0\nTop roles: none"
        }
        return diagnosticsSummary(for: app, maxCount: maxCount)
    }

    func diagnosticsSummary(for app: NSRunningApplication, maxCount: Int) -> String {
        let targets = scanClickableTargets(for: app, maxCount: maxCount, intensity: .full)
        let roleHistogram = Dictionary(grouping: targets, by: { $0.role }).mapValues { $0.count }
        let topRoles = roleHistogram
            .sorted { $0.value > $1.value }
            .prefix(8)
            .map { "\($0.key): \($0.value)" }
            .joined(separator: ", ")
        let roleSummary = topRoles.isEmpty ? "none" : topRoles

        return "Clickable targets: \(targets.count)\nTop roles: \(roleSummary)"
    }

    func scanScrollAreas() -> [HintTarget] {
        guard let app = NSWorkspace.shared.frontmostApplication else {
            return []
        }

        noteChromium(app)
        let appElement = AXUIElementCreateApplication(app.processIdentifier)
        enableManualAccessibility(on: appElement, bundleID: app.bundleIdentifier ?? "")
        let focused = copyElementAttribute(appElement, key: kAXFocusedWindowAttribute as String)
            ?? copyElementAttribute(appElement, key: kAXMainWindowAttribute as String)
        let windows = focused.map { [$0] } ?? copyArrayAttribute(appElement, key: kAXWindowsAttribute as String)
        var areas: [(AXUIElement, CGPoint, String, String, CGRect?)] = []

        for window in windows {
            scanScrollable(window, depth: 0, maxDepth: 12, out: &areas, hardLimit: 30, clip: readNode(window)?.rect)
        }

        // A web view reports the same rect as its scroll area; keep one. Biggest first so 0 is the main content.
        areas.sort { ($0.4.map { $0.width * $0.height } ?? 0) > ($1.4.map { $0.width * $0.height } ?? 0) }
        var kept: [(AXUIElement, CGPoint, String, String, CGRect?)] = []
        for a in areas {
            // Same pane reported twice (scroll area + its list/web view): drop the smaller echo.
            let echo = a.4.map { r in kept.contains { k in
                guard let kr = k.4 else { return false }
                let i = r.intersection(kr)
                return !i.isNull && i.width * i.height >= 0.85 * r.width * r.height && r.width * r.height >= 0.6 * kr.width * kr.height
            } } ?? false
            if !echo { kept.append(a) }
        }
        areas = kept
        // Apps with no scroll area in their tree (some Electron/terminal windows): scroll the window itself.
        if areas.isEmpty, let window = windows.first, let rect = readNode(window)?.rect, rect.width > 10, rect.height > 10 {
            areas.append((window, CGPoint(x: rect.midX, y: rect.midY), "AXWindow", "AXWindow", rect))
        }
        // Only ten areas are addressable with a single digit key.
        let deduped = Array(dedupe(areas).prefix(10))
        let labels = Labels.digits(count: deduped.count)
        return zip(deduped, labels).map { item, label in
            HintTarget(axElement: item.0, point: item.1, title: item.2, role: item.3, label: label, elementFrame: item.4)
        }
    }

    private func scanChildren(
        _ element: AXUIElement,
        parentRole: String?,
        depth: Int,
        maxDepth: Int,
        rawTargets: inout [(AXUIElement, CGPoint, String, String, CGRect?)],
        hardLimit: Int,
        preferSearchPredicate: Bool,
        includeDiscoveredAttributes: Bool,
        clipFrame: CGRect?,
        deadline: DispatchTime
    ) {
        if rawTargets.count >= hardLimit || depth > maxDepth || DispatchTime.now() >= deadline {
            return
        }
        guard let node = readNode(element) else { return }
        let role = node.role
        // Scrollbar parts (page buttons, thumb) are not useful targets.
        if role == "AXScrollBar" { return }
        // Frames of 10pt or less are decoration; this is the same cut-off `frame(of:)` used.
        let elementFrame = node.rect.flatMap { $0.width > 10 && $0.height > 10 ? $0 : nil }

        // A context menu may reach past its window, so nothing inside one is clipped to the window.
        let clipFrame = role == "AXMenu" ? nil : clipFrame
        // Prune whole subtrees outside the window before paying to walk into them.
        if let clipFrame, let elementFrame, !clipFrame.intersects(elementFrame) {
            return
        }
        countLock.lock(); nodesRead += 1; countLock.unlock()

        // Rows scrolled out of their scroll area are still inside the window; clip to the area.
        var childClip = clipFrame
        if role == "AXScrollArea", let elementFrame {
            childClip = clipFrame.map { $0.intersection(elementFrame.insetBy(dx: -1, dy: -1)) } ?? elementFrame
        }

        let isContainer = role.map { containerRolesToSkip.contains($0) } ?? false
        // Roles in `clickableByRole` are targets whatever their actions say, so skip that IPC call.
        let knownClickable = role.map { clickableByRole.contains($0) } == true && role != "AXTextField"
        let actions = isContainer || knownClickable ? [] : copyActionNames(element)

        // Finder icon-view items are plain AXGroups inside an AXList with no action.
        let isIconGridEntry = role == "AXGroup" && parentRole == "AXList"

        if isActionable(role: role, actions: actions) || isIconGridEntry,
           let rect = node.rect, rect.width > 4, rect.height > 4,
           clipFrame?.contains(CGPoint(x: rect.midX, y: rect.midY)) ?? true {
            let title = node.title.isEmpty ? extractTitle(for: element) : node.title
            let reported = role == "AXTextField" && actions.contains("AXOpen") ? Item.openableName : role ?? ""
            let inMenu = reported == "AXMenuItem" && parentRole == "AXMenu"
            rawTargets.append((element, CGPoint(x: rect.midX, y: rect.midY), title, inMenu ? Self.openMenuItem : reported, elementFrame))
        }

        if preferSearchPredicate && role == "AXWebArea" {
            for child in copySearchPredicateDescendants(of: element) {
                if rawTargets.count >= hardLimit { return }
                guard let childNode = readNode(child),
                      let childRect = childNode.rect, childRect.width > 4, childRect.height > 4 else { continue }
                let childActions = childNode.role.map({ clickableByRole.contains($0) }) == true ? [] : copyActionNames(child)
                guard isActionable(role: childNode.role, actions: childActions) else { continue }
                let title = childNode.title.isEmpty ? extractTitle(for: child) : childNode.title
                let frame = childRect.width > 10 && childRect.height > 10 ? childRect : nil
                rawTargets.append((child, CGPoint(x: childRect.midX, y: childRect.midY), title, childNode.role ?? "", frame))
            }
        }

        // Upper levels fan out: Accessibility calls are latency-bound, so overlapping them
        // across the big subtrees (sidebar, list, toolbar) is much faster than walking in turn.
        let children = node.children
        if depth <= 4, children.count > 1 {
            let slots = UnsafeMutablePointer<[RawTarget]>.allocate(capacity: children.count)
            slots.initialize(repeating: [], count: children.count)
            nonisolated(unsafe) let output = slots
            let remaining = hardLimit - rawTargets.count
            DispatchQueue.concurrentPerform(iterations: children.count) { index in
                var local: [RawTarget] = []
                scanChildren(
                    children[index], parentRole: role, depth: depth + 1, maxDepth: maxDepth,
                    rawTargets: &local, hardLimit: remaining,
                    preferSearchPredicate: preferSearchPredicate,
                    includeDiscoveredAttributes: includeDiscoveredAttributes,
                    clipFrame: childClip, deadline: deadline
                )
                output[index] = local
            }
            for index in 0..<children.count where rawTargets.count < hardLimit {
                rawTargets.append(contentsOf: slots[index].prefix(hardLimit - rawTargets.count))
            }
            slots.deinitialize(count: children.count)
            slots.deallocate()
            return
        }

        for child in children {
            scanChildren(
                child,
                parentRole: role,
                depth: depth + 1,
                maxDepth: maxDepth,
                rawTargets: &rawTargets,
                hardLimit: hardLimit,
                preferSearchPredicate: preferSearchPredicate,
                includeDiscoveredAttributes: includeDiscoveredAttributes,
                clipFrame: childClip,
                deadline: deadline
            )
            if rawTargets.count >= hardLimit || DispatchTime.now() >= deadline {
                return
            }
        }
    }

    private func scanScrollable(
        _ element: AXUIElement,
        depth: Int,
        maxDepth: Int,
        out: inout [(AXUIElement, CGPoint, String, String, CGRect?)],
        hardLimit: Int,
        clip: CGRect?,
        deadline: DispatchTime = .now() + .milliseconds(700)
    ) {
        if out.count >= hardLimit || depth > maxDepth || DispatchTime.now() >= deadline { return }
        guard let node = readNode(element) else { return }
        let role = node.role ?? ""
        var childClip = clip
        if isScrollable(role: role), let full = node.rect {
            // A list taller than its scroll area reports its whole content; only the visible part can be scrolled with the pointer.
            let rect = clip.map { full.intersection($0) } ?? full
            if !rect.isNull, rect.width > 4, rect.height > 4 {
                out.append((element, CGPoint(x: rect.midX, y: rect.midY), role, role, rect.width > 10 && rect.height > 10 ? rect : nil))
                childClip = rect
            }
        }
        for child in node.children {
            scanScrollable(child, depth: depth + 1, maxDepth: maxDepth, out: &out, hardLimit: hardLimit, clip: childClip, deadline: deadline)
            if out.count >= hardLimit { return }
        }
    }

    private func isActionable(role: String?, actions: [String]) -> Bool {
        guard let role = normalizeRole(role) else {
            return false
        }

        // Some apps (WhatsApp) give their titles a press action that does nothing.
        if role == "AXHeading" { return false }

        if containerRolesToSkip.contains(role) {
            return false
        }

        let ignoredActions: Set<String> = [
            "AXShowMenu",
            "AXScrollToVisible",
            "AXShowDefaultUI",
            "AXShowAlternateUI",
            "AXRaise",
            "AXCancel",
            "AXDelete",
            "AXSetValue"
        ]
        let actionSet = Set(actions).subtracting(ignoredActions)

        if actionSet.contains(kAXPressAction as String)
            || actionSet.contains("AXConfirm")
            || actionSet.contains("AXPick") {
            return true
        }

        // Lightweight fallback for apps that under-report AXPress on otherwise clickable controls.
        // AXRow/AXDisclosureTriangle matter a lot here: Finder's file list *and* sidebar,
        // Mail's message list, Xcode's navigator, System Settings groups, etc. are all built from
        // AXRow items that frequently don't advertise kAXPressAction even though clicking them
        // absolutely works. Without this, entire list-based UIs can silently produce zero targets.
        // (AXCell is deliberately excluded: it's usually a child of AXRow at ~the same point and
        // would just produce a visually duplicate badge stacked on top of the row's badge.)
        return clickableByRole.contains(role)
    }

    private func isScrollable(role: String) -> Bool {
        return role == kAXScrollAreaRole as String
            || role == "AXWebArea"
            || role == kAXListRole as String
            || role == kAXTableRole as String
            || role == kAXOutlineRole as String
            || role == kAXTextAreaRole as String
    }

    private func centerPoint(of element: AXUIElement) -> CGPoint? {
        guard let positionValue = copyAXValueAttribute(element, key: kAXPositionAttribute as String),
              let sizeValue = copyAXValueAttribute(element, key: kAXSizeAttribute as String) else {
            return nil
        }

        var point = CGPoint.zero
        var size = CGSize.zero
        guard AXValueGetType(positionValue) == .cgPoint,
              AXValueGetValue(positionValue, .cgPoint, &point),
              AXValueGetType(sizeValue) == .cgSize,
              AXValueGetValue(sizeValue, .cgSize, &size),
              size.width > 4,
              size.height > 4 else {
            return nil
        }

        return CGPoint(x: point.x + (size.width / 2), y: point.y + (size.height / 2))
    }

    private func dedupe(_ list: [(AXUIElement, CGPoint, String, String, CGRect?)]) -> [(AXUIElement, CGPoint, String, String, CGRect?)] {
        Geometry.uniqueIndices(points: list.map { $0.1 }, kinds: list.map { $0.3 }).map { list[$0] }
    }

    private func filterByFocusedWindowIfAvailable(
        _ targets: [(AXUIElement, CGPoint, String, String, CGRect?)],
        focusedFrame: CGRect?
    ) -> [(AXUIElement, CGPoint, String, String, CGRect?)] {
        guard let focusedFrame else {
            return []
        }

        let expanded = focusedFrame.insetBy(dx: -24, dy: -24)
        let inside = targets.filter { expanded.contains($0.1) }
        return inside.isEmpty ? targets : inside
    }

    private func filterLowValueContainerTargets(
        _ targets: [(AXUIElement, CGPoint, String, String, CGRect?)]
    ) -> [(AXUIElement, CGPoint, String, String, CGRect?)] {
        // "AXGroup" is normally skipped here since it's almost always a pure layout
        // wrapper - EXCEPT any AXGroup that made it this far can only have gotten into
        // the target list via the isIconGridEntry check in scanChildren (icon-view
        // items like Finder's Applications/Desktop icons, exposed as a titled AXGroup
        // whose parent is an AXList). Filtering those back out here would silently
        // re-break the exact icon-grid coverage that check exists to fix.
        let rolesToSkip = containerRolesToSkip.subtracting(["AXGroup"])
        return targets.filter { item in
            let role = normalizeRole(item.3) ?? item.3
            return !rolesToSkip.contains(role)
        }
    }

    private func filterByElementFrameQuality(
        _ targets: [(AXUIElement, CGPoint, String, String, CGRect?)],
        focusedFrame: CGRect?
    ) -> [(AXUIElement, CGPoint, String, String, CGRect?)] {
        guard let focusedFrame else {
            return targets
        }

        let maxArea = focusedFrame.width * focusedFrame.height * 0.65
        let filtered = targets.filter { item in
            // Reuse the frame captured during traversal instead of paying for another
            // AX IPC round trip here.
            guard let frame = item.4 ?? frame(of: item.0) else {
                return true
            }
            let area = frame.width * frame.height
            if area > maxArea {
                return false
            }
            if frame.width < 6 || frame.height < 6 {
                return false
            }
            return frame.intersects(focusedFrame.insetBy(dx: -20, dy: -20))
        }

        // Same defensive fallback as the other focused-frame filters: a mismatched or
        // stale focusedFrame (e.g. from the CGWindowList fallback picking a different
        // window than the one actually traversed) must never wipe out every real target
        // we already found.
        return filtered.isEmpty ? targets : filtered
    }

    private func normalizeRole(_ role: String?) -> String? {
        role?.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Finder (and some other apps) expose a hidden full-screen "Desktop" AXWindow
    /// alongside real user-facing windows. Picking it up as the focused/root window
    /// causes labels to scatter across desktop-icon coordinates instead of the
    /// actual visible window. Filter those out using title and full-screen-size heuristics.
    private func isDesktopLikeWindow(_ element: AXUIElement) -> Bool {
        let title = copyStringAttribute(element, key: kAXTitleAttribute as String)?.lowercased() ?? ""
        let subrole = copyStringAttribute(element, key: kAXSubroleAttribute as String) ?? ""

        if subrole == "AXSystemDialog" { return true }
        // A real window (a Finder window on the Desktop folder, a full-screen video) is never the desktop.
        if subrole == "AXStandardWindow" || subrole == "AXDialog" { return false }
        if title == "desktop" { return true }

        guard let elementFrame = frame(of: element) else {
            return false
        }

        let coveredByAnyScreen = quartzScreens.contains { screenFrame in
            let screenArea = screenFrame.width * screenFrame.height
            guard screenArea > 0 else { return false }
            let overlap = screenFrame.intersection(elementFrame)
            let overlapArea = overlap.width * overlap.height
            return overlapArea >= screenArea * 0.95
        }

        // A window that exactly blankets an entire screen and has no title is almost
        // certainly a desktop/background element rather than a real focusable window.
        return coveredByAnyScreen && title.isEmpty
    }

    private func frame(of element: AXUIElement) -> CGRect? {
        guard let positionValue = copyAXValueAttribute(element, key: kAXPositionAttribute as String),
              let sizeValue = copyAXValueAttribute(element, key: kAXSizeAttribute as String) else {
            return nil
        }

        var origin = CGPoint.zero
        var size = CGSize.zero
        guard AXValueGetType(positionValue) == .cgPoint,
              AXValueGetValue(positionValue, .cgPoint, &origin),
              AXValueGetType(sizeValue) == .cgSize,
              AXValueGetValue(sizeValue, .cgSize, &size),
              size.width > 10,
              size.height > 10 else {
            return nil
        }

        return CGRect(origin: origin, size: size)
    }

    private func copyArrayAttribute(_ element: AXUIElement, key: String) -> [AXUIElement] {
        var raw: CFTypeRef?
        let result = AXUIElementCopyAttributeValue(element, key as CFString, &raw)
        guard result == .success, let arr = raw as? [AXUIElement] else {
            return []
        }
        return arr
    }

    private func copyElementAttribute(_ element: AXUIElement, key: String) -> AXUIElement? {
        var raw: CFTypeRef?
        let result = AXUIElementCopyAttributeValue(element, key as CFString, &raw)
        guard result == .success, let value = raw, CFGetTypeID(value) == AXUIElementGetTypeID() else {
            return nil
        }
        return (value as! AXUIElement)
    }

    private func parentRole(of element: AXUIElement) -> String? {
        guard let parent = copyElementAttribute(element, key: kAXParentAttribute as String) else {
            return nil
        }
        return normalizeRole(copyStringAttribute(parent, key: kAXRoleAttribute as String))
    }

    private func copyChildElements(_ element: AXUIElement, includeDiscoveredAttributes: Bool = false) -> [AXUIElement] {
        var merged: [AXUIElement] = []
        var seen = Set<CFHashCode>()

        func appendUnique(_ value: AXUIElement) {
            let hash = CFHash(value)
            if seen.insert(hash).inserted {
                merged.append(value)
            }
        }

        for key in childAttributeKeys {
            let values = copyArrayAttribute(element, key: key)
            for value in values {
                appendUnique(value)
            }
        }

        if includeDiscoveredAttributes {
            for key in copyAttributeNames(element) {
                let values = copyArrayAttribute(element, key: key)
                if values.isEmpty {
                    continue
                }
                for value in values {
                    appendUnique(value)
                }
            }
        }

        return merged
    }

    private func copyAttributeNames(_ element: AXUIElement) -> [String] {
        var names: CFArray?
        let result = AXUIElementCopyAttributeNames(element, &names)
        guard result == .success, let arr = names as? [String] else {
            return []
        }
        return arr
    }

    private func copySearchPredicateDescendants(of element: AXUIElement) -> [AXUIElement] {
        let queryBase: [String: Any] = [
            "AXDirection": "AXDirectionNext",
            "AXImmediateDescendantsOnly": false,
            "AXResultsLimit": -1,
            "AXVisibleOnly": true
        ]

        let searchKeys: [Any] = [
            "AXButtonSearchKey",
            "AXCheckBoxSearchKey",
            "AXControlSearchKey",
            "AXGraphicSearchKey",
            "AXLinkSearchKey",
            "AXRadioGroupSearchKey",
            "AXTextFieldSearchKey"
        ]

        var allMatches: [AXUIElement] = []

        var multiQuery = queryBase
        multiQuery["AXSearchKey"] = searchKeys
        allMatches.append(contentsOf: copyParameterizedElementArray(
            element,
            parameterizedAttribute: "AXUIElementsForSearchPredicate",
            parameter: multiQuery
        ))

        if allMatches.isEmpty {
            for key in searchKeys {
                var singleQuery = queryBase
                singleQuery["AXSearchKey"] = key
                allMatches.append(contentsOf: copyParameterizedElementArray(
                    element,
                    parameterizedAttribute: "AXUIElementsForSearchPredicate",
                    parameter: singleQuery
                ))
            }
        }

        var unique: [AXUIElement] = []
        var seen = Set<CFHashCode>()
        for item in allMatches {
            let hash = CFHash(item)
            if seen.insert(hash).inserted {
                unique.append(item)
            }
        }

        return unique
    }

    private func copyParameterizedElementArray(
        _ element: AXUIElement,
        parameterizedAttribute: String,
        parameter: [String: Any]
    ) -> [AXUIElement] {
        var raw: CFTypeRef?
        let result = AXUIElementCopyParameterizedAttributeValue(
            element,
            parameterizedAttribute as CFString,
            parameter as CFTypeRef,
            &raw
        )
        guard result == .success, let arr = raw as? [AXUIElement] else {
            return []
        }
        return arr
    }

    private func enableManualAccessibility(on appElement: AXUIElement, bundleID: String) {
        // Electron listens for this; other apps ignore it.
        _ = AXUIElementSetAttributeValue(appElement, "AXManualAccessibility" as CFString, kCFBooleanTrue)
        // Chromium needs this one, but it breaks window managers, so only set it there.
        if shouldUseSearchPredicateFallback(bundleID: bundleID) {
            _ = AXUIElementSetAttributeValue(appElement, "AXEnhancedUserInterface" as CFString, kCFBooleanTrue)
        }
    }

    /// Electron and other Chromium-embedding apps, found from their frameworks rather than a name
    /// list, so Claude, Notion, Discord and the like get the web-content treatment too.
    private var chromiumBundles: Set<String> = []

    private func noteChromium(_ app: NSRunningApplication) {
        guard let bundleID = app.bundleIdentifier, let url = app.bundleURL else { return }
        let frameworks = url.appendingPathComponent("Contents/Frameworks")
        let names = (try? FileManager.default.contentsOfDirectory(atPath: frameworks.path)) ?? []
        if names.contains(where: { $0.contains("Electron Framework") || $0.contains("Chromium Embedded") || $0.hasSuffix("Chromium Framework.framework") }) {
            chromiumBundles.insert(bundleID)
        }
    }

    private func shouldUseSearchPredicateFallback(bundleID: String) -> Bool {
        if chromiumBundles.contains(bundleID) { return true }
        if searchPredicatePreferredBundles.contains(bundleID) {
            return true
        }
        return bundleID.lowercased().contains("microsoft")
            || bundleID.lowercased().contains("chrome")
            || bundleID.lowercased().contains("slack")
            || bundleID.lowercased().contains("electron")
    }

    /// Items of the app's open pop-up and right-click menus, found through the menu's own window.
    private func popupMenuItems(of pid: pid_t, element app: AXUIElement) -> [RawTarget] {
        let level = Int(CGWindowLevelForKey(.popUpMenuWindow))
        var found: [RawTarget] = []
        for window in onScreenWindows() where window.pid == pid && window.layer == level {
            var hit: AXUIElement?
            guard AXUIElementCopyElementAtPosition(app, Float(window.frame.midX), Float(window.frame.midY), &hit) == .success else { continue }
            var current = hit
            for _ in 0..<4 {
                guard let element = current, let node = readNode(element) else { break }
                if node.role == kAXMenuRole as String {
                    for child in node.children {
                        guard let item = readNode(child), item.role == "AXMenuItem", let rect = item.rect, rect.width > 4, rect.height > 4,
                              !(item.title.isEmpty && rect.height < 14) else { continue }
                        found.append((child, CGPoint(x: rect.midX, y: rect.midY), item.title, Self.openMenuItem, rect))
                    }
                    break
                }
                current = copyElementAttribute(element, key: kAXParentAttribute as String)
            }
        }
        return found
    }

    private func onScreenWindows() -> [(pid: pid_t, layer: Int, frame: CGRect)] {
        let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]]
        return (list ?? []).compactMap { info in
            guard let pid = info[kCGWindowOwnerPID as String] as? pid_t,
                  let layer = info[kCGWindowLayer as String] as? Int,
                  let alpha = info[kCGWindowAlpha as String] as? Double, alpha > 0.1,
                  let bounds = info[kCGWindowBounds as String] as? NSDictionary,
                  let frame = CGRect(dictionaryRepresentation: bounds) else { return nil }
            return (pid, layer, frame)
        }
    }

    /// Windows that can hide the front app's content: normal and floating ones. Left out: our own, full-screen
    /// sheets of glass (screen tints and annotation tools), and the system services that draw another app's
    /// Open and Save panels.
    private func coveringWindows(_ windows: [(pid: pid_t, layer: Int, frame: CGRect)], app: pid_t) -> [(pid: Int32, frame: CGRect)] {
        let screens = quartzScreens
        let own = ProcessInfo.processInfo.processIdentifier
        return windows.filter { window in
            guard window.layer >= 0, window.layer < Int(CGWindowLevelForKey(.dockWindow)), window.pid != own else { return false }
            if window.pid == app { return true }
            if window.layer > 0, screens.contains(where: { window.frame.contains($0) }) { return false }
            return NSRunningApplication(processIdentifier: window.pid)?.bundleIdentifier?.hasPrefix("com.apple.appkit.xpc") != true
        }.map { (pid: $0.pid, frame: $0.frame) }
    }

    private func cgWindowFrame(for pid: pid_t) -> CGRect? {
        guard let infoList = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] else {
            return nil
        }

        for info in infoList {
            guard let ownerPID = info[kCGWindowOwnerPID as String] as? Int,
                  ownerPID == Int(pid),
                  let layer = info[kCGWindowLayer as String] as? Int,
                  layer == 0,
                  let alpha = info[kCGWindowAlpha as String] as? Double,
                  alpha > 0,
                                    let boundsDict = info[kCGWindowBounds as String] as? NSDictionary,
                                    let bounds = CGRect(dictionaryRepresentation: boundsDict),
                  bounds.width > 50,
                  bounds.height > 50 else {
                continue
            }
            return bounds
        }

        return nil
    }

    private func copyActionNames(_ element: AXUIElement) -> [String] {
        var names: CFArray?
        let result = AXUIElementCopyActionNames(element, &names)
        guard result == .success, let arr = names as? [String] else {
            return []
        }
        return arr
    }

    private func copyStringAttribute(_ element: AXUIElement, key: String) -> String? {
        var raw: CFTypeRef?
        let result = AXUIElementCopyAttributeValue(element, key as CFString, &raw)
        guard result == .success, let value = raw as? String else {
            return nil
        }
        return value
    }

    /// Title/description/value can each be *successfully fetched but empty* (e.g. many
    /// web `AXRow`/`AXCell` elements report AXTitle == "" rather than nil). Swift's `??`
    /// only falls through on `nil`, so a naive `a ?? b ?? c` chain would stop at the
    /// first empty-but-non-nil result and never reach the attribute that actually holds
    /// the visible text. Explicitly skip empty strings at each step instead.
    private func extractTitle(for element: AXUIElement) -> String {
        if let title = copyStringAttribute(element, key: kAXTitleAttribute as String), !title.isEmpty {
            return title
        }
        if let description = copyStringAttribute(element, key: kAXDescriptionAttribute as String), !description.isEmpty {
            return description
        }
        if let value = copyStringAttribute(element, key: kAXValueAttribute as String), !value.isEmpty {
            return value
        }
        // Rows/containers (e.g. a Chrome data-grid AXRow, a Finder AXRow) frequently have
        // no title/description/value of their own — the real visible text lives on
        // descendant AXStaticText/AXCell elements instead. Walk a few levels down and
        // stitch together whatever text we find as a last resort so search/query
        // matching has something meaningful to work with.
        return descendantText(of: element, maxDepth: 3, maxLength: 160)
    }

    private func descendantText(of element: AXUIElement, maxDepth: Int, maxLength: Int) -> String {
        var pieces: [String] = []
        var visitedCount = 0
        let visitLimit = 40

        func visit(_ node: AXUIElement, depth: Int) {
            if depth > maxDepth || visitedCount >= visitLimit {
                return
            }
            let children = copyChildElements(node, includeDiscoveredAttributes: false)
            for child in children {
                visitedCount += 1
                if visitedCount >= visitLimit {
                    return
                }
                let childRole = normalizeRole(copyStringAttribute(child, key: kAXRoleAttribute as String))
                let text = copyStringAttribute(child, key: kAXValueAttribute as String)
                    ?? copyStringAttribute(child, key: kAXTitleAttribute as String)
                    ?? copyStringAttribute(child, key: kAXDescriptionAttribute as String)
                if let text, !text.isEmpty, childRole != "AXRow" {
                    pieces.append(text)
                }
                if pieces.joined(separator: " ").count >= maxLength {
                    return
                }
                visit(child, depth: depth + 1)
            }
        }

        visit(element, depth: 0)
        let joined = pieces.joined(separator: " ")
        return joined.count > maxLength ? String(joined.prefix(maxLength)) : joined
    }

    private func copyAXValueAttribute(_ element: AXUIElement, key: String) -> AXValue? {
        var raw: CFTypeRef?
        let result = AXUIElementCopyAttributeValue(element, key as CFString, &raw)
        guard result == .success, let value = raw else {
            return nil
        }
        guard CFGetTypeID(value) == AXValueGetTypeID() else {
            return nil
        }
        return (value as! AXValue)
    }
}
