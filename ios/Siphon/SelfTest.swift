#if DEBUG
import AVFoundation
import Foundation

/// Used by the automatic build (../test.sh): downloads the links in SIPHON_TEST and writes what came out to Documents/test.json.
@MainActor
enum SelfTest {
    static func run(_ model: AppModel) async {
        let environment = ProcessInfo.processInfo.environment
        if environment["SIPHON_NEW"] != nil { model.release = Release(version: "9.9.9", page: URL(string: "https://github.com/otterdrew/siphon/releases/latest")!) }
        guard let list = environment["SIPHON_TEST"] else { return }
        var report: [String: Any] = ["app": AppModel.version]
        let began = Date()
        while model.engine.hasPrefix("Getting") { try? await Task.sleep(nanoseconds: 100_000_000) }
        report["engine"] = model.engine; report["startSeconds"] = Date().timeIntervalSince(began)
        report["versions"] = AppModel.isNewer("1.10.0", than: "1.9.2") && !AppModel.isNewer("1.1.0", than: "1.1.0") && !AppModel.isNewer("1.0.9", than: "1.1.0")
        report["links"] = Links.find(in: "look https://youtu.be/x?a=1 and tiktok.com/@a/video/1!").joined(separator: " ")

        // YouTube's own player script, solved with JavaScriptCore on the engine's thread. Checked by the script that started this test.
        if let player = environment["SIPHON_PLAYER"] {
            do { let a = try await Engine.shared.call("solve", ["player": player, "challenges": ["rYKKd90cGmViBQaX"]]); report["solve"] = a["results"] ?? ""; report["solveSeconds"] = a["seconds"] ?? 0; report["solveAgainSeconds"] = try await Engine.shared.call("solve", ["player": player, "challenges": ["rYKKd90cGmViBQaX"]])["seconds"] ?? 0 } catch { report["solve"] = error.localizedDescription }
        }
        var results: [[String: Any]] = []
        for entry in list.split(separator: " ").map(String.init) {
            let parts = entry.split(separator: "|", maxSplits: 1).map(String.init)
            model.want = Want(rawValue: parts[0]) ?? .auto
            let start = Date()
            model.add(parts[1])
            while model.items.contains(where: { $0.state.isBusy }) { try? await Task.sleep(nanoseconds: 100_000_000) }
            guard let item = model.items.first else { continue }
            var r: [String: Any] = ["url": parts[1], "want": parts[0], "state": item.state.rawValue, "detail": item.detail, "title": item.title, "seconds": Date().timeIntervalSince(start)]
            var files: [String] = []
            for file in item.fileURLs {
                let asset = AVURLAsset(url: file)
                let playable = (try? await asset.load(.isPlayable)) ?? false, length = (try? await asset.load(.duration))?.seconds ?? 0
                let tracks = (try? await asset.load(.tracks)) ?? []
                var kinds: [String] = []
                for t in tracks { let s = (try? await t.load(.naturalSize)) ?? .zero; kinds.append(t.mediaType == .video ? "video \(Int(s.width))x\(Int(s.height))" : t.mediaType.rawValue) }
                let size = (try? FileManager.default.attributesOfItem(atPath: file.path)[.size] as? Int) ?? 0
                files.append("\(file.lastPathComponent) | \(size) bytes | playable \(playable) | \(String(format: "%.1f", length)) s | \(kinds.joined(separator: " + "))")
            }
            r["files"] = files
            results.append(r)
        }
        report["results"] = results; report["log"] = Log.text
        if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]) { try? data.write(to: AppModel.documents.appendingPathComponent("test.json"), options: .atomic) }
    }
}
#endif
