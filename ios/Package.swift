// swift-tools-version:5.5
import PackageDescription

let package = Package(
    name: "Drop",
    platforms: [
        .iOS(.v15)
    ],
    products: [
        .library(
            name: "Drop",
            targets: ["Drop"]
        ),
    ],
    dependencies: [],
    targets: [
        .target(
            name: "Drop",
            dependencies: [],
            path: "Sources"
        ),
        .testTarget(
            name: "DropTests",
            dependencies: ["Drop"],
            path: "Tests"
        ),
    ]
)