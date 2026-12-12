import Foundation

struct PluginEntry: Sendable, Codable, Identifiable {
    var name: String
    var spec: String
    var version: String?
    var latest: String?
    var outdated: Bool
    var pinned: Bool
    var error: String?

    var id: String { name }
}

struct PluginReport: Sendable, Codable {
    var profile: String
    var directory: String
    var packages: [PluginEntry]
    var error: String?
    var checkedAt: String?
}

/// Reads the profile's package.json and compares installed plugin versions with
/// the registry's `latest` dist-tag. Applying an update deliberately goes through
/// `dsh plugin ... add`, not `pnpm update --latest`, so DSH's compatibility gate
/// still runs (same policy as the Windows launcher).
enum Plugins {
    static func report(machine: Machine) async -> PluginReport {
        let home = dshHome()
        let directory = home
            .appendingPathComponent("profiles", isDirectory: true)
            .appendingPathComponent(Paths.sanitize(machine.profile), isDirectory: true)
        var report = PluginReport(
            profile: machine.profile,
            directory: directory.path,
            packages: [],
            error: nil,
            checkedAt: ISO8601DateFormatter().string(from: Date())
        )
        guard machine.isLocal else {
            report.error = "リモートのプラグイン管理は現在未対応です"
            return report
        }
        let packageFile = directory.appendingPathComponent("package.json")
        guard let data = FileManager.default.contents(atPath: packageFile.path) else {
            report.error = "\(packageFile.path) がありません"
            return report
        }
        guard let raw = try? JSONSerialization.jsonObject(with: data),
              let object = raw as? [String: Any],
              let dependencies = object["dependencies"] as? [String: String] else {
            report.error = "dependencies を読めません"
            return report
        }

        var entries: [PluginEntry] = []
        for (name, spec) in dependencies.sorted(by: { $0.key < $1.key }) {
            let installed = installedVersion(name: name, directory: directory)
            let pinned = isPinned(spec)
            var latest: String?
            var errorMessage: String?
            if !pinned {
                do {
                    latest = try await registryLatest(name)
                } catch {
                    errorMessage = error.localizedDescription
                }
            }
            let outdated: Bool = {
                guard let installed, let latest else { return false }
                return VersionOrder.compare(latest, installed) > 0
            }()
            entries.append(PluginEntry(
                name: name,
                spec: spec,
                version: installed,
                latest: latest,
                outdated: outdated,
                pinned: pinned,
                error: errorMessage
            ))
        }
        report.packages = entries
        return report
    }

    static func update(
        _ entries: [PluginEntry],
        machine: Machine,
        progress: (@Sendable (String) -> Void)? = nil
    ) async -> (Bool, String) {
        guard machine.isLocal else {
            return (false, "リモートのプラグイン更新は現在未対応です")
        }
        let targets = entries.filter { $0.outdated && !$0.pinned }
        guard !targets.isEmpty else {
            return (true, "更新するプラグインはありません")
        }
        guard let install = DshResolver.find() else {
            return (false, "dsh が見つかりません")
        }
        for entry in targets {
            guard let latest = entry.latest else { continue }
            progress?("\(entry.name) → \(latest)")
            let result = await Shell.run(
                install.command[0],
                Array(install.command.dropFirst()) + [
                    "plugin", "--profile", machine.profile, "add", "\(entry.name)@\(latest)",
                ],
                timeout: 300,
                environment: environment(install)
            )
            guard result.ok else {
                let detail = result.combined.trimmingCharacters(in: .whitespacesAndNewlines)
                return (false, "\(entry.name) の更新に失敗しました: \(detail)")
            }
        }
        return (true, "\(targets.count) 件のプラグインを更新しました")
    }

    // MARK: Discovery

    private static func dshHome() -> URL {
        if let value = ProcessInfo.processInfo.environment["DSH_HOME"], !value.isEmpty {
            return URL(fileURLWithPath: value)
        }
        return Paths.home.appendingPathComponent(".dsh", isDirectory: true)
    }

    private static func installedVersion(name: String, directory: URL) -> String? {
        let file = directory
            .appendingPathComponent("node_modules", isDirectory: true)
            .appendingPathComponent(name, isDirectory: true)
            .appendingPathComponent("package.json")
        guard let data = FileManager.default.contents(atPath: file.path),
              let raw = try? JSONSerialization.jsonObject(with: data),
              let object = raw as? [String: Any] else {
            return nil
        }
        return object["version"] as? String
    }

    private static func isPinned(_ spec: String) -> Bool {
        let value = spec.trimmingCharacters(in: .whitespacesAndNewlines)
        return value.hasPrefix("link:")
            || value.hasPrefix("file:")
            || value.hasPrefix("github:")
            || value.hasPrefix("git+")
            || value.hasPrefix("http:")
            || value.hasPrefix("https:")
            || value.hasPrefix("workspace:")
            || value.hasSuffix(".tgz")
    }

    private static func registryLatest(_ name: String) async throws -> String {
        let encoded = name
            .replacingOccurrences(of: "@", with: "%40")
            .replacingOccurrences(of: "/", with: "%2f")
        guard let url = URL(string: "https://registry.npmjs.org/\(encoded)/latest") else {
            throw PluginError("URL が不正です: \(name)")
        }
        var request = URLRequest(url: url)
        request.timeoutInterval = 12
        request.setValue("DSHLauncher/\(AppInfo.version)", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await session().data(for: request)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
            throw PluginError("registry: HTTP \(http.statusCode)")
        }
        guard let object = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              let version = object["version"] as? String else {
            throw PluginError("registry の応答を読めません")
        }
        return version
    }

    private static func environment(_ install: DshInstall) -> [String: String] {
        let path = (install.pathEntries + [
            "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin",
        ]).joined(separator: ":")
        return ["PATH": path]
    }

    private static func session() -> URLSession {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 12
        config.timeoutIntervalForResource = 20
        config.httpCookieAcceptPolicy = .never
        config.httpShouldSetCookies = false
        return URLSession(configuration: config)
    }
}

private struct PluginError: LocalizedError {
    var message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}
