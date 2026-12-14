# Siphon 1.0 for Android

A phone version of Siphon (Kotlin + Jetpack Compose) built around the same engine:
yt-dlp, run on the phone by youtubedl-android 0.18.1 together with Python, FFmpeg and QuickJS.

**Install:** copy `..\Siphon-Android.apk` to the phone and open it (allow "Install unknown apps"
for My Files or your browser when Android asks). Samsung phones are arm64; for an old 32-bit
phone use `app\build\outputs\apk\release\app-armeabi-v7a-release.apk`.

## How it works on the phone
- Share a link to Siphon from YouTube, TikTok, Instagram, X, a browser... and it starts by itself.
  Or paste into the card. Select text with a link and pick "Download with Siphon" also works.
- Auto saves audio as MP3 and video as MP4 (H.264 preferred so Gallery plays it).
- Video: MP4, MKV, WEBM (falls back to MKV when the site has no WebM streams), MOV.
  Audio: MP3, M4A, OPUS, OGG, FLAC, WAV. Nothing is re-encoded except the audio conversion.
- Files go to Download/Siphon (or Movies/Music/Pictures/Siphon with "Sort" on in Settings).
- Downloads keep running in the background with a notification and a Stop button.
- Signed-in downloads: Settings -> sign in to Instagram, X, Facebook, TikTok, Reddit, Threads,
  Pinterest, Twitch, Vimeo or Bilibili inside Siphon. The login stays on the phone.
- The engine updates itself on first launch and then weekly (Settings -> Update engine now).

## Differences from the PC app
- No ProRes / Motion JPEG / FFV1 / H.264 / H.265 / VP9 re-encode profiles, no AVI, GIF,
  AIFF or ALAC (too slow on a phone, or Apple-only formats).
- Sign-in uses Siphon's own sign-in pages, not your browser's cookies. Google blocks in-app sign-in,
  so age-restricted YouTube may fail.

## Build
`bash build.sh` (Git Bash). Uses JDK 17, Gradle 8.11.1 and the Android SDK from
`~/AndroidBuild` (or set `JAVA_HOME`, `ANDROID_HOME` and `GRADLE`). Signing key: `keys\siphon-release.jks` with passwords in
`keystore.properties`. Back both up: Android only installs updates signed with the same key.
