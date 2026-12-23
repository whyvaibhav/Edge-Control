// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "EdgeControl",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(name: "EdgeControl", targets: ["EdgeControl"])
    ],
    targets: [
        .executableTarget(
            name: "EdgeControl",
            path: "Sources",
            swiftSettings: [
                .unsafeFlags(["-parse-as-library"])
            ],
            linkerSettings: [
                .linkedFramework("Cocoa"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("IOKit"),
                .linkedFramework("CoreAudio"),
                .linkedFramework("AudioToolbox"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("ApplicationServices"),
                .linkedFramework("ServiceManagement"),
                .linkedFramework("QuartzCore")
            ]
        ),
        .testTarget(
            name: "EdgeControlTests",
            dependencies: ["EdgeControl"],
            path: "Tests/EdgeControlTests"
        )
    ]
)
