import AppKit
import CryptoKit
import HackeyCore
import Security

/// "Check for Updates": downloads the latest GitHub release, checks it, swaps the app and relaunches.
/// This is HacKey's only network use, and only when asked.
@MainActor
final class Updater {
    struct Release: Decodable {
        struct Asset: Decodable {
            let name: String
            let browser_download_url: URL
        }
        let tag_name: String
        let assets: [Asset]
    }

    struct Failure: LocalizedError {
        let errorDescription: String?
        init(_ text: String) { errorDescription = text }
    }

    private static var feed: URL {
        #if DEBUG
        // Test builds only, so the update can be exercised against local files.
        if let override = ProcessInfo.processInfo.environment["HACKEY_UPDATE_FEED"], let url = URL(string: override) { return url }
        #endif
        return URL(string: "https://api.github.com/repos/harshakondreddy/HacKey/releases/latest")!
    }

    static var currentVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
    }

    private static func download(_ url: URL) async throws -> Data {
        var request = URLRequest(url: url)
        request.cachePolicy = .reloadIgnoringLocalCacheData
        let (data, response) = try await URLSession.shared.data(for: request)
        if let http = response as? HTTPURLResponse, http.statusCode != 200 {
            throw Failure("The download server answered \(http.statusCode).")
        }
        return data
    }

    /// nil when this is already the newest version.
    func check() async throws -> Release? {
        let release = try JSONDecoder().decode(Release.self, from: try await Self.download(Self.feed))
        return Version.isNewer(release.tag_name, than: Self.currentVersion) ? release : nil
    }

    /// Replaces the running app with the release's app, then relaunches it.
    func install(_ release: Release) async throws {
        let app = Bundle.main.bundleURL
        guard app.pathExtension == "app" else { throw Failure("This copy is not an app bundle; update it from the source.") }
        guard !app.path.contains("/AppTranslocation/"), FileManager.default.isWritableFile(atPath: app.deletingLastPathComponent().path) else {
            throw Failure("Move HacKey to the Applications folder, open it from there, then check again.")
        }
        guard let zip = release.assets.first(where: { $0.name.hasSuffix(".zip") }),
              let sums = release.assets.first(where: { $0.name == "SHA256SUMS" }) else {
            throw Failure("Release \(release.tag_name) has no download yet. Try again in a few minutes.")
        }
        let data = try await Self.download(zip.browser_download_url)
        let listed = String(decoding: try await Self.download(sums.browser_download_url), as: UTF8.self)
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard listed.split(separator: "\n").contains(where: { $0.hasPrefix(digest) && $0.hasSuffix(zip.name) }) else {
            throw Failure("The download does not match its checksum.")
        }

        let folder = try FileManager.default.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: app, create: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let archive = folder.appendingPathComponent("update.zip")
        try data.write(to: archive)
        try Self.run("/usr/bin/ditto", ["-x", "-k", archive.path, folder.path])
        let fresh = folder.appendingPathComponent("HacKey.app")
        guard Bundle(url: fresh)?.bundleIdentifier == Bundle.main.bundleIdentifier else { throw Failure("The download is not HacKey.") }
        try Self.verify(fresh, against: app)
        _ = try FileManager.default.replaceItemAt(app, withItemAt: fresh)
        Self.relaunch(app)
    }

    /// The new app must be intact, and when this one is signed with a certificate, signed with the same one.
    private static func verify(_ fresh: URL, against current: URL) throws {
        var newCode: SecStaticCode?, oldCode: SecStaticCode?
        guard SecStaticCodeCreateWithPath(fresh as CFURL, [], &newCode) == errSecSuccess, let newCode,
              SecStaticCodeCheckValidity(newCode, SecCSFlags(rawValue: kSecCSCheckAllArchitectures), nil) == errSecSuccess else {
            throw Failure("The downloaded app's signature is broken.")
        }
        var requirement: SecRequirement?, text: CFString?
        guard SecStaticCodeCreateWithPath(current as CFURL, [], &oldCode) == errSecSuccess, let oldCode,
              SecCodeCopyDesignatedRequirement(oldCode, [], &requirement) == errSecSuccess, let requirement,
              SecRequirementCopyString(requirement, [], &text) == errSecSuccess, let text else { return }
        // Ad-hoc builds are identified by their own hash, which no update can match.
        guard (text as String).contains("certificate") else { return }
        guard SecStaticCodeCheckValidity(newCode, [], requirement) == errSecSuccess else {
            throw Failure("The update is not signed with the same certificate as this copy, so it was not installed.")
        }
    }

    private static func run(_ tool: String, _ arguments: [String]) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = arguments
        try process.run()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw Failure("Could not unpack the update.") }
    }

    /// A small shell waits for this process to exit, then opens the new app.
    private static func relaunch(_ app: URL) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-c", "while /bin/kill -0 \"$1\" 2>/dev/null; do /bin/sleep 0.2; done; /usr/bin/open \"$0\"",
                             app.path, String(ProcessInfo.processInfo.processIdentifier)]
        try? process.run()
        NSApp.terminate(nil)
    }
}
