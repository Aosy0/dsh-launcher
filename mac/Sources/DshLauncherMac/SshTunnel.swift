import Darwin
import Foundation

/// One `ssh -N -L` forward owned by the launcher.
final class SshTunnel: @unchecked Sendable {
    let machineID: String
    let localPort: Int
    let remotePort: Int

    private let process = Process()
    private let stderrPipe = Pipe()
    private let lock = NSLock()
    private var stderrText = ""
    private var finished = false

    init(machine: Machine, localPort: Int) {
        self.machineID = machine.id
        self.localPort = localPort
        self.remotePort = machine.port
        process.executableURL = URL(fileURLWithPath: SshTransport.executable)
        process.arguments = [
            "-N",
            "-o", "BatchMode=yes",
            "-o", "ConnectTimeout=5",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ExitOnForwardFailure=yes",
            "-o", "ServerAliveInterval=15",
            "-o", "ServerAliveCountMax=3",
            "-o", "LogLevel=ERROR",
            "-L", "127.0.0.1:\(localPort):127.0.0.1:\(machine.port)",
            machine.sshDestination,
        ]
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = FileHandle.nullDevice
        process.standardError = stderrPipe
    }

    var isAlive: Bool {
        process.isRunning
    }

    var errorText: String {
        lock.lock()
        defer { lock.unlock() }
        return stderrText.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func start() throws {
        stderrPipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard let self else { return }
            if data.isEmpty {
                handle.readabilityHandler = nil
                return
            }
            guard let text = String(data: data, encoding: .utf8) else { return }
            self.lock.lock()
            if self.stderrText.count < 4_000 { self.stderrText += text }
            self.lock.unlock()
        }
        try process.run()
    }

    func stop() {
        stderrPipe.fileHandleForReading.readabilityHandler = nil
        guard !finished else { return }
        finished = true
        process.terminate()
        let deadline = Date().addingTimeInterval(2)
        while process.isRunning, Date() < deadline {
            Thread.sleep(forTimeInterval: 0.05)
        }
        if process.isRunning {
            process.interrupt()
            Thread.sleep(forTimeInterval: 0.2)
        }
        if process.isRunning {
            kill(process.processIdentifier, SIGKILL)
        }
    }

    deinit {
        stop()
    }
}

/// Keeps one forward per machine for as long as the launcher (or a `--tunnel` CLI
/// invocation) runs. The URL issued for a remote machine is only meaningful while this
/// process is alive.
enum SshTunnels {
    private static let lock = NSLock()
    private static var active: [String: SshTunnel] = [:]
    private static let firstPort = 13080
    private static let lastPort = 13095

    static func ensure(_ machine: Machine) async -> (SshTunnel?, String) {
        guard !machine.isLocal, !machine.sshDestination.isEmpty else {
            return (nil, "リモートの接続先が設定されていません")
        }
        let key = "\(machine.id):\(machine.port)"
        if let existing = tunnel(for: key), existing.isAlive {
            return (existing, "")
        }
        if let existing = tunnel(for: key) {
            remove(key)
            existing.stop()
        }

        guard let localPort = freePort() else {
            return (nil, "認証 URL 用のローカルポートを確保できませんでした")
        }
        let tunnel = SshTunnel(machine: machine, localPort: localPort)
        do {
            try tunnel.start()
        } catch {
            return (nil, "SSH トンネルを開始できません: \(error.localizedDescription)")
        }
        let listening = await Ports.waitUntilListening(localPort, timeout: 6)
        guard listening else {
            let detail = tunnel.errorText
            tunnel.stop()
            return (nil, detail.isEmpty
                ? "SSH トンネルを開けませんでした（接続先を確認してください）"
                : "SSH トンネルを開けませんでした: \(detail)")
        }
        lock.lock()
        active[key] = tunnel
        lock.unlock()
        return (tunnel, "")
    }

    static func tunnel(for key: String) -> SshTunnel? {
        lock.lock()
        defer { lock.unlock() }
        return active[key]
    }

    static func remove(_ key: String) {
        lock.lock()
        active.removeValue(forKey: key)
        lock.unlock()
    }

    static func disposeAll() {
        lock.lock()
        let tunnels = active.values
        active.removeAll()
        lock.unlock()
        for tunnel in tunnels { tunnel.stop() }
    }

    private static func freePort() -> Int? {
        for port in firstPort...lastPort where Ports.listenerPID(port) == nil {
            return port
        }
        return nil
    }
}
