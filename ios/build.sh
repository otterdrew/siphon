#!/usr/bin/env bash
# Builds Siphon for iPhone. Needs a Mac with Xcode 16, Python 3.13 and XcodeGen (brew install xcodegen).
#   ./build.sh ipa         build/Siphon-iPhone.ipa, unsigned: AltStore, SideStore or Sideloadly signs it with your Apple ID
#   ./build.sh simulator   an app for the iOS Simulator, used by test.sh
set -euo pipefail
cd "$(dirname "$0")"; ./fetch.sh; xcodegen generate -q
common=(-project Siphon.xcodeproj -scheme Siphon -derivedDataPath build/derived)
case "${1:-ipa}" in
  simulator) xcodebuild "${common[@]}" -configuration Debug -destination 'generic/platform=iOS Simulator' ARCHS="$(uname -m)" build ;;
  ipa)
    xcodebuild "${common[@]}" -configuration Release -destination 'generic/platform=iOS' ARCHS=arm64 CODE_SIGNING_ALLOWED=NO build
    rm -rf build/Payload build/Siphon-iPhone.ipa; mkdir build/Payload
    cp -R build/derived/Build/Products/Release-iphoneos/Siphon.app build/Payload/
    app=build/Payload/Siphon.app
    # Every compiled part of Python must be there and be made for iPhone (not for the simulator).
    find "$app" -name "*.fwork" | while read -r f; do [ -f "$app/$(cat "$f")" ] || { echo "Missing $(cat "$f")"; exit 1; }; done
    for b in "$app/Siphon" "$app/Frameworks/Python.framework/Python" "$app"/Frameworks/_ssl.framework/_ssl; do
      vtool -show-build "$b" | grep -q "platform IOS$" || { echo "$b is not an iPhone program"; exit 1; }
    done
    if find "$app" -name "*.so" | grep -q .; then echo "A Python part was not converted"; exit 1; fi
    (cd build && zip -qry Siphon-iPhone.ipa Payload); ls -lh build/Siphon-iPhone.ipa ;;
esac
