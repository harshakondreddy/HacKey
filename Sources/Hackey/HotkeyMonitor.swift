import AppKit
import Carbon.HIToolbox
import Foundation
import HackeyCore

/// Global keyboard capture through a `CGEventTap`, which (unlike an `NSEvent`
/// global monitor) can stop keys from reaching the frontmost app.
/// `@unchecked Sendable`: only ever touched on the main thread.
final class HotkeyMonitor: @unchecked Sendable {
    private let onKey: @MainActor (KeyPress) -> Bool
    private let onMouseDown: @MainActor () -> Void
    private let onOptionTap: @MainActor () -> Void
    private var tap = ModifierTap()
    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var retryTimer: Timer?
    /// Keys whose key-down was swallowed, so the key-up is swallowed too.
    private var swallowed: Set<UInt16> = []
    /// Ordinary keys currently down, for shortcuts made of several keys.
    private var down: Set<UInt16> = []
    private let onKeyUp: @MainActor (UInt16) -> Void

    init(onKey: @escaping @MainActor (KeyPress) -> Bool, onMouseDown: @escaping @MainActor () -> Void,
         onOptionTap: @escaping @MainActor () -> Void,
         onKeyUp: @escaping @MainActor (UInt16) -> Void) {
        self.onKeyUp = onKeyUp
        self.onKey = onKey
        self.onMouseDown = onMouseDown
        self.onOptionTap = onOptionTap
    }

    @MainActor
    func start() {
        watchPermission()
        if createTap() {
            return
        }
        retry()
    }

    /// A tap left behind after Accessibility is revoked can freeze the mouse and keyboard.
    private var watchdog: Timer?

    @MainActor
    private func watchPermission() {
        watchdog = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.eventTap != nil, !AXIsProcessTrusted() else { return }
                self.removeTap()
                self.onMouseDown()
                self.retry()
            }
        }
    }

    private func removeTap() {
        if let eventTap {
            CGEvent.tapEnable(tap: eventTap, enable: false)
            CFMachPortInvalidate(eventTap)
        }
        if let runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), runLoopSource, .commonModes)
        }
        eventTap = nil
        runLoopSource = nil
        swallowed = []
        down = []
    }

    @MainActor
    private func retry() {
        // The tap needs Accessibility permission, which may be granted after launch.
        print("[Hackey] waiting for Accessibility permission")
        retryTimer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.createTap() else { return }
                self.retryTimer?.invalidate()
                self.retryTimer = nil
            }
        }
    }

    private func createTap() -> Bool {
        let types: [CGEventType] = [.keyDown, .keyUp, .leftMouseDown, .rightMouseDown, .otherMouseDown, .scrollWheel, .flagsChanged]
        let mask = types.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }

        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: { _, type, cgEvent, refcon in
                guard let refcon else {
                    return Unmanaged.passUnretained(cgEvent)
                }
                let monitor = Unmanaged<HotkeyMonitor>.fromOpaque(refcon).takeUnretainedValue()
                return monitor.handle(type: type, event: cgEvent)
                    ? nil : Unmanaged.passUnretained(cgEvent)
            },
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else {
            return false
        }

        eventTap = tap
        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        runLoopSource = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        print("[Hackey] ready")
        return true
    }

    /// Returns true to block the event. Runs on the main run loop.
    private func handle(type: CGEventType, event: CGEvent) -> Bool {
        switch type {
        case .flagsChanged:
            var modifiers: Modifiers = []
            if event.flags.contains(.maskCommand) { modifiers.insert(.command) }
            if event.flags.contains(.maskShift) { modifiers.insert(.shift) }
            if event.flags.contains(.maskAlternate) { modifiers.insert(.option) }
            if event.flags.contains(.maskControl) { modifiers.insert(.control) }
            // Option pressed while another key is still down is part of typing, not a tap.
            if tap.change(to: modifiers, at: ProcessInfo.processInfo.systemUptime) {
                let handler = onOptionTap
                // Not inside the tap callback: opening Click mode starts a scan.
                DispatchQueue.main.async { MainActor.assumeIsolated { handler() } }
            }
            return false
        case .scrollWheel, .otherMouseDown:
            tap.interrupt()
            return false
        case .tapDisabledByTimeout, .tapDisabledByUserInput:
            // Releases were missed while disabled.
            swallowed = []
            down = []
            if let eventTap {
                CGEvent.tapEnable(tap: eventTap, enable: true)
            }
            return false
        case .leftMouseDown, .rightMouseDown:
            tap.interrupt()
            // Our own synthetic click must not end the mode (continuous mode keeps going).
            if event.getIntegerValueField(.eventSourceUserData) == InteractionPerformer.marker { return false }
            let handler = onMouseDown
            MainActor.assumeIsolated { handler() }
            return false
        case .keyUp:
            if event.getIntegerValueField(.eventSourceUserData) == InteractionPerformer.marker { return false }
            let code = UInt16(event.getIntegerValueField(.keyboardEventKeycode))
            down.remove(code)
            let handler = onKeyUp
            MainActor.assumeIsolated { handler(code) }
            return swallowed.remove(code) != nil
        case .keyDown:
            // Arrow keys HacKey itself sends must pass straight through.
            if event.getIntegerValueField(.eventSourceUserData) == InteractionPerformer.marker { return false }
            tap.interrupt()
            guard var press = Self.press(from: event) else {
                return false
            }
            // Several-key shortcuts need a modifier, so plain typing also clears anything left stale.
            if press.modifiers.isEmpty { down = [] }
            press = KeyPress(key: press.key, keyCode: press.keyCode, modifiers: press.modifiers, isRepeat: press.isRepeat,
                             held: down.subtracting([press.keyCode]), latin: press.latin)
            down.insert(press.keyCode)
            let handler = onKey
            let consumed = MainActor.assumeIsolated { handler(press) }
            if consumed {
                swallowed.insert(press.keyCode)
                return true
            }
            // Repeats of a swallowed key (Return or Esc held a moment) must not reach the app.
            if press.isRepeat { return swallowed.contains(press.keyCode) }
            swallowed.remove(press.keyCode)
            return false
        default:
            return false
        }
    }

    /// The letter this key types on the Latin layout macOS keeps for shortcuts, for Cyrillic, Greek and the like.
    private static func latinCharacter(_ code: UInt16) -> String? {
        guard let source = TISCopyCurrentASCIICapableKeyboardLayoutInputSource()?.takeRetainedValue(),
              let pointer = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        let data = Unmanaged<CFData>.fromOpaque(pointer).takeUnretainedValue() as Data
        var dead: UInt32 = 0, length = 0
        var characters = [UniChar](repeating: 0, count: 4)
        let status = data.withUnsafeBytes { bytes -> OSStatus in
            guard let layout = bytes.bindMemory(to: UCKeyboardLayout.self).baseAddress else { return -1 }
            return UCKeyTranslate(layout, code, UInt16(kUCKeyActionDisplay), 0, UInt32(LMGetKbdType()),
                                  OptionBits(kUCKeyTranslateNoDeadKeysMask), &dead, characters.count, &length, &characters)
        }
        return status == noErr && length > 0 ? String(utf16CodeUnits: characters, count: length).lowercased() : nil
    }

    private static func press(from cgEvent: CGEvent) -> KeyPress? {
        guard let event = NSEvent(cgEvent: cgEvent) else {
            return nil
        }
        var modifiers: Modifiers = []
        if event.modifierFlags.contains(.command) { modifiers.insert(.command) }
        if event.modifierFlags.contains(.shift) { modifiers.insert(.shift) }
        if event.modifierFlags.contains(.option) { modifiers.insert(.option) }
        if event.modifierFlags.contains(.control) { modifiers.insert(.control) }
        let key = event.charactersIgnoringModifiers?.lowercased() ?? ""
        let nonLatin = key.unicodeScalars.first.map { $0.value > 0x24F && !(0xF700...0xF8FF).contains($0.value) } ?? false
        return KeyPress(
            key: key,
            keyCode: event.keyCode,
            modifiers: modifiers,
            isRepeat: event.isARepeat,
            latin: nonLatin ? latinCharacter(event.keyCode) : nil
        )
    }

    deinit {
        retryTimer?.invalidate()
        watchdog?.invalidate()
        removeTap()
    }
}
