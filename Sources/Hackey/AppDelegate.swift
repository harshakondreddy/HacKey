import AppKit
import CoreGraphics
import Foundation
import HackeyCore
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate {
    private let coordinator = HackeyCoordinator()
    private let instanceGuard = SingleInstanceGuard()
    private var statusItem: NSStatusItem?
    private let popover = NSPopover()
    private var outsideClickMonitor: Any?
    private var isOnlyInstance = false
    private var signalSources: [any DispatchSourceSignal] = []
    private lazy var model = PanelModel(coordinator: coordinator)
    /// The last app in front that is not HacKey, so the panel can offer "Turn off in <app>".
    private var lastApp: (id: String, name: String)?

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard instanceGuard.acquire() else {
            print("[Hackey] another instance is already running")
            NSApp.terminate(nil)
            return
        }
        isOnlyInstance = true
        // A plain kill or logout must still put Caps Lock back. Handled off the main thread, which may be
        // showing an alert.
        signalSources = [SIGTERM, SIGINT].map { number in
            signal(number, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: number, queue: .global())
            source.setEventHandler { @Sendable in
                CapsLockRemap.set(false)
                exit(0)
            }
            source.resume()
            return source
        }

        // The new shortcut is saved just after the recording ends, so refresh on the next turn.
        coordinator.onRecordingChange = { [weak self] _ in DispatchQueue.main.async { self?.refreshPanel() } }
        coordinator.start()
        installMenuBarItem()
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.noteFrontApp() }
        }
        noteFrontApp()
        // First run without permission: say what is needed and why, once, instead of a silent icon.
        if !coordinator.isTrusted {
            // Not DispatchQueue.main: an alert run from there would hold up every scan queued behind it.
            RunLoop.main.perform { [weak self] in MainActor.assumeIsolated { self?.explainPermission() } }
        }
    }

    private func installMenuBarItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let image = AppIcon.image(size: 20, template: true)
        image.accessibilityDescription = "HacKey"
        statusItem?.button?.image = image
        statusItem?.button?.target = self
        statusItem?.button?.action = #selector(statusClicked)
        statusItem?.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])

        model.openPermissionHelp = { [weak self] in self?.popover.performClose(nil); self?.explainPermission() }
        model.checkForUpdates = { [weak self] in self?.popover.performClose(nil); self?.checkForUpdates() }
        let host = NSHostingController(rootView: PanelView(model: model, quit: { NSApp.terminate(nil) }))
        host.sizingOptions = .preferredContentSize
        popover.contentViewController = host
        popover.behavior = .transient
        popover.delegate = self
        coordinator.onAppearanceChange = { [weak self] look in self?.popover.appearance = look ?? Self.systemLook }
    }

    private static var systemLook: NSAppearance? {
        NSAppearance(named: NSApp.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) ?? .aqua)
    }

    private func noteFrontApp() {
        guard let app = NSWorkspace.shared.frontmostApplication, let id = app.bundleIdentifier, id != Bundle.main.bundleIdentifier else { return }
        lastApp = (id, app.localizedName ?? id)
    }

    private func refreshPanel() {
        model.refresh(frontApp: lastApp)
    }

    @objc private func statusClicked() {
        guard let button = statusItem?.button else { return }
        if NSApp.currentEvent?.type == .rightMouseUp {
            let menu = NSMenu()
            let quit = NSMenuItem(title: "Quit HacKey", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
            let update = NSMenuItem(title: "Check for Updates", action: #selector(checkForUpdates), keyEquivalent: "")
            update.target = self
            menu.addItem(update)
            menu.addItem(quit)
            statusItem?.menu = menu
            button.performClick(nil)
            statusItem?.menu = nil
            return
        }
        if popover.isShown {
            popover.performClose(nil)
        } else {
            noteFrontApp()
            refreshPanel()
            // Left to itself the panel copies the menu bar, whose look follows the wallpaper rather than the theme.
            popover.appearance = coordinator.currentAppearance ?? Self.systemLook
            model.maxContentHeight = max(300, ((button.window?.screen ?? NSScreen.main)?.visibleFrame.height ?? 800) - 270)
            popover.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
            if let window = popover.contentViewController?.view.window {
                window.collectionBehavior.formUnion([.canJoinAllSpaces, .fullScreenAuxiliary])
                window.makeKey()
            }
            // A menu-bar app is never "active", so .transient alone ignores clicks in other apps.
            outsideClickMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown, .otherMouseDown]) { [weak self] _ in
                self?.popover.performClose(nil)
            }
        }
    }

    private let updater = Updater()
    private var updating = false

    /// One click: check, install and relaunch. Says something only when there is nothing to do or it fails.
    @objc private func checkForUpdates() {
        guard !updating else { return }
        updating = true
        statusItem?.button?.appearsDisabled = true
        Task { @MainActor in
            defer {
                updating = false
                statusItem?.button?.appearsDisabled = false
            }
            do {
                if let release = try await updater.check() {
                    try await updater.install(release)
                } else {
                    tell("HacKey is up to date", "Version \(Updater.currentVersion) is the newest.")
                }
            } catch {
                tell("Could not update HacKey", error.localizedDescription)
            }
        }
    }

    private func tell(_ title: String, _ detail: String) {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.runModal()
    }

    func applicationWillTerminate(_ notification: Notification) {
        // A second copy that is quitting at once must not undo the first one's remap.
        if isOnlyInstance { coordinator.shutDown() }
    }

    func popoverDidClose(_ notification: Notification) {
        if let monitor = outsideClickMonitor { NSEvent.removeMonitor(monitor) }
        outsideClickMonitor = nil
        // A half-finished shortcut capture must not outlive the panel.
        coordinator.recordingSlot = nil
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
}
