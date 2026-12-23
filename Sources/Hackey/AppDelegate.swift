import AppKit
import Foundation
import HackeyCore
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    private let coordinator = HackeyCoordinator()
    private let instanceGuard = SingleInstanceGuard()
    private var statusItem: NSStatusItem?
    private var settingsWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard instanceGuard.acquire() else {
            print("[Hackey] another instance is already running")
            NSApp.terminate(nil)
            return
        }

        coordinator.start()
        installMenuBarItem()
        // First run without permission: show what is needed instead of leaving a silent icon.
        if !coordinator.isTrusted { showSettings() }
    }

    private func installMenuBarItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let image = NSImage(systemSymbolName: "keyboard", accessibilityDescription: "HacKey")
        image?.isTemplate = true
        statusItem?.button?.image = image

        let menu = NSMenu()
        menu.delegate = self
        statusItem?.menu = menu
    }

    /// Rebuilt on every open so the shortcuts shown are the current ones.
    func menuNeedsUpdate(_ menu: NSMenu) {
        let settings = coordinator.settings
        menu.removeAllItems()
        func add(_ title: String, _ action: Selector, to menu: NSMenu, key: String = "") {
            let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
            item.target = self
            menu.addItem(item)
        }
        add("Click Mode    \(settings.clickPrimary.display)", #selector(activateClickMode), to: menu)
        add("Scroll Mode    \(settings.scroll.display)", #selector(activateScrollMode), to: menu)
        menu.addItem(.separator())
        add("Settings…", #selector(showSettings), to: menu, key: ",")
        add("Ignore / Un-ignore Current App", #selector(toggleIgnoreCurrentApp), to: menu)
        let advanced = NSMenu()
        add("Show Diagnostics", #selector(showDiagnostics), to: advanced)
        add("Run System Coverage Audit", #selector(runSystemCoverageAudit), to: advanced)
        add("Reload Settings File", #selector(reloadSettings), to: advanced)
        add("Reveal Settings File in Finder", #selector(revealSettingsFile), to: advanced)
        let advancedItem = NSMenuItem(title: "Advanced", action: nil, keyEquivalent: "")
        advancedItem.submenu = advanced
        menu.addItem(advancedItem)
        menu.addItem(.separator())
        add("Quit HacKey", #selector(quit), to: menu, key: "q")
    }

    @objc
    private func showSettings() {
        if settingsWindow == nil {
            let window = NSWindow(contentViewController: NSHostingController(rootView: SettingsView(model: SettingsModel(coordinator: coordinator))))
            window.title = "HacKey Settings"
            window.styleMask = [.titled, .closable]
            window.delegate = self
            window.isReleasedWhenClosed = false
            window.center()
            settingsWindow = window
        }
        // An accessory app is never active by itself; without this the window opens behind others.
        NSApp.activate(ignoringOtherApps: true)
        settingsWindow?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        coordinator.isRecordingShortcut = false
    }

    @objc
    private func toggleIgnoreCurrentApp() {
        guard let (appName, isIgnored) = coordinator.toggleIgnoreForFrontmostApp() else {
            return
        }
        let alert = NSAlert()
        alert.messageText = isIgnored ? "App Ignored" : "App Un-ignored"
        alert.informativeText = isIgnored
            ? "Hackey will no longer activate over \(appName)."
            : "Hackey will activate over \(appName) again."
        alert.addButton(withTitle: "OK")
        alert.runModal()
    }

    @objc
    private func reloadSettings() {
        coordinator.reloadSettingsFromDisk()
    }

    @objc
    private func revealSettingsFile() {
        NSWorkspace.shared.selectFile(coordinator.settingsFilePath, inFileViewerRootedAtPath: "")
    }

    @objc
    private func activateClickMode() {
        coordinator.activate(.click)
    }

    @objc
    private func activateScrollMode() {
        coordinator.activate(.scroll)
    }

    @objc
    private func showDiagnostics() {
        let alert = NSAlert()
        alert.messageText = "Hackey Diagnostics"
        alert.informativeText = coordinator.diagnosticsSummary()
        alert.addButton(withTitle: "OK")
        alert.runModal()
    }

    @objc
    private func runSystemCoverageAudit() {
        let alert = NSAlert()
        alert.messageText = "Hackey Coverage Audit"

        if let url = coordinator.runSystemCoverageAudit() {
            alert.informativeText = "Audit complete.\nSaved to:\n\(url.path)"
        } else {
            alert.informativeText = "Audit failed to write report file."
        }

        alert.addButton(withTitle: "OK")
        alert.runModal()
    }

    @objc
    private func quit() {
        NSApp.terminate(nil)
    }
}
