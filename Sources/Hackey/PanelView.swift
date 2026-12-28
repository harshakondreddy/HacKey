import AppKit
import HackeyCore
import IOKit.hid
import ServiceManagement
import SwiftUI

typealias AppSettings = HackeyCore.Settings

/// What the menu-bar panel shows. Every edit goes through the coordinator, which saves it.
@MainActor
final class PanelModel: ObservableObject {
    @Published var settings: AppSettings
    @Published var recording: HackeyCoordinator.ShortcutSlot?
    @Published var trusted = true
    @Published var launchAtLogin = false
    @Published var frontApp: (id: String, name: String)?
    @Published var unneededPermissions: [String] = []
    /// Measured height of the scrolling part of the panel.
    @Published var contentHeight: CGFloat = 600
    /// What fits under the menu bar of the screen the panel opened on.
    @Published var maxContentHeight: CGFloat = 600
    @Published var recordingHint: String?

    private let coordinator: HackeyCoordinator
    var openPermissionHelp: () -> Void = {}
    var checkForUpdates: () -> Void = {}

    init(coordinator: HackeyCoordinator) {
        self.coordinator = coordinator
        settings = coordinator.settings
    }

    func refresh(frontApp app: (id: String, name: String)?) {
        settings = coordinator.settings
        recording = coordinator.recordingSlot
        recordingHint = coordinator.recordingHint
        trusted = coordinator.isTrusted
        launchAtLogin = SMAppService.mainApp.status == .enabled
        frontApp = app
        var extra: [String] = []
        if CGPreflightScreenCaptureAccess() { extra.append("Screen Recording") }
        if IOHIDCheckAccess(kIOHIDRequestTypeListenEvent) == kIOHIDAccessTypeGranted { extra.append("Input Monitoring") }
        unneededPermissions = extra
    }

    func change(_ edit: (inout AppSettings) -> Void) {
        var updated = coordinator.settings
        edit(&updated)
        coordinator.update(updated)
        settings = coordinator.settings
    }

    func record(_ slot: HackeyCoordinator.ShortcutSlot) {
        coordinator.recordingSlot = recording == slot ? nil : slot
        recording = coordinator.recordingSlot
    }

    func setLaunchAtLogin(_ on: Bool) {
        // Only works from the packaged app; a bare executable throws.
        var problem: String?
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            problem = "\(error.localizedDescription) (\((error as NSError).domain) \((error as NSError).code))"
            print("[Hackey] launch at login failed: \(error)")
        }
        let status = SMAppService.mainApp.status
        launchAtLogin = status == .enabled
        // Turned off by the user in System Settings earlier: only they can allow it again, so take them there.
        if on, status == .requiresApproval {
            SMAppService.openSystemSettingsLoginItems()
        } else if on != launchAtLogin {
            // Never let the switch just flip back without saying why.
            let alert = NSAlert()
            alert.messageText = on ? "HacKey could not be set to open at login" : "HacKey could not be removed from login items"
            alert.informativeText = "\(problem ?? "macOS gave no reason (status \(status.rawValue)).")\n\nRunning from: \(Bundle.main.bundlePath)"
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
        }
    }

    func restoreDefaults() {
        var restored = AppSettings()
        restored.ignoredBundleIDs = settings.ignoredBundleIDs
        coordinator.update(restored)
        settings = coordinator.settings
    }
}

struct PanelView: View {
    @ObservedObject var model: PanelModel
    var quit: () -> Void

    private static let speeds: [(String, Int32)] = [("Slow", 20), ("Normal", 42), ("Fast", 80), ("Very fast", 150)]
    private let defaults = AppSettings()
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast

    /// The system's secondary grey is under 4.5:1 at this size; these are above it in both looks.
    private var secondaryText: Color {
        if contrast == .increased { return .primary }
        return Color(white: scheme == .dark ? 0.75 : 0.29)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Divider()
            // Tall panels scroll on small screens instead of running off the bottom.
            ScrollView(.vertical, showsIndicators: true) {
            VStack(alignment: .leading, spacing: 14) {
                Picker("Appearance", selection: Binding(get: { model.settings.appearance }, set: { v in model.change { $0.appearance = v } })) {
                    ForEach(AppearanceMode.allCases, id: \.self) { Text($0 == .system ? "System" : $0.title).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .accessibilityLabel("Appearance")
                section("Click mode") {
                    shortcutRow("Shortcut", icon: "cursorarrow.click", slot: .click, combo: model.settings.clickPrimary, fallback: defaults.clickPrimary)
                    if model.recording == .click { recordingNote }
                    toggleRow("Use Option key for HacKey", icon: "option", caption: "Press Option by itself to show the letters. Press it again to hide them.",
                              isOn: Binding(get: { model.settings.optionTapClick }, set: { on in model.change { $0.optionTapClick = on } }))
                    toggleRow("Search by name", icon: "magnifyingglass", caption: "Type a name to jump to it. Off: only the letter labels work.",
                              isOn: Binding(get: { !model.settings.labelsOnlyMode }, set: { on in model.change { $0.labelsOnlyMode = !on } }))
                    toggleRow("Press Return to click", icon: "return", caption: "Off: HacKey clicks by itself when one match is left and you stop typing. ⇧Return always right-clicks.",
                              isOn: Binding(get: { model.settings.returnToClick }, set: { on in model.change { $0.returnToClick = on } }))
                    toggleRow("Continuous mode", icon: "repeat", caption: "Stay in Click mode after each click or app switch, until Esc.",
                              isOn: Binding(get: { model.settings.continuousMode }, set: { on in model.change { $0.continuousMode = on } }))
                }
                // Hidden unless switched on in settings.json (`scrollModeEnabled`).
                if model.settings.scrollModeEnabled {
                    section("Scroll mode") {
                        shortcutRow("Shortcut", icon: "arrow.up.and.down", slot: .scroll, combo: model.settings.scroll, fallback: defaults.scroll)
                        if model.recording == .scroll { recordingNote }
                        pickerRow("Scroll keys", icon: "keyboard", selection: Binding(get: { model.settings.scrollKeys }, set: { v in model.change { $0.scrollKeys = v } })) {
                            ForEach(ScrollKeys.allCases, id: \.self) { Text($0.title).tag($0) }
                        }
                        speedRow
                        note("Arrow keys always scroll. Hold ⇧ to go ten times faster.")
                    }
                }
                section("Scrolling") {
                    toggleRow("Scroll while typing", icon: "arrow.up.arrow.down", caption: nil,
                              isOn: Binding(get: { model.settings.typingScrollEnabled }, set: { on in model.change { $0.typingScrollEnabled = on } }))
                    if model.settings.typingScrollEnabled {
                        if !model.settings.scrollModeEnabled { speedRow }
                        pickerRow("Hold", icon: "command", selection: Binding(get: { model.settings.typingScrollHold }, set: { v in model.change { $0.typingScrollHold = v } })) {
                            ForEach(ScrollHold.allCases, id: \.self) { Text($0.title).tag($0) }
                        }
                        if model.settings.typingScrollHold == .custom {
                            shortcutRow("Scroll up", icon: "arrow.up", slot: .scrollUp, combo: model.settings.typingScrollUp, fallback: defaults.typingScrollUp)
                            shortcutRow("Scroll down", icon: "arrow.down", slot: .scrollDown, combo: model.settings.typingScrollDown, fallback: defaults.typingScrollDown)
                            note(model.recording == .scrollUp || model.recording == .scrollDown
                                 ? model.recordingHint ?? "Hold ⌘, ⌥ or ⌃, press one key, then let go."
                                 : "These scroll under the pointer. Other apps no longer get them.")
                        } else {
                        pickerRow("Press", icon: "textformat.abc", selection: Binding(get: { model.settings.typingScrollKeys }, set: { v in model.change { $0.typingScrollKeys = v } })) {
                            ForEach(ScrollKeys.allCases, id: \.self) { Text($0.title).tag($0) }
                        }
                        note("Hold \(model.settings.typingScrollHold.title) and press \(model.settings.typingScrollKeys.letters.map { $0.uppercased() }.joined(separator: " ")) to scroll ↑ ← ↓ → under the pointer.\(model.settings.typingScrollHold.modifiers.contains(.shift) ? "" : " Add ⇧ to go faster.") Other apps no longer get these keys.")
                        }
                    }
                }
                section("Arrow keys while typing") {
                    toggleRow("Use letters as arrow keys", icon: "arrow.left.arrow.right", caption: nil,
                              isOn: Binding(get: { model.settings.arrowLayerEnabled }, set: { on in model.change { $0.arrowLayerEnabled = on } }))
                    if model.settings.arrowLayerEnabled {
                        pickerRow("Hold", icon: "option", selection: Binding(get: { model.settings.arrowHold }, set: { v in model.change { $0.arrowHold = v } })) {
                            ForEach(ArrowHold.allCases, id: \.self) { Text($0.title).tag($0) }
                        }
                        pickerRow("Press", icon: "textformat.abc", selection: Binding(get: { model.settings.arrowKeys }, set: { v in model.change { $0.arrowKeys = v } })) {
                            ForEach(ScrollKeys.allCases, id: \.self) { Text($0.title).tag($0) }
                        }
                        note(arrowNote)
                        let taken = model.settings.arrowKeysTakenByScroll
                        if !taken.isEmpty {
                            note("⚠︎ Scroll while typing also uses \(taken.map { $0.uppercased() }.joined(separator: " ")), so those combinations scroll instead. Pick another Hold there to keep both.")
                        }
                    }
                    toggleRow("Caps Lock works as Option", icon: "capslock", caption: "Option under your left little finger. Normal again when you turn this off or quit HacKey.",
                              isOn: Binding(get: { model.settings.capsLockAsOption }, set: { on in model.change { $0.capsLockAsOption = on } }))
                }
                section("General") {
                    pickerRow("Label size", icon: "textformat.size", selection: Binding(get: { model.settings.labelSize }, set: { v in model.change { $0.labelSize = v } })) {
                        ForEach(LabelSize.allCases, id: \.self) { Text($0.title).tag($0) }
                    }
                    toggleRow("Open at login", icon: "power", caption: nil, isOn: Binding(get: { model.launchAtLogin }, set: { model.setLaunchAtLogin($0) }))
                    if let app = model.frontApp {
                        let ignored = model.settings.ignoredBundleIDs.contains(app.id)
                        toggleRow("Turn off in \(app.name)", icon: "nosign", caption: nil, isOn: Binding(get: { ignored }, set: { on in
                            model.change { if on { $0.ignoredBundleIDs.insert(app.id) } else { $0.ignoredBundleIDs.remove(app.id) } }
                        }))
                    }
                }
            }
            .padding(16)
            .background(GeometryReader { proxy in
                Color.clear
                    .onAppear { model.contentHeight = proxy.size.height }
                    .onChange(of: proxy.size.height) { model.contentHeight = $0 }
            })
            }
            .frame(height: min(model.contentHeight, model.maxContentHeight))
            Divider()
            footer
        }
        .frame(width: 360)
        // Opaque: the popover's own material lets a light wallpaper wash everything out.
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var recordingNote: some View {
        note(model.recordingHint ?? "Hold the modifiers, press up to 3 keys together, then let go.")
    }

    private var speedRow: some View {
        pickerRow("Speed", icon: "speedometer", selection: Binding(get: { model.settings.scrollSpeed }, set: { v in model.change { $0.scrollSpeed = v } })) {
            ForEach(Self.speeds, id: \.1) { Text($0.0).tag($0.1) }
            if !Self.speeds.contains(where: { $0.1 == model.settings.scrollSpeed }) {
                Text("Custom (\(model.settings.scrollSpeed))").tag(model.settings.scrollSpeed)
            }
        }
    }

    private var arrowNote: String {
        let keys = model.settings.arrowKeys.letters.map { $0.uppercased() }.joined(separator: " ")
        let hold = model.settings.arrowHold
        var text = "Hold \(hold.title) and press \(keys) for ↑ ← ↓ →. Add ⇧ to select text."
        let combos = model.settings.arrowKeys.letters.map { hold == .command ? "⌘" + $0.uppercased() : "⌥" + $0.uppercased() }.joined(separator: ", ")
        if hold == .command { text += " This replaces \(combos) in other apps." }
        if hold == .option { text += " \(combos) stop typing their special characters." }
        return text
    }

    // MARK: Pieces

    private var header: some View {
        HStack(spacing: 10) {
            Image(nsImage: AppIcon.image(size: 36, template: false)).resizable().frame(width: 36, height: 36)
            VStack(alignment: .leading, spacing: 1) {
                Text("HacKey").font(.headline)
                Text("Click and scroll with the keyboard").font(.caption).foregroundStyle(secondaryText)
            }
            Spacer()
        }
        .padding(.horizontal, 16).padding(.vertical, 12)
    }

    private var footer: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: model.trusted ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                    .foregroundStyle(model.trusted ? .green : .orange)
                Text(model.trusted ? "Accessibility allowed. It is the only permission HacKey needs." : "Accessibility is not allowed yet. HacKey needs it to work.")
                    .font(.caption).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                if !model.trusted { Button("Allow…") { model.openPermissionHelp() } }
            }
            if !model.unneededPermissions.isEmpty {
                note("\(model.unneededPermissions.joined(separator: " and ")) \(model.unneededPermissions.count > 1 ? "are" : "is") on for HacKey but not needed. You can turn \(model.unneededPermissions.count > 1 ? "them" : "it") off in System Settings.")
            }
            HStack {
                Text("Version \(Updater.currentVersion)").font(.caption).foregroundStyle(secondaryText)
                Spacer()
                Button("Check for Updates") { model.checkForUpdates() }
            }
            HStack {
                Button("Restore defaults") { model.restoreDefaults() }
                Spacer()
                Button("Quit HacKey", action: quit)
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 12)
    }

    private func section<Content: View>(_ title: String, @ViewBuilder _ content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title.uppercased()).font(.caption2.weight(.semibold)).foregroundStyle(secondaryText).padding(.leading, 4)
            VStack(alignment: .leading, spacing: 10) { content() }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(card)
        }
    }

    /// A soft glass-like card: a translucent fill with a light edge, in both appearances.
    // shortcut: Apple's real Liquid Glass (macOS 26+ `glassEffect`) is not used yet; it can't be checked without screenshots.
    private var card: some View {
        let shape = RoundedRectangle(cornerRadius: 14, style: .continuous)
        let ink = scheme == .dark ? Color.white : Color.black
        return shape.fill(ink.opacity(scheme == .dark ? 0.07 : 0.045))
            .overlay(shape.strokeBorder(ink.opacity(contrast == .increased ? 0.5 : 0.12), lineWidth: 1))
    }

    private func iconBadge(_ name: String) -> some View {
        Image(systemName: name).font(.system(size: 11, weight: .semibold)).foregroundStyle(.white)
            .frame(width: 22, height: 22)
            .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Color.accentColor.gradient))
            .accessibilityHidden(true)
    }

    private func note(_ text: String) -> some View {
        Text(text).font(.caption).foregroundStyle(secondaryText).fixedSize(horizontal: false, vertical: true)
    }

    private func toggleRow(_ title: String, icon: String, caption: String?, isOn: Binding<Bool>) -> some View {
        HStack(alignment: .top, spacing: 10) {
            iconBadge(icon)
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                if let caption { note(caption) }
            }
            Spacer(minLength: 8)
            Toggle(title, isOn: isOn).labelsHidden().toggleStyle(.switch).controlSize(.small)
        }
    }

    private func pickerRow<V: Hashable, Content: View>(_ title: String, icon: String, selection: Binding<V>, @ViewBuilder _ content: () -> Content) -> some View {
        HStack(spacing: 10) {
            iconBadge(icon)
            Text(title)
            Spacer(minLength: 8)
            Picker(title, selection: selection, content: content).labelsHidden().pickerStyle(.menu).fixedSize()
        }
    }

    private static func spokenName(_ slot: HackeyCoordinator.ShortcutSlot) -> String {
        switch slot {
        case .click: return "Click mode"
        case .scroll: return "Scroll mode"
        case .scrollUp: return "Scroll up"
        case .scrollDown: return "Scroll down"
        }
    }

    private func shortcutRow(_ title: String, icon: String, slot: HackeyCoordinator.ShortcutSlot, combo: KeyCombo, fallback: KeyCombo) -> some View {
        HStack(spacing: 10) {
            iconBadge(icon)
            Text(title)
            Spacer(minLength: 8)
            if combo.display != fallback.display {
                Button { model.change {
                    switch slot {
                    case .click: $0.clickPrimary = fallback
                    case .scroll: $0.scroll = fallback
                    case .scrollUp: $0.typingScrollUp = fallback
                    case .scrollDown: $0.typingScrollDown = fallback
                    }
                } } label: {
                    Image(systemName: "arrow.counterclockwise")
                }
                .buttonStyle(.borderless).help("Back to \(fallback.display)").accessibilityLabel("Reset \(Self.spokenName(slot)) shortcut")
            }
            Button(model.recording == slot ? "Press keys… (Esc cancels)" : combo.display) { model.record(slot) }
                .accessibilityLabel("\(Self.spokenName(slot)) shortcut")
                // Keys are captured by the event tap, which does not exist without the permission.
                .disabled(!model.trusted)
        }
    }
}
