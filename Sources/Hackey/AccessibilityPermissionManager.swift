import ApplicationServices
import Foundation

@MainActor
final class AccessibilityPermissionManager {
    func ensurePermission() {
        let options = ["AXTrustedCheckOptionPrompt": true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    func isTrusted(for bundleID: String?) -> Bool {
        // Older SDKs lack the per-app option; Swift 6.4.4 ships with the 27.3 SDK.
        #if compiler(>=6.4.4)
        if #available(macOS 27.3, *), let bundleID {
            // AXIsProcessTrusted() is also true when only some other app is allowed.
            let options = [kAXTrustedCheckOptionTargetBundleIdentifier: bundleID] as CFDictionary
            return AXIsProcessTrustedWithOptions(options)
        }
        #endif
        return AXIsProcessTrusted()
    }
}
