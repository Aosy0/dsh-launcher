import CryptoKit
import Foundation
import Network

/// First-run authentication for the installed PWA.
///
/// The PWA window has its own cookie jar and cannot be given a header. DSH's browser
/// session cookie is signed with the `client-connection/browser-session` secret from
/// `$DSH_HOME/.credentials.yaml`; the launcher can mint the same cookie and hand it to
/// the browser through a one-shot loopback page. The page redirects to DSH, leaving the
/// cookie in the profile the PWA uses.
///
/// Unlike the Windows launcher this does not hide a native browser window (macOS gives no
/// supported way to do that): the browser opens one visible tab which the user can close.
enum PwaAuth {
    private static let cookiePrefix = "dsh-auth-"

    /// Returns nil when the PWA can simply be opened (already authenticated recently), or
    /// an error when authentication could not be installed.
    static func ensure(_ machine: Machine, _ info: PwaInfo, force: Bool = false) async -> (Bool, String) {
        guard machine.isLocal else {
            return (false, "PWA の認証はローカルの DSH でのみ行えます")
        }
        guard info.installed else {
            return (true, "")
        }
        let authority = "127.0.0.1:\(machine.port)"
        if !force, let entry = loadState()[authority],
           entry.expiresAt > Date().addingTimeInterval(3_600).timeIntervalSince1970 {
            return (true, "")
        }
        guard let secret = readSecret(home: dshHome()) else {
            return (false, "PWA の認証情報を作れません（\(dshHome().path)/.credentials.yaml に browser-session secret がありません）")
        }
        guard let material = await prepareCookie(secret: secret, authority: authority) else {
            return (false, "PWA の認証クッキーを検証できませんでした")
        }
        guard let browserPath = info.browsers.first(where: { $0.name == info.browser })?.appPath else {
            return (false, "PWA を開くブラウザが見つかりません")
        }
        do {
            let result = try await install(material: material, browserPath: browserPath)
            guard result else {
                return (false, "ブラウザで認証ページを開けませんでした")
            }
        } catch {
            return (false, "PWA の認証に失敗しました: \(error.localizedDescription)")
        }
        saveState(authority: authority, expiresAt: material.expiresAt)
        return (true, "PWA を認証して開きました（ブラウザのタブは閉じて構いません）")
    }

    // MARK: Cookie material

    private struct Material {
        var name: String
        var value: String
        var origin: String
        var maxAge: Int
        var expiresAt: Double
    }

    private static func prepareCookie(secret: Data, authority: String) async -> Material? {
        let origin = "http://127.0.0.1:\(authority.split(separator: ":").last ?? "80")/"
        let days = 30.0
        let lifetime = min(days * 0.95, 400) * 86_400
        let now = Date()
        let issued = Int64(now.timeIntervalSince1970 * 1000)
        let expires = Int64(now.addingTimeInterval(lifetime).timeIntervalSince1970 * 1000)
        let name = cookiePrefix + base64url(Data(SHA256.hash(data: Data(authority.utf8))))
        let payload = "{\"version\":1,\"authority\":\"\(authority)\",\"issuedAt\":\(issued),\"expiresAt\":\(expires)}"
        let body = base64url(Data(payload.utf8))
        let key = SymmetricKey(data: secret)
        let signature = base64url(Data(HMAC<SHA256>.authenticationCode(
            for: Data(body.utf8),
            using: key
        )))
        let value = "v1.\(body).\(signature)"

        var request = URLRequest(url: URL(string: origin)!)
        request.httpMethod = "GET"
        request.setValue("\(name)=\(value)", forHTTPHeaderField: "Cookie")
        request.setValue("DSHLauncher/\(AppInfo.version)", forHTTPHeaderField: "User-Agent")
        request.cachePolicy = .reloadIgnoringLocalCacheData
        do {
            let (_, response) = try await verifySession.data(for: request)
            guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                return nil
            }
        } catch {
            return nil
        }
        return Material(
            name: name,
            value: value,
            origin: origin,
            maxAge: Int(max(60, lifetime)),
            expiresAt: now.addingTimeInterval(lifetime).timeIntervalSince1970
        )
    }

    private static func install(material: Material, browserPath: String) async throws -> Bool {
        let response = """
        HTTP/1.1 302 Found\r
        Location: \(material.origin)\r
        Set-Cookie: \(material.name)=\(material.value); Path=/; Max-Age=\(material.maxAge); HttpOnly; SameSite=Strict\r
        Connection: close\r
        Content-Length: 0\r
        \r
        """
        let server = try AuthPageServer(response: Data(response.utf8))
        guard let port = server.start() else {
            server.stop()
            return false
        }
        let authURL = "http://127.0.0.1:\(port)/"
        let opened = await Shell.run("/usr/bin/open", ["-a", browserPath, authURL])
        guard opened.ok else {
            server.stop()
            return false
        }
        let served = await server.waitServed(timeout: 60)
        server.stop()
        return served
    }

    // MARK: Credentials

    private static func dshHome() -> URL {
        if let value = ProcessInfo.processInfo.environment["DSH_HOME"], !value.isEmpty {
            return URL(fileURLWithPath: value)
        }
        return Paths.home.appendingPathComponent(".dsh", isDirectory: true)
    }

    /// Reads `client-connection/browser-session: secret: <base64url>` from the YAML
    /// without a YAML dependency. The secrets file is small and the record is flat.
    static func readSecret(home: URL) -> Data? {
        let file = home.appendingPathComponent(".credentials.yaml")
        guard let text = try? String(contentsOf: file, encoding: .utf8) else { return nil }
        var inRecord = false
        for rawLine in text.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.contains("browser-session") && line.hasSuffix(":") {
                inRecord = true
                continue
            }
            guard inRecord else { continue }
            if let range = line.range(of: "secret:") {
                var value = String(line[range.upperBound...])
                    .trimmingCharacters(in: .whitespaces)
                value = value.trimmingCharacters(in: CharacterSet(charactersIn: "\"'"))
                return decodeBase64URL(value)
            }
            if !rawLine.hasPrefix(" ") && !rawLine.hasPrefix("\t") && !line.isEmpty {
                break
            }
        }
        return nil
    }

    // MARK: State

    private struct Entry: Codable {
        var authority: String
        var expiresAt: Double
    }

    private static func stateFile() -> URL {
        Paths.supportDir.appendingPathComponent("pwa-auth.json")
    }

    private static func loadState() -> [String: Entry] {
        guard let data = FileManager.default.contents(atPath: stateFile().path),
              let entries = try? JSONDecoder().decode([String: Entry].self, from: data) else {
            return [:]
        }
        return entries
    }

    private static func saveState(authority: String, expiresAt: Double) {
        var entries = loadState()
        entries[authority] = Entry(authority: authority, expiresAt: expiresAt)
        guard let data = try? JSONEncoder().encode(entries) else { return }
        try? FileManager.default.createDirectory(at: Paths.supportDir, withIntermediateDirectories: true)
        try? data.write(to: stateFile(), options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: stateFile().path)
    }

    // MARK: Encoding

    private static func base64url(_ data: Data) -> String {
        data.base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    private static func decodeBase64URL(_ value: String) -> Data? {
        var text = value.replacingOccurrences(of: "-", with: "+")
            .replacingOccurrences(of: "_", with: "/")
        while text.count % 4 != 0 { text += "=" }
        return Data(base64Encoded: text)
    }

    // MARK: Verify

    private static let verifySession: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 5
        config.httpCookieAcceptPolicy = .never
        config.httpShouldSetCookies = false
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        config.connectionProxyDictionary = [:]
        return URLSession(
            configuration: config,
            delegate: PwaNoRedirect(),
            delegateQueue: nil
        )
    }()

    private final class PwaNoRedirect: NSObject, URLSessionTaskDelegate {
        func urlSession(
            _ session: URLSession,
            task: URLSessionTask,
            willPerformHTTPRedirection response: HTTPURLResponse,
            newRequest request: URLRequest,
            completionHandler: @escaping (URLRequest?) -> Void
        ) {
            completionHandler(nil)
        }
    }
}

/// Serves exactly one request with a fixed HTTP response, then stops.
private final class AuthPageServer: @unchecked Sendable {
    private let listener: NWListener
    private let response: Data
    private let queue = DispatchQueue(label: "io.github.aosy0.dshlauncher.pwa-auth")
    private let ready = DispatchSemaphore(value: 0)
    private let served = DispatchSemaphore(value: 0)
    private var portNumber: UInt16 = 0
    private var didStart = false

    init(response: Data) throws {
        self.response = response
        self.listener = try NWListener(using: .tcp, on: .any)
    }

    func start() -> UInt16? {
        listener.stateUpdateHandler = { [weak self] state in
            guard case .ready = state, let self else { return }
            self.portNumber = self.listener.port?.rawValue ?? 0
            self.ready.signal()
        }
        listener.newConnectionHandler = { [weak self] connection in
            guard let self else {
                connection.cancel()
                return
            }
            connection.start(queue: self.queue)
            connection.receive(minimumIncompleteLength: 1, maximumLength: 64 * 1024) { _, _, _, _ in
                connection.send(content: self.response, completion: .contentProcessed { _ in
                    connection.cancel()
                    self.served.signal()
                })
            }
        }
        listener.start(queue: queue)
        didStart = true
        _ = ready.wait(timeout: .now() + 3)
        return portNumber > 0 ? portNumber : nil
    }

    func waitServed(timeout: TimeInterval) async -> Bool {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).async {
                let result = self.served.wait(timeout: .now() + timeout) == .success
                continuation.resume(returning: result)
            }
        }
    }

    func stop() {
        listener.cancel()
    }

    deinit {
        stop()
    }
}
