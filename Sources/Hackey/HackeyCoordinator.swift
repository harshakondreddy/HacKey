import AppKit
import Dispatch
import Foundation
import HackeyCore

/// Connects `Session` (decisions) to the scanner, overlay and event posting (effects).
@MainActor
final class HackeyCoordinator {
    private let permissions = AccessibilityPermissionManager()
    private let scanner = AXElementScanner()
    private let overlay = OverlayManager()
    private let performer = InteractionPerformer()
    private let settingsURL = HackeyCoordinator.makeSettingsURL()

    private var session = Session()
    private var targets: [HintTarget] = []
    /// Bumped on every scan and hide, so a superseded scan is discarded.
    private var generation = 0 {
        didSet { scanner.want(generation) }
    }

    private lazy var hotkeys = HotkeyMonitor(
        onKey: { [weak self] press in self?.handle(press) ?? false },
        onMouseDown: { [weak self] in self?.cancel() },
        onOptionTap: { [weak self] in self?.optionTapped() },
        onKeyUp: { [weak self] code in self?.finishRecording(released: code) }
    )

    func start() {
        // A hung target app must not stall keyboard handling.
        AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.25)
        session.settings = SettingsFile.load(from: settingsURL)
        if session.settings.typingScrollTakes(session.settings.clickSecondary) {
            session.settings.clickSecondary = session.settings.clickPrimary
        }
        applyAppearanceAndKeys()
        hotkeys.start()
        if let app = NSWorkspace.shared.frontmostApplication, permissions.isTrusted(for: nil) {
            let scanner = scanner
            let screens = AXElementScanner.currentScreens()
            scanner.queue.async {
                scanner.apply(screens)
                scanner.warmUp(frontmost: app)
            }
        }

        // Labels drawn for one Space or monitor layout mean nothing on another.
        let workspace = NSWorkspace.shared.notificationCenter
        let stale: [(NotificationCenter, Notification.Name)] = [
            (workspace, NSWorkspace.willSleepNotification),
            (workspace, NSWorkspace.sessionDidResignActiveNotification),
            (.default, NSApplication.didChangeScreenParametersNotification),
        ]
        for (center, name) in stale {
            center.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.cancel() }
            }
        }

        workspace.addObserver(forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.follow() }
        }

        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.follow()
                guard let self, let app = NSWorkspace.shared.frontmostApplication,
                      app.bundleIdentifier != Bundle.main.bundleIdentifier, self.permissions.isTrusted(for: nil) else { return }
                let scanner = self.scanner
                scanner.queue.async { scanner.prepare(app) }
            }
        }
    }

    var settingsFilePath: String {
        settingsURL.path
    }

    var settings: Settings { session.settings }

    enum ShortcutSlot { case click, scroll, scrollUp, scrollDown }

    /// While set, the next key press with a modifier (or a function key) becomes that shortcut. Esc cancels.
    /// The global tap captures it, so no window has to be focused.
    var recordingSlot: ShortcutSlot? {
        didSet {
            recorded = []
            if recordingSlot != nil { recordingHint = nil }
            onRecordingChange?(recordingSlot)
        }
    }
    /// Why the last attempt was refused, shown in the panel.
    private(set) var recordingHint: String?
    /// Keys held so far during a capture; the shortcut is taken when one is released.
    private var recorded: [KeyPress] = []

    private func finishRecording(released code: UInt16) {
        guard let slot = recordingSlot, let first = recorded.first, recorded.contains(where: { $0.keyCode == code }) else { return }
        let modifiers = recorded.reduce(into: Modifiers()) { $0.formUnion($1.modifiers) }
        let combo = KeyCombo(key: first.latin, keyCode: first.keyCode, modifiers: modifiers,
                             extraKeyCodes: recorded.dropFirst().map(\.keyCode))
        let current = session.settings
        let typing = slot == .scrollUp || slot == .scrollDown
        var others: [KeyCombo]
        switch slot {
        case .click: others = [current.scroll]
        case .scroll: others = [current.clickPrimary, current.clickSecondary]
        case .scrollUp: others = [current.clickPrimary, current.clickSecondary, current.scroll, current.typingScrollDown]
        case .scrollDown: others = [current.clickPrimary, current.clickSecondary, current.scroll, current.typingScrollUp]
        }
        if !typing, current.typingScrollEnabled, current.typingScrollHold == .custom {
            others += [current.typingScrollUp, current.typingScrollDown]
        }
        if let reason = combo.isReserved ? "\(combo.display) belongs to macOS apps."
            : !combo.isSafeGlobalShortcut ? "Hold ⌘, ⌥, ⌃ or ⇧ with it, and use at most \(KeyCombo.maxKeys) other keys."
            : typing && (!combo.extraKeyCodes.isEmpty || combo.modifiers.subtracting(.shift).isEmpty) ? "Use one key with ⌘, ⌥ or ⌃."
            : others.contains(where: { $0.conflicts(with: combo) }) ? "\(combo.display) clashes with another HacKey shortcut."
            : nil {
            recorded = []
            recordingHint = reason
            onRecordingChange?(recordingSlot)
            return
        }
        var updated = current
        switch slot {
        case .click:
            updated.clickPrimary = combo
            // A shortcut of your own replaces both defaults: the old alternate must not stay live unseen.
            updated.clickSecondary = combo
        case .scroll: updated.scroll = combo
        case .scrollUp: updated.typingScrollUp = combo
        case .scrollDown: updated.typingScrollDown = combo
        }
        recordingSlot = nil
        update(updated)
    }
    var onRecordingChange: ((ShortcutSlot?) -> Void)?
    /// Tells the panel which look to use (nil: the system's).
    var onAppearanceChange: ((NSAppearance?) -> Void)?

    func update(_ new: Settings) {
        var settings = new
        // Scroll-while-typing was asked for explicitly, so the hidden second Click shortcut gives way.
        if settings.typingScrollTakes(settings.clickSecondary) { settings.clickSecondary = settings.clickPrimary }
        cancel()
        session.settings = settings
        SettingsFile.save(settings, to: settingsURL)
        applyAppearanceAndKeys()
    }

    var currentAppearance: NSAppearance? {
        switch session.settings.appearance {
        case .system: return nil
        case .light: return NSAppearance(named: .aqua)
        case .dark: return NSAppearance(named: .darkAqua)
        }
    }

    /// Settings that act outside the key handler: badge letter size and the Caps Lock remap.
    private func applyAppearanceAndKeys() {
        overlay.labelFontSize = session.settings.labelSize.fontSize
        overlay.appearance = currentAppearance
        onAppearanceChange?(currentAppearance)
        CapsLockRemap.set(session.settings.capsLockAsOption)
    }

    /// Put Caps Lock back to normal when HacKey quits.
    func shutDown() { CapsLockRemap.set(false) }

    var isTrusted: Bool { permissions.isTrusted(for: nil) }

    /// Asks macOS to list HacKey under Accessibility (the system prompt), once the user has agreed.
    func requestPermission() { permissions.ensurePermission() }

    func reloadSettingsFromDisk() {
        cancel()
        session.settings = SettingsFile.load(from: settingsURL)
        applyAppearanceAndKeys()
    }

    func toggleLabelsOnly() {
        cancel()
        session.settings.labelsOnlyMode.toggle()
        SettingsFile.save(session.settings, to: settingsURL)
    }

    func toggleIgnoreForFrontmostApp() -> (appName: String, isIgnored: Bool)? {
        guard let app = NSWorkspace.shared.frontmostApplication,
              let bundleID = app.bundleIdentifier else {
            return nil
        }

        let isIgnored = session.settings.ignoredBundleIDs.remove(bundleID) == nil
        if isIgnored {
            session.settings.ignoredBundleIDs.insert(bundleID)
        }
        SettingsFile.save(session.settings, to: settingsURL)
        return (app.localizedName ?? bundleID, isIgnored)
    }

    func activate(_ mode: Mode) {
        let ignored = session.settings.ignoredBundleIDs
        apply(session.activate(mode, canActivate: canActivate(ignoring: ignored)).effects)
    }

    func diagnosticsSummary() -> String {
        let summary = scanner.diagnosticsSummary(maxCount: session.settings.maxTargets)
        let appName = NSWorkspace.shared.frontmostApplication?.localizedName ?? "Unknown"
        return "Front app: \(appName)\n\(summary)"
    }

    func runSystemCoverageAudit() -> URL? {
        let runningApps = NSWorkspace.shared.runningApplications
            .filter { $0.activationPolicy == .regular && $0.processIdentifier > 0 }
            .sorted { ($0.localizedName ?? "") < ($1.localizedName ?? "") }

        var lines = ["Hackey Coverage Audit", "Generated: \(Date())", "Apps audited: \(runningApps.count)", ""]
        for app in runningApps {
            lines.append("=== \(app.localizedName ?? "Unknown") (\(app.bundleIdentifier ?? "unknown.bundle")) ===")
            lines.append(scanner.diagnosticsSummary(for: app, maxCount: session.settings.maxTargets))
            lines.append("")
        }

        let formatter = DateFormatter()
        formatter.dateFormat = "yyyyMMdd-HHmmss"
        let url = URL(fileURLWithPath: NSTemporaryDirectory())
            .appendingPathComponent("hackey-coverage-audit-\(formatter.string(from: Date())).txt")
        do {
            try lines.joined(separator: "\n").write(to: url, atomically: true, encoding: .utf8)
            return url
        } catch {
            return nil
        }
    }

    /// When the current mode began; used to forgive still-held activation modifiers.
    private var activatedAt = DispatchTime.now()
    /// Modifiers still held since the activation shortcut; released ones are never forgiven again.
    private var lingering: Modifiers = []

    private func handle(_ original: KeyPress) -> Bool {
        if recordingSlot != nil {
            if original.keyCode == KeyCode.escape { recordingSlot = nil; return true }
            if !original.isRepeat, recorded.count <= KeyCombo.maxKeys { recorded.append(original) }
            return true
        }
        var press = original
        // Right after ⌘⇧K people are usually still holding ⌘⇧ when they start typing, which
        // would read as ⌘⇧S and exit the mode. Ignore those modifiers until they are let go.
        let settings = session.settings
        let isActivationKey = ([settings.clickPrimary, settings.clickSecondary] + (settings.scrollModeEnabled ? [settings.scroll] : [])).contains { $0.matches(original) || $0.isStarted(by: original) }
        if isActivationKey {
            lingering = original.modifiers
        } else if session.mode != .idle {
            lingering.formIntersection(original.modifiers)
            let heldSince = DispatchTime.now().uptimeNanoseconds - activatedAt.uptimeNanoseconds
            // Return with ⌘ or ⇧ stays a command- or right-click, and Option picks labels.
            let isReturn = original.keyCode == KeyCode.returnKey || original.keyCode == KeyCode.keypadEnter
            if heldSince < 900_000_000, !isReturn {
                press = KeyPress(key: original.key, keyCode: original.keyCode, modifiers: original.modifiers.subtracting(lingering.subtracting(.option)),
                                 isRepeat: original.isRepeat, held: original.held, latin: original.latin)
            }
        }
        // Copied first: the check runs while `session` is being mutated.
        let ignored = session.settings.ignoredBundleIDs
        // Scroll keys are not label letters: without this, ⌥⇧J on top of labels right-clicked badge J.
        if session.mode != .scroll, let step = settings.typingScroll(for: original),
           !ignored.contains(NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "") {
            performer.scroll(deltaX: step.dx, deltaY: step.dy)
            // The badges are in the wrong places now.
            apply(session.relabel())
            return true
        }
        let response = session.handle(press, canActivate: canActivate(ignoring: ignored))
        if session.mode != .idle || response.consumed {
            print("[Hackey] key '\(press.key)' code \(press.keyCode) -> consumed \(response.consumed), \(response.effects), mode \(session.mode), query '\(session.query)', visible \(session.visible.count)")
        }
        apply(response.effects)
        // Arrow layer: only while typing normally, and not in apps the user told HacKey to ignore.
        if !response.consumed, session.mode == .idle, let out = settings.arrowLayerOutput(for: original),
           !ignored.contains(NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "") {
            performer.pressKey(out.keyCode, modifiers: out.modifiers)
            return true
        }
        return response.consumed
    }

    private func optionTapped() {
        guard session.settings.optionTapClick, recordingSlot == nil else { return }
        if session.mode == .click { return cancel() }
        lingering = []
        activate(.click)
    }

    private func cancel() {
        apply(session.deactivate())
    }

    private func follow() {
        guard session.mode != .idle else { return }
        // Not into HacKey itself or an app it is turned off in.
        guard canActivate(ignoring: session.settings.ignoredBundleIDs) else { return cancel() }
        apply(session.follow())
    }

    /// Pages keep loading after the first look: look again a few times and relabel if something changed.
    private func refreshLater(generation requested: Int, delays: [Double]) {
        guard let delay = delays.first else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
            guard let self, requested == self.generation, self.session.canRefresh else { return }
            let screens = AXElementScanner.currentScreens()
            let scanner = self.scanner
            let maxTargets = self.session.settings.maxTargets
            scanner.queue.async {
                guard scanner.isWanted(requested) else { return }
                scanner.apply(screens)
                scanner.menuExpected = false
                let found = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                DispatchQueue.main.async {
                    MainActor.assumeIsolated {
                        guard requested == self.generation, self.session.canRefresh else { return }
                        let key = { (t: HintTarget) in "\(t.role)|\(t.title)|\(Int(t.point.x)),\(Int(t.point.y))" }
                        if !found.isEmpty, found.map(key) != self.targets.map(key) {
                            print("[Hackey] page changed: \(self.targets.count) -> \(found.count) targets")
                            self.targets = found
                            self.apply(self.session.load(found.map { Item(title: $0.title, role: $0.role, label: $0.label) }))
                        }
                        self.refreshLater(generation: requested, delays: Array(delays.dropFirst()))
                    }
                }
            }
        }
    }

    private func canActivate(ignoring ignored: Set<String>) -> Bool {
        let bundleID = NSWorkspace.shared.frontmostApplication?.bundleIdentifier
        // Our own Settings window would scan itself and swallow what is typed into it.
        guard bundleID == nil || bundleID != Bundle.main.bundleIdentifier else {
            return false
        }
        guard permissions.isTrusted(for: bundleID) else {
            return false
        }
        return !ignored.contains(bundleID ?? "")
    }

    private func apply(_ effects: [Effect]) {
        for effect in effects {
            switch effect {
            case .scan(let mode):
                expectMenu = false
                activatedAt = .now()
                generation += 1
                let requested = generation
                // Scanning is slow: return from the event tap callback, and keep the main thread free.
                DispatchQueue.main.async { self.scan(mode, generation: requested) }
            case .rescan(let mode):
                generation += 1
                let requested = generation
                // Give the clicked app a moment to react before looking at it again.
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { self.scan(mode, generation: requested) }
            case .render:
                render()
            case .hide:
                generation += 1
                targets = []
                overlay.hide()
            case .click(let index, let kind):
                guard targets.indices.contains(index) else { continue }
                // Outside the key handler: a slow app must not stall the event tap.
                let target = targets[index]
                expectMenu = kind == .right
                DispatchQueue.main.async { self.click(target, kind: kind) }
            case .focusScrollArea(let index):
                guard targets.indices.contains(index) else { continue }
                // Scroll events go to whatever is under the pointer.
                performer.moveMouse(to: targets[index].point)
            case .scroll(let dx, let dy):
                performer.scroll(deltaX: dx, deltaY: dy)
            case .autoClick(let version):
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { self.apply(self.session.autoClick(version: version)) }
            }
        }
    }

    private func scan(_ mode: Mode, generation requested: Int) {
        guard requested == generation, session.mode == mode else {
            return
        }

        let screens = AXElementScanner.currentScreens()
        let scanner = scanner
        let maxTargets = session.settings.maxTargets
        let waitForMenu = expectMenu && mode == .click
        expectMenu = false
        let start = DispatchTime.now()
        // The scan makes thousands of IPC calls; on the main thread it would freeze the keyboard tap.
        scanner.queue.async {
            guard scanner.isWanted(requested) else { return }
            scanner.apply(screens)
            scanner.menuExpected = waitForMenu
            var targets: [HintTarget]
            if mode == .scroll {
                targets = scanner.scanScrollAreas()
            } else {
                targets = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                if targets.isEmpty {
                    // Attributes can be briefly empty right after an app switch.
                    Thread.sleep(forTimeInterval: 0.07)
                    targets = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                }
                // An Electron/Chromium app that was never looked at yet shows only its menu bar at first.
                if targets.count < 40, let app = NSWorkspace.shared.frontmostApplication, scanner.isChromium(app) {
                    scanner.prepare(app)
                    // The first time, the page's tree can take seconds to appear: look until it does.
                    let before = targets.count
                    for _ in 0..<4 where targets.count < before + 5 && scanner.isWanted(requested) {
                        Thread.sleep(forTimeInterval: 0.45)
                        targets = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                    }
                }
            }
            // After an app switch or a page load there may be nothing yet: wait a little before giving up.
            if mode == .click {
                for pause in [0.4, 0.8] where targets.isEmpty && scanner.isWanted(requested) {
                    Thread.sleep(forTimeInterval: pause)
                    targets = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                }
            }
            // Web apps open their context menu a beat after the click: looking too early labels the
            // page underneath instead. Look again a couple of times until menu items show up.
            if waitForMenu {
                for _ in 0..<3 where !targets.contains(where: { $0.role == "AXMenuItem" }) {
                    Thread.sleep(forTimeInterval: 0.25)
                    targets = scanner.scanClickableTargetsResult(maxCount: maxTargets, intensity: .fast).targets
                }
            }
            let found = targets
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    // Superseded by a newer scan, or the mode ended while scanning.
                    guard requested == self.generation, self.session.mode == mode else { return }
                    let elapsed = (DispatchTime.now().uptimeNanoseconds - start.uptimeNanoseconds) / 1_000_000
                    print("[Hackey] \(mode) scan took \(elapsed)ms, found \(found.count) targets")
                    self.targets = found
                    // Nothing to label: say so, rather than ending without a sign.
                    if found.isEmpty { NSSound.beep() }
                    self.apply(self.session.load(found.map { Item(title: $0.title, role: $0.role, label: $0.label) }))
                    // Not after a right-click: a later look would label the page instead of the menu.
                    if mode == .click, !waitForMenu { self.refreshLater(generation: requested, delays: [0.8, 1.5, 3]) }
                }
            }
        }
    }

    private func render() {
        let visible = session.visible.compactMap { targets.indices.contains($0) ? targets[$0] : nil }
        let focused = session.focusedIndex.flatMap { targets.indices.contains($0) ? targets[$0].id : nil }
        overlay.show(targets: visible, focusedID: focused, mode: session.mode, query: session.query)
    }

    /// Set by a right-click; the next scan waits (briefly) for the context menu to appear.
    private var expectMenu = false

    private func click(_ target: HintTarget, kind: ClickKind) {
        print("[Hackey] click \(kind) label '\(target.label)' \(target.role) '\(target.title.prefix(40))' at \(Int(target.point.x)),\(Int(target.point.y))")
        // The label belongs to this exact element, so use its own action when it has one.
        switch kind {
        // A text field needs a real click so it takes the keyboard focus; the press action may not.
        case .left where !Item.textInputRoles.contains(target.role) && scanner.perform(kAXPressAction as String, on: target.axElement): return
        case .double where scanner.perform("AXOpen", on: target.axElement): return
        default: break
        }
        // The page may have moved since the scan.
        let point = scanner.currentPoint(for: target.axElement) ?? target.point
        switch kind {
        case .left: performer.leftClick(at: point)
        case .right: performer.rightClick(at: point)
        case .command: performer.commandClick(at: point)
        case .double: performer.doubleLeftClick(at: point)
        }
    }

    private static func makeSettingsURL() -> URL {
        let directory = FileManager.default
            .urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Hackey", isDirectory: true)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return directory.appendingPathComponent("settings.json")
    }
}
