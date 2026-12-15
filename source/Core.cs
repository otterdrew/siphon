using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Siphon
{
    public class Preferences
    {
        public int Version { get; set; }
        public string Folder { get; set; }
        public int Quality { get; set; }
        public int Format { get; set; }
        public int Profile { get; set; }
        public int Cookies { get; set; }
        public bool Subtitles { get; set; }
        public bool Thumbnail { get; set; }
        public bool ReduceMotion { get; set; }
        public bool OpenFolderWhenDone { get; set; }
        public bool AutomaticFormat { get; set; }
    }
    public static class AppPaths
    {
        public const string Name = "Siphon";
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Bin = Path.Combine(Root, "bin");
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Siphon");
        public static readonly string Settings = Path.Combine(Data, "settings.json");
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        public static string Downloads()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B"); IntPtr pointer;
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out pointer) == 0) { try { return Marshal.PtrToStringUni(pointer); } finally { Marshal.FreeCoTaskMem(pointer); } }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        public static string DefaultFolder() { return Path.Combine(Downloads(), "Siphon Downloads"); }
        public static Preferences Load()
        {
            try
            {
                var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(Settings));
                if (p != null && !String.IsNullOrWhiteSpace(p.Folder))
                {
                    p.Version = 5; p.Quality = Clamp(p.Quality, 0, Engine.Heights.Length - 1); p.Format = Clamp(p.Format, 0, Engine.Formats.Length - 1);
                    p.Profile = Clamp(p.Profile, 0, Engine.Profiles[p.Format].Length - 1); p.Cookies = Clamp(p.Cookies, 0, Engine.CookieSources.Length - 1); return p;
                }
            }
            catch { }
            return new Preferences { Version = 5, Folder = DefaultFolder(), Quality = 0, Format = Engine.Auto, AutomaticFormat = true, OpenFolderWhenDone = true };
        }
        static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
        public static void Save(Preferences p)
        {
            Directory.CreateDirectory(Data); p.Version = 5;
            string temp = Settings + ".new"; File.WriteAllText(temp, new JavaScriptSerializer().Serialize(p), Encoding.UTF8);
            if (File.Exists(Settings)) File.Replace(temp, Settings, null); else File.Move(temp, Settings);
        }
    }
    public class DownloadOptions
    {
        public string Folder;
        public int Quality = 0;
        public int Format;
        public int Profile;
        public int Cookies;
        public bool Subtitles;
        public bool Thumbnail;
        /// <summary>True when Siphon picked the output itself (Auto), so direct files are saved untouched.</summary>
        public bool Auto;
        public MediaInfo Info;
    }
    public class MediaInfo
    {
        public string Title;
        public string Platform;
        public string Kind;
        public double Duration;
        public string Thumbnail;
        public string Uploader;
        public int Count = 1;
        public bool Direct;
        public string DirectUrl;
        /// <summary>Address the engine should use when it differs from the pasted link (for example a Vimeo player link).</summary>
        public string SourceUrl;
        public long Size = -1;
        public string Label { get { return Platform + " · " + Kind + (Count > 1 ? " ×" + Count : ""); } }
    }
    public class EngineEvent
    {
        public string Kind;
        public string Text;
        public double Percent;
    }
    public static class Engine
    {
        public static readonly string[] QualityNames = { "Best available", "8K / 4320p", "4K / 2160p", "2K / 1440p", "Full HD / 1080p", "HD / 720p", "SD / 480p", "360p", "240p", "144p" };
        public static readonly int[] Heights = { 0, 4320, 2160, 1440, 1080, 720, 480, 360, 240, 144 };
        // Output formats. 0 is Auto, 1-6 are video, 7 and up are audio.
        public const int Auto = 0, MP4 = 1, MKV = 2, WEBM = 3, MOV = 4, AVI = 5, GIF = 6, MP3 = 7, M4A = 8, OPUS = 9, OGG = 10, FLAC = 11, WAV = 12, AIFF = 13, ALAC = 14;
        public static readonly string[] Formats = { "Auto", "MP4", "MKV", "WEBM", "MOV", "AVI", "GIF", "MP3 audio", "M4A audio", "OPUS audio", "OGG audio", "FLAC audio", "WAV audio", "AIFF audio", "ALAC audio" };
        static readonly string[] Extensions = { "", "mp4", "mkv", "webm", "mov", "avi", "gif", "mp3", "m4a", "opus", "ogg", "flac", "wav", "aiff", "m4a" };
        public static bool IsAudio(int format) { return format >= MP3; }
        public static bool IsVideo(int format) { return format >= MP4 && format <= GIF; }
        public static readonly string[][] Profiles = {
            new [] { "Detect each link" },
            new [] { "Original / plays everywhere", "High quality / H.264", "Balanced / H.264", "Small file / H.264", "Smaller file / H.265 (HEVC)" },
            new [] { "Original / no re-encode", "Lossless / FFV1", "High quality / H.264" },
            new [] { "Original when possible / else VP9", "High quality / VP9", "Small file / VP9" },
            new [] { "Editing / ProRes 422 HQ", "Editing / ProRes 4444", "High quality / H.264" },
            new [] { "Editing / Motion JPEG", "Balanced / H.264", "Lossless video / FFV1" },
            new [] { "480 px wide / 15 fps", "720 px wide / 20 fps", "320 px wide / 12 fps (small)" },
            new [] { "Best / variable bitrate", "320 kbps", "192 kbps", "128 kbps" },
            new [] { "Best quality", "256 kbps", "192 kbps", "128 kbps" },
            new [] { "Best quality", "160 kbps", "128 kbps", "96 kbps" },
            new [] { "Best / variable bitrate", "256 kbps", "192 kbps", "128 kbps" },
            new [] { "Lossless / source quality" },
            new [] { "PCM 16-bit / source rate", "PCM 24-bit / source rate", "Float 32-bit / source rate" },
            new [] { "PCM 16-bit / source rate", "PCM 24-bit / source rate" },
            new [] { "Lossless / source quality" }
        };
        static readonly string[][] Tags = {
            new [] { "auto" },
            new [] { "original", "h264-hq", "h264-balanced", "h264-small", "h265" },
            new [] { "original", "ffv1-lossless", "h264-hq" },
            new [] { "webm", "vp9-hq", "vp9-small" },
            new [] { "prores422hq", "prores4444", "h264-hq" },
            new [] { "mjpeg", "h264-balanced", "ffv1-lossless" },
            new [] { "gif480", "gif720", "gif320" },
            new [] { "vbr", "320k", "192k", "128k" },
            new [] { "aac", "aac256k", "aac192k", "aac128k" },
            new [] { "opus", "opus160k", "opus128k", "opus96k" },
            new [] { "vorbis", "vorbis256k", "vorbis192k", "vorbis128k" },
            new [] { "flac" },
            new [] { "pcm16", "pcm24", "float32" },
            new [] { "aiff16", "aiff24" },
            new [] { "alac" }
        };
        // yt-dlp --audio-format / --audio-quality per audio format. AIFF and ALAC are made by FFmpeg afterwards (yt-dlp turns "alac" into AAC).
        static readonly Dictionary<int, string> AudioCodec = new Dictionary<int, string> { { MP3, "mp3" }, { M4A, "m4a" }, { OPUS, "opus" }, { OGG, "vorbis" }, { FLAC, "flac" }, { WAV, "wav" } };
        static readonly Dictionary<int, string[]> AudioQuality = new Dictionary<int, string[]> { { MP3, new [] { "0", "320K", "192K", "128K" } }, { M4A, new [] { "0", "256K", "192K", "128K" } }, { OPUS, new [] { "0", "160K", "128K", "96K" } }, { OGG, new [] { "0", "256K", "192K", "128K" } } };
        /// <summary>GIF is for clips: longer videos make enormous files.</summary>
        public const double GifMaxSeconds = 120;
        public static readonly string[] CookieSources = { "Off: public posts only", "Firefox", "Chrome", "Edge", "Brave", "Opera", "Vivaldi" };
        static readonly string[] CookieIds = { "", "firefox", "chrome", "edge", "brave", "opera", "vivaldi" };
        static readonly string[] VideoExt = { "mp4", "m4v", "webm", "mov", "mkv", "avi", "wmv", "flv", "ts", "m2ts", "3gp", "mpg", "mpeg" };
        static readonly string[] AudioExt = { "mp3", "m4a", "aac", "wav", "flac", "ogg", "oga", "opus", "aiff", "aif", "wma", "alac" };
        static readonly string[] ImageExt = { "jpg", "jpeg", "png", "gif", "webp", "avif", "bmp", "tif", "tiff", "heic", "svg" };
        static readonly string[] FileExt = { "zip", "rar", "7z", "tar", "gz", "pdf", "psd", "clip", "kra", "blend", "fbx", "obj", "glb", "gltf", "stl", "rbxm", "rbxl", "txt", "json", "exe", "msi", "apk", "iso", "srt", "vtt", "ttf", "otf", "docx", "xlsx", "pptx", "csv" };

        public static string Description(int format, int profile)
        {
            switch (format)
            {
                case Auto: return "Audio is saved as MP3, video as MP4, and images or files exactly as they are.";
                case MP3: return "Plays everywhere. MP3 encoding changes the original audio; resolution does not apply.";
                case M4A: return "AAC audio in an .m4a file. If the source is already AAC it is kept as is, with no quality loss.";
                case OPUS: return "Small files that sound great. YouTube audio is usually Opus already, so it is kept as is.";
                case OGG: return "Ogg Vorbis, an open format that games and Linux apps like. The audio is re-encoded.";
                case FLAC: return "Lossless FLAC. Saves the source exactly, but can't restore detail a compressed source never had.";
                case WAV: return "Uncompressed WAV at the source sample rate. Larger files; converting compressed audio cannot restore lost detail.";
                case AIFF: return "Uncompressed AIFF for Mac and music apps like Logic and GarageBand. Large files; can't restore lost detail.";
                case ALAC: return "Apple Lossless in an .m4a file, for iTunes and Apple Music. Can't restore detail a compressed source never had.";
                case GIF: return "Silent, looping GIF for short clips (up to " + (int)(GifMaxSeconds / 60) + " minutes). Large files and only 256 colours.";
                case WEBM: return profile == 0 ? "Keeps the original VP9/AV1 and Opus streams when the site has them; otherwise converts to VP9." : "Converts to VP9 video and Opus audio. VP9 encoding is slow on long videos.";
            }
            if (format == MP4 && profile == 0) return "Original quality as H.264 + AAC, which plays everywhere. Kept as is when the site has it; otherwise only the part that won't play is converted.";
            if (format == MKV && profile == 0) return "Keeps the original video and audio streams exactly (often AV1, VP9 or H.265). No re-encoding or quality loss.";
            if (format == MP4 && profile == 4) return "H.265 (HEVC) files are about half the size of H.264. Some older players can't open them.";
            if (format == MKV && profile == 1) return "Lossless FFV1 video with original audio. Large files; no lost detail from video encoding.";
            if (format == AVI && profile == 2) return "Lossless FFV1 video and uncompressed PCM audio. Large files; player support varies.";
            if (format == MOV && profile < 2) return "ProRes for editing. High quality, larger files. This is a lossy codec, not lossless.";
            if (format == AVI && profile == 0) return "Motion JPEG and PCM audio for editing. Larger files; video is re-encoded.";
            return "Re-encodes to H.264 for compatibility. Smaller presets trade detail for file size.";
        }
        public static bool NeedsConversion(DownloadOptions o) { return o.Format == AIFF || o.Format == ALAC || (IsVideo(o.Format) && !((o.Format == MP4 || o.Format == MKV) && o.Profile == 0)); }
        public static string ProfileTag(DownloadOptions o) { return Tags[o.Format][o.Profile]; }
        public static string OutputLabel(DownloadOptions o)
        {
            if (o.Info != null && o.Info.Direct && SavesDirectly(o)) return "Original file";
            return Formats[o.Format];
        }
        public static bool ValidUrl(string value)
        {
            Uri uri; return !String.IsNullOrWhiteSpace(value) && !value.Any(Char.IsWhiteSpace) && Uri.TryCreate(value, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && !String.IsNullOrWhiteSpace(uri.Host) && String.IsNullOrEmpty(uri.UserInfo);
        }
        /// <summary>Accepts links pasted without a scheme (youtube.com/..., www.tiktok.com/...).</summary>
        public static string Normalize(string value)
        {
            value = (value ?? "").Trim().Trim('<', '>', '"', '\'');
            if (value.Length > 0 && !value.Contains("://") && Regex.IsMatch(value, @"^(www\.)?[a-z0-9-]+(\.[a-z0-9-]+)+(/|$)", RegexOptions.IgnoreCase)) value = "https://" + value;
            return value;
        }
        public static string Quote(string value)
        {
            var b = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value) { if (c == '\\') { slashes++; continue; } if (c == '"') { b.Append('\\', slashes * 2 + 1); b.Append('"'); slashes = 0; continue; } b.Append('\\', slashes); slashes = 0; b.Append(c); }
            b.Append('\\', slashes * 2); return b.Append('"').ToString();
        }
        public static void Validate(DownloadOptions o)
        {
            if (o.Quality < 0 || o.Quality >= Heights.Length || o.Format < 0 || o.Format >= Formats.Length || o.Profile < 0 || o.Profile >= Profiles[o.Format].Length || o.Cookies < 0 || o.Cookies >= CookieSources.Length) throw new ArgumentException("Choose a valid resolution, format, and encoding profile.");
        }
        static void AddCookies(List<string> a, int cookies) { if (cookies > 0 && cookies < CookieIds.Length) { a.Add("--cookies-from-browser"); a.Add(CookieIds[cookies]); } }
        public static List<string> Arguments(string url, DownloadOptions o)
        {
            if (!ValidUrl(url)) throw new ArgumentException("Enter one complete http:// or https:// link per line."); Validate(o);
            if (o.Format == Auto) throw new ArgumentException("Inspect the link and resolve Auto before building download arguments.");
            bool convert = NeedsConversion(o); string target = convert ? Path.Combine(o.Folder, ".siphon-cache") : o.Folder;
            string suffix = convert ? "source" : ProfileTag(o);
            var a = new List<string> {
                "--ignore-config", "--no-playlist", "--playlist-items", "1:30", "--no-overwrites", "--continue", "--newline", "--progress", "--no-colors", "--no-quiet", "--no-simulate",
                "--encoding", "utf-8", "--windows-filenames", "--socket-timeout", "30", "--retries", "5", "--fragment-retries", "5", "--extractor-retries", "2", "--concurrent-fragments", "4", "--progress-delta", "0.3",
                "--ffmpeg-location", AppPaths.Bin, "--js-runtimes", "deno:" + Path.Combine(AppPaths.Bin, "deno.exe"), "--paths", target,
                "--paths", "subtitle:" + o.Folder, "--paths", "thumbnail:" + o.Folder,
                "--output", IsAudio(o.Format) ? "%(title).90B [%(id)s] [audio-" + suffix + "].%(ext)s" : "%(title).85B [%(id)s] [%(resolution)s] [" + suffix + "].%(ext)s",
                "--print", "before_dl:CH_TITLE %(title)j", "--print", "before_dl:CH_RES %(resolution)s", "--print", "after_move:CH_FILE %(filepath)j",
                "--progress-template", "download:CH_PROGRESS|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s"
            };
            AddCookies(a, o.Cookies);
            if (o.Format == AIFF || o.Format == ALAC) a.AddRange(new [] { "--format", "bestaudio/best" });
            else if (IsAudio(o.Format))
            {
                a.AddRange(new [] { "--format", "bestaudio/best", "--extract-audio", "--audio-format", AudioCodec[o.Format] });
                string[] levels; if (AudioQuality.TryGetValue(o.Format, out levels)) a.AddRange(new [] { "--audio-quality", levels[o.Profile] });
                if (o.Format == WAV) a.AddRange(new [] { "--postprocessor-args", "ExtractAudio+ffmpeg_o:-c:a " + new [] { "pcm_s16le", "pcm_s24le", "pcm_f32le" }[o.Profile] });
            }
            else
            {
                int height = Heights[o.Quality]; if (o.Format == GIF && (height == 0 || height > 720)) height = 720;
                string cap = height == 0 ? "" : "[height<=" + height + "]"; string ext = convert || o.Format == MKV ? "mkv" : "mp4";
                string pick = "bv*" + cap + "+ba/b" + cap + "/bv*+ba/b";
                if (o.Format == WEBM) pick = "bv*[ext=webm]" + cap + "+ba[ext=webm]/" + pick;
                a.AddRange(new [] { "--format", pick, "--merge-output-format", ext, "--remux-video", ext });
                // MP4 should open everywhere (Firefox, Premiere, After Effects, older TVs): among the formats at the best resolution, prefer H.264 + AAC over AV1, VP9 and H.265.
                if (o.Format == MP4) a.AddRange(new [] { "--format-sort", "res,fps,vcodec:h264,acodec:aac" });
            }
            if (o.Subtitles) a.AddRange(new [] { "--write-subs", "--write-auto-subs", "--sub-langs", "en.*", "--convert-subs", "srt" });
            if (o.Thumbnail) a.AddRange(new [] { "--write-thumbnail", "--convert-thumbnails", "jpg" });
            a.Add("--"); a.Add(url); return a;
        }
        public static EngineEvent Parse(string line)
        {
            if (line.StartsWith("CH_TITLE ")) return new EngineEvent { Kind = "title", Text = new JavaScriptSerializer().Deserialize<string>(line.Substring(9)) };
            if (line.StartsWith("CH_FILE ")) return new EngineEvent { Kind = "file", Text = new JavaScriptSerializer().Deserialize<string>(line.Substring(8)) };
            if (line.StartsWith("CH_RES ")) return new EngineEvent { Kind = "resolution", Text = line.Substring(7) };
            if (line.StartsWith("CH_PROGRESS|"))
            {
                string[] p = line.Split('|'); double done, total, speed, eta;
                if (p.Length != 5) return new EngineEvent { Kind = "log", Text = line };
                Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out done); Double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out total);
                Double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out speed); Double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out eta);
                return ProgressEvent(done, total, speed, eta);
            }
            return new EngineEvent { Kind = "log", Text = line };
        }
        static EngineEvent ProgressEvent(double done, double total, double speed, double eta)
        {
            double pc = total > 0 ? Math.Max(0, Math.Min(100, done / total * 100)) : -1;
            string text = pc >= 0 ? pc.ToString("0", CultureInfo.InvariantCulture) + "%" : Size(done);
            if (speed > 0) text += "  ·  " + Size(speed) + "/s";
            if (eta > 0 && eta < 604800) text += "  ·  " + TimeSpan.FromSeconds(eta).ToString(@"hh\:mm\:ss") + " left";
            return new EngineEvent { Kind = "progress", Text = text, Percent = pc };
        }
        public static string Size(double n) { string[] u = { "B", "KB", "MB", "GB" }; int i = 0; while (n >= 1024 && i < 3) { n /= 1024; i++; } return n.ToString("0.0", CultureInfo.InvariantCulture) + " " + u[i]; }
        public static void CheckTools() { foreach (string tool in new [] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe", "deno.exe" }) if (!File.Exists(Path.Combine(AppPaths.Bin, tool))) throw new FileNotFoundException("Missing " + tool + ". Keep the bin folder beside Siphon.exe."); }
        public static async Task<int> RunTool(string tool, List<string> args, Action<string> output, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(Path.Combine(AppPaths.Bin, tool), String.Join(" ", args.Select(Quote))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = AppPaths.Root };
            using (var process = new Process { StartInfo = info })
            {
                process.Start();
                using (token.Register(delegate { KillTree(process); }))
                {
                    var stdout = Pump(process.StandardOutput, output); var stderr = Pump(process.StandardError, output);
                    await Task.Run(delegate { process.WaitForExit(); }).ConfigureAwait(false); await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested(); return process.ExitCode;
                }
            }
        }
        public static Task<int> Run(List<string> a, Action<string> line, CancellationToken token) { return RunTool("yt-dlp.exe", a, line, token); }
        static string Value(IDictionary<string, object> data, string key) { object v; return data != null && data.TryGetValue(key, out v) && v != null ? System.Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }

        // ---------- Site names ----------
        static readonly string[][] Sites = {
            new [] { "YouTube Music", "music.youtube.com" }, new [] { "YouTube", "youtube.com", "youtu.be", "youtube-nocookie.com" },
            new [] { "SoundCloud", "soundcloud.com", "snd.sc" }, new [] { "Vimeo", "vimeo.com" }, new [] { "Dailymotion", "dailymotion.com", "dai.ly" },
            new [] { "Twitch", "twitch.tv" }, new [] { "Rumble", "rumble.com" }, new [] { "Bilibili", "bilibili.com", "bilibili.tv", "b23.tv" },
            new [] { "VK Video", "vk.com", "vk.ru", "vkvideo.ru" }, new [] { "X", "x.com", "twitter.com", "t.co", "fxtwitter.com", "vxtwitter.com", "fixupx.com" },
            new [] { "Facebook", "facebook.com", "fb.watch", "fb.com" }, new [] { "Instagram", "instagram.com", "instagr.am" }, new [] { "Threads", "threads.net", "threads.com" },
            new [] { "TikTok", "tiktok.com" }, new [] { "Reddit", "reddit.com", "redd.it" }, new [] { "Pinterest", "pinterest.com", "pin.it" }, new [] { "Tumblr", "tumblr.com" },
            new [] { "Bandcamp", "bandcamp.com" }, new [] { "Mixcloud", "mixcloud.com" }, new [] { "Discord", "discord.com", "discordapp.com", "discordapp.net", "discord.gg" },
            new [] { "Spotify", "spotify.com", "spotify.link" }, new [] { "Streamable", "streamable.com" }, new [] { "Imgur", "imgur.com" }, new [] { "Kick", "kick.com" },
            new [] { "Bluesky", "bsky.app" }, new [] { "Internet Archive", "archive.org" }, new [] { "Niconico", "nicovideo.jp" }, new [] { "OK.ru", "ok.ru" },
            new [] { "Telegram", "t.me" }, new [] { "Google Drive", "drive.google.com" }, new [] { "Dropbox", "dropbox.com" }, new [] { "Catbox", "catbox.moe" }
        };
        static bool HostIs(string host, string domain) { return host == domain || host.EndsWith("." + domain); }
        public static string PlatformFromUrl(string url)
        {
            if (!ValidUrl(url)) return "Link"; string host = new Uri(url).Host.ToLowerInvariant();
            foreach (var s in Sites) for (int i = 1; i < s.Length; i++) if (HostIs(host, s[i])) return s[0];
            if (Regex.IsMatch(host, @"(^|\.)pinterest\.[a-z.]{2,8}$")) return "Pinterest";
            return host.StartsWith("www.") ? host.Substring(4) : host;
        }
        /// <summary>Stops links that cannot work, with an explanation that tells the user what to do instead.</summary>
        public static void Precheck(string url)
        {
            var uri = new Uri(url); string host = uri.Host.ToLowerInvariant(); string path = uri.AbsolutePath.ToLowerInvariant();
            if (HostIs(host, "spotify.com") || HostIs(host, "spotify.link") || HostIs(host, "music.apple.com") || HostIs(host, "tidal.com") || HostIs(host, "deezer.com") || HostIs(host, "music.amazon.com"))
                throw new InvalidOperationException("Music streaming services lock their audio with DRM, so it can't be downloaded. Paste the same song from YouTube, SoundCloud or Bandcamp instead.");
            if (HostIs(host, "netflix.com") || HostIs(host, "disneyplus.com") || HostIs(host, "primevideo.com") || HostIs(host, "hulu.com") || HostIs(host, "max.com") || HostIs(host, "crunchyroll.com"))
                throw new InvalidOperationException("This streaming service is DRM-protected, so it can't be downloaded.");
            if ((HostIs(host, "discord.com") || HostIs(host, "discordapp.com")) && (path.StartsWith("/channels/") || path.StartsWith("/invite/")) || HostIs(host, "discord.gg"))
                throw new InvalidOperationException("Discord message links need your Discord login. In Discord, right-click the video or file, choose Copy Link, and paste that cdn.discordapp.com link here.");
        }
        static string Extension(string url) { try { return Path.GetExtension(new Uri(url).AbsolutePath).TrimStart('.').ToLowerInvariant(); } catch { return ""; } }
        public static string KindFromExtension(string ext)
        {
            if (VideoExt.Contains(ext)) return "Video"; if (AudioExt.Contains(ext)) return "Audio"; if (ImageExt.Contains(ext)) return "Image"; if (FileExt.Contains(ext)) return "File"; return null;
        }
        public static bool IsDirectFile(string url)
        {
            if (!ValidUrl(url)) return false; var uri = new Uri(url); string host = uri.Host.ToLowerInvariant();
            if ((HostIs(host, "discordapp.com") || HostIs(host, "discordapp.net")) && uri.AbsolutePath.StartsWith("/attachments/")) return true;
            return KindFromExtension(Extension(url)) != null;
        }
        static string KindFromContentType(string ct, string url)
        {
            ct = (ct ?? "").ToLowerInvariant();
            if (ct.StartsWith("video/") || ct.Contains("mpegurl")) return "Video"; if (ct.StartsWith("audio/")) return "Audio"; if (ct.StartsWith("image/")) return "Image";
            return KindFromExtension(Extension(url)) ?? "File";
        }

        // ---------- yt-dlp metadata ----------
        static IDictionary<string, object> FirstEntry(IDictionary<string, object> data)
        {
            object list; if (!data.TryGetValue("entries", out list) || !(list is IEnumerable)) return null;
            foreach (object item in (IEnumerable)list) { var d = item as IDictionary<string, object>; if (d != null) return d; }
            return null;
        }
        static string BestThumbnail(IDictionary<string, object> data)
        {
            if (data == null) return null; object list; string best = null;
            if (data.TryGetValue("thumbnails", out list) && list is IEnumerable)
                foreach (object item in (IEnumerable)list) { var t = item as IDictionary<string, object>; string u = Value(t, "url"); if (u.StartsWith("http") && !u.Contains(".webp") && !u.Contains("/vi_webp/")) best = u; }
            string single = Value(data, "thumbnail");
            if (best == null && single.StartsWith("http") && !single.Contains(".webp")) best = single;
            string id = Value(data, "id");
            if (best == null && Value(data, "extractor").StartsWith("youtube") && id.Length == 11) best = "https://i.ytimg.com/vi/" + id + "/hqdefault.jpg";
            return best;
        }
        public static MediaInfo ParseMedia(string json, string url)
        {
            var data = new JavaScriptSerializer { MaxJsonLength = 50000000, RecursionLimit = 200 }.Deserialize<Dictionary<string, object>>(json);
            if (data == null) throw new Exception("The source did not return media information.");
            string extractor = Value(data, "extractor").ToLowerInvariant(); string key = Value(data, "extractor_key");
            var first = FirstEntry(data); int count = 1;
            if (first != null || Value(data, "_type") == "playlist")
            {
                int total; if (!Int32.TryParse(Value(data, "playlist_count"), out total)) total = 0;
                if (Regex.IsMatch(key, "Tab|Playlist|Set$|User|Channel|Album|Profile|Search|Favorites|Likes|Feed|Collection|Mix|Discography|Artist", RegexOptions.IgnoreCase) || total > 30)
                    throw new InvalidOperationException("That's a whole playlist, album or profile" + (total > 0 ? " (" + total + " items)" : "") + ". Paste a link to one video or track.");
                if (first == null) throw new Exception("This post has no downloadable media.");
                count = Math.Max(1, total);
            }
            var main = first ?? data;
            string platform = PlatformFromUrl(url);
            if (platform == "Link" || platform.Contains(".")) { if (extractor.StartsWith("soundcloud")) platform = "SoundCloud"; else if (extractor.StartsWith("youtube")) platform = "YouTube"; else if (key.Length > 0 && key != "Generic") platform = key; }
            bool video = false, audio = false;
            Action<IDictionary<string, object>> classify = delegate(IDictionary<string, object> f) {
                string vc = Value(f, "vcodec"), ac = Value(f, "acodec"), ext = Value(f, "ext").ToLowerInvariant(); double h, w;
                Double.TryParse(Value(f, "height"), out h); Double.TryParse(Value(f, "width"), out w);
                if ((!String.IsNullOrEmpty(vc) && vc != "none") || h > 0 || w > 0) video = true;
                if ((!String.IsNullOrEmpty(ac) && ac != "none") || AudioExt.Contains(ext)) audio = true;
            };
            classify(main); object formats;
            if (main.TryGetValue("formats", out formats) && formats is IEnumerable) foreach (object item in (IEnumerable)formats) { var f = item as IDictionary<string, object>; if (f != null && Value(f, "format_note").ToLowerInvariant() != "storyboard" && Value(f, "ext") != "mhtml") classify(f); }
            if (extractor.StartsWith("soundcloud") || extractor.StartsWith("bandcamp") || extractor.StartsWith("mixcloud")) { audio = true; if (!extractor.StartsWith("bandcamp:weekly")) video = false; }
            double duration; Double.TryParse(Value(main, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
            string title = Value(data, "title"); if (title.Length == 0) title = Value(main, "title");
            string uploader = Value(main, "uploader"); if (uploader.Length == 0) uploader = Value(main, "channel");
            return new MediaInfo { Title = title, Platform = platform, Kind = video ? "Video" : audio ? "Audio" : "Unknown", Duration = duration, Thumbnail = BestThumbnail(main) ?? BestThumbnail(data), Uploader = uploader, Count = count };
        }

        // ---------- Plain HTTP: direct files and page scanning ----------
        const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        static HttpWebRequest Request(string url, string method)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
            var r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.UserAgent = BrowserAgent; r.AllowAutoRedirect = true; r.MaximumAutomaticRedirections = 10;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; r.Timeout = 30000; r.ReadWriteTimeout = 60000; r.Accept = "*/*";
            r.Headers["Accept-Language"] = "en-US,en;q=0.9"; return r;
        }
        static async Task<HttpWebResponse> GetResponse(HttpWebRequest r, CancellationToken token)
        {
            using (token.Register(r.Abort))
            {
                try { return (HttpWebResponse)await r.GetResponseAsync().ConfigureAwait(false); }
                catch (WebException ex)
                {
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    var hr = ex.Response as HttpWebResponse;
                    if (hr != null) { int code = (int)hr.StatusCode; hr.Dispose(); throw new WebFailure(code, "The site answered HTTP " + code + "."); }
                    throw new WebFailure(0, "Could not reach the site. " + ex.Message);
                }
            }
        }
        public class WebFailure : Exception { public readonly int Code; public WebFailure(int code, string message) : base(message) { Code = code; } }
        static readonly Dictionary<string, string> TypeExtensions = new Dictionary<string, string> {
            { "video/mp4", ".mp4" }, { "video/webm", ".webm" }, { "video/quicktime", ".mov" }, { "audio/mpeg", ".mp3" }, { "audio/mp4", ".m4a" }, { "audio/ogg", ".ogg" }, { "audio/wav", ".wav" }, { "audio/x-wav", ".wav" }, { "audio/flac", ".flac" },
            { "image/jpeg", ".jpg" }, { "image/png", ".png" }, { "image/gif", ".gif" }, { "image/webp", ".webp" }, { "image/avif", ".avif" }, { "application/zip", ".zip" }, { "application/pdf", ".pdf" } };
        public static string SafeName(string name, string contentType)
        {
            name = (name ?? "").Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim(' ', '.'); if (name.Length == 0) name = "download";
            string ext = Path.GetExtension(name), stem = Path.GetFileNameWithoutExtension(name);
            string ct = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant(); string mapped;
            if ((ext.Length == 0 || ext.Length > 6) && TypeExtensions.TryGetValue(ct, out mapped)) { stem = name; ext = mapped; }
            if (stem.Length > 120) stem = stem.Substring(0, 120).Trim();
            if (stem.Length == 0) stem = "download";
            return stem + ext;
        }
        static string FileNameFor(HttpWebResponse resp, string url)
        {
            string cd = resp.Headers["Content-Disposition"], name = null;
            if (!String.IsNullOrEmpty(cd))
            {
                var m = Regex.Match(cd, @"filename\*\s*=\s*[\w-]*'[^']*'([^;]+)", RegexOptions.IgnoreCase);
                if (m.Success) { try { name = Uri.UnescapeDataString(m.Groups[1].Value.Trim('"', ' ')); } catch { } }
                if (String.IsNullOrWhiteSpace(name)) { m = Regex.Match(cd, "filename\\s*=\\s*\"?([^\";]+)\"?", RegexOptions.IgnoreCase); if (m.Success) name = m.Groups[1].Value.Trim(); }
            }
            if (String.IsNullOrWhiteSpace(name)) { try { name = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath)); } catch { } }
            if (String.IsNullOrWhiteSpace(name) && resp.ResponseUri != null) { try { name = Uri.UnescapeDataString(Path.GetFileName(resp.ResponseUri.AbsolutePath)); } catch { } }
            return SafeName(name, resp.ContentType);
        }
        static MediaInfo DirectInfo(string url, HttpWebResponse resp)
        {
            string name = FileNameFor(resp, url);
            return new MediaInfo { Title = name, Platform = PlatformFromUrl(url), Kind = KindFromContentType(resp.ContentType, name), Direct = true, DirectUrl = url, Size = resp.ContentLength, Thumbnail = KindFromContentType(resp.ContentType, name) == "Image" ? url : null };
        }
        static async Task<MediaInfo> ProbeDirect(string url, CancellationToken token)
        {
            HttpWebResponse resp = null;
            try { resp = await GetResponse(Request(url, "HEAD"), token).ConfigureAwait(false); }
            catch (WebFailure ex) { if (ex.Code == 404 || ex.Code == 410) throw; }
            if (resp == null) resp = await GetResponse(Request(url, "GET"), token).ConfigureAwait(false);
            using (resp)
            {
                if ((resp.ContentType ?? "").ToLowerInvariant().Contains("text/html")) return null;
                return DirectInfo(url, resp);
            }
        }
        static string UniquePath(string path)
        {
            if (!File.Exists(path) && !File.Exists(path + ".part")) return path;
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int i = 2; ; i++) { string p = Path.Combine(dir, stem + " (" + i + ")" + ext); if (!File.Exists(p) && !File.Exists(p + ".part")) return p; }
        }
        public static async Task<string> DirectDownload(string url, string folder, Action<EngineEvent> output, CancellationToken token)
        {
            Directory.CreateDirectory(folder); var request = Request(url, "GET");
            using (var resp = await GetResponse(request, token).ConfigureAwait(false))
            {
                string target = UniquePath(Path.Combine(folder, FileNameFor(resp, url))), part = target + ".part";
                long total = resp.ContentLength, done = 0, lastBytes = 0, lastTick = 0; var clock = Stopwatch.StartNew();
                output(new EngineEvent { Kind = "title", Text = Path.GetFileName(target) });
                try
                {
                    using (token.Register(request.Abort))
                    using (var input = resp.GetResponseStream())
                    using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
                    {
                        var buffer = new byte[1 << 16]; int n;
                        while (true)
                        {
                            try { n = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false); }
                            catch (Exception) { if (token.IsCancellationRequested) throw new OperationCanceledException(token); throw; }
                            if (n <= 0) break;
                            await file.WriteAsync(buffer, 0, n, token).ConfigureAwait(false); done += n;
                            long now = clock.ElapsedMilliseconds;
                            if (now - lastTick >= 250) { double speed = (done - lastBytes) * 1000.0 / Math.Max(1, now - lastTick); lastBytes = done; lastTick = now; output(ProgressEvent(done, total, speed, speed > 0 && total > 0 ? (total - done) / speed : 0)); }
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if (done == 0) throw new Exception("The server sent an empty file.");
                    if (total > 0 && done < total) throw new Exception("The download was cut off before it finished. Try again.");
                    File.Move(part, target); output(ProgressEvent(done, done, 0, 0)); return target;
                }
                finally { if (File.Exists(part)) { try { File.Delete(part); } catch { } } }
            }
        }
        static string Attr(string tag, string name)
        {
            var m = Regex.Match(tag, @"\b" + name + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;
        }
        static string Absolute(Uri page, string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null; Uri u;
            if (!Uri.TryCreate(page, value.Trim(), out u) || (u.Scheme != "http" && u.Scheme != "https")) return null; return u.AbsoluteUri;
        }
        /// <summary>Finds the best video, audio or image on an ordinary web page (Open Graph tags, video tags, linked media files).</summary>
        public static MediaInfo ParsePage(string html, Uri page)
        {
            var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(html, @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
            {
                string key = Attr(m.Value, "property") ?? Attr(m.Value, "name") ?? Attr(m.Value, "itemprop"), content = Attr(m.Value, "content");
                if (key != null && content != null && !meta.ContainsKey(key)) meta[key] = content;
            }
            Func<string[], string> get = keys => { foreach (var k in keys) { string v; if (meta.TryGetValue(k, out v) && v.Trim().Length > 0) return v.Trim(); } return null; };
            string title = get(new [] { "og:title", "twitter:title" });
            if (title == null) { var t = Regex.Match(html, @"<title[^>]*>([^<]{1,300})</title>", RegexOptions.IgnoreCase); if (t.Success) title = WebUtility.HtmlDecode(t.Groups[1].Value).Trim(); }
            string image = Absolute(page, get(new [] { "og:image:secure_url", "og:image", "twitter:image", "twitter:image:src" }));
            string found = null, kind = null;
            string videoType = (get(new [] { "og:video:type" }) ?? "").ToLowerInvariant();
            foreach (var k in new [] { "og:video:secure_url", "og:video:url", "og:video", "twitter:player:stream" })
            {
                string v = Absolute(page, get(new [] { k })); if (v == null) continue; string kk = KindFromExtension(Extension(v));
                if (kk == "Video" || kk == "Audio" || (videoType.StartsWith("video/") && k != "twitter:player:stream") || k == "twitter:player:stream") { found = v; kind = kk ?? "Video"; break; }
            }
            if (found == null) { string v = Absolute(page, get(new [] { "og:audio:secure_url", "og:audio:url", "og:audio" })); if (v != null) { found = v; kind = "Audio"; } }
            if (found == null)
                foreach (Match m in Regex.Matches(html, @"<(?:video|audio|source)\b[^>]*>", RegexOptions.IgnoreCase))
                {
                    string v = Absolute(page, Attr(m.Value, "src")); if (v == null || v.StartsWith("blob:")) continue;
                    string kk = KindFromExtension(Extension(v)); if (kk == "Video" || kk == "Audio" || kk == null) { found = v; kind = kk ?? (m.Value.StartsWith("<audio", StringComparison.OrdinalIgnoreCase) ? "Audio" : "Video"); break; }
                }
            if (found == null)
            {
                var link = Regex.Match(html.Replace("\\/", "/"), @"https?://[^""'\s<>\\]+?\.(?:mp4|webm|m4v|mov|mp3|m4a|ogg|opus|wav|flac)(?:\?[^""'\s<>\\]*)?", RegexOptions.IgnoreCase);
                if (link.Success) { found = WebUtility.HtmlDecode(link.Value); kind = KindFromExtension(Extension(found)) ?? "Video"; }
            }
            if (found == null && image != null) { found = image; kind = "Image"; }
            if (found == null) return null;
            return new MediaInfo { Title = String.IsNullOrWhiteSpace(title) ? page.Host : title, Platform = PlatformFromUrl(page.AbsoluteUri), Kind = kind, Direct = true, DirectUrl = found, Thumbnail = image };
        }
        static async Task<MediaInfo> PageScan(string url, CancellationToken token)
        {
            var r = Request(url, "GET"); r.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
            using (var resp = await GetResponse(r, token).ConfigureAwait(false))
            {
                if (!(resp.ContentType ?? "").ToLowerInvariant().Contains("html")) return DirectInfo(url, resp);
                var buffer = new MemoryStream(); var chunk = new byte[1 << 15]; int n;
                using (var s = resp.GetResponseStream()) while (buffer.Length < (4 << 20) && (n = await s.ReadAsync(chunk, 0, chunk.Length, token).ConfigureAwait(false)) > 0) buffer.Write(chunk, 0, n);
                return ParsePage(Encoding.UTF8.GetString(buffer.ToArray()), resp.ResponseUri ?? new Uri(url));
            }
        }
        static bool NeedsLogin(string error) { return Regex.IsMatch(error ?? "", @"sign in|log ?in|logged|cookies|authenticat|private|age.restrict|confirm your age|not a bot|members.only|NSFW|rate.?limit|429", RegexOptions.IgnoreCase); }
        static bool NoMediaFound(string error) { return Regex.IsMatch(error ?? "", @"Unsupported URL|No video|no media|There's no video|Unable to extract|No video formats|not a video|does not contain|No formats found|no downloadable", RegexOptions.IgnoreCase); }
        public static string Friendly(string error, string url, int cookies)
        {
            error = (error ?? "").Trim(); string platform = PlatformFromUrl(url);
            if (Regex.IsMatch(error, @"could not (copy|find).*cookie|cookie.*(database|decrypt)|Failed to decrypt", RegexOptions.IgnoreCase))
                return "Couldn't read the login from " + CookieSources[Math.Max(0, Math.Min(cookies, CookieSources.Length - 1))] + ". Close that browser completely (or pick Firefox in Settings) and retry.";
            if (Regex.IsMatch(error, @"DRM", RegexOptions.IgnoreCase)) return "This media is DRM-protected, so it can't be downloaded.";
            if (NeedsLogin(error)) return platform + " wants you signed in for this one." + (cookies == 0 ? " Open Settings → Signed-in downloads, pick the browser you use " + platform + " in, then press Retry." : " Make sure you're logged in to " + platform + " in that browser, then retry.");
            if (Regex.IsMatch(error, @"\b(404|410)\b|not found|no longer available|has been removed|deleted", RegexOptions.IgnoreCase)) return platform == "Discord" ? "That Discord link has expired. Copy a fresh link from Discord and paste it again." : "The post seems to be gone (deleted, removed or the link is wrong).";
            if (Regex.IsMatch(error, @"\b412\b|IP address is blocked|data center IP", RegexOptions.IgnoreCase)) return platform + " is blocking downloads from your connection right now. Turn off any VPN or proxy, update the engine in Settings, or try again later.";
            if (Regex.IsMatch(error, @"\b403\b|forbidden", RegexOptions.IgnoreCase)) return platform == "Discord" ? "Discord refused the link. Attachment links expire after about a day; copy a fresh one." : "The site refused the download (403). Try signing in via Settings → Signed-in downloads, or update the engine.";
            if (Regex.IsMatch(error, @"geo|not available in your (country|location)", RegexOptions.IgnoreCase)) return "This media isn't available in your country.";
            if (NoMediaFound(error)) return "Couldn't find a video, song or image on that page.";
            return error.Length > 0 ? error : "Download failed. Open Activity for details.";
        }
        /// <summary>Some sites block their normal page but allow their embed player. Returns that player address, or null.</summary>
        public static string AlternateUrl(string url)
        {
            if (!ValidUrl(url)) return null; var uri = new Uri(url); string host = uri.Host.ToLowerInvariant();
            if (HostIs(host, "vimeo.com") && !host.StartsWith("player."))
            {
                var m = Regex.Match(uri.AbsolutePath, @"^/(?:channels/[^/]+/|groups/[^/]+/videos/)?(\d+)(?:/([0-9a-f]{6,}))?/?$");
                if (m.Success) return "https://player.vimeo.com/video/" + m.Groups[1].Value + (m.Groups[2].Success ? "?h=" + m.Groups[2].Value : "");
            }
            return null;
        }
        /// <summary>Runs the engine in read-only mode. Returns { json, failure }; exactly one is null.</summary>
        static async Task<string[]> ReadMetadata(string url, int cookies, CancellationToken token)
        {
            string json = null, failure = null; var errors = new List<string>(); object gate = new object();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(60000);
                var a = new List<string> { "--ignore-config", "--no-playlist", "--playlist-items", "1", "--skip-download", "--dump-single-json", "--no-colors", "--encoding", "utf-8", "--socket-timeout", "20", "--retries", "2", "--extractor-retries", "2", "--js-runtimes", "deno:" + Path.Combine(AppPaths.Bin, "deno.exe") };
                AddCookies(a, cookies); a.Add("--"); a.Add(url);
                try
                {
                    int code = await Run(a, line => { lock (gate) { if (line.TrimStart().StartsWith("{")) json = line; else if (line.StartsWith("ERROR:")) errors.Add(line.Substring(6).Trim()); } }, timeout.Token).ConfigureAwait(false);
                    if (code != 0 || json == null) { failure = errors.Count > 0 ? String.Join(" ", errors.Take(2)) : "Could not read this link."; json = null; }
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); failure = "Timed out while reading this link."; json = null; }
            }
            return new [] { json, failure };
        }
        public static async Task<MediaInfo> Inspect(string url, int cookies, CancellationToken token)
        {
            if (!ValidUrl(url)) throw new ArgumentException("Paste a full link, like https://youtube.com/watch?v=…"); Precheck(url); CheckTools();
            if (IsDirectFile(url))
            {
                MediaInfo direct = null; Exception directError = null;
                try { direct = await ProbeDirect(url, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { directError = ex; }
                if (direct != null) return direct;
                if (directError != null && PlatformFromUrl(url) == "Discord") throw new Exception(Friendly(directError.Message, url, cookies));
            }
            string[] read = await ReadMetadata(url, cookies, token).ConfigureAwait(false);
            string json = read[0], failure = read[1];
            if (failure == null) return ParseMedia(json, url);
            string alternate = AlternateUrl(url);
            if (alternate != null)
            {
                string[] second = await ReadMetadata(alternate, cookies, token).ConfigureAwait(false);
                if (second[1] == null) { var info = ParseMedia(second[0], url); info.SourceUrl = alternate; return info; }
            }
            // yt-dlp could not handle it: look for media on the page itself, unless the site is asking for a login.
            if (!NeedsLogin(failure))
            {
                MediaInfo page = null;
                try { page = await PageScan(url, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
                if (page != null && (page.Kind != "Image" || NoMediaFound(failure))) return page;
            }
            throw new Exception(Friendly(failure, url, cookies));
        }
        public static bool SavesDirectly(DownloadOptions o) { return o.Info != null && o.Info.Direct && (o.Auto || o.Info.Kind == "Image" || o.Info.Kind == "File" || o.Info.Kind == "Unknown"); }
        public static DownloadOptions Resolve(DownloadOptions o, MediaInfo info)
        {
            Validate(o); int target = o.Format; bool auto = target == Auto;
            if (auto) target = info != null && info.Kind == "Audio" ? MP3 : MP4;
            else if (info != null && info.Kind == "Audio" && IsVideo(target) && !info.Direct) throw new Exception("This link is audio only. Choose Auto or one of the audio formats.");
            if (target == GIF && info != null && info.Duration > GifMaxSeconds) throw new Exception("GIF is for short clips, and this one is " + (info.Duration / 60).ToString("0.#", CultureInfo.InvariantCulture) + " minutes long. Choose MP4 or WEBM instead.");
            return new DownloadOptions { Folder = o.Folder, Quality = o.Quality, Format = target, Profile = auto ? 0 : o.Profile, Cookies = o.Cookies, Subtitles = o.Subtitles, Thumbnail = o.Thumbnail, Info = info, Auto = auto };
        }
        static async Task Pump(StreamReader reader, Action<string> output) { string line; while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null) output(line); }
        static void KillTree(Process process)
        {
            try
            {
                if (process.HasExited) return;
                var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskkill.exe"), "/PID " + process.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                using (var killer = Process.Start(info)) killer.WaitForExit(10000);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { try { process.Kill(); } catch { } }
        }
        public static List<string> ConversionArguments(string source, string target, DownloadOptions o) { return ConversionArguments(source, target, o, null, null); }
        /// <summary>FFmpeg options for the chosen format. videoCodec / audioCodec come from ffprobe ("none" when the stream is missing, null when unknown).</summary>
        public static List<string> ConversionArguments(string source, string target, DownloadOptions o, string videoCodec, string audioCodec)
        {
            Validate(o); var a = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "warning", "-y", "-i", source, "-progress", "pipe:1", "-nostats", "-threads", "4" };
            if (o.Format == AIFF) a.AddRange(new [] { "-map", "0:a:0", "-vn", "-c:a", o.Profile == 0 ? "pcm_s16be" : "pcm_s24be" });
            else if (o.Format == ALAC) a.AddRange(new [] { "-map", "0:a:0", "-vn", "-c:a", "alac" });
            else if (o.Format == GIF)
            {
                int[] g = new [] { new [] { 480, 15 }, new [] { 720, 20 }, new [] { 320, 12 } }[o.Profile];
                a.AddRange(new [] { "-map", "0:v:0", "-an", "-vf", "fps=" + g[1] + ",scale='min(" + g[0] + ",iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle", "-loop", "0" });
            }
            else
            {
                a.AddRange(new [] { "-map", "0:v:0", "-map", "0:a:0?" });
                if (o.Format == WEBM)
                {
                    bool copyVideo = o.Profile == 0 && IsOneOf(videoCodec, "vp8", "vp9", "av1"), copyAudio = o.Profile == 0 && IsOneOf(audioCodec, "opus", "vorbis", "none");
                    if (copyVideo) a.AddRange(new [] { "-c:v", "copy" });
                    else a.AddRange(new [] { "-c:v", "libvpx-vp9", "-crf", o.Profile == 2 ? "38" : "31", "-b:v", "0", "-deadline", "good", "-cpu-used", "4", "-row-mt", "1", "-pix_fmt", "yuv420p" });
                    if (copyAudio) a.AddRange(new [] { "-c:a", "copy" }); else a.AddRange(new [] { "-c:a", "libopus", "-b:a", o.Profile == 2 ? "96k" : "160k" });
                }
                else if (o.Format == MP4 && o.Profile == 4) a.AddRange(new [] { "-c:v", "libx265", "-preset", "medium", "-crf", "24", "-tag:v", "hvc1", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k" });
                else if (o.Format == MOV && o.Profile < 2) a.AddRange(new [] { "-c:v", "prores_ks", "-profile:v", o.Profile == 0 ? "3" : "4", "-pix_fmt", o.Profile == 0 ? "yuv422p10le" : "yuv444p10le", "-c:a", "pcm_s24le" });
                else if (o.Format == AVI && o.Profile == 0) a.AddRange(new [] { "-c:v", "mjpeg", "-q:v", "2", "-pix_fmt", "yuvj420p", "-c:a", "pcm_s24le" });
                else if ((o.Format == AVI && o.Profile == 2) || (o.Format == MKV && o.Profile == 1)) a.AddRange(new [] { "-c:v", "ffv1", "-level", "3", "-coder", "1", "-context", "1", "-g", "1", "-slicecrc", "1", "-c:a", o.Format == MKV ? "copy" : "pcm_s24le" });
                else { int crf = o.Format == MP4 ? new [] { 17, 17, 22, 28 }[o.Profile] : o.Format == AVI ? 22 : 17; a.AddRange(new [] { "-c:v", "libx264", "-preset", "fast", "-crf", crf.ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p", "-c:a", o.Format == AVI ? "pcm_s24le" : "aac" }); if (o.Format != AVI) a.AddRange(new [] { "-b:a", "192k" }); }
            }
            if (o.Format == MP4 || o.Format == MOV) a.AddRange(new [] { "-movflags", "+faststart" }); a.Add(target); return a;
        }
        static bool IsOneOf(string value, params string[] options) { return value != null && options.Contains(value); }
        /// <summary>First video and audio codec names in a file, "none" for a missing stream; nulls when ffprobe fails.</summary>
        static async Task<string[]> ProbeCodecs(string file, CancellationToken token)
        {
            var lines = new List<string>(); object gate = new object();
            int code = await RunTool("ffprobe.exe", new List<string> { "-v", "error", "-show_entries", "stream=codec_type,codec_name", "-of", "csv=p=0", file }, line => { lock (gate) lines.Add(line); }, token).ConfigureAwait(false);
            if (code != 0) return new string[2];
            string video = "none", audio = "none";
            foreach (var line in lines)
            {
                var parts = line.Split(','); if (parts.Length < 2) continue;
                string name = parts[0].Trim().ToLowerInvariant(), type = parts[1].Trim().ToLowerInvariant();
                if (name == "video" || name == "audio") { string t = name; name = type; type = t; }
                if (type == "video" && video == "none") video = name; else if (type == "audio" && audio == "none") audio = name;
            }
            return new [] { video, audio };
        }
        /// <summary>
        /// FFmpeg options that make an MP4 play everywhere: H.264 video and AAC (or MP3) audio. Streams that already fit are copied untouched.
        /// Returns null when nothing needs changing. videoCodec / audioCodec come from ffprobe ("none" for a missing stream).
        /// </summary>
        public static List<string> CompatibilityArguments(string source, string target, string videoCodec, string audioCodec)
        {
            if (videoCodec == null || audioCodec == null) return null;
            bool videoOk = IsOneOf(videoCodec, "h264", "none"), audioOk = IsOneOf(audioCodec, "aac", "mp3", "none");
            if (videoOk && audioOk) return null;
            var a = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "warning", "-y", "-i", source, "-progress", "pipe:1", "-nostats", "-threads", "4", "-map", "0:v:0?", "-map", "0:a:0?" };
            if (videoOk) a.AddRange(new [] { "-c:v", "copy" }); else a.AddRange(new [] { "-c:v", "libx264", "-preset", "fast", "-crf", "17", "-pix_fmt", "yuv420p" });
            if (audioOk) a.AddRange(new [] { "-c:a", "copy" }); else a.AddRange(new [] { "-c:a", "aac", "-b:a", "192k" });
            a.AddRange(new [] { "-movflags", "+faststart", target }); return a;
        }
        /// <summary>Re-encodes only the stream of an MP4 that common players can't open (AV1, VP9, H.265 video; Opus audio). Keeps the same file name.</summary>
        static async Task<string> MakePlayable(string file, Action<EngineEvent> output, CancellationToken token)
        {
            string[] codecs = await ProbeCodecs(file, token).ConfigureAwait(false);
            string partial = file + ".converting.mp4";
            var args = CompatibilityArguments(file, partial, codecs[0], codecs[1]);
            if (args == null) return file;
            var probe = new StringBuilder(); object gate = new object();
            int probeCode = await RunTool("ffprobe.exe", new List<string> { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", file }, line => { lock (gate) probe.AppendLine(line); }, token).ConfigureAwait(false);
            double duration; if (probeCode != 0 || !Double.TryParse(probe.ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration)) duration = 0;
            string what = !IsOneOf(codecs[0], "h264", "none") ? "Converting " + codecs[0].ToUpperInvariant() + " video to H.264" : "Converting " + codecs[1] + " audio to AAC";
            output(new EngineEvent { Kind = "log", Text = what + " so the MP4 plays everywhere." });
            output(new EngineEvent { Kind = "phase", Text = what, Percent = -1 });
            var errors = new List<string>();
            try
            {
                int code = await RunTool("ffmpeg.exe", args, delegate(string line) {
                    lock (gate)
                    {
                        if (line.StartsWith("out_time_us=")) { double us; Double.TryParse(line.Substring(12), NumberStyles.Float, CultureInfo.InvariantCulture, out us); double pc = duration > 0 ? Math.Min(100, Math.Max(0, us / 1000000 / duration * 100)) : -1; output(new EngineEvent { Kind = "encoding", Percent = pc, Text = what + (pc >= 0 ? " · " + pc.ToString("0") + "%" : "") }); }
                        else if (!line.Contains("=")) { if (errors.Count < 20) errors.Add(line); output(new EngineEvent { Kind = "log", Text = line }); }
                    }
                }, token).ConfigureAwait(false);
                if (code != 0 || !File.Exists(partial) || new FileInfo(partial).Length == 0) throw new Exception("Making the MP4 playable failed. " + String.Join(" ", errors.Take(4)));
                token.ThrowIfCancellationRequested();
                File.Delete(file); File.Move(partial, file);
                return file;
            }
            finally { if (File.Exists(partial)) { try { File.Delete(partial); } catch { } } }
        }
        static async Task<string> Convert(string source, DownloadOptions o, Action<EngineEvent> output, CancellationToken token)
        {
            string stem = Path.GetFileNameWithoutExtension(source);
            foreach (string mark in new [] { " [source]", " [audio-source]" }) if (stem.EndsWith(mark)) { stem = stem.Substring(0, stem.Length - mark.Length); break; }
            string ext = Extensions[o.Format]; string final = Path.Combine(o.Folder, stem + " [" + ProfileTag(o) + "]." + ext);
            if (File.Exists(final)) return final;
            string partial = final + ".converting." + ext;
            var probe = new StringBuilder(); object gate = new object();
            int probeCode = await RunTool("ffprobe.exe", new List<string> { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", source }, line => { lock (gate) probe.AppendLine(line); }, token).ConfigureAwait(false);
            double duration; if (probeCode != 0 || !Double.TryParse(probe.ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration)) duration = 0;
            string[] codecs = o.Format == WEBM ? await ProbeCodecs(source, token).ConfigureAwait(false) : new string[2];
            output(new EngineEvent { Kind = "phase", Text = "Encoding " + Formats[o.Format] + " · " + Profiles[o.Format][o.Profile], Percent = -1 });
            var errors = new List<string>();
            try
            {
                int code = await RunTool("ffmpeg.exe", ConversionArguments(source, partial, o, codecs[0], codecs[1]), delegate(string line) {
                    lock (gate)
                    {
                        if (line.StartsWith("out_time_us=")) { double us; Double.TryParse(line.Substring(12), NumberStyles.Float, CultureInfo.InvariantCulture, out us); double pc = duration > 0 ? Math.Min(100, Math.Max(0, us / 1000000 / duration * 100)) : -1; output(new EngineEvent { Kind = "encoding", Percent = pc, Text = "Encoding " + Formats[o.Format] + (pc >= 0 ? " · " + pc.ToString("0") + "%" : "") }); }
                        else if (!line.Contains("=")) { if (errors.Count < 20) errors.Add(line); output(new EngineEvent { Kind = "log", Text = line }); }
                    }
                }, token).ConfigureAwait(false);
                if (code != 0 || !File.Exists(partial) || new FileInfo(partial).Length == 0) throw new Exception("Conversion failed. " + String.Join(" ", errors.Take(4)));
                token.ThrowIfCancellationRequested(); File.Move(partial, final);
                try { File.Delete(source); } catch { }
                return final;
            }
            finally { if (File.Exists(partial)) { try { File.Delete(partial); } catch { } } }
        }
        public static async Task<string> Download(string url, DownloadOptions o, Action<EngineEvent> output, CancellationToken token)
        {
            CheckTools(); Validate(o); Directory.CreateDirectory(o.Folder);
            if (o.Info == null)
            {
                output(new EngineEvent { Kind = "detecting", Text = "Reading the link…" });
                MediaInfo info = await Inspect(url, o.Cookies, token).ConfigureAwait(false); o = Resolve(o, info);
                output(new EngineEvent { Kind = "media", Text = info.Label + " → " + OutputLabel(o) });
            }
            if (SavesDirectly(o))
            {
                try { return await DirectDownload(o.Info.DirectUrl, o.Folder, output, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (WebFailure ex) { throw new Exception(Friendly(ex.Message, url, o.Cookies)); }
            }
            string source = o.Info != null && o.Info.Direct ? o.Info.DirectUrl : o.Info != null && !String.IsNullOrEmpty(o.Info.SourceUrl) ? o.Info.SourceUrl : url;
            string file = null; var errors = new List<string>(); object gate = new object();
            int code = await Run(Arguments(source, o), delegate(string line) {
                lock (gate)
                {
                    EngineEvent ev; try { ev = Parse(line); } catch { ev = new EngineEvent { Kind = "log", Text = line }; }
                    if (ev.Kind == "file") file = ev.Text; if (line.StartsWith("ERROR:")) errors.Add(line.Substring(6).Trim()); output(ev);
                }
            }, token).ConfigureAwait(false);
            if (code != 0 && (String.IsNullOrEmpty(file) || !File.Exists(file))) throw new Exception(Friendly(errors.Count > 0 ? String.Join(" ", errors.Take(2)) : "Download failed (exit " + code + ").", url, o.Cookies));
            if (String.IsNullOrEmpty(file) || !File.Exists(file)) throw new Exception("The engine did not return a finished file. Open Activity for details.");
            if (NeedsConversion(o)) return await Convert(file, o, output, token).ConfigureAwait(false);
            if (o.Format == MP4 && o.Profile == 0 && file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return await MakePlayable(file, output, token).ConfigureAwait(false);
            return file;
        }
    }
}
