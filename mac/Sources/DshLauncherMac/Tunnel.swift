import Darwin
import Foundation

/// Result of opening (or reusing) an SSH forward.
struct TunnelResult: Sendable {
    var ok: Bool
    var port: Int
    var message: String

    static func failure(_ message: String) -> TunnelResult {
        TunnelResult(ok: false, port: 0, message: message)
    }
}

/// Keeps ssh -N -L forwards alive so a remote DSH's loopback listener is reachable
/// from this Mac. Mirrors the Windows launcher's Tunnel.cs.
enum SshTunnels {
    private static let firstPort = 13080
    private static let portAttempts = 16
    private static let connectTimeout: TimeInterval = 6
    private static let pollNanoseconds: UInt64 = 120_000_000

    private static let lock = NSLock()
    private static var active: [String: Tunnel] = [:]

    /// One live ssh -N -L child.
    final class Tunnel: @unchecked Sendable {
        let machineId: String
        let port: Int
        let process: Process

        init(machineId: String, port: Int, process: Process) {
            self.machineId = machineId
            self.port = port
            self.process = process
        }

        var isAlive: Bool { process.isRunning }

        func dispose() {
            if process.isRunning {
                process.terminate()
            }
        }
    }

    // MARK: - Lifecycle

    /// Opens (or reuses) the forward for the machine.
    static func ensure(_ machine: Machine) async -> TunnelResult {
        if let existing = tunnel(for: machine.id),
           existing.isAlive,
           Ports.listenerPID(existing.port) != nil {
            return TunnelResult(ok: true, port: existing.port, message: "")
        }
        dispose(machine.id)

        var lastDetail: String?
        for port in firstPort..<(firstPort + portAttempts) {
            // The listener probe doubles as the free-port check. If another process
            // bound the port without listening, ssh says "Address already in use" and
            // the next candidate is tried below.
            if Ports.listenerPID(port) != nil { continue }

            switch await start(machine: machine, port: port) {
            case .ready(let tunnel):
                store(tunnel)
                return TunnelResult(ok: true, port: port, message: "")
            case .failed(let detail, let retryable):
                lastDetail = detail
                if !retryable { break }
            }
        }

        let detail = lastDetail ?? "空きポートが見つかりませんでした。"
        return .failure("SSH トンネルを開けませんでした。\(detail)")
    }

    static func isAlive(_ machineId: String) -> Bool {
        tunnel(for: machineId)?.isAlive == true
    }

    static func dispose(_ machineId: String) {
        lock.lock()
        let tunnel = active.removeValue(forKey: machineId)
        lock.unlock()
        tunnel?.dispose()
    }

    static func disposeAll() {
        lock.lock()
        let tunnels = Array(active.values)
        active.removeAll()
        lock.unlock()
        for tunnel in tunnels { tunnel.dispose() }
    }

    // MARK: - Start

    private enum StartOutcome {
        case ready(Tunnel)
        case failed(detail: String, retryable: Bool)
    }

    private static func start(machine: Machine, port: Int) async -> StartOutcome {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: SshTransport.executable)
        process.arguments = [
            "-N",
            "-o", "BatchMode=yes",
            "-o", "ConnectTimeout=5",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ExitOnForwardFailure=yes",
            "-o", "ServerAliveInterval=15",
            "-o", "ServerAliveCountMax=3",
            "-L", "127.0.0.1:\(port):127.0.0.1:\(machine.port)",
            machine.sshDestination,
        ]
        if let null = FileHandle(forWritingAtPath: "/dev/null") {
            process.standardOutput = null
        }

        let stderr = Pipe()
        process.standardError = stderr
        let capture = StderrCapture()
        capture.drain(stderr)

        do {
            try process.run()
        } catch {
            try? stderr.fileHandleForWriting.close()
            return .failed(detail: error.localizedDescription, retryable: false)
        }

        let deadline = Date().addingTimeInterval(connectTimeout)
        while Date() < deadline {
            if Ports.listenerPID(port) != nil {
                return .ready(Tunnel(machineId: machine.id, port: port, process: process))
            }
            if !process.isRunning { break }
            try? await Task.sleep(nanoseconds: pollNanoseconds)
        }

        // Not ready: stop the helper and report ssh's first complaint.
        if process.isRunning { process.terminate() }
        let exitDeadline = Date().addingTimeInterval(1)
        while process.isRunning && Date() < exitDeadline {
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        if process.isRunning { kill(process.processIdentifier, SIGKILL) }
        try? await Task.sleep(nanoseconds: 100_000_000)

        let detail = capture.firstLine ?? "ssh が終了しました。"
        let lower = detail.lowercased()
        let retryable = lower.contains("address already in use")
            || lower.contains("cannot listen to port")
            || lower.contains("could not request local forwarding")
        return .failed(detail: detail, retryable: retryable)
    }

    // MARK: - State

    private static func tunnel(for machineId: String) -> Tunnel? {
        lock.lock()
        defer { lock.unlock() }
        return active[machineId]
    }

    private static func store(_ tunnel: Tunnel) {
        lock.lock()
        let old = active.updateValue(tunnel, forKey: tunnel.machineId)
        lock.unlock()
        old?.dispose()
    }

    private final class StderrCapture: @unchecked Sendable {
        private let lock = NSLock()
        private var buffer = Data()

        func drain(_ pipe: Pipe) {
            let handle = pipe.fileHandleForReading
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let data = handle.readDataToEndOfFile()
                guard let self else { return }
                self.lock.lock()
                self.buffer.append(data)
                self.lock.unlock()
            }
        }

        var firstLine: String? {
            lock.lock()
            defer { lock.unlock() }
            let text = String(decoding: buffer, as: UTF8.self)
            return text
                .split(separator: "\n", omittingEmptySubsequences: true)
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                .first { !$0.isEmpty }
        }
    }
}
