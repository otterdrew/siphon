#!/usr/bin/env bash
# Runs the simulator build with real downloads and takes screenshots. Results: build/report
set -euo pipefail
cd "$(dirname "$0")"; mkdir -p build/report; id=app.siphon.ios
phone=$(xcrun simctl list devices available -j | python3 -c "
import json,sys
all=[(r,d) for r,ds in json.load(sys.stdin)['devices'].items() if 'iOS' in r for d in ds if d['name'].startswith('iPhone 1') and 'SE' not in d['name']]
print(sorted(all,key=lambda x:(x[0],x[1]['name']))[-1][1]['udid'])")
xcrun simctl boot "$phone" 2>/dev/null || true; xcrun simctl bootstatus "$phone" -b >/dev/null
xcrun simctl install "$phone" build/derived/Build/Products/Debug-iphonesimulator/Siphon.app
xcrun simctl privacy "$phone" grant photos-add $id || true
data=$(xcrun simctl get_app_container "$phone" $id data)
shot() { xcrun simctl io "$phone" screenshot --type=jpeg "build/report/$1.jpg" >/dev/null 2>&1 || true; }

export SIMCTL_CHILD_SIPHON_TEST="$SIPHON_LINKS"
export SIMCTL_CHILD_SIPHON_PLAYER="https://www.youtube.com/s/player/3661b2b3/tv-player-ias.vflset/tv-player-ias.js"
# iPhones run JavaScript in apps like this one without the fast compiler, so test it the same way.
export SIMCTL_CHILD_JSC_useJIT=0
xcrun simctl launch --stdout="$PWD/build/report/stdout.txt" --stderr="$PWD/build/report/stderr.txt" "$phone" $id
for i in $(seq 1 150); do sleep 2; [ "$i" = 4 ] && shot start; [ $((i % 10)) = 0 ] && shot working; [ -f "$data/Documents/test.json" ] && break; done
sleep 1; shot finished
cp "$data/Documents/test.json" build/report/ 2>/dev/null || { echo "The app never finished its test"; find ~/Library/Logs/DiagnosticReports -name "Siphon*" -exec cp {} build/report/ \; ; exit 1; }
unset SIMCTL_CHILD_SIPHON_PLAYER SIMCTL_CHILD_SIPHON_TEST
# The rest is only screenshots, so a slow simulator can't fail the build here.
try() { perl -e 'alarm shift; exec @ARGV' 60 "$@" >/dev/null 2>&1 || true; }
# Opens the app with one setting and waits until it has drawn something (an empty screen is a much smaller picture).
show() {
  try xcrun simctl terminate "$phone" $id; try env "SIMCTL_CHILD_$1" xcrun simctl launch "$phone" $id
  for i in $(seq 1 12); do sleep 5; try xcrun simctl io "$phone" screenshot --type=jpeg "build/report/$2.jpg"
    [ "$(wc -c < "build/report/$2.jpg" 2>/dev/null || echo 0)" -gt 90000 ] && break; done
}
show SIPHON_TAB=1 library; show SIPHON_TAB=2 settings; show SIPHON_NEW=1 update
python3 - <<'PY'
import json,sys
r=json.load(open('build/report/test.json')); bad=[]
if not str(r['engine']).startswith('yt-dlp'): bad.append('engine: '+str(r['engine']))
if r.get('solve')!={'rYKKd90cGmViBQaX':'tgcTVQWa8TJ'}: bad.append('JavaScript: '+str(r.get('solve')))
if not r['versions']: bad.append('version compare')
if r['links']!='https://youtu.be/x?a=1 https://tiktok.com/@a/video/1': bad.append('links: '+r['links'])
for t in r['results']:
    # YouTube refuses the addresses of build machines, so it is reported but doesn't fail the build.
    ok=t['state']=='saved' and t['files'] and all('playable true' in f or f.split(' | ')[0].endswith(('.jpg','.png')) for f in t['files'])
    print('OK  ' if ok else 'FAIL',t['want'],t['url'],'%.1fs'%t['seconds'],t['detail'],*t['files'],sep=' | ')
    if not ok and 'youtube' not in t['url']: bad.append(t['url'])
print('engine',r['engine'],'start %.1fs'%r['startSeconds'],'solve',r.get('solveSeconds'),'again',r.get('solveAgainSeconds'))
sys.exit('FAILED: '+'; '.join(bad) if bad else 0)
PY
