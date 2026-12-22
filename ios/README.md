# Siphon for iPhone

A native iPhone and iPad app (SwiftUI, iOS 16 or newer) with the same engine as the other two: yt-dlp runs inside the app.

## Install
Apple doesn't allow downloaders in the App Store, so you install the file yourself with your own (free) Apple ID.

**AltStore or SideStore (best: it also updates Siphon)**
1. Install [AltStore](https://altstore.io) or [SideStore](https://sidestore.io) by following their guide. You need a computer once.
2. In it, open **Sources → +** and add
   `https://raw.githubusercontent.com/otterdrew/siphon/main/ios/altstore.json`
3. Install **Siphon** from that source. New versions show up under **My Apps**.

**Sideloadly (from a PC or Mac)**: download `Siphon-iPhone.ipa` from
[Releases](https://github.com/otterdrew/siphon/releases/latest), drag it into [Sideloadly](https://sideloadly.io) and press Start.

After installing, turn on **Settings → Privacy & Security → Developer Mode**, and trust your Apple ID under
**Settings → General → VPN & Device Management**.

Apple's rule for free Apple IDs: an app installed this way stops opening after **7 days** until it is refreshed. AltStore and
SideStore refresh it for you; with Sideloadly you install it again (your downloads stay). A paid developer account gets a year.

## Use
Paste a link and it starts. Videos and pictures go to Photos and to **Files → On My iPhone → Siphon**; audio goes to Files.
Keep Siphon on screen while it downloads, because iOS pauses apps that leave it (short downloads get about half a minute to finish).

**From the Share sheet:** in the Shortcuts app make a shortcut that receives URLs from the Share Sheet and add one action,
*Open URLs*, with `siphon://download?url=` followed by *Shortcut Input*.

## Differences from the PC app
- iOS has no FFmpeg, so nothing is re-encoded. Siphon picks the best H.264 or H.265 version, joins picture and sound, and is
  done. YouTube only offers those up to 1080p; 1440p and 4K are VP9 or AV1, which Photos can't play.
- Formats: MP4 video, M4A audio (or MP3 when that is what the site has), WAV.
- A few sites only send `.ts` streams. Those are saved as they are and play in VLC.
- The engine updates itself every few days (Settings → Update download engine).

## Build
On a Mac with Xcode 16 or newer, Python 3.13 and `brew install xcodegen`: `./build.sh ipa`, or `./build.sh simulator && ./test.sh`.
GitHub does the same for every change ([workflow](../.github/workflows/ios.yml)): it builds the app, downloads real links in the
iOS Simulator, and attaches `Siphon-iPhone.ipa` to each release. `fetch.sh` checks everything it downloads against a fixed SHA-256.
