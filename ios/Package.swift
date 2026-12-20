// swift-tools-version:5.5
import PackageDescription

let package = Package(
    name: "AirdropClone",
    platforms: [
        .iOS(.v15)
    ],
    products: [
        .library(
            name: "AirdropClone",
            targets: ["AirdropClone"]
        ),
    ],
    dependencies: [],
    targets: [
        .target(
            name: "AirdropClone",
            dependencies: [],
            path: "Sources"
        ),
        .testTarget(
            name: "AirdropCloneTests",
            dependencies: ["AirdropClone"],
            path: "Tests"
        ),
    ]
)