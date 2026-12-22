import Foundation

struct EngineError: LocalizedError {
    let message: String
    var stopped = false
    var errorDescription: String? { message }
}

/// Runs one thing at a time on its own thread. JavaScriptCore and yt-dlp nest deeply, so the thread gets a big stack.
private final class EngineThread: Thread {
    private let lock = NSCondition()
    private var work: [() -> Void] = []

    override init() {
        super.init()
        name = "Siphon engine"; stackSize = 32 << 20; qualityOfService = .userInitiated
        start()
    }

    override func main() {
        while true {
            lock.lock()
            while work.isEmpty { lock.wait() }
            let next = work.removeFirst()
            lock.unlock()
            autoreleasepool { next() }
        }
    }

    func run(_ job: @escaping () -> Void) { lock.lock(); work.append(job); lock.signal(); lock.unlock() }
}

/// yt-dlp inside the app. See ../engine/siphon_engine.py.
final class Engine: @unchecked Sendable {
    static let shared = Engine()
    private let thread = EngineThread()
    private let lock = NSLock()
    private var stopped = Set<String>()
    private var listeners: [String: ([String: Any]) -> Void] = [:]

    static let support: URL = {
        let u = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Siphon", isDirectory: true)
        try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
        return u
    }()
    static let cookies = support.appendingPathComponent("cookies.txt")

    private init() {
        SiphonPython.onEvent = { [weak self] job, json in
            guard let self else { return true }
            self.lock.lock()
            let stop = self.stopped.contains(job), listener = self.listeners[job]
            self.lock.unlock()
            if let listener, let data = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any] { listener(data) }
            return stop
        }
    }

    func start() async throws -> String {
        let bundle = Bundle.main.resourceURL!
        let library = bundle.appendingPathComponent("python/lib")
        let version = (try? FileManager.default.contentsOfDirectory(atPath: library.path))?.first { $0.hasPrefix("python3.") } ?? "python3.13"
        let standard = library.appendingPathComponent(version)
        let folders = [standard.path, standard.appendingPathComponent("lib-dynload").path, bundle.appendingPathComponent("engine").path]
        let problem: String? = await withCheckedContinuation { done in
            thread.run { done.resume(returning: SiphonPython.start(withHome: bundle.appendingPathComponent("python").path, folders: folders)) }
        }
        if let problem { throw EngineError(message: problem) }
        let cache = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("engine")
        let answer = try await call("setup", ["support": Self.support.path, "cache": cache.path, "bundled": bundle.appendingPathComponent("app_packages").path])
        return answer["version"] as? String ?? "?"
    }

    func call(_ function: String, _ argument: [String: Any]) async throws -> [String: Any] {
        let json = String(decoding: try JSONSerialization.data(withJSONObject: argument), as: UTF8.self)
        let text: String = await withCheckedContinuation { done in thread.run { done.resume(returning: SiphonPython.call(function, json: json)) } }
        guard let answer = try JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { throw EngineError(message: "The download engine gave no answer.") }
        if answer["ok"] as? Bool == true { return answer }
        if let detail = answer["detail"] as? String { Log.add(detail) }
        throw EngineError(message: answer["error"] as? String ?? "The download failed.", stopped: answer["stopped"] as? Bool ?? false)
    }

    struct Piece { let how, title, id, kind, thumbnail: String; let files: [URL]; let stream: Bool }

    func download(id: String, url: String, folder: URL, want: String, cap: Int, event: @escaping ([String: Any]) -> Void) async throws -> [Piece] {
        lock.withLock { stopped.remove(id); listeners[id] = event }
        defer { lock.withLock { listeners[id] = nil; stopped.remove(id) } }
        let answer = try await call("download", ["id": id, "url": url, "folder": folder.path, "want": want, "cap": cap, "cookies": Self.cookies.path])
        return (answer["items"] as? [[String: Any]] ?? []).map { i in
            func text(_ k: String) -> String { i[k] as? String ?? "" }
            return Piece(how: text("how"), title: text("title"), id: text("id"), kind: text("kind"), thumbnail: text("thumbnail"),
                         files: (i["files"] as? [String] ?? []).map { URL(fileURLWithPath: $0) }, stream: i["stream"] as? Bool ?? false)
        }
    }

    func stop(_ id: String) { lock.withLock { _ = stopped.insert(id) } }
}

/// A short activity log for Settings → Copy activity log. It stays on the phone.
enum Log {
    private static let lock = NSLock()
    private static var lines: [String] = []
    static func add(_ s: String) { lock.withLock { lines.append(s); if lines.count > 400 { lines.removeFirst(lines.count - 400) } } }
    static var text: String { lock.withLock { lines.joined(separator: "\n") } }
}
