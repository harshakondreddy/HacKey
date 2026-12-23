import AppKit
import HackeyCore
import ServiceManagement
import SwiftUI

typealias AppSettings = HackeyCore.Settings

@MainActor
final class SettingsModel: ObservableObject {
    @Published var settings: AppSettings {
        didSet { if settings != oldValue { coordinator.update(settings) } }
    }
    @Published var trusted: Bool
    @Published var launchAtLogin: Bool

    private let coordinator: HackeyCoordinator

    init(coordinator: HackeyCoordinator) {
        self.coordinator = coordinator
        settings = coordinator.settings
        trusted = coordinator.isTrusted
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    func refresh() {
        settings = coordinator.settings
        trusted = coordinator.isTrusted
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    func setLaunchAtLogin(_ on: Bool) {
        // Only works from the packaged .app; a bare executable throws.
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            print("[Hackey] launch at login failed: \(error)")
        }
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    func setRecording(_ recording: Bool) {
        coordinator.isRecordingShortcut = recording
    }
}

struct SettingsView: View {
    @ObservedObject var model: SettingsModel

    var body: some View {
        Form {
            Section("Shortcuts") {
                recorder("Click mode", \.clickPrimary)
                recorder("Click mode (second)", \.clickSecondary)
                recorder("Scroll mode", \.scroll)
                Text("Shortcuts need ⌘, ⌥ or ⌃ so they never swallow ordinary typing.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Behaviour") {
                Toggle("Search by name", isOn: Binding(
                    get: { !model.settings.labelsOnlyMode }, set: { model.settings.labelsOnlyMode = !$0 }
                ))
                .accessibilityLabel("Search by name")
                Text(model.settings.labelsOnlyMode
                     ? "Keystrokes only: type a badge's letters and it clicks at once."
                     : "Type part of a name, or a badge's letters, then press Return.")
                    .font(.caption).foregroundStyle(.secondary)
                Toggle("Stay active after a click (Esc to leave)", isOn: $model.settings.continuousMode)
                    .accessibilityLabel("Stay active after a click")
                Stepper(value: $model.settings.scrollSpeed, in: AppSettings.scrollSpeedRange, step: 6) {
                    Text("Scroll speed: \(model.settings.scrollSpeed) px per key")
                }
                Stepper(value: $model.settings.maxTargets, in: AppSettings.maxTargetsRange, step: 20) {
                    Text("Maximum labels: \(model.settings.maxTargets)")
                }
                Toggle("Open at login", isOn: Binding(get: { model.launchAtLogin }, set: model.setLaunchAtLogin))
                    .accessibilityLabel("Open at login")
            }
            Section("Permission") {
                HStack {
                    Image(systemName: model.trusted ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                        .foregroundStyle(model.trusted ? .green : .orange)
                    Text(model.trusted ? "Accessibility: allowed" : "Accessibility: not allowed yet")
                    Spacer()
                    if !model.trusted {
                        Button("Open System Settings") {
                            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                        }
                    }
                }
                Text("This is the only permission HacKey uses: it reads buttons and fields and sends your click.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .frame(width: 480, height: 660)
        .onAppear { model.refresh() }
        // The user comes back from System Settings after granting.
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            model.refresh()
        }
    }

    private func recorder(_ title: String, _ path: WritableKeyPath<AppSettings, KeyCombo>) -> some View {
        LabeledContent(title) {
            ShortcutRecorder(
                combo: Binding(get: { model.settings[keyPath: path] }, set: { model.settings[keyPath: path] = $0 }),
                onRecording: model.setRecording
            )
            .frame(width: 150, height: 24)
        }
    }
}

/// Click to record: the next key press with ⌘, ⌥ or ⌃ becomes the shortcut. Esc cancels.
struct ShortcutRecorder: NSViewRepresentable {
    @Binding var combo: KeyCombo
    var onRecording: (Bool) -> Void

    func makeNSView(context: Context) -> RecorderButton {
        let button = RecorderButton()
        button.bezelStyle = .rounded
        button.target = button
        button.action = #selector(RecorderButton.toggle)
        return button
    }

    func updateNSView(_ button: RecorderButton, context: Context) {
        button.onRecording = onRecording
        button.onCombo = { combo = $0 }
        button.combo = combo
    }
}

final class RecorderButton: NSButton {
    var combo = AppSettings().clickPrimary { didSet { refreshTitle() } }
    var onCombo: (KeyCombo) -> Void = { _ in }
    var onRecording: (Bool) -> Void = { _ in }
    private var monitor: Any?

    private func refreshTitle() {
        title = monitor == nil ? combo.display : "Type shortcut…"
    }

    @objc func toggle() {
        monitor == nil ? start() : stop()
    }

    private func start() {
        onRecording(true)
        // A local monitor sees ⌘-combos too, which a plain keyDown override would miss.
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            self?.record(event)
            return nil
        }
        refreshTitle()
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        onRecording(false)
        refreshTitle()
    }

    private func record(_ event: NSEvent) {
        if event.keyCode == KeyCode.escape { return stop() }
        var modifiers: Modifiers = []
        if event.modifierFlags.contains(.command) { modifiers.insert(.command) }
        if event.modifierFlags.contains(.shift) { modifiers.insert(.shift) }
        if event.modifierFlags.contains(.option) { modifiers.insert(.option) }
        if event.modifierFlags.contains(.control) { modifiers.insert(.control) }
        let candidate = KeyCombo(
            key: event.charactersIgnoringModifiers?.lowercased(), keyCode: event.keyCode, modifiers: modifiers
        )
        // Plain keys stay in recording mode so the user can try again.
        guard candidate.isSafeGlobalShortcut else { return NSSound.beep() }
        onCombo(candidate)
        stop()
    }
}
