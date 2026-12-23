import AppKit
import CoreGraphics
import Foundation
import HackeyCore
import IOKit.hid
import ServiceManagement

/// A menu item that runs a closure, so the menu can be rebuilt freely each time it opens.
private final class ActionItem: NSMenuItem {
    private let run: () -> Void

    init(_ title: String, checked: Bool = false, enabled: Bool = true, run: @escaping () -> Void = {}) {
        self.run = run
        super.init(title: title, action: #selector(fire), keyEquivalent: "")
        target = self
        state = checked ? .on : .off
        isEnabled = enabled
    }

    required init(coder: NSCoder) { fatalError("not used") }

    @objc private func fire() { run() }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let coordinator = HackeyCoordinator()
    private let instanceGuard = SingleInstanceGuard()
    private var statusItem: NSStatusItem?
    private var recordingPanel: NSPanel?

    private static let defaults = Settings()
    private static let speeds: [Int32] = [20, 42, 80, 150]

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard instanceGuard.acquire() else {
            print("[Hackey] another instance is already running")
            NSApp.terminate(nil)
            return
        }

        coordinator.onRecordingChange = { [weak self] slot in self?.showRecordingPrompt(for: slot) }
        coordinator.start()
        installMenuBarItem()
        // First run without permission: say what is needed and why, once, instead of a silent icon.
        if !coordinator.isTrusted {
            DispatchQueue.main.async { self.explainPermission() }
        }
    }

    private func installMenuBarItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let image = AppIcon.image(size: 20, template: true)
        image.accessibilityDescription = "HacKey"
        statusItem?.button?.image = image
        let menu = NSMenu()
        menu.delegate = self
        statusItem?.menu = menu
    }

    // MARK: Menu

    /// Rebuilt on every open, so every value shown is the current one.
    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let settings = coordinator.settings

        if !coordinator.isTrusted {
            menu.addItem(ActionItem("⚠︎ Allow Accessibility to start…") { [self] in explainPermission() })
            menu.addItem(.separator())
        }
        menu.addItem(ActionItem("Click Mode    \(settings.clickPrimary.display)") { [self] in coordinator.activate(.click) })
        menu.addItem(ActionItem("Scroll Mode    \(settings.scroll.display)") { [self] in coordinator.activate(.scroll) })
        menu.addItem(.separator())

        menu.addItem(ActionItem("Search by name", checked: !settings.labelsOnlyMode) { [self] in
            change { $0.labelsOnlyMode.toggle() }
        })
        menu.addItem(ActionItem("Continuous mode (stay active until Esc)", checked: settings.continuousMode) { [self] in
            change { $0.continuousMode.toggle() }
        })
        menu.addItem(.separator())

        menu.addItem(shortcutMenu("Click shortcut", current: settings.clickPrimary, slot: .click, fallback: Self.defaults.clickPrimary))
        menu.addItem(shortcutMenu("Scroll shortcut", current: settings.scroll, slot: .scroll, fallback: Self.defaults.scroll))
        menu.addItem(arrowLayerMenu(settings))
        menu.addItem(scrollKeysMenu(current: settings.scrollKeys))
        menu.addItem(speedMenu(current: settings.scrollSpeed))
        menu.addItem(ActionItem("Open at login", checked: SMAppService.mainApp.status == .enabled) {
            // Only works from the packaged app; a bare executable throws.
            do {
                if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() } else { try SMAppService.mainApp.register() }
            } catch { print("[Hackey] launch at login failed: \(error)") }
        })
        if let app = NSWorkspace.shared.frontmostApplication, let id = app.bundleIdentifier, id != Bundle.main.bundleIdentifier {
            let ignored = settings.ignoredBundleIDs.contains(id)
            menu.addItem(ActionItem("Ignore \(app.localizedName ?? id)", checked: ignored) { [self] in
                change { if ignored { $0.ignoredBundleIDs.remove(id) } else { $0.ignoredBundleIDs.insert(id) } }
            })
        }
        menu.addItem(.separator())

        let permissions = NSMenuItem(title: "Permissions", action: nil, keyEquivalent: "")
        permissions.submenu = permissionsMenu()
        menu.addItem(permissions)
        menu.addItem(ActionItem("Restore Default Settings") { [self] in
            var restored = Self.defaults
            restored.ignoredBundleIDs = coordinator.settings.ignoredBundleIDs
            coordinator.update(restored)
        })
        menu.addItem(.separator())
        let quit = ActionItem("Quit HacKey") { NSApp.terminate(nil) }
        quit.keyEquivalent = "q"
        menu.addItem(quit)
    }

    private func change(_ edit: (inout HackeyCore.Settings) -> Void) {
        var updated = coordinator.settings
        edit(&updated)
        coordinator.update(updated)
    }

    private func shortcutMenu(_ title: String, current: KeyCombo, slot: HackeyCoordinator.ShortcutSlot, fallback: KeyCombo) -> NSMenuItem {
        let item = NSMenuItem(title: "\(title)    \(current.display)", action: nil, keyEquivalent: "")
        let submenu = NSMenu()
        submenu.addItem(ActionItem("Change…") { [self] in coordinator.recordingSlot = slot })
        submenu.addItem(ActionItem("Default (\(fallback.display))", checked: current == fallback) { [self] in
            change { if slot == .click { $0.clickPrimary = fallback } else { $0.scroll = fallback } }
        })
        submenu.addItem(.separator())
        submenu.addItem(ActionItem("Any of ⇧ ⌥ ⌃ ⌘ works; ⇧ or ⌥ with a letter stops typing it", enabled: false))
        item.submenu = submenu
        return item
    }

    /// Hold a modifier + letters to press arrow keys while typing, without leaving the home row.
    private func arrowLayerMenu(_ settings: Settings) -> NSMenuItem {
        let item = NSMenuItem(title: "Arrow keys while typing    \(settings.arrowLayerEnabled ? "On" : "Off")", action: nil, keyEquivalent: "")
        let submenu = NSMenu()
        submenu.addItem(ActionItem("Turn on", checked: settings.arrowLayerEnabled) { [self] in change { $0.arrowLayerEnabled.toggle() } })
        submenu.addItem(.separator())
        submenu.addItem(ActionItem("Hold this key:", enabled: false))
        for hold in ArrowHold.allCases {
            submenu.addItem(ActionItem(hold.title, checked: hold == settings.arrowHold) { [self] in change { $0.arrowHold = hold } })
        }
        submenu.addItem(.separator())
        submenu.addItem(ActionItem("…and press:", enabled: false))
        for keys in ScrollKeys.allCases {
            submenu.addItem(ActionItem(keys.title, checked: keys == settings.arrowKeys) { [self] in change { $0.arrowKeys = keys } })
        }
        submenu.addItem(.separator())
        submenu.addItem(ActionItem("⇧ selects. Command as the hold key takes over ⌘I/J/K/L in apps", enabled: false))
        item.submenu = submenu
        return item
    }

    private func scrollKeysMenu(current: ScrollKeys) -> NSMenuItem {
        let item = NSMenuItem(title: "Scroll keys    \(current.letters.map { $0.uppercased() }.joined(separator: " "))", action: nil, keyEquivalent: "")
        let submenu = NSMenu()
        for keys in ScrollKeys.allCases {
            submenu.addItem(ActionItem(keys.title, checked: keys == current) { [self] in change { $0.scrollKeys = keys } })
        }
        submenu.addItem(ActionItem("Arrow keys always work; add ⇧ to move faster", enabled: false))
        item.submenu = submenu
        return item
    }

    private func speedMenu(current: Int32) -> NSMenuItem {
        let item = NSMenuItem(title: "Scroll speed    \(current)", action: nil, keyEquivalent: "")
        let submenu = NSMenu()
        let names: [Int32: String] = [20: "Slow", 42: "Default", 80: "Fast", 150: "Very fast"]
        for speed in Self.speeds {
            submenu.addItem(ActionItem("\(names[speed] ?? "") (\(speed))", checked: speed == current) { [self] in
                change { $0.scrollSpeed = speed }
            })
        }
        if !Self.speeds.contains(current) {
            submenu.addItem(ActionItem("Custom (\(current))", checked: true))
        }
        item.submenu = submenu
        return item
    }

    /// HacKey needs Accessibility and nothing else. This shows that, and flags anything extra that is switched on.
    private func permissionsMenu() -> NSMenu {
        let menu = NSMenu()
        menu.addItem(ActionItem(coordinator.isTrusted ? "Accessibility: allowed ✓ (the only one needed)" : "Accessibility: not allowed yet — needed", enabled: false))
        let screen = CGPreflightScreenCaptureAccess()
        menu.addItem(ActionItem(screen ? "Screen Recording: ON but not needed — you can remove it" : "Screen Recording: not used ✓", enabled: false))
        let input = IOHIDCheckAccess(kIOHIDRequestTypeListenEvent) == kIOHIDAccessTypeGranted
        menu.addItem(ActionItem(input ? "Input Monitoring: ON but not needed — you can remove it" : "Input Monitoring: not used ✓", enabled: false))
        menu.addItem(.separator())
        menu.addItem(ActionItem("Open Accessibility Settings…") { Self.openAccessibilitySettings() })
        return menu
    }

    // MARK: Permission and recording prompts

    private static func openAccessibilitySettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
    }

    private func explainPermission() {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = "HacKey needs one permission: Accessibility"
        alert.informativeText = "It reads buttons and fields in the app in front and sends your click. Nothing else: no screen recording, no input monitoring. Turn HacKey on in the list that opens, then use the shortcut."
        alert.addButton(withTitle: "Open System Settings")
        alert.addButton(withTitle: "Later")
        if alert.runModal() == .alertFirstButtonReturn {
            coordinator.requestPermission()
            Self.openAccessibilitySettings()
        }
    }

    /// A small panel that tells the user the next shortcut is being captured; it never takes focus.
    private func showRecordingPrompt(for slot: HackeyCoordinator.ShortcutSlot?) {
        recordingPanel?.orderOut(nil)
        recordingPanel = nil
        guard let slot else { return }
        let text = "Press the new \(slot == .click ? "Click mode" : "Scroll mode") shortcut…   Esc to cancel"
        let label = NSTextField(labelWithString: text)
        label.font = .systemFont(ofSize: 15, weight: .medium)
        label.textColor = .white
        label.sizeToFit()
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: label.frame.width + 40, height: label.frame.height + 24),
                            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = NSColor.black.withAlphaComponent(0.85)
        panel.hasShadow = true
        panel.ignoresMouseEvents = true
        label.frame.origin = NSPoint(x: 20, y: 12)
        panel.contentView?.addSubview(label)
        panel.contentView?.wantsLayer = true
        panel.contentView?.layer?.cornerRadius = 10
        if let screen = NSScreen.main {
            panel.setFrameOrigin(NSPoint(x: screen.frame.midX - panel.frame.width / 2, y: screen.frame.maxY - 120))
        }
        panel.orderFrontRegardless()
        recordingPanel = panel
    }
}
