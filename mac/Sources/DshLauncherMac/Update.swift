import AppKit
import CryptoKit
import Foundation

/// A discovered launcher release. The Windows launcher has the same fields in
/// `Update.cs`; this is intentionally a value type so the UI and CLI can share it.
struct UpdateInfo: Sendable, Codable {
    var currentVersion: String
    var targetVersion: String
    var tag: String
    var assetName: String?
    var assetURL: String?
    var sumsURL: String?
    var notes: String
    var isNewer: Bool
    var assetSize: Int?
    var error: String?
    var checkedAt: String?
}

/// GitHub Releases based self-update for the macOS app bundle.
///
/// Unlike Windows there is no single-file exe: the release asset is a zip of
/// `DSH Launcher.app`. A helper shell script waits for this process to exit,
/// replaces the bundle, and reopens it.
enum Updater {
    static let repository = "Aosy0/dsh-launcher"
    static let apiURL = "https://api.github.com/repos/\(repository)/releases/latest"

    static var currentVersion: String {
        AppInfo.version
    }

    // MARK: Check

    static func check() async -> UpdateInfo {
        let current = currentVersion
        let checkedAt = ISO8601DateFormatter().string(from: Date())
        var info = UpdateInfo(
            currentVersion: current,
            targetVersion: current,
            tag: "",
            assetName: nil,
            assetURL: nil,
            sumsURL: nil,
            notes: "",
            isNewer: false,
            assetSize: nil,
            error: nil,
            checkedAt: checkedAt
        )

        guard let url = URL(string: apiURL) else {
            info.error = "URL が不正です"
            return info
        }
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.timeoutInterval = 15
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("DSHLauncher/\(current)", forHTTPHeaderField: "User-Agent")

        do {
            let (data, response) = try await session().data(for: request)
            guard let http = response as? HTTPURLResponse else {
                info.error = "GitHub の応答を読めません"
                return info
            }
            guard http.statusCode == 200 else {
                info.error = "GitHub の応答: HTTP \(http.statusCode)"
                return info
            }
            guard let object = try JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let tag = object["tag_name"] as? String else {
                info.error = "リリース情報を読めません"
                return info
            }
            info.tag = tag
            info.targetVersion = tag.hasPrefix("v") ? String(tag.dropFirst()) : tag
            info.notes = object["body"] as? String ?? ""
            info.isNewer = VersionOrder.compare(info.targetVersion, current) > 0

            let assets = object["assets"] as? [[String: Any]] ?? []
            if let asset = selectAsset(assets: assets, version: info.targetVersion) {
                info.assetName = asset["name"] as? String
                info.assetURL = asset["browser_download_url"] as? String
                info.assetSize = asset["size"] as? Int
            }
            info.sumsURL = assets.first {
                ($0["name"] as? String) == "SHA256SUMS.txt"
            }?["browser_download_url"] as? String
            if info.isNewer && info.assetURL == nil {
                info.error = "このリリースには macOS 用の配布物がありません（\(tag)）"
            }
        } catch {
            info.error = "更新を確認できません: \(error.localizedDescription)"
        }
        return info
    }

    private static func selectAsset(
        assets: [[String: Any]],
        version: String
    ) -> [String: Any]? {
        #if arch(arm64)
        let arch = "arm64"
        #elseif arch(x86_64)
        let arch = "x86_64"
        #else
        let arch = ""
        #endif
        let names = [
            "dshl-\(version)-mac-universal.zip",
            "dshl-\(version)-mac-\(arch).zip",
            "dshl-\(version)-mac.zip",
            "DSHLauncher-\(version)-mac-universal.zip",
            "DSHLauncher-\(version)-mac-\(arch).zip",
        ]
        for name in names {
            if let asset = assets.first(where: { ($0["name"] as? String) == name }) {
                return asset
            }
        }
        // Be tolerant of release-asset naming changes, but never pick a Windows exe.
        return assets.first {
            guard let name = $0["name"] as? String else { return false }
            return name.hasSuffix(".zip") && name.contains("mac")
                && (arch.isEmpty || name.contains(arch) || name.contains("universal"))
        }
    }

    // MARK: Install

    /// Download, verify and stage the app bundle. The caller must terminate the
    /// app after this returns; the helper relaunches the new bundle.
    static func install(
        _ info: UpdateInfo,
        progress: (@Sendable (String) -> Void)? = nil
    ) async -> (Bool, String) {
        guard info.isNewer, let assetURL = info.assetURL, let assetName = info.assetName else {
            return (false, info.error ?? "更新するバージョンがありません")
        }
        guard let bundle = appBundle() else {
            return (false, "アプリとして起動していないため更新できません")
        }
        let target = bundle.path
        let parent = bundle.deletingLastPathComponent().path
        guard FileManager.default.isWritableFile(atPath: parent) else {
            return (false, "更新先に書き込めません: \(parent)")
        }
        let others = NSRunningApplication
            .runningApplications(withBundleIdentifier: AppInfo.bundleIdentifier)
            .filter { $0.processIdentifier != ProcessInfo.processInfo.processIdentifier }
        if !others.isEmpty {
            return (false, "別の DSH Launcher が起動中です。終了してから再試行してください。")
        }

        let zip = Paths.tempDir.appendingPathComponent("dshl-update-\(UUID().uuidString).zip")
        let staged = Paths.tempDir.appendingPathComponent("dshl-update-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: zip) }

        do {
            progress?("ダウンロード中")
            try await download(assetURL, to: zip)
            if let sumsURL = info.sumsURL {
                progress?("チェックサムを確認中")
                let expected = try await expectedSHA256(sumsURL: sumsURL, assetName: assetName)
                let actual = try sha256(of: zip)
                guard actual.caseInsensitiveCompare(expected) == .orderedSame else {
                    return (false, "チェックサムが一致しませんでした")
                }
            } else {
                return (false, "チェックサムを取得できませんでした")
            }

            progress?("展開中")
            try FileManager.default.createDirectory(at: staged, withIntermediateDirectories: true)
            let ditto = await Shell.run(
                "/usr/bin/ditto",
                ["-x", "-k", zip.path, staged.path],
                timeout: 60
            )
            guard ditto.ok else {
                return (false, "展開に失敗しました: \(ditto.stderr.trimmingCharacters(in: .whitespacesAndNewlines))")
            }
            let newApp = staged.appendingPathComponent("DSH Launcher.app")
            guard FileManager.default.fileExists(atPath: newApp.path) else {
                return (false, "配布物に DSH Launcher.app がありません")
            }
            guard bundleVersion(newApp) == info.targetVersion else {
                return (false, "配布物のバージョンが一致しません")
            }

            progress?("再起動の準備中")
            let pid = ProcessInfo.processInfo.processIdentifier
            try scheduleSwap(
                pid: pid,
                target: URL(fileURLWithPath: target),
                staged: newApp
            )
            return (true, "v\(info.targetVersion) を適用して再起動します")
        } catch {
            return (false, error.localizedDescription)
        }
    }

    private static func appBundle() -> URL? {
        let bundle = Bundle.main.bundleURL
        guard bundle.pathExtension == "app" else { return nil }
        return bundle
    }

    private static func session() -> URLSession {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 15
        config.timeoutIntervalForResource = 120
        config.httpCookieAcceptPolicy = .never
        config.httpShouldSetCookies = false
        return URLSession(configuration: config)
    }

    private static func download(_ urlString: String, to destination: URL) async throws {
        guard let url = URL(string: urlString) else {
            throw UpdaterError("ダウンロード URL が不正です")
        }
        var request = URLRequest(url: url)
        request.setValue("DSHLauncher/\(currentVersion)", forHTTPHeaderField: "User-Agent")
        let (temp, response) = try await session().download(for: request)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
            throw UpdaterError("ダウンロードに失敗しました: HTTP \(http.statusCode)")
        }
        try? FileManager.default.removeItem(at: destination)
        try FileManager.default.copyItem(at: temp, to: destination)
    }

    private static func expectedSHA256(sumsURL: String, assetName: String) async throws -> String {
        guard let url = URL(string: sumsURL) else {
            throw UpdaterError("チェックサム URL が不正です")
        }
        var request = URLRequest(url: url)
        request.setValue("DSHLauncher/\(currentVersion)", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await session().data(for: request)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
            throw UpdaterError("チェックサムを取得できませんでした: HTTP \(http.statusCode)")
        }
        let text = String(decoding: data, as: UTF8.self)
        for line in text.components(separatedBy: .newlines) {
            let parts = line.split(whereSeparator: { $0 == " " || $0 == "\t" }).map(String.init)
            guard parts.count >= 2 else { continue }
            let name = parts[1].hasPrefix("*") ? String(parts[1].dropFirst()) : parts[1]
            if name == assetName {
                return parts[0]
            }
        }
        throw UpdaterError("SHA256SUMS.txt に \(assetName) がありません")
    }

    private static func sha256(of url: URL) throws -> String {
        let data = try Data(contentsOf: url)
        return SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    private static func bundleVersion(_ app: URL) -> String? {
        let plist = app.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plist),
              let object = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil),
              let dict = object as? [String: Any] else {
            return nil
        }
        return dict["CFBundleShortVersionString"] as? String
    }

    private static func scheduleSwap(pid: Int32, target: URL, staged: URL) throws {
        let script = Paths.tempDir.appendingPathComponent("dshl-update-\(UUID().uuidString).sh")
        let scriptText = """
        #!/bin/sh
        set -eu
        pid="$1"
        target="$2"
        staged="$3"
        while kill -0 "$pid" 2>/dev/null; do sleep 0.2; done
        sleep 0.6
        parent="$(dirname "$target")"
        new="$parent/DSH Launcher.app.new.$$"
        old="$parent/DSH Launcher.app.old.$$"
        /usr/bin/ditto "$staged" "$new"
        mv "$target" "$old"
        mv "$new" "$target"
        rm -rf "$old" "$staged"
        /usr/bin/open "$target"
        rm -f "$0"
        """
        try scriptText.write(to: script, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: script.path)

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/nohup")
        process.arguments = [
            "/bin/sh",
            script.path,
            String(pid),
            target.path,
            staged.path,
        ]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
    }
}

private struct UpdaterError: LocalizedError {
    var message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

/// Lightweight SemVer ordering, shared by the launcher and DSH updates.
enum VersionOrder {
    static func compare(_ lhs: String, _ rhs: String) -> Int {
        let a = parse(lhs)
        let b = parse(rhs)
        for index in 0..<3 {
            if a.core[index] != b.core[index] {
                return a.core[index] < b.core[index] ? -1 : 1
            }
        }
        if a.pre.isEmpty && b.pre.isEmpty { return 0 }
        if a.pre.isEmpty { return 1 }
        if b.pre.isEmpty { return -1 }
        for index in 0..<min(a.pre.count, b.pre.count) {
            let x = a.pre[index]
            let y = b.pre[index]
            if x == y { continue }
            let xn = Int(x)
            let yn = Int(y)
            switch (xn, yn) {
            case let (x?, y?):
                return x < y ? -1 : 1
            case (nil, .some):
                return 1
            case (.some, nil):
                return -1
            default:
                return x < y ? -1 : 1
            }
        }
        if a.pre.count == b.pre.count { return 0 }
        return a.pre.count < b.pre.count ? -1 : 1
    }

    private static func parse(_ raw: String) -> (core: [Int], pre: [String]) {
        var text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.hasPrefix("v") || text.hasPrefix("V") {
            text = String(text.dropFirst())
        }
        if let plus = text.firstIndex(of: "+") {
            text = String(text[..<plus])
        }
        var pre: [String] = []
        if let dash = text.firstIndex(of: "-") {
            pre = String(text[text.index(after: dash)...])
                .split(separator: ".")
                .map(String.init)
            text = String(text[..<dash])
        }
        var core = text.split(separator: ".").map { Int($0) ?? 0 }
        while core.count < 3 { core.append(0) }
        if core.count > 3 { core = Array(core.prefix(3)) }
        return (core, pre)
    }
}
