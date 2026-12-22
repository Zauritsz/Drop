// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Drop",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [.library(name: "Drop", targets: ["Drop"])],
    targets: [
        .target(name: "DropCore"),                          // network and files, no screen
        .target(name: "Drop", dependencies: ["DropCore"]),  // the app
        .testTarget(name: "DropCoreTests", dependencies: ["DropCore"]),
    ],
    swiftLanguageModes: [.v5]
)
