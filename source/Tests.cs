using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
namespace Siphon
{
    public static class Tests
    {
        public static void Run(string report)
        {
            int passed = 0; bool rejected; Action<bool, string> check = (ok, label) => { if (!ok) throw new Exception("Failed: " + label); passed++; };
            check(Engine.ValidUrl("https://www.youtube.com/watch?v=9BqcZ4RSX7s&list=a"), "YouTube URL");
            foreach (string value in new [] { "--exec calc.exe", "file:///c:/secret", "ftp://example.org/a", "https://example.org/a b", "https://u:p@example.org/v" }) check(!Engine.ValidUrl(value), "Reject non-web URL " + value);
            check(Engine.Normalize("youtube.com/shorts/abc") == "https://youtube.com/shorts/abc" && Engine.Normalize("--exec calc") == "--exec calc", "Scheme-less links");
            check(Engine.Quote(@"C:\A folder\") == "\"C:\\A folder\\\\\"", "Windows trailing slash quoting");
            check(Engine.Quote("a\"b") == "\"a\\\"b\"", "Quote escaping");
            for (int q = 0; q < Engine.Heights.Length; q++)
            {
                var o = new DownloadOptions { Folder = @"C:\Downloads\A folder", Quality = q, Format = Engine.MP4 };
                var a = Engine.Arguments("https://example.org/v?a=1&b=2", o); string cap = Engine.Heights[q] == 0 ? "" : "[height<=" + Engine.Heights[q] + "]";
                check(a.Contains("bv*" + cap + "+ba/b" + cap + "/bv*+ba/b"), "Resolution ceiling " + q);
                check(a[a.Count - 2] == "--" && a.Last().Contains("&b=2"), "Atomic URL argument");
            }
            for (int f = 0; f < Engine.Formats.Length; f++) for (int p = 0; p < Engine.Profiles[f].Length; p++)
            {
                var o = new DownloadOptions { Folder = @"C:\Downloads", Format = f, Profile = p };
                if (f == Engine.Auto) { check(Engine.Resolve(o, new MediaInfo { Kind = "Audio" }).Format == Engine.MP3, "Auto chooses MP3 for audio"); check(Engine.Resolve(o, new MediaInfo { Kind = "Video" }).Format == Engine.MP4, "Auto chooses MP4 for video"); continue; }
                var a = Engine.Arguments("https://example.org/v", o);
                check(a.Contains("--no-playlist") && a.Contains("--ignore-config") && a.Contains("--no-simulate"), "Deterministic engine options");
                if (Engine.NeedsConversion(o)) check(Engine.ConversionArguments("in.mkv", "out.tmp", o).Contains("-progress"), "Real conversion options");
                if (Engine.IsAudio(f) && f != Engine.AIFF && f != Engine.ALAC) check(a.Contains("--extract-audio") && a.Contains(new [] { "", "", "", "", "", "", "", "mp3", "m4a", "opus", "vorbis", "flac", "wav", "", "alac" }[f]), "Audio extraction " + Engine.Formats[f]);
                if (Engine.IsAudio(f)) check(a.Any(x => x.Contains("[audio-")), "Audio file name " + Engine.Formats[f]);
                if (f == Engine.ALAC) check(Engine.NeedsConversion(o) && Engine.ConversionArguments("in.webm", "out.m4a", o).Contains("alac"), "ALAC made by FFmpeg");
                if (f == Engine.AIFF) check(Engine.NeedsConversion(o) && Engine.ConversionArguments("in.webm", "out.aiff", o).Contains(p == 0 ? "pcm_s16be" : "pcm_s24be"), "AIFF made by FFmpeg");
                if (f == Engine.GIF) { var g = Engine.ConversionArguments("in.mkv", "out.gif", o); check(g.Contains("-an") && g.Any(x => x.Contains("palettegen")), "GIF palette and no audio"); }
                if (f == Engine.WEBM) check(a.Any(x => x.StartsWith("bv*[ext=webm]")), "WEBM prefers WebM streams");
            }
            var webmCopy = Engine.ConversionArguments("in.mkv", "out.webm", new DownloadOptions { Folder = @"C:\D", Format = Engine.WEBM }, "vp9", "opus");
            check(webmCopy.Contains("copy") && !webmCopy.Contains("libvpx-vp9"), "WEBM keeps VP9 + Opus as is");
            var webmEncode = Engine.ConversionArguments("in.mkv", "out.webm", new DownloadOptions { Folder = @"C:\D", Format = Engine.WEBM }, "h264", "aac");
            check(webmEncode.Contains("libvpx-vp9") && webmEncode.Contains("libopus"), "WEBM converts H.264 + AAC");
            check(Engine.ConversionArguments("in.mkv", "out.mp4", new DownloadOptions { Folder = @"C:\D", Format = Engine.MP4, Profile = 4 }).Contains("libx265"), "HEVC option");
            rejected = false; try { Engine.Resolve(new DownloadOptions { Format = Engine.GIF }, new MediaInfo { Kind = "Video", Duration = 600 }); } catch { rejected = true; } check(rejected, "Long videos can't become GIFs");
            check(Engine.Resolve(new DownloadOptions { Format = Engine.GIF }, new MediaInfo { Kind = "Video", Duration = 20 }).Format == Engine.GIF, "Short clips can become GIFs");
            check(Engine.Formats.Length == Engine.Profiles.Length, "Every format has profiles");
            var cookieArgs = Engine.Arguments("https://instagram.com/p/x", new DownloadOptions { Folder = @"C:\D", Cookies = 1, Format = Engine.MP4 });
            check(cookieArgs.Contains("--cookies-from-browser") && cookieArgs.Contains("firefox"), "Browser login option");
            check(!Engine.Arguments("https://instagram.com/p/x", new DownloadOptions { Folder = @"C:\D", Format = Engine.MP4 }).Contains("--cookies-from-browser"), "No cookies by default");
            var audio = Engine.ParseMedia("{\"extractor\":\"soundcloud\",\"title\":\"Track\",\"formats\":[{\"vcodec\":\"none\",\"acodec\":\"mp3\"}]}", "https://soundcloud.com/artist/track");
            check(audio.Kind == "Audio" && audio.Platform == "SoundCloud", "SoundCloud audio detection");
            var video = Engine.ParseMedia("{\"extractor\":\"youtube\",\"id\":\"abcdefghijk\",\"formats\":[{\"vcodec\":\"none\",\"acodec\":\"opus\"},{\"vcodec\":\"av01\",\"height\":2160}],\"thumbnail\":\"https://i.ytimg.com/vi_webp/x/maxresdefault.webp\"}", "https://youtu.be/abc");
            check(video.Kind == "Video" && video.Thumbnail == "https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg", "Video detection and JPEG thumbnail");
            var tweet = Engine.ParseMedia("{\"_type\":\"playlist\",\"extractor\":\"twitter\",\"extractor_key\":\"Twitter\",\"title\":\"post\",\"playlist_count\":2,\"entries\":[{\"vcodec\":\"avc1\",\"height\":720}]}", "https://x.com/a/status/1");
            check(tweet.Kind == "Video" && tweet.Count == 2 && tweet.Platform == "X", "Multi-video post accepted");
            rejected = false; try { Engine.ParseMedia("{\"_type\":\"playlist\",\"extractor_key\":\"YoutubeTab\",\"playlist_count\":200,\"entries\":[{}]}", "https://youtube.com/playlist?list=x"); } catch { rejected = true; } check(rejected, "Reject whole playlists");
            // MP4 "Original": prefer H.264 + AAC, leave VP9 / AV1 as they are, and convert video only when the user asked (or for short H.265 clips).
            check(Engine.Arguments("https://example.org/v", new DownloadOptions { Folder = "C:\\x", Format = Engine.MP4 }).Contains("res,fps,vcodec:h264,acodec:aac"), "MP4 prefers H.264 + AAC");
            check(!Engine.Arguments("https://example.org/v", new DownloadOptions { Folder = "C:\\x", Format = Engine.MKV }).Contains("--format-sort"), "MKV keeps the site's own original");
            check(!Engine.ShouldConvertVideo("vp9", 30, false) && !Engine.ShouldConvertVideo("av1", 5000, false) && !Engine.ShouldConvertVideo("hevc", 5000, false), "Nothing slow happens by default");
            check(Engine.ShouldConvertVideo("vp9", 5000, true) && Engine.ShouldConvertVideo("av1", 30, true) && Engine.ShouldConvertVideo("hevc", 5000, true), "The setting converts everything that isn't H.264");
            check(Engine.ShouldConvertVideo("hevc", 36, false) && !Engine.ShouldConvertVideo("hevc", 0, false), "Short H.265 clips still become playable");
            check(!Engine.ShouldConvertVideo("h264", 30, true) && !Engine.ShouldConvertVideo("none", 30, true) && !Engine.ShouldConvertVideo(null, 30, true), "H.264 is never re-encoded");
            check(Engine.CompatibilityArguments("a.mp4", "b.mp4", "vp9", "aac", false, "libx264") == null && Engine.CompatibilityArguments("a.mp4", "b.mp4", null, null, true, "libx264") == null, "Nothing to do returns null");
            var hevc = Engine.CompatibilityArguments("a.mp4", "b.mp4", "hevc", "aac", true, "libx264");
            check(hevc != null && hevc.Contains("libx264") && hevc[hevc.IndexOf("-c:a") + 1] == "copy" && !hevc.Contains("-threads"), "H.265 video becomes H.264 on every core, AAC kept");
            var gpu = Engine.CompatibilityArguments("a.mp4", "b.mp4", "av1", "opus", true, "h264_nvenc");
            check(gpu != null && gpu.Contains("h264_nvenc") && gpu[gpu.IndexOf("-c:a") + 1] == "aac" && gpu[gpu.Count - 1] == "b.mp4", "AV1 + Opus becomes H.264 + AAC on the graphics card");
            var opus = Engine.CompatibilityArguments("a.mp4", "b.mp4", "vp9", "opus", false, "libx264");
            check(opus != null && opus[opus.IndexOf("-c:v") + 1] == "copy" && opus.Contains("aac"), "Opus audio alone is converted");
            check(Engine.ConversionArguments("a", "b", new DownloadOptions { Format = Engine.MP4, Profile = 1 }, null, null, "h264_nvenc").Contains("h264_nvenc") && Engine.ConversionArguments("a", "b", new DownloadOptions { Format = Engine.MP4, Profile = 3 }, null, null, "h264_nvenc").Contains("libx264"), "Small-file presets stay on the processor, which compresses better");
            // Reusing what was already read about a link
            var known = new MediaInfo { Kind = "Video", EngineJson = "{\"_type\": \"video\"}", ReadAt = DateTime.UtcNow }; var reuse = new DownloadOptions { Format = Engine.MP4, Info = known };
            check(Engine.CanReuse(reuse, DateTime.UtcNow) && !Engine.CanReuse(reuse, DateTime.UtcNow.AddMinutes(21)), "Fresh link information is reused");
            check(!Engine.CanReuse(new DownloadOptions { Format = Engine.MP4, Info = known, Subtitles = true }, DateTime.UtcNow) && !Engine.CanReuse(new DownloadOptions { Format = Engine.MP4, Info = known, Cookies = 1 }, DateTime.UtcNow) && !Engine.CanReuse(new DownloadOptions { Format = Engine.MP4, Info = new MediaInfo { Count = 3, EngineJson = "{}", ReadAt = DateTime.UtcNow } }, DateTime.UtcNow), "Subtitles, another login or several videos read the link again");
            var fromFile = Engine.Arguments("https://example.org/v", new DownloadOptions { Folder = "C:\\x", Format = Engine.MP4 }, "C:\\i.json"); check(fromFile[fromFile.Count - 2] == "--load-info-json" && !fromFile.Contains("https://example.org/v"), "Saved link information argument");
            check(fromFile[fromFile.IndexOf("--concurrent-fragments") + 1] == "8", "Eight connections");
            var split = Engine.SplitRanges(100, 6); check(split.Length == 6 && split[0][0] == 0 && split[5][1] == 99 && Enumerable.Range(1, 5).All(i => split[i][0] == split[i - 1][1] + 1), "File parts cover every byte once");
            // Updates
            check(AppUpdate.IsNewer("1.1.0", "1.0.3") && AppUpdate.IsNewer("v1.10", "1.9.9") && !AppUpdate.IsNewer("1.1.0", "1.1.0") && !AppUpdate.IsNewer("1.0.9", "1.1.0") && !AppUpdate.IsNewer("junk", "1.0"), "Version comparison");
            string asset = "{\"tag_name\":\"v2.0.0\",\"html_url\":\"https://github.com/otterdrew/siphon/releases/tag/v2.0.0\",\"assets\":[{\"name\":\"Siphon.exe\",\"size\":5,\"digest\":\"sha256:AB\",\"browser_download_url\":\"URL\"}]}";
            var good = AppUpdate.Parse(asset.Replace("URL", "https://github.com/otterdrew/siphon/releases/download/v2.0.0/Siphon.exe")); check(good.Version == "2.0.0" && good.CanInstall && good.ExeHash == "ab", "Reads the release");
            check(!AppUpdate.Parse(asset.Replace("URL", "https://example.org/Siphon.exe")).CanInstall && !AppUpdate.Parse(asset.Replace("URL", "https://github.com/otterdrew/siphon/releases/download/v2.0.0/Siphon.exe").Replace("sha256:AB", "")).CanInstall, "Never installs a file from elsewhere or without a checksum");
            string box = Path.Combine(Path.GetTempPath(), "siphon-swap-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(box);
            try
            {
                string exe = Path.Combine(box, "S.exe"); File.WriteAllText(exe, "old"); File.WriteAllText(exe + ".new", "new"); AppUpdate.Swap(exe, exe + ".new");
                check(File.ReadAllText(exe) == "new" && File.ReadAllText(exe + ".old") == "old", "Swap keeps the old version until restart");
                rejected = false; try { AppUpdate.Swap(exe, exe + ".missing"); } catch { rejected = true; } check(rejected && File.ReadAllText(exe) == "new", "A failed swap puts the program back");
                check(AppUpdate.Hash(exe) == "11507a0e2f5e69d5dfa40a62a1bd7b6ee57e6bcd85c67c9b8431b36fff21c437", "SHA-256");
            }
            finally { Directory.Delete(box, true); }
            check(Engine.Resolve(new DownloadOptions { Format = Engine.Auto }, new MediaInfo { Kind = "Unknown" }).Format == Engine.MP4, "Unknown media falls back to MP4");
            var direct = Engine.Resolve(new DownloadOptions { Format = Engine.Auto }, new MediaInfo { Kind = "Image", Direct = true, DirectUrl = "https://cdn.discordapp.com/attachments/1/2/a.png" });
            check(Engine.SavesDirectly(direct) && Engine.OutputLabel(direct) == "Original file", "Direct images save untouched");
            check(!Engine.SavesDirectly(Engine.Resolve(new DownloadOptions { Format = Engine.MP3 }, new MediaInfo { Kind = "Video", Direct = true, DirectUrl = "https://e.org/a.mp4" })), "Manual MP3 converts a direct video");
            check(Engine.IsDirectFile("https://cdn.discordapp.com/attachments/1/2/clip.mov?ex=1&is=2&hm=3") && Engine.IsDirectFile("https://example.org/pack.zip") && !Engine.IsDirectFile("https://www.youtube.com/watch?v=x"), "Direct file detection");
            foreach (var pair in new [] { new [] { "https://www.youtube.com/shorts/abc", "YouTube" }, new [] { "https://vm.tiktok.com/x", "TikTok" }, new [] { "https://twitter.com/a/status/1", "X" }, new [] { "https://www.instagram.com/reel/x", "Instagram" }, new [] { "https://clips.twitch.tv/x", "Twitch" }, new [] { "https://artist.bandcamp.com/track/x", "Bandcamp" }, new [] { "https://www.mixcloud.com/a/b", "Mixcloud" }, new [] { "https://www.bilibili.com/video/x", "Bilibili" }, new [] { "https://vkvideo.ru/video1", "VK Video" }, new [] { "https://www.pinterest.co.uk/pin/1", "Pinterest" }, new [] { "https://cdn.discordapp.com/attachments/1/2/a.mp4", "Discord" }, new [] { "https://on.soundcloud.com/short", "SoundCloud" }, new [] { "https://soundcloud.com.example.org/fake", "soundcloud.com.example.org" } })
                check(Engine.PlatformFromUrl(pair[0]) == pair[1], "Site name " + pair[0]);
            foreach (var blocked in new [] { "https://open.spotify.com/track/x", "https://discord.com/channels/1/2/3", "https://www.netflix.com/watch/1" }) { rejected = false; try { Engine.Precheck(blocked); } catch (InvalidOperationException) { rejected = true; } check(rejected, "Explain unsupported " + blocked); }
            Engine.Precheck("https://cdn.discordapp.com/attachments/1/2/a.mp4"); passed++;
            var page = Engine.ParsePage("<html><head><title>T</title><meta property=\"og:title\" content=\"Cool &amp; clip\"><meta property=\"og:image\" content=\"/i.jpg\"><meta property=\"og:video\" content=\"https://cdn.example.org/v.mp4?x=1\"></head></html>", new Uri("https://example.org/post/1"));
            check(page != null && page.Kind == "Video" && page.DirectUrl == "https://cdn.example.org/v.mp4?x=1" && page.Title == "Cool & clip" && page.Thumbnail == "https://example.org/i.jpg", "Page scan finds og:video");
            var embed = Engine.ParsePage("<meta property=\"og:video\" content=\"https://player.example.org/embed/1\"><meta property=\"og:video:type\" content=\"text/html\"><video src=\"/media/a.webm\"></video>", new Uri("https://example.org/p"));
            check(embed != null && embed.DirectUrl == "https://example.org/media/a.webm", "Page scan skips HTML embeds and reads video tags");
            var img = Engine.ParsePage("<meta name=\"twitter:image\" content=\"https://img.example.org/a.png\">", new Uri("https://example.org/p"));
            check(img != null && img.Kind == "Image", "Page scan falls back to the image");
            check(Engine.ParsePage("<html>nothing</html>", new Uri("https://example.org/")) == null, "Empty page gives nothing");
            check(Engine.SafeName("a:b?.mp4", "video/mp4") == "a_b_.mp4" && Engine.SafeName("", "image/png") == "download.png" && Engine.SafeName("file", "image/jpeg") == "file.jpg", "Safe file names");
            check(Engine.Friendly("ERROR: [Instagram] x: Requested content is not available, rate-limit reached or login required", "https://instagram.com/p/x", 0).Contains("Signed-in downloads"), "Login hint");
            check(Engine.Friendly("HTTP Error 404: Not Found", "https://cdn.discordapp.com/attachments/1/2/a.mp4", 0).Contains("expired"), "Discord expiry hint");
            check(SiphonApp.ShouldOpenFolder(true, 1, false) && !SiphonApp.ShouldOpenFolder(false, 1, false) && !SiphonApp.ShouldOpenFolder(true, 0, false) && !SiphonApp.ShouldOpenFolder(true, 1, true), "Open-folder rules");
            var progress = Engine.Parse("CH_PROGRESS|52428800|104857600|1048576|50"); check(progress.Percent == 50 && progress.Text.Contains("1.0 MB/s"), "Progress parsing");
            check(Engine.Parse("CH_PROGRESS|1|NA|NA|NA").Percent == -1, "Unknown progress");
            check(Engine.Parse("CH_TITLE \"Hello \\u2603\"").Text == "Hello \u2603", "Unicode metadata");
            check(Engine.AlternateUrl("https://vimeo.com/76979871") == "https://player.vimeo.com/video/76979871" && Engine.AlternateUrl("https://vimeo.com/123456/abcdef1234") == "https://player.vimeo.com/video/123456?h=abcdef1234" && Engine.AlternateUrl("https://www.youtube.com/watch?v=x") == null, "Vimeo player fallback address");
            check(Engine.Friendly("HTTP Error 412: Precondition Failed", "https://www.bilibili.com/video/x", 0).Contains("blocking downloads from your connection"), "Blocked-connection hint");
            Engine.CheckTools(); passed++;
            File.WriteAllText(report, new JavaScriptSerializer().Serialize(new { passed = passed, failed = 0, version = AppUpdate.Current }));
        }
    }
}
