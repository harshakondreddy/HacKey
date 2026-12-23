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
        permissions.ensurePermission()
        hotkeys.start()

        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.cancel() }
        }
    }

    var settingsFilePath: String {
        settingsURL.path
    }

    func reloadSettingsFromDisk() {
        cancel()
        session.settings = SettingsFile.load(from: settingsURL)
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

    private func handle(_ press: KeyPress) -> Bool {
        // Copied first: the check runs while `session` is being mutated.
        let ignored = session.settings.ignoredBundleIDs
        let response = session.handle(press, canActivate: canActivate(ignoring: ignored))
        apply(response.effects)
        return response.consumed
    }

    private func cancel() {
        apply(session.deactivate())
    }

    private func canActivate(ignoring ignored: Set<String>) -> Bool {
        let bundleID = NSWorkspace.shared.frontmostApplication?.bundleIdentifier
        guard permissions.isTrusted(for: bundleID) else {
            return false
        }
        return !ignored.contains(bundleID ?? "")
    }

    private func apply(_ effects: [Effect]) {
        for effect in effects {
            switch effect {
            case .scan(let mode):
                generation += 1
                let requested = generation
                // Scanning is slow; return from the event tap callback first.
                DispatchQueue.main.async { self.scan(mode, generation: requested) }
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
            }
        }
    }

    private func scan(_ mode: Mode, generation requested: Int) {
        guard requested == generation, session.mode == mode else {
            return
        }

        let start = DispatchTime.now()
        if mode == .scroll {
            targets = scanner.scanScrollAreas()
        } else {
            targets = scanClickTargets()
            if targets.isEmpty {
                // Attributes can be briefly empty right after an app switch.
                Thread.sleep(forTimeInterval: 0.07)
                targets = scanClickTargets()
            }
        }
        let elapsed = (DispatchTime.now().uptimeNanoseconds - start.uptimeNanoseconds) / 1_000_000
        print("[Hackey] \(mode) scan took \(elapsed)ms, found \(targets.count) targets")

        apply(session.load(targets.map { Item(title: $0.title, role: $0.role, label: $0.label) }))
    }

    private func scanClickTargets() -> [HintTarget] {
        scanner.scanClickableTargetsResult(maxCount: session.settings.maxTargets, intensity: .fast).targets
    }

    private func render() {
        let visible = session.visible.compactMap { targets.indices.contains($0) ? targets[$0] : nil }
        let focused = session.focusedIndex.flatMap { targets.indices.contains($0) ? targets[$0].id : nil }
        overlay.show(targets: visible, focusedID: focused, mode: session.mode, query: session.query)
    }

    private func click(_ target: HintTarget, kind: ClickKind) {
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
