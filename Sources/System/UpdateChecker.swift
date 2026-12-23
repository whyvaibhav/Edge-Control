import AppKit
import CryptoKit
import Foundation
import ServiceManagement

/// Commercial-style, zero-dependency software updater backed by official GitHub Releases.
/// Supports in-place bundle replacement and automatic relaunch, with DMG fallback for read-only locations.
public final class UpdateChecker: ObservableObject {
    public enum Status: Equatable {
        case idle
        case checking
        case upToDate(String)
        case available(version: String, zipURL: URL?, dmgURL: URL?, sha256: String?, pageURL: URL)
        case downloading(version: String, progress: Double)
        case installing(version: String)
        case downloaded(URL)
        case error(String)
    }

    private enum UpdateError: LocalizedError {
        case downloadFailed
        case missingChecksum
        case checksumMismatch
        case untrustedSource
        case extractionFailed(String)
        case bundleNotFound
        case invalidBundle(String)

        var errorDescription: String? {
            switch self {
            case .downloadFailed: return "Download failed — try again"
            case .missingChecksum: return "Update missing integrity checksum"
            case .checksumMismatch: return "Update verification failed"
            case .untrustedSource: return "Update source is not trusted"
            case .extractionFailed(let detail): return "Unpack failed: \(detail)"
            case .bundleNotFound: return "No app bundle found in update"
            case .invalidBundle(let detail): return "Invalid update: \(detail)"
            }
        }
    }

    private static let releaseRepo = "whyvaibhav/Edge-Control"
    private static let defaultBundleID = "com.whyvaibhav.edgecontrol"
    private static let allowedDownloadHosts: Set<String> = [
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    ]

    @Published public var status: Status = .idle

    public var currentVersion: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.2.0"
    }

    private var currentBundleID: String {
        Bundle.main.bundleIdentifier ?? Self.defaultBundleID
    }

    public init() {}

    /// Pure semantic version comparison ("1.2.0" > "1.1.9", ignores leading "v").
    public static func isNewer(remote: String, current: String) -> Bool {
        func parts(_ v: String) -> [Int] {
            let trimmed = v.trimmingCharacters(in: .whitespacesAndNewlines)
                .drop(while: { $0 == "v" || $0 == "V" })
            return trimmed.split(separator: ".").map { Int($0) ?? 0 }
        }
        let r = parts(remote)
        let c = parts(current)
        let n = max(r.count, c.count)
        for i in 0..<n {
            let rv = i < r.count ? r[i] : 0
            let cv = i < c.count ? c[i] : 0
            if rv != cv { return rv > cv }
        }
        return false
    }

    /// Parses GitHub asset digest strings like "sha256:abcdef...".
    public static func parseSHA256Digest(_ digest: String?) -> String? {
        guard let digest = digest?.trimmingCharacters(in: .whitespacesAndNewlines),
              !digest.isEmpty else { return nil }
        let lower = digest.lowercased()
        let hex = lower.hasPrefix("sha256:") ? String(lower.dropFirst("sha256:".count)) : lower
        guard hex.count == 64, hex.allSatisfy({ $0.isHexDigit }) else { return nil }
        return hex
    }

    /// Validates that a download URL uses HTTPS, targets an official GitHub release host,
    /// and carries the expected archive extension.
    public static func isAllowedDownloadURL(_ url: URL, expectedExtension: String) -> Bool {
        guard url.scheme?.lowercased() == "https",
              let host = url.host?.lowercased(),
              allowedDownloadHosts.contains(host) else {
            return false
        }
        let ext = url.pathExtension.lowercased()
        let name = url.lastPathComponent
        guard !name.isEmpty,
              name != ".",
              name != "..",
              !name.contains("/"),
              !name.contains("\\"),
              ext == expectedExtension.lowercased() else {
            return false
        }
        return true
    }

    /// Validates that a GitHub release page URL uses HTTPS on github.com.
    public static func isAllowedReleasePageURL(_ url: URL) -> Bool {
        url.scheme?.lowercased() == "https" && url.host?.lowercased() == "github.com"
    }

    /// Validates that `CFBundleExecutable` is a safe single path component.
    public static func isSafeExecutableName(_ name: String) -> Bool {
        guard !name.isEmpty,
              name != ".",
              name != "..",
              !name.contains("/"),
              !name.contains("\\"),
              !name.contains("\0") else {
            return false
        }
        return true
    }

    /// Returns true if the running `.app` bundle can be safely replaced in place.
    public static func canReplaceInPlace(appURL: URL, fileManager: FileManager = .default) -> Bool {
        let standardized = appURL.standardizedFileURL
        guard standardized.pathExtension == "app" else { return false }
        let path = standardized.path
        if path.hasPrefix("/Volumes/") || path.contains("/AppTranslocation/") {
            return false
        }
        let parentDir = standardized.deletingLastPathComponent()
        return fileManager.isWritableFile(atPath: parentDir.path)
    }

    /// Single-quotes a string for safe inclusion in a POSIX `/bin/sh` script.
    static func shellQuote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\"'\"'") + "'"
    }

    /// Generates the detached POSIX shell script that waits for `pid` to exit,
    /// atomically swaps `targetApp` with `stagedApp` (with rollback), removes temp files, and relaunches.
    static func buildSwapScript(
        pid: Int32,
        targetApp: URL,
        stagedApp: URL,
        backupApp: URL,
        workDir: URL,
        scriptFile: URL
    ) -> String {
        let targetQ = shellQuote(targetApp.path)
        let stagedQ = shellQuote(stagedApp.path)
        let backupQ = shellQuote(backupApp.path)
        let workQ = shellQuote(workDir.path)
        let scriptQ = shellQuote(scriptFile.path)

        return """
        #!/bin/sh
        PID=\(pid)
        TARGET=\(targetQ)
        STAGED=\(stagedQ)
        BACKUP=\(backupQ)
        WORKDIR=\(workQ)
        SCRIPT=\(scriptQ)

        cleanup() {
            rm -rf "$WORKDIR"
            rm -f "$SCRIPT"
        }
        trap cleanup EXIT

        # Wait up to ~15s for the current process to exit cleanly
        COUNT=0
        while kill -0 "$PID" 2>/dev/null; do
            COUNT=$((COUNT + 1))
            if [ "$COUNT" -ge 150 ]; then
                exit 1
            fi
            sleep 0.1
        done

        rm -rf "$BACKUP"

        if mv "$TARGET" "$BACKUP"; then
            if mv "$STAGED" "$TARGET"; then
                rm -rf "$BACKUP"
            else
                # Roll back to the previous app bundle on failure
                mv "$BACKUP" "$TARGET" 2>/dev/null || true
                exit 1
            fi
        else
            exit 1
        fi

        open "$TARGET" >/dev/null 2>&1 || true
        """
    }

    @MainActor
    public func checkForUpdates(silent: Bool = false) async {
        guard let url = URL(string: "https://api.github.com/repos/\(Self.releaseRepo)/releases/latest") else {
            return
        }

        status = .checking
        var request = URLRequest(url: url, timeoutInterval: 10)
        request.setValue("EdgeControl/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        do {
            let (data, response) = try await URLSession.shared.data(for: request)
            guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                status = silent ? .idle : .error("No updates available right now")
                return
            }

            struct Asset: Decodable {
                let name: String
                let browser_download_url: String
                let digest: String?
            }
            struct Release: Decodable {
                let tag_name: String
                let html_url: String
                let assets: [Asset]?
            }

            let release = try JSONDecoder().decode(Release.self, from: data)
            if Self.isNewer(remote: release.tag_name, current: currentVersion),
               let pageURL = URL(string: release.html_url),
               Self.isAllowedReleasePageURL(pageURL) {
                let assets = release.assets ?? []
                let zipAsset = assets.first(where: {
                    let lower = $0.name.lowercased()
                    return lower.hasSuffix(".zip") && (lower.contains("edge-control") || lower.contains("edgecontrol"))
                }) ?? assets.first(where: { $0.name.lowercased().hasSuffix(".zip") })
                let dmgAsset = assets.first(where: {
                    let lower = $0.name.lowercased()
                    return lower.hasSuffix(".dmg") && (lower.contains("edge-control") || lower.contains("edgecontrol"))
                }) ?? assets.first(where: { $0.name.lowercased().hasSuffix(".dmg") })

                let zipURL = zipAsset
                    .flatMap { URL(string: $0.browser_download_url) }
                    .flatMap { Self.isAllowedDownloadURL($0, expectedExtension: "zip") ? $0 : nil }
                let dmgURL = dmgAsset
                    .flatMap { URL(string: $0.browser_download_url) }
                    .flatMap { Self.isAllowedDownloadURL($0, expectedExtension: "dmg") ? $0 : nil }
                let chosenDigest = zipURL != nil
                    ? Self.parseSHA256Digest(zipAsset?.digest)
                    : Self.parseSHA256Digest(dmgAsset?.digest)

                status = .available(
                    version: release.tag_name,
                    zipURL: zipURL,
                    dmgURL: dmgURL,
                    sha256: chosenDigest,
                    pageURL: pageURL
                )
            } else {
                status = .upToDate(currentVersion)
            }
        } catch {
            status = silent ? .idle : .error("Unable to check for updates")
        }
    }

    /// Downloads the update archive, verifies it, atomically replaces the running `.app`, and relaunches.
    /// Falls back to downloading and opening the DMG if the running bundle is in a read-only location.
    @MainActor
    public func downloadAndInstall(
        version: String,
        zipURL: URL?,
        dmgURL: URL?,
        expectedSHA256: String?,
        fallbackPageURL: URL
    ) async {
        let downloadURL = zipURL ?? dmgURL
        guard let downloadURL else {
            NSWorkspace.shared.open(fallbackPageURL)
            return
        }

        // Validate source URL and require a checksum before downloading anything.
        let expectedExt = (zipURL != nil) ? "zip" : "dmg"
        guard Self.isAllowedDownloadURL(downloadURL, expectedExtension: expectedExt) else {
            status = .error(UpdateError.untrustedSource.errorDescription ?? "Update source is not trusted")
            return
        }
        guard let expectedSHA256 else {
            status = .error(UpdateError.missingChecksum.errorDescription ?? "Update missing integrity checksum")
            return
        }

        let currentAppURL = Bundle.main.bundleURL.standardizedFileURL
        let inPlaceAllowed = Self.canReplaceInPlace(appURL: currentAppURL)

        // If we cannot replace the running bundle in place (e.g., running from a DMG or read-only dir),
        // fall back to downloading and opening the verified DMG for manual install.
        if !inPlaceAllowed {
            if let dmgURL, Self.isAllowedDownloadURL(dmgURL, expectedExtension: "dmg") {
                await downloadAndOpenFallback(version: version, url: dmgURL, expectedSHA256: expectedSHA256)
            } else {
                await downloadAndOpenFallback(version: version, url: downloadURL, expectedSHA256: expectedSHA256)
            }
            return
        }

        let fm = FileManager.default
        let workDir = fm.temporaryDirectory.appendingPathComponent("EdgeControlUpdate-\(UUID().uuidString)", isDirectory: true)
        var stagedAppURL: URL?

        status = .downloading(version: version, progress: 0.05)

        do {
            try fm.createDirectory(at: workDir, withIntermediateDirectories: true)
            let archiveURL = workDir.appendingPathComponent(downloadURL.lastPathComponent)

            try await downloadFile(from: downloadURL, to: archiveURL) { [weak self] progress in
                Task { @MainActor in
                    guard let self else { return }
                    self.status = .downloading(version: version, progress: progress)
                }
            }

            let actualSHA256 = try Self.sha256Hex(of: archiveURL)
            guard actualSHA256 == expectedSHA256 else {
                throw UpdateError.checksumMismatch
            }

            status = .installing(version: version)

            let candidateApp = try await Task.detached(priority: .userInitiated) {
                try Self.extractAppBundle(from: archiveURL, workDir: workDir)
            }.value

            // Verify bundle metadata, executable path, and code signature (plus Team ID when present)
            let currentTeamID = Self.codeSigningTeamID(of: currentAppURL)
            try Self.verifyAppBundle(at: candidateApp, expectedBundleID: currentBundleID, expectedTeamID: currentTeamID)

            // Stage the new bundle in the same directory as the running app so `mv` is atomic on the same volume
            let parentDir = currentAppURL.deletingLastPathComponent()
            let token = UUID().uuidString.prefix(8)
            let staged = parentDir.appendingPathComponent(".\(currentAppURL.lastPathComponent).update-\(token)", isDirectory: true)
            let backup = parentDir.appendingPathComponent(".\(currentAppURL.lastPathComponent).backup-\(token)", isDirectory: true)

            try fm.copyItem(at: candidateApp, to: staged)
            stagedAppURL = staged

            // Verify the staged copy as well (never strip Gatekeeper quarantine xattrs)
            try Self.verifyAppBundle(at: staged, expectedBundleID: currentBundleID, expectedTeamID: currentTeamID)

            let scriptURL = fm.temporaryDirectory.appendingPathComponent("edgecontrol_update_\(UUID().uuidString).sh")
            let script = Self.buildSwapScript(
                pid: ProcessInfo.processInfo.processIdentifier,
                targetApp: currentAppURL,
                stagedApp: staged,
                backupApp: backup,
                workDir: workDir,
                scriptFile: scriptURL
            )
            guard let scriptData = script.data(using: .utf8),
                  fm.createFile(atPath: scriptURL.path, contents: scriptData, attributes: [.posixPermissions: 0o700]) else {
                throw UpdateError.extractionFailed("could not create swap script")
            }

            // Launch detached helper process and terminate this instance so it can swap the bundle cleanly
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/sh")
            process.arguments = [scriptURL.path]
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            process.standardInput = FileHandle.nullDevice
            try process.run()

            // Give the helper process a moment to spawn before terminating
            try? await Task.sleep(nanoseconds: 150_000_000)
            NSApp.terminate(nil)
        } catch {
            if let stagedAppURL {
                try? fm.removeItem(at: stagedAppURL)
            }
            try? fm.removeItem(at: workDir)
            let message = (error as? LocalizedError)?.errorDescription ?? "Update failed — try again"
            status = .error(message)
        }
    }

    @MainActor
    private func downloadAndOpenFallback(version: String, url: URL, expectedSHA256: String) async {
        let fm = FileManager.default
        let tempFile = fm.temporaryDirectory.appendingPathComponent("EdgeControl-\(UUID().uuidString).\(url.pathExtension.lowercased())")
        status = .downloading(version: version, progress: 0.1)
        do {
            try await downloadFile(from: url, to: tempFile) { [weak self] progress in
                Task { @MainActor in
                    guard let self else { return }
                    self.status = .downloading(version: version, progress: progress)
                }
            }

            let actualSHA256 = try Self.sha256Hex(of: tempFile)
            guard actualSHA256 == expectedSHA256 else {
                try? fm.removeItem(at: tempFile)
                throw UpdateError.checksumMismatch
            }

            let downloads = fm.urls(for: .downloadsDirectory, in: .userDomainMask).first
                ?? URL(fileURLWithPath: NSTemporaryDirectory())
            let baseName = url.lastPathComponent
            var destURL = downloads.appendingPathComponent(baseName)
            if fm.fileExists(atPath: destURL.path) {
                let stem = destURL.deletingPathExtension().lastPathComponent
                let ext = destURL.pathExtension
                destURL = downloads.appendingPathComponent("\(stem)-\(UUID().uuidString.prefix(6)).\(ext)")
            }

            try fm.moveItem(at: tempFile, to: destURL)
            status = .downloaded(destURL)
            NSWorkspace.shared.activateFileViewerSelecting([destURL])
        } catch {
            try? fm.removeItem(at: tempFile)
            let message = (error as? LocalizedError)?.errorDescription ?? "Download failed — try again"
            status = .error(message)
        }
    }

    private func downloadFile(
        from url: URL,
        to destinationURL: URL,
        onProgress: @escaping @Sendable (Double) -> Void
    ) async throws {
        var request = URLRequest(url: url, timeoutInterval: 60)
        request.setValue("EdgeControl/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        let (tempURL, response) = try await URLSession.shared.download(for: request)
        guard let http = response as? HTTPURLResponse,
              (200..<300).contains(http.statusCode),
              let finalURL = response.url,
              finalURL.scheme?.lowercased() == "https",
              let host = finalURL.host?.lowercased(),
              Self.allowedDownloadHosts.contains(host) else {
            try? FileManager.default.removeItem(at: tempURL)
            throw UpdateError.downloadFailed
        }

        let fm = FileManager.default
        if fm.fileExists(atPath: destinationURL.path) {
            try fm.removeItem(at: destinationURL)
        }
        try fm.moveItem(at: tempURL, to: destinationURL)
        onProgress(1.0)
    }

    private static func sha256Hex(of fileURL: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: fileURL)
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try handle.read(upToCount: 64 * 1024), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    /// Extracts a `.zip` (via `ditto`) or mounts a `.dmg` (via `hdiutil`) and copies out the `.app` bundle.
    private static func extractAppBundle(from archiveURL: URL, workDir: URL) throws -> URL {
        let ext = archiveURL.pathExtension.lowercased()
        let extractDir = workDir.appendingPathComponent("extracted", isDirectory: true)
        try FileManager.default.createDirectory(at: extractDir, withIntermediateDirectories: true)

        if ext == "zip" {
            let result = try runTool("/usr/bin/ditto", arguments: ["-xk", archiveURL.path, extractDir.path])
            guard result.exitCode == 0 else {
                throw UpdateError.extractionFailed("ditto exited \(result.exitCode)")
            }
            guard let app = findAppBundle(in: extractDir) else {
                throw UpdateError.bundleNotFound
            }
            return app
        } else if ext == "dmg" {
            let mountResult = try runTool(
                "/usr/bin/hdiutil",
                arguments: ["attach", "-nobrowse", "-readonly", "-plist", archiveURL.path]
            )
            guard mountResult.exitCode == 0,
                  let mountPoint = parseMountPoint(from: mountResult.stdout) else {
                throw UpdateError.extractionFailed("could not mount DMG")
            }

            defer {
                _ = try? runTool("/usr/bin/hdiutil", arguments: ["detach", "-quiet", mountPoint.path])
            }

            guard let mountedApp = findAppBundle(in: mountPoint) else {
                throw UpdateError.bundleNotFound
            }

            let copiedApp = extractDir.appendingPathComponent(mountedApp.lastPathComponent, isDirectory: true)
            try FileManager.default.copyItem(at: mountedApp, to: copiedApp)
            return copiedApp
        } else {
            throw UpdateError.extractionFailed("unsupported archive format")
        }
    }

    private static func findAppBundle(in directory: URL) -> URL? {
        let fm = FileManager.default
        guard let entries = try? fm.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey],
            options: [.skipsHiddenFiles]
        ) else {
            return nil
        }

        let apps = entries.filter { $0.pathExtension.lowercased() == "app" }
        if let preferred = apps.first(where: { $0.lastPathComponent == "Edge Control.app" }) {
            return preferred
        }
        return apps.first
    }

    private static func parseMountPoint(from plistData: Data) -> URL? {
        guard let plist = try? PropertyListSerialization.propertyList(from: plistData, format: nil) as? [String: Any],
              let entities = plist["system-entities"] as? [[String: Any]] else {
            return nil
        }
        for entity in entities {
            if let path = entity["mount-point"] as? String, !path.isEmpty {
                return URL(fileURLWithPath: path, isDirectory: true)
            }
        }
        return nil
    }

    private static func codeSigningTeamID(of appURL: URL) -> String? {
        guard let result = try? runTool("/usr/bin/codesign", arguments: ["-dv", "--verbose=2", appURL.path]),
              result.exitCode == 0 else {
            return nil
        }
        let text = String(data: result.stderr, encoding: .utf8) ?? ""
        for line in text.split(separator: "\n") {
            if line.hasPrefix("TeamIdentifier=") {
                let value = line.dropFirst("TeamIdentifier=".count).trimmingCharacters(in: .whitespaces)
                if !value.isEmpty && value != "not set" {
                    return value
                }
            }
        }
        return nil
    }

    private static func verifyAppBundle(at appURL: URL, expectedBundleID: String, expectedTeamID: String?) throws {
        let infoURL = appURL.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: infoURL),
              let info = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] else {
            throw UpdateError.invalidBundle("missing Info.plist")
        }

        guard let bundleID = info["CFBundleIdentifier"] as? String, bundleID == expectedBundleID else {
            throw UpdateError.invalidBundle("bundle identifier mismatch")
        }

        guard let executableName = info["CFBundleExecutable"] as? String,
              isSafeExecutableName(executableName) else {
            throw UpdateError.invalidBundle("invalid executable entry")
        }

        let macOSDir = appURL.appendingPathComponent("Contents/MacOS", isDirectory: true).standardizedFileURL
        let executableURL = macOSDir.appendingPathComponent(executableName).standardizedFileURL
        guard executableURL.deletingLastPathComponent() == macOSDir,
              FileManager.default.isExecutableFile(atPath: executableURL.path) else {
            throw UpdateError.invalidBundle("executable not runnable")
        }

        let verifyResult = try runTool("/usr/bin/codesign", arguments: ["--verify", "--deep", "--strict", appURL.path])
        if verifyResult.exitCode != 0 {
            throw UpdateError.invalidBundle("code signature check failed")
        }

        if let expectedTeamID {
            guard codeSigningTeamID(of: appURL) == expectedTeamID else {
                throw UpdateError.invalidBundle("signing team mismatch")
            }
        }
    }

    private static func runTool(_ launchPath: String, arguments: [String]) throws -> (exitCode: Int32, stdout: Data, stderr: Data) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: launchPath)
        process.arguments = arguments

        let stdoutPipe = Pipe()
        let stderrPipe = Pipe()
        process.standardOutput = stdoutPipe
        process.standardError = stderrPipe

        try process.run()
        let stdout = stdoutPipe.fileHandleForReading.readDataToEndOfFile()
        let stderr = stderrPipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()

        return (process.terminationStatus, stdout, stderr)
    }
}

/// Native macOS 13+ Open at Login helper using SMAppService.
public enum LoginItemHelper {
    public static var isEnabled: Bool {
        if #available(macOS 13.0, *) {
            return SMAppService.mainApp.status == .enabled
        }
        return false
    }

    @discardableResult
    public static func setEnabled(_ enabled: Bool) -> Bool {
        guard #available(macOS 13.0, *) else { return false }
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
            return true
        } catch {
            return false
        }
    }
}
