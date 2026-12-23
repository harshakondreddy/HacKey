// swift-tools-version: 6.3
import PackageDescription

var targets: [Target] = [
    .target(name: "HackeyCore"),
    .testTarget(name: "HackeyCoreTests", dependencies: ["HackeyCore"]),
]

// The app and the end-to-end harness need AppKit; HackeyCore builds anywhere.
#if os(macOS)
targets += [
    .executableTarget(name: "Hackey", dependencies: ["HackeyCore"]),
    .executableTarget(name: "HackeyE2E"),
]
#endif

let package = Package(
    name: "Hackey",
    platforms: [.macOS(.v13)],
    targets: targets,
    swiftLanguageModes: [.v6]
)
