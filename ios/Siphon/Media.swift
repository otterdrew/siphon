import AVFoundation
import Photos
import UIKit

/// Joins, trims and converts with what iOS already has. Picture and sound are copied, not re-encoded, so it takes a second or two.
enum Media {
    static func merge(video: URL, audio: URL, into folder: URL) async throws -> URL {
        let mix = AVMutableComposition()
        try await add(.video, from: video, to: mix)
        try await add(.audio, from: audio, to: mix)
        return try await copy(mix, into: folder, as: .mp4)
    }

    /// The sound of a video as M4A, or a clean M4A from one that was sent in pieces.
    static func sound(of file: URL, into folder: URL) async throws -> URL {
        let mix = AVMutableComposition()
        try await add(.audio, from: file, to: mix)
        do { return try await copy(mix, into: folder, as: .m4a) } catch {
            return try await copy(mix, into: folder, as: .m4a, preset: AVAssetExportPresetAppleM4A)
        }
    }

    private static func add(_ type: AVMediaType, from file: URL, to mix: AVMutableComposition) async throws {
        let asset = AVURLAsset(url: file, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        guard let track = try await asset.loadTracks(withMediaType: type).first,
              let copy = mix.addMutableTrack(withMediaType: type, preferredTrackID: kCMPersistentTrackID_Invalid)
        else { throw EngineError(message: type == .audio ? "There is no sound in this post." : "iOS can't read this video.") }
        let range = try await track.load(.timeRange)
        try copy.insertTimeRange(range, of: track, at: .zero)
        if type == .video { copy.preferredTransform = try await track.load(.preferredTransform) }
    }

    private static func copy(_ asset: AVAsset, into folder: URL, as type: AVFileType, preset: String = AVAssetExportPresetPassthrough) async throws -> URL {
        guard let export = AVAssetExportSession(asset: asset, presetName: preset) else { throw EngineError(message: "iOS can't save this file.") }
        let out = folder.appendingPathComponent(UUID().uuidString + (type == .m4a ? ".m4a" : ".mp4"))
        export.outputURL = out; export.outputFileType = type
        await export.export()
        guard export.status == .completed else { throw export.error ?? EngineError(message: "iOS couldn't save this file.") }
        return out
    }

    static func wav(from file: URL, into folder: URL) throws -> URL {
        let input = try AVAudioFile(forReading: file), out = folder.appendingPathComponent(UUID().uuidString + ".wav")
        let format = input.processingFormat
        let settings: [String: Any] = [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: format.sampleRate, AVNumberOfChannelsKey: format.channelCount,
                                       AVLinearPCMBitDepthKey: 16, AVLinearPCMIsFloatKey: false, AVLinearPCMIsBigEndianKey: false]
        let output = try AVAudioFile(forWriting: out, settings: settings, commonFormat: format.commonFormat, interleaved: format.isInterleaved)
        guard let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 1 << 16) else { throw EngineError(message: "Not enough memory to make a WAV.") }
        while input.framePosition < input.length {
            try input.read(into: buffer)
            if buffer.frameLength == 0 { break }
            try output.write(from: buffer)
        }
        return out
    }

    enum PhotoResult { case saved, refused, unsuitable }

    static func saveToPhotos(_ file: URL, video: Bool) async -> PhotoResult {
        if video && !UIVideoAtPathIsCompatibleWithSavedPhotosAlbum(file.path) { return .unsuitable }
        let access = await PHPhotoLibrary.requestAuthorization(for: .addOnly)
        guard access == .authorized || access == .limited else { return .refused }
        do {
            try await PHPhotoLibrary.shared().performChanges {
                let request = PHAssetCreationRequest.forAsset()
                request.addResource(with: video ? .video : .photo, fileURL: file, options: nil)
            }
            return .saved
        } catch { Log.add("Photos: \(error.localizedDescription)"); return .unsuitable }
    }
}
