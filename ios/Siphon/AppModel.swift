import SwiftUI
import UIKit

enum ItemState: String, Codable { case waiting, reading, downloading, saving, saved, failed, stopped
    var isBusy: Bool { self == .waiting || self == .reading || self == .downloading || self == .saving }
}

struct Item: Identifiable, Codable, Equatable {
    var id = UUID().uuidString
    var url: String
    var title: String
    var site: String
    var state = ItemState.waiting
    var detail = "Waiting"
    var percent = -1.0
    var thumbnail = ""
    var kind = "video"
    var files: [String] = []
    var date = Date()
    var fileURLs: [URL] { files.map { AppModel.documents.appendingPathComponent($0) }.filter { FileManager.default.fileExists(atPath: $0.path) } }
}

struct Release: Equatable { let version: String; let page: URL }

enum Want: String, CaseIterable, Identifiable {
    case auto, video, audio, wav
    var id: String { rawValue }
    var name: String { ["auto": "Auto", "video": "MP4 video", "audio": "M4A audio", "wav": "WAV audio"][rawValue]! }
    var short: String { ["auto": "Auto", "video": "MP4", "audio": "M4A", "wav": "WAV"][rawValue]! }
    var icon: String { ["auto": "sparkles", "video": "film", "audio": "music.note", "wav": "waveform"][rawValue]! }
}

@MainActor
final class AppModel: ObservableObject {
    nonisolated static let documents = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
    static let caps: [(name: String, value: Int)] = [("Best", 0), ("1080p", 1080), ("720p", 720), ("480p", 480), ("360p", 360)]

    @Published var items: [Item] = []
    @Published var engine = "Getting ready…"
    @Published var engineFailed = false
    @Published var updatingEngine = false
    @Published var release: Release?
    @Published var note = ""
    @Published var signedIn: [String] = []
    @AppStorage("want") var want = Want.auto
    @AppStorage("cap") var cap = 0
    @AppStorage("photos") var photos = true
    @AppStorage("checkUpdates") var checkUpdates = true
    @AppStorage("skipped") private var skipped = ""
    @AppStorage("checkedAt") private var checkedAt = 0.0
    @AppStorage("engineCheckedAt") private var engineCheckedAt = 0.0

    private let library = Engine.support.appendingPathComponent("library.json")
    private var running = false
    private var ready = false
    private var current: String?
    private var grace = UIBackgroundTaskIdentifier.invalid

    static var version: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?" }

    init() {
        if let data = try? Data(contentsOf: library), let saved = try? JSONDecoder().decode([Item].self, from: data) {
            items = saved.map { var i = $0; if i.state.isBusy { i.state = .stopped; i.detail = "Siphon was closed. Tap to try again."; i.percent = -1 }; return i }
        }
        signedIn = SignIn.signedIn()
        Task { await boot() }
    }

    private func boot() async {
        do {
            let version = try await Engine.shared.start()
            engine = "yt-dlp \(version)"; ready = true
            Log.add("Siphon \(Self.version), yt-dlp \(version), iOS \(UIDevice.current.systemVersion)")
            run()
        } catch { engine = error.localizedDescription; engineFailed = true; Log.add("Engine: \(error.localizedDescription)"); return }
        let now = Date().timeIntervalSince1970
        if checkUpdates && now - checkedAt > 12 * 3600 { _ = await checkForUpdate(asked: false) }
        if now - engineCheckedAt > 3 * 86400 && !running { await updateEngine() }
    }

    // MARK: Queue
    func add(_ text: String) {
        let links = Links.find(in: text)
        guard !links.isEmpty else { note = "That doesn't look like a link. Copy the link of a video, song or picture and paste it here."; return }
        note = ""
        let busy = Set(items.filter { $0.state.isBusy }.map(\.url))
        for link in links where !busy.contains(link) { items.insert(Item(url: link, title: Links.short(link), site: Links.site(link)), at: 0) }
        run()
    }

    func retry(_ item: Item) {
        guard let i = index(item.id), !items[i].state.isBusy else { return }
        items[i].state = .waiting; items[i].detail = "Waiting"; items[i].percent = -1; items[i].date = Date()
        run()
    }

    func stop(_ item: Item) {
        guard let i = index(item.id) else { return }
        if item.id == current { Engine.shared.stop(item.id); items[i].detail = "Stopping…" }
        else if items[i].state == .waiting { items[i].state = .stopped; items[i].detail = "Stopped. Tap to try again." }
    }

    func remove(_ item: Item, deletingFiles: Bool = false) {
        guard !item.state.isBusy else { return }
        if deletingFiles { item.fileURLs.forEach { try? FileManager.default.removeItem(at: $0) } }
        items.removeAll { $0.id == item.id }
        save()
    }

    private func index(_ id: String) -> Int? { items.firstIndex { $0.id == id } }
    private func save() { try? JSONEncoder().encode(items).write(to: library, options: .atomic) }

    private func run() {
        guard ready, !running else { return }
        running = true
        UIApplication.shared.isIdleTimerDisabled = true
        // iOS gives an app that leaves the screen about half a minute to finish.
        grace = UIApplication.shared.beginBackgroundTask { [weak self] in MainActor.assumeIsolated { self?.endGrace() } }
        Task {
            while let next = items.last(where: { $0.state == .waiting }) { await download(next.id) }
            running = false
            UIApplication.shared.isIdleTimerDisabled = false
            endGrace()
        }
    }

    private func endGrace() { if grace != .invalid { UIApplication.shared.endBackgroundTask(grace); grace = .invalid } }

    private func change(_ id: String, _ edit: (inout Item) -> Void) { if let i = index(id) { edit(&items[i]) } }

    private func download(_ id: String) async {
        guard let i = index(id) else { return }
        let url = items[i].url, want = self.want
        current = id
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("work-\(id)", isDirectory: true)
        try? FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: work); current = nil; save() }
        change(id) { $0.state = .reading; $0.detail = "Reading the link…" }
        Log.add("Link: \(url)")
        do {
            let pieces = try await Engine.shared.download(id: id, url: url, folder: work, want: want == .wav ? "audio" : want.rawValue, cap: cap) { [weak self] event in
                Task { @MainActor [weak self] in self?.heard(id, event) }
            }
            change(id) { $0.state = .saving; $0.detail = "Saving…"; $0.percent = -1 }
            var names: [String] = [], extra = ""
            for piece in pieces {
                let (file, message) = try await finish(piece, want: want, work: work)
                names.append(file); if !message.isEmpty { extra = message }
            }
            guard !names.isEmpty else { throw EngineError(message: "No video, audio or image was found at this link.") }
            change(id) {
                $0.files = names; $0.state = .saved; $0.percent = 100
                $0.detail = (names.count > 1 ? "\(names.count) files saved" : "Saved") + (extra.isEmpty ? "" : " · " + extra)
            }
            Log.add("Saved: " + names.joined(separator: ", "))
            UINotificationFeedbackGenerator().notificationOccurred(.success)
        } catch {
            let stopped = (error as? EngineError)?.stopped == true
            change(id) { $0.state = stopped ? .stopped : .failed; $0.detail = stopped ? "Stopped. Tap to try again." : error.localizedDescription; $0.percent = -1 }
            Log.add("FAILED: \(error.localizedDescription)")
        }
    }

    private func heard(_ id: String, _ event: [String: Any]) {
        guard id == current else { return }
        switch event["t"] as? String {
        case "info":
            let label = event["label"] as? String ?? ""
            change(id) {
                if let t = event["title"] as? String, !t.isEmpty { $0.title = t }
                if let t = event["thumbnail"] as? String, !t.isEmpty { $0.thumbnail = t }
                if let k = event["kind"] as? String { $0.kind = k }
                $0.state = .downloading; $0.percent = -1; $0.detail = label.isEmpty ? "Starting…" : "Starting… · \(label)"
            }
        case "progress":
            let done = event["done"] as? Double ?? 0, total = event["total"] as? Double ?? 0, speed = event["speed"] as? Double ?? 0, eta = event["eta"] as? Double ?? 0
            change(id) {
                guard $0.state == .downloading else { return }
                $0.percent = event["percent"] as? Double ?? -1
                var parts = [total > 0 ? "\(Self.size(done)) of \(Self.size(total))" : Self.size(done)]
                if speed > 0 { parts.append(Self.size(speed) + "/s") }
                if eta >= 1 && eta < 86400 { parts.append(eta < 60 ? "\(Int(eta)) s left" : "\(Int(eta / 60)) min left") }
                $0.detail = parts.joined(separator: " · ")
            }
        case "log": Log.add(event["text"] as? String ?? "")
        default: break
        }
    }

    static func size(_ bytes: Double) -> String { ByteCountFormatter.string(fromByteCount: Int64(bytes), countStyle: .file) }

    /// Joins or converts what was downloaded, moves it to On My iPhone → Siphon, and copies it to Photos.
    private func finish(_ piece: Engine.Piece, want: Want, work: URL) async throws -> (String, String) {
        guard var file = piece.files.first else { throw EngineError(message: "The download is missing.") }
        var kind = piece.kind, message = ""
        if piece.stream { message = "this site only sends a .ts file, which plays in VLC" }
        else if piece.how == "merge", piece.files.count > 1 { file = try await Media.merge(video: file, audio: piece.files[1], into: work) }
        else if piece.how == "extract" || (kind == "audio" && ["m4a", "mp4"].contains(file.pathExtension.lowercased())) { file = try await Media.sound(of: file, into: work); kind = "audio" }
        if want == .wav && kind == "audio" && !piece.stream {
            do { file = try Media.wav(from: file, into: work) } catch { Log.add("WAV: \(error.localizedDescription)"); message = "kept as \(file.pathExtension.uppercased()), iOS can't turn it into WAV" }
        }
        let target = Self.free(name: piece.title, ext: piece.stream ? "ts" : file.pathExtension)
        try FileManager.default.moveItem(at: file, to: target)
        if photos && !piece.stream && (kind == "video" || kind == "image") {
            switch await Media.saveToPhotos(target, video: kind == "video") {
            case .saved: message = "in Photos and Files"
            case .refused: message = "in Files. Allow Photos in iPhone Settings → Siphon to save there too"
            case .unsuitable: message = "in Files. Photos can't show this format"
            }
        }
        return (target.lastPathComponent, message)
    }

    private static func free(name: String, ext: String) -> URL {
        var clean = name.components(separatedBy: CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)).joined(separator: " ").trimmingCharacters(in: .whitespaces)
        while clean.utf8.count > 150 { clean.removeLast() }
        if clean.isEmpty || clean.hasPrefix(".") { clean = "Download " + clean }
        var url = documents.appendingPathComponent(clean + "." + ext), n = 2
        while FileManager.default.fileExists(atPath: url.path) { url = documents.appendingPathComponent("\(clean) \(n).\(ext)"); n += 1 }
        return url
    }

    // MARK: Updates
    /// Asks GitHub which version is newest. Nothing about you or your downloads is sent.
    func checkForUpdate(asked: Bool) async -> String {
        struct Asset: Decodable { let name: String }
        struct Answer: Decodable { let tag_name: String; let html_url: URL; let assets: [Asset] }
        var request = URLRequest(url: URL(string: "https://api.github.com/repos/otterdrew/siphon/releases/latest")!, timeoutInterval: 15)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        do {
            let answer = try JSONDecoder().decode(Answer.self, from: try await URLSession.shared.data(for: request).0)
            checkedAt = Date().timeIntervalSince1970
            let version = answer.tag_name.trimmingCharacters(in: CharacterSet(charactersIn: "vV"))
            guard answer.assets.contains(where: { $0.name.hasSuffix(".ipa") }), Self.isNewer(version, than: Self.version) else { return "Siphon \(Self.version) is the newest version." }
            if asked || skipped != version { release = Release(version: version, page: answer.html_url) }
            return "Siphon \(version) is out."
        } catch { return "Couldn't reach GitHub. Try again later." }
    }

    func later() { skipped = release?.version ?? ""; release = nil }

    nonisolated static func isNewer(_ a: String, than b: String) -> Bool { a.compare(b, options: .numeric) == .orderedDescending }

    /// Sites change often, so Siphon fetches a newer yt-dlp every few days. It is used from the next start.
    func updateEngine() async {
        guard ready, !updatingEngine else { return }
        updatingEngine = true
        defer { updatingEngine = false }
        do {
            let answer = try await Engine.shared.call("update", [:])
            engineCheckedAt = Date().timeIntervalSince1970
            let version = answer["version"] as? String ?? "?"
            engine = answer["updated"] as? Bool == true ? "yt-dlp \(version) is ready. Close and reopen Siphon to use it." : "yt-dlp \(version) (newest)"
        } catch { Log.add("Engine update: \(error.localizedDescription)") }
    }
}

enum Links {
    static func find(in text: String) -> [String] {
        var found: [String] = []
        let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue)
        detector?.enumerateMatches(in: text, range: NSRange(text.startIndex..., in: text)) { match, _, _ in
            guard let url = match?.url, let host = url.host, host.contains(".") else { return }
            // Links typed without https:// are found as http://.
            let typed = Range(match!.range, in: text).map { text[$0].lowercased() } ?? ""
            let link = url.scheme == "http" && !typed.hasPrefix("http://") ? "https" + url.absoluteString.dropFirst(4) : url.absoluteString
            if (url.scheme == "https" || url.scheme == "http") && !found.contains(link) { found.append(link) }
        }
        return found
    }

    private static let names: [(String, [String])] = [
        ("YouTube Music", ["music.youtube.com"]), ("YouTube", ["youtube.com", "youtu.be"]), ("TikTok", ["tiktok.com"]), ("Instagram", ["instagram.com"]), ("X", ["x.com", "twitter.com", "t.co"]),
        ("SoundCloud", ["soundcloud.com"]), ("Reddit", ["reddit.com", "redd.it"]), ("Facebook", ["facebook.com", "fb.watch"]), ("Threads", ["threads.net", "threads.com"]), ("Twitch", ["twitch.tv"]),
        ("Vimeo", ["vimeo.com"]), ("Pinterest", ["pinterest.com", "pin.it"]), ("Discord", ["discordapp.com", "discordapp.net", "discord.com"]), ("Bandcamp", ["bandcamp.com"]), ("Dailymotion", ["dailymotion.com"]),
        ("Tumblr", ["tumblr.com"]), ("Bilibili", ["bilibili.com", "b23.tv"]), ("Bluesky", ["bsky.app"]), ("Internet Archive", ["archive.org"])]

    static func short(_ link: String) -> String { link.replacingOccurrences(of: "^https?://(www\\.)?", with: "", options: .regularExpression) }

    static func site(_ link: String) -> String {
        let host = URL(string: link)?.host?.lowercased() ?? ""
        for (name, hosts) in names where hosts.contains(where: { host == $0 || host.hasSuffix("." + $0) }) { return name }
        return host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
    }
}
