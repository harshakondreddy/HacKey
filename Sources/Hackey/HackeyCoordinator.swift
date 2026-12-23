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
    private var generation = 0

    private lazy var hotkeys = HotkeyMonitor(
        onKey: { [weak self] press in self?.handle(press) ?? false },
        onMouseDown: { [weak self] in self?.cancel() }
    )

    func start() {
        // A hung target app must not stall keyboard handling.
        AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.25)
        session.settings = SettingsFile.load(from: settingsURL)
        applyAppearanceAndKeys()
        hotkeys.start()
        scanner.refreshScreens()
        if let app = NSWorkspace.shared.frontmostApplication, permissions.isTrusted(for: nil) {
            let scanner = scanner
            DispatchQueue.global(qos: .utility).async { scanner.warmUp(frontmost: app) }
        }

        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.cancel()
                guard let self, let app = NSWorkspace.shared.frontmostApplication,
                      app.bundleIdentifier != Bundle.main.bundleIdentifier, self.permissions.isTrusted(for: nil) else { return }
                let scanner = self.scanner
                DispatchQueue.global(qos: .utility).async { scanner.prepare(app) }
            }
        }
    }

    var settingsFilePath: String {
        settingsURL.path
    }

    var settings: Settings { session.settings }

    enum ShortcutSlot { case click, scroll }

    /// While set, the next key press with a modifier (or a function key) becomes that shortcut. Esc cancels.
    /// The global tap captures it, so no window has to be focused.
    var recordingSlot: ShortcutSlot? {
        didSet { onRecordingChange?(recordingSlot) }
    }
    var onRecordingChange: ((ShortcutSlot?) -> Void)?
    /// Tells the panel which look to use (nil: the system's).
    var onAppearanceChange: ((NSAppearance?) -> Void)?

    func update(_ settings: Settings) {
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

    private func handle(_ original: KeyPress) -> Bool {
        if let slot = recordingSlot {
            if original.keyCode == KeyCode.escape { recordingSlot = nil; return true }
            let combo = KeyCombo(key: original.key, keyCode: original.keyCode, modifiers: original.modifiers)
            // A bare letter is ignored (and swallowed) so the user can try again.
            guard combo.isSafeGlobalShortcut else { return true }
            var updated = session.settings
            if slot == .click { updated.clickPrimary = combo } else { updated.scroll = combo }
            recordingSlot = nil
            update(updated)
            return true
        }
        var press = original
        // Right after ⌘⇧K people are usually still holding ⌘⇧ when they start typing, which
        // would read as ⌘⇧S and exit the mode. For a moment, ignore those held modifiers.
        let settings = session.settings
        let isActivationKey = [settings.clickPrimary, settings.clickSecondary, settings.scroll].contains { $0.matches(original) }
        let heldSince = DispatchTime.now().uptimeNanoseconds - activatedAt.uptimeNanoseconds
        if session.mode != .idle, !isActivationKey, heldSince < 900_000_000 {
            let held = settings.clickPrimary.modifiers.union(settings.clickSecondary.modifiers).union(settings.scroll.modifiers)
            // Return with ⌘ is still a command-click, and Option picks labels, so only the activation set is dropped.
            let isCommandReturn = original.modifiers == .command && original.keyCode == KeyCode.returnKey
            if !isCommandReturn {
                press = KeyPress(key: original.key, keyCode: original.keyCode, modifiers: original.modifiers.subtracting(held.subtracting(.option)), isRepeat: original.isRepeat)
            }
        }
        // Copied first: the check runs while `session` is being mutated.
        let ignored = session.settings.ignoredBundleIDs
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

    private func cancel() {
        apply(session.deactivate())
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
                click(targets[index], kind: kind)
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

        scanner.refreshScreens()
        let scanner = scanner
        let maxTargets = session.settings.maxTargets
        let waitForMenu = expectMenu && mode == .click
        expectMenu = false
        let start = DispatchTime.now()
        // The scan makes thousands of IPC calls; on the main thread it would freeze the keyboard tap.
        DispatchQueue.global(qos: .userInteractive).async {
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
                    Thread.sleep(forTimeInterval: 0.45)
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
                    self.apply(self.session.load(found.map { Item(title: $0.title, role: $0.role, label: $0.label) }))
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
        expectMenu = kind == .right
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
