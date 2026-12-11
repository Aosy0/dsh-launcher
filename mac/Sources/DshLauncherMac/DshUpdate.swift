import Foundation

struct DshVersionInfo: Sendable, Codable {
    var currentVersion: String
    var targetVersion: String
    var channel: String
    var tags: [String: String]
    var isNewer: Bool
    var dshPath: String?
    var npmPath: String?
    var error: String?
    var checkedAt: String?
}

/// Update checker/installer for DSH itself (`@deepseek-ai/dsh`).
///
/// Mirrors the Windows `DshUpdate.cs`: consider every dist-tag (including
/// prereleases), pick the highest version, and install the exact version through
/// `npm install -g` so the user's profile is not silently moved to another tag.
enum DshUpdater {
    static let packageName = "@deepseek-ai/dsh"
    static let distTagsURL = "https://registry.npmjs.org/-/package/@deepseek-ai/dsh/dist-tags"

    static func check() async -> DshVersionInfo {
        let install = DshResolver.find()
        let dshPath = install?.displayPath
        let npm = npmPath(for: install)
        var info = DshVersionInfo(
            currentVersion: "",
            targetVersion: "",
            channel: "",
            tags: [:],
            isNewer: false,
            dshPath: dshPath,
            npmPath: npm,
            error: nil,
            checkedAt: ISO8601DateFormatter().string(from: Date())
        )
        guard let install else {
            info.error = "dsh が見つかりません"
            return info
        }
        info.currentVersion = localVersion(install) ?? ""
        guard let url = URL(string: distTagsURL) else {
            info.error = "dist-tags の URL が不正です"
            return info
        }
        var request = URLRequest(url: url)
        request.timeoutInterval = 15
        request.setValue("DSHLauncher/\(AppInfo.version)", forHTTPHeaderField: "User-Agent")
        do {
            let (data, response) = try await session().data(for: request)
            guard let http = response as? HTTPURLResponse else {
                info.error = "npm の応答を読めません"
                return info
            }
            guard http.statusCode == 200 else {
                info.error = "npm の応答: HTTP \(http.statusCode)"
                return info
            }
            guard let tags = try JSONSerialization.jsonObject(with: data) as? [String: String],
                  !tags.isEmpty else {
                info.error = "dist-tags を読めません"
                return info
            }
            info.tags = tags
            let selected = selectTarget(tags)
            info.targetVersion = selected.version
            info.channel = selected.channel
            info.isNewer = !info.currentVersion.isEmpty
                && VersionOrder.compare(selected.version, info.currentVersion) > 0
        } catch {
            info.error = "DSH の更新を確認できません: \(error.localizedDescription)"
        }
        return info
    }

    /// Install the exact target version. The caller owns start/stop of the DSH
    /// process: stop before calling, start after (or restart the old version on
    /// failure).
    static func install(
        _ info: DshVersionInfo,
        progress: (@Sendable (String) -> Void)? = nil
    ) async -> (Bool, String) {
        guard !info.targetVersion.isEmpty else {
            return (false, info.error ?? "更新先のバージョンがありません")
        }
        guard let install = DshResolver.find() else {
            return (false, "dsh が見つかりません")
        }
        guard let npm = npmPath(for: install) else {
            return (false, "npm が見つかりません")
        }
        progress?("npm install -g \(packageName)@\(info.targetVersion)")
        let nodeDir = (npm as NSString).deletingLastPathComponent
        let path = ([nodeDir] + install.pathEntries + [
            "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin",
        ]).joined(separator: ":")
        let result = await Shell.run(
            npm,
            ["install", "-g", "\(packageName)@\(info.targetVersion)"],
            timeout: 600,
            environment: ["PATH": path, "HOME": Paths.home.path]
        )
        guard result.ok else {
            let detail = result.combined.trimmingCharacters(in: .whitespacesAndNewlines)
            return (false, "npm install に失敗しました: \(detail)")
        }
        let installed = localVersion(DshResolver.find() ?? install) ?? ""
        guard VersionOrder.compare(installed, info.targetVersion) == 0 else {
            return (false, "インストール後のバージョンを確認できません（\(installed.isEmpty ? "不明" : installed)）")
        }
        return (true, "DSH \(installed) をインストールしました")
    }

    // MARK: Helpers

    static func localVersion(_ install: DshInstall) -> String? {
        guard let executable = install.command.first else { return nil }
        let args = Array(install.command.dropFirst()) + ["--version"]
        let result = Shell.runSync(executable: executable, arguments: args, timeout: 15)
        guard result.ok else { return nil }
        return parseVersion(result.stdout) ?? parseVersion(result.stderr)
    }

    private static func parseVersion(_ text: String) -> String? {
        let pattern = #"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?"#
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return nil }
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        guard let match = regex.firstMatch(in: text, range: range),
              let found = Range(match.range, in: text) else {
            return nil
        }
        return String(text[found])
    }

    private static func npmPath(for install: DshInstall?) -> String? {
        var candidates: [String] = []
        if let node = DshResolver.bestNode() {
            candidates.append((node.path as NSString).deletingLastPathComponent + "/npm")
        }
        if let install {
            for entry in install.pathEntries {
                candidates.append(entry + "/npm")
            }
        }
        if let login = Shell.loginWhich("npm") {
            candidates.append(login)
        }
        return candidates.first { FileManager.default.isExecutableFile(atPath: $0) }
    }

    private static func selectTarget(_ tags: [String: String]) -> (version: String, channel: String) {
        var bestVersion = ""
        var bestChannel = ""
        for (channel, version) in tags {
            let order = VersionOrder.compare(version, bestVersion)
            if order > 0 || (order == 0 && channel == "latest") {
                bestVersion = version
                bestChannel = channel
            }
        }
        if bestChannel == "" {
            bestChannel = tags.first(where: { $0.value == bestVersion })?.key ?? "latest"
        }
        return (bestVersion, bestChannel)
    }

    private static func session() -> URLSession {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 15
        config.timeoutIntervalForResource = 30
        config.httpCookieAcceptPolicy = .never
        config.httpShouldSetCookies = false
        return URLSession(configuration: config)
    }
}
