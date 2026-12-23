import AppKit
import Foundation
import HackeyCore

/// Global keyboard capture through a `CGEventTap`, which (unlike an `NSEvent`
/// global monitor) can stop keys from reaching the frontmost app.
/// `@unchecked Sendable`: only ever touched on the main thread.
final class HotkeyMonitor: @unchecked Sendable {
    private let onKey: @MainActor (KeyPress) -> Bool
    private let onMouseDown: @MainActor () -> Void
    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var retryTimer: Timer?
    /// Keys whose key-down was swallowed, so the key-up is swallowed too.
    private var swallowed: Set<UInt16> = []

    init(onKey: @escaping @MainActor (KeyPress) -> Bool, onMouseDown: @escaping @MainActor () -> Void) {
        self.onKey = onKey
        self.onMouseDown = onMouseDown
    }

    @MainActor
    func start() {
        if createTap() {
            return
        }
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
        let types: [CGEventType] = [.keyDown, .keyUp, .leftMouseDown, .rightMouseDown]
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
        case .tapDisabledByTimeout, .tapDisabledByUserInput:
            if let eventTap {
                CGEvent.tapEnable(tap: eventTap, enable: true)
            }
            return false
        case .leftMouseDown, .rightMouseDown:
            // Our own synthetic click must not end the mode (continuous mode keeps going).
            if event.getIntegerValueField(.eventSourceUserData) == InteractionPerformer.marker { return false }
            let handler = onMouseDown
            MainActor.assumeIsolated { handler() }
            return false
        case .keyUp:
            return swallowed.remove(UInt16(event.getIntegerValueField(.keyboardEventKeycode))) != nil
        case .keyDown:
            guard let press = Self.press(from: event) else {
                return false
            }
            let handler = onKey
            let consumed = MainActor.assumeIsolated { handler(press) }
            if consumed {
                swallowed.insert(press.keyCode)
            }
            return consumed
        default:
            return false
        }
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
        return KeyPress(
            key: event.charactersIgnoringModifiers?.lowercased() ?? "",
            keyCode: event.keyCode,
            modifiers: modifiers,
            isRepeat: event.isARepeat
        )
    }

    deinit {
        retryTimer?.invalidate()
        if let eventTap {
            CGEvent.tapEnable(tap: eventTap, enable: false)
        }
        if let runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), runLoopSource, .commonModes)
        }
    }
}
