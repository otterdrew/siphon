# Siphon

Download video and audio from almost any link: YouTube, TikTok, X, Instagram, SoundCloud,
Discord and 1,800+ other sites. Paste a link and it starts by itself. For Windows, Android and iPhone.

**Download:** grab the latest build from [Releases](https://github.com/otterdrew/siphon/releases).
Windows: unzip and open **Siphon.exe** (keep the `bin` folder beside it).
Android: install `Siphon-Android.apk` (see [android/README.md](android/README.md)).
iPhone: install it with AltStore, SideStore or Sideloadly (see [ios/README.md](ios/README.md)).

Paste a link (or drag it onto the window, or press Ctrl+V anywhere). It starts
after a short pause. On **Auto**, audio becomes MP3, video becomes MP4, and
images or files are saved exactly as they are. Downloads go to
`Downloads\Siphon Downloads`.

## Formats
This is the Windows app; the phone apps have fewer formats, because they never re-encode video.
Pick a format from the chip next to **Paste**. Settings → *Encoding quality*
has the options for each one.

| Video | Options |
|---|---|
| MP4 | Original (saved as the site sends it, so it's fast), H.264 high / balanced / small, H.265 (HEVC) |
| MKV | Original, lossless FFV1, H.264 |
| WEBM | Original VP9/AV1 + Opus when the site has it (else VP9), VP9 high / small |
| MOV | ProRes 422 HQ, ProRes 4444, H.264 |
| AVI | Motion JPEG, H.264, lossless FFV1 |
| GIF | 480 px / 15 fps, 720 px / 20 fps, 320 px / 12 fps. Clips up to 2 minutes |

| Audio | Options |
|---|---|
| MP3 | Best VBR, 320 / 192 / 128 kbps |
| M4A (AAC) | Best, 256 / 192 / 128 kbps. AAC sources are kept as is |
| OPUS | Best, 160 / 128 / 96 kbps. Opus sources (most of YouTube) are kept as is |
| OGG (Vorbis) | Best VBR, 256 / 192 / 128 kbps |
| FLAC | Lossless |
| WAV | PCM 16-bit, 24-bit, 32-bit float |
| AIFF | PCM 16-bit, 24-bit |
| ALAC | Apple Lossless (.m4a) |

**MP4 and VP9.** Siphon takes H.264 when a site offers it at the best resolution. 1440p and 4K are
usually VP9 or AV1, and those are saved as they are, so a video is done as soon as it's downloaded.
If your editor or player can't open VP9, turn on Settings → *Convert MP4 videos to H.264* (**slow**).
It uses your graphics card when it can. Short H.265 clips (3 minutes or less) are always converted,
because Firefox and many players can't open them and it only takes seconds.

Lossless formats keep the source exactly. They can't add back detail that a
compressed source (like YouTube audio) never had.

## What works
- yt-dlp sites: YouTube (videos and Shorts), Dailymotion, Twitch clips/VODs,
  VK Video, X, Facebook, Instagram, TikTok, Reddit, Pinterest, Tumblr,
  SoundCloud, Bandcamp, Mixcloud, Bilibili, Vimeo, Rumble and ~1,800 more.
- Direct files: any link ending in a media or file extension, plus Discord
  attachment links (cdn.discordapp.com / media.discordapp.net).
- Any other page: Siphon looks for a video, audio or image on the page itself.
- Multi-video posts (for example X) save every clip, up to 30.

## Not supported, with an explanation in the app
- Spotify, Apple Music, Tidal, Deezer, Netflix and similar: DRM.
- Discord message links: copy the attachment's own link instead.
- Whole playlists, albums and profiles: paste one item.

## Settings
- **Signed-in downloads**: uses your browser login (yt-dlp
  `--cookies-from-browser`) for private, age-restricted or login-only posts.
  Firefox works best; close Chromium browsers fully first.
- **Convert MP4 videos to H.264**: off by default, because it's slow. See above.
- **Update download engine**: updates yt-dlp. Do this when a site breaks. Siphon also does it by
  itself every few days.
- **Tell me about new versions**: asks GitHub at most twice a day whether a newer Siphon is out, and
  shows an Update button. Nothing about you is sent, and nothing installs until you press it.

Only download what you have the right to save.

## Build and test
`source\build.ps1` builds with the Windows .NET Framework compiler.
`Siphon.exe --icon app.ico` redraws the app icon (rebuild afterwards to embed it).
`Siphon.exe --self-test report.json` runs the engine checks.
`Siphon.exe --inspect-test urls.txt out.txt` reads each link without downloading.
`Siphon.exe --download-test <url> <folder> <quality> <format> <option> <log> [convert]` downloads one link.
`Siphon.exe --flow-test urls.txt folder report.json` pastes each link into the real UI.

Built on [yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://ffmpeg.org)
and [Deno](https://deno.com). Their licenses are in `licenses`.

Siphon's own code is MIT. The downloads also contain programs with their own licenses: the FFmpeg
build is GPL v3, and the Android app uses
[youtubedl-android](https://github.com/yausername/youtubedl-android), which is GPL v3 too.
