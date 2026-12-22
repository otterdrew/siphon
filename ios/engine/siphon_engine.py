"""Siphon's download engine for iPhone.

yt-dlp runs inside the app. iOS has no FFmpeg and allows no helper programs, so this file picks formats an
iPhone can play as they are (H.264 / H.265 + AAC). Swift then joins picture and sound without re-encoding.
YouTube's JavaScript puzzles are solved by JavaScriptCore, the engine that is already part of iOS.

Swift calls the functions at the bottom with one JSON string and gets one JSON string back.
The app provides the module `_siphon`: event(job, json) -> 1 when the user pressed Stop, run_js(code) -> printed text.
"""
import hashlib
import json
import os
import re
import shutil
import sys
import threading
import time
import traceback
import urllib.parse
import zipfile

import _siphon

MAX_ITEMS = 30
CONNECTIONS = 8
SPLIT_FROM = 12 << 20
PARTS = 5
IMAGE = {'jpg', 'jpeg', 'png', 'gif', 'webp', 'avif', 'bmp', 'tif', 'tiff', 'heic', 'svg'}
VIDEO = {'mp4', 'm4v', 'mov', 'webm', 'mkv', 'avi', 'wmv', 'flv', 'ts', '3gp', 'mpg', 'mpeg'}
AUDIO = {'mp3', 'm4a', 'aac', 'wav', 'flac', 'ogg', 'oga', 'opus', 'aiff', 'aif', 'wma'}
FILES = {'zip', 'rar', '7z', 'tar', 'gz', 'pdf', 'psd', 'blend', 'fbx', 'obj', 'glb', 'gltf', 'stl', 'rbxm', 'rbxl', 'txt', 'json',
         'srt', 'vtt', 'ttf', 'otf', 'docx', 'xlsx', 'pptx', 'csv', 'ipa'}

SETTINGS = {'support': '', 'cache': '', 'bundled': ''}
yt_dlp = None


class Problem(Exception):
    """Something the user can understand and act on."""


class Stopped(Exception):
    pass


# ---------- Start-up ----------
def _load(folder):
    """Imports yt-dlp from one folder; forgets a half-loaded copy when that fails."""
    global yt_dlp
    sys.path.insert(0, folder)
    try:
        import yt_dlp as module
        import yt_dlp.extractor.youtube  # noqa: F401
        yt_dlp = module
        _register_javascript()
        return module.version.__version__
    except BaseException:
        sys.path.remove(folder)
        for name in [n for n in sys.modules if n.split('.')[0] in ('yt_dlp', 'yt_dlp_ejs')]:
            del sys.modules[name]
        yt_dlp = None
        raise


def _register_javascript():
    from yt_dlp.extractor.youtube.jsc._builtin.ejs import EJSBaseJCP
    from yt_dlp.extractor.youtube.jsc.provider import JsChallengeProviderError, register_preference, register_provider
    from yt_dlp.extractor.youtube.pot._provider import BuiltinIEContentProvider

    @register_provider
    class AppleJCP(EJSBaseJCP, BuiltinIEContentProvider):
        PROVIDER_NAME = 'javascriptcore'
        JS_RUNTIME_NAME = 'javascriptcore'
        # Apps on iPhone get JavaScript without the fast compiler. Preparing YouTube's player is most of the work, so the
        # prepared copy is kept until YouTube changes its player (see _tidy).
        _ENABLE_PREPROCESSED_PLAYER_CACHE = True

        def is_available(self, /):
            return self._available

        def _run_js_runtime(self, stdin, /):
            try:
                return _siphon.run_js(stdin)
            except RuntimeError as e:
                raise JsChallengeProviderError(f'JavaScriptCore: {e}') from e

    register_preference(AppleJCP)(lambda provider, requests: 1000)


def _setup(a):
    SETTINGS.update(support=a['support'], cache=a['cache'], bundled=a['bundled'])
    os.makedirs(SETTINGS['cache'], exist_ok=True)
    _tidy()
    marker = os.path.join(SETTINGS['support'], 'engine.json')
    try:
        with open(marker, encoding='utf-8') as f:
            newer = json.load(f)
        # An app update can ship a newer engine than the one downloaded earlier.
        with open(os.path.join(SETTINGS['bundled'], 'yt_dlp', 'version.py'), encoding='utf-8') as f:
            shipped = re.search(r"__version__ = '([^']+)'", f.read())[1]
        if _numbers(newer['version']) > _numbers(shipped):
            return {'version': _load(os.path.join(SETTINGS['support'], newer['folder'])), 'updated': True}
    except FileNotFoundError:
        pass
    except Exception:
        try:
            os.remove(marker)
        except OSError:
            pass
    return {'version': _load(SETTINGS['bundled']), 'updated': False}


def _tidy():
    """Keeps only the newest prepared YouTube players; each is a few MB."""
    folder = os.path.join(SETTINGS['cache'], 'challenge-solver')
    try:
        files = sorted((os.path.join(folder, n) for n in os.listdir(folder)), key=os.path.getmtime, reverse=True)
        for old in files[3:]:
            os.remove(old)
    except OSError:
        pass


def _numbers(version):
    return tuple(int(n) for n in re.findall(r'\d+', version))


# ---------- Choosing formats ----------
def _codec(f, key):
    return (f.get(key) or '').lower()


def _size(f):
    return f.get('filesize') or f.get('filesize_approx') or 0


def _short_side(f):
    sides = [s for s in (f.get('width'), f.get('height')) if s]
    return min(sides) if sides else 0


def _direct(f):
    """Plain downloads beat streams made of pieces (.m3u8), which often hold a format iOS can't save."""
    return 'm3u8' not in (f.get('protocol') or '') and 'mhtml' not in (f.get('protocol') or '')


def _apple_video(f):
    v = _codec(f, 'vcodec')
    if v in ('', 'unknown'):
        return (f.get('ext') or '') in ('mp4', 'mov', 'm4v')
    return v.startswith(('avc', 'h264', 'hvc', 'hev', 'h265', 'hevc', 'bytevc1', 'mp4v'))


def _is_h264(f):
    return _codec(f, 'vcodec').startswith(('avc', 'h264'))


def _apple_audio(f):
    a = _codec(f, 'acodec')
    return a.startswith(('mp4a', 'aac', 'mp3', 'alac', 'ac-3', 'ec-3')) or (a in ('', 'unknown') and (f.get('ext') or '') in ('m4a', 'mp3', 'mp4', 'aac', 'wav'))


def choose(info, want, cap):
    """Returns (how, [formats]). how: 'keep' the file, 'merge' picture + sound, or 'extract' the sound."""
    formats = [f for f in (info.get('formats') or [info]) if (f.get('url') or f.get('fragments')) and not f.get('has_drm') and f.get('ext') != 'mhtml']
    if not formats:
        raise Problem('This post has no video or audio that can be downloaded.')
    # A site that says nothing about codecs is assumed to send picture and sound together.
    has_v = [f for f in formats if _codec(f, 'vcodec') != 'none']
    only_a = [f for f in formats if _codec(f, 'vcodec') == 'none' and _codec(f, 'acodec') != 'none']
    muxed = [f for f in has_v if _codec(f, 'acodec') != 'none']
    only_v = [f for f in has_v if _codec(f, 'acodec') == 'none']

    def sound_score(f):
        return (_apple_audio(f), _direct(f), (f.get('language_preference') or -1), 'drc' not in str(f.get('format_id')), f.get('abr') or f.get('tbr') or 0)

    def video_score(f):
        side = _short_side(f)
        fits = not cap or side <= cap
        return (_apple_video(f), fits, side if fits else -side, min(f.get('fps') or 0, 60), _direct(f), _is_h264(f), f.get('tbr') or 0, f.get('quality') or 0)

    sound = max(only_a, key=sound_score, default=None)
    if want == 'audio' or not has_v:
        if sound:
            return 'keep', [sound]
        if not muxed:
            raise Problem('There is no sound in this post.')
        with_sound = [f for f in muxed if _apple_audio(f)] or muxed
        return 'extract', [min(with_sound, key=lambda f: (not _direct(f), _size(f) or (f.get('tbr') or 0) or _short_side(f)))]
    whole = max(muxed, key=video_score, default=None)
    picture = max(only_v, key=video_score, default=None)
    if picture and sound and _apple_audio(sound) and (not whole or video_score(picture)[:4] > video_score(whole)[:4]):
        return 'merge', [picture, sound]
    if whole:
        return 'keep', [whole]
    return 'keep', [picture]


# ---------- Links ----------
def _host(url):
    return (urllib.parse.urlsplit(url).hostname or '').lower()


def _on(host, *domains):
    return any(host == d or host.endswith('.' + d) for d in domains)


def _extension(url):
    name = urllib.parse.urlsplit(url).path.rsplit('/', 1)[-1]
    return name.rsplit('.', 1)[-1].lower() if '.' in name else ''


def _kind(ext, content_type=''):
    c = content_type.lower()
    for name, known in (('image', IMAGE), ('video', VIDEO), ('audio', AUDIO)):
        if c.startswith(name + '/') or ext in known:
            return name
    return 'file'


def _precheck(url):
    host, path = _host(url), urllib.parse.urlsplit(url).path.lower()
    if _on(host, 'spotify.com', 'spotify.link', 'music.apple.com', 'tidal.com', 'deezer.com', 'music.amazon.com'):
        raise Problem("Music streaming services lock their audio with DRM, so it can't be downloaded. Try the same song from YouTube, SoundCloud or Bandcamp.")
    if _on(host, 'netflix.com', 'disneyplus.com', 'primevideo.com', 'hulu.com', 'max.com', 'crunchyroll.com'):
        raise Problem("This streaming service is DRM-protected, so it can't be downloaded.")
    if _on(host, 'discord.gg') or (_on(host, 'discord.com', 'discordapp.com') and path.startswith(('/channels/', '/invite/'))):
        raise Problem('Discord message links need your Discord login. Hold the video or file in Discord, tap Copy Media Link and paste that link here.')


def _friendly(error, url, signed_in):
    text = re.sub(r'\x1b\[[0-9;]*m', '', str(error)).strip()
    text = re.sub(r'^ERROR:\s*', '', text)
    low = text.lower()
    if 'not a bot' in low:
        return 'YouTube wants to check that you are not a bot. Try again in a few minutes, or switch between Wi-Fi and mobile data.'
    if 'sign in to confirm your age' in low or 'age-restricted' in low:
        return 'This video is age-restricted, so YouTube only shows it to signed-in people.'
    if any(s in low for s in ('login required', 'log in', 'logged-in', 'login page', 'use --cookies', 'cookies-from-browser', 'private', 'rate-limit reached', 'empty media response')):
        return ('This post needs a login. ' + ('Your sign-in may have expired: sign in again in Settings.' if signed_in else 'Sign in to the site in Settings, then try again.'))
    if 'unsupported url' in low or 'no video' in low or 'no media' in low:
        return 'No video, audio or image was found at this link.'
    if '404' in low or 'removed' in low or 'unavailable' in low or 'does not exist' in low or 'deleted' in low:
        return 'The post seems to be gone (deleted, removed or the link is wrong).'
    if any(s in low for s in ('timed out', 'getaddrinfo', 'nodename nor servname', 'network is', 'connection', 'temporary failure')):
        return "Couldn't reach the site. Check your internet connection and try again."
    if '403' in low:
        return 'The site refused the download. Try again; if it keeps happening, update the download engine in Settings.'
    return re.sub(r';? ?please report this issue.*', '', text, flags=re.S)[:300] or 'The download failed.'


# ---------- One download ----------
class Job:
    def __init__(self, a):
        self.id, self.url, self.folder = a['id'], a['url'], a['folder']
        self.want, self.cap, self.cookies = a.get('want', 'auto'), int(a.get('cap') or 0), a.get('cookies') or ''
        self.total = self.before = self.current = 0
        self.last = 0.0
        self.rate = []

    def send(self, event, /, **data):
        if _siphon.event(self.id, json.dumps({'t': event, **data})):
            raise Stopped

    def progress(self, done, total, force=False):
        now = time.monotonic()
        self.current = done
        if not force and now - self.last < 0.2:
            return
        self.last = now
        done, total = self.before + done, max(self.total, self.before + (total or 0))
        self.rate = [r for r in self.rate if now - r[0] < 3] + [(now, done)]
        first = self.rate[0]
        speed = (done - first[1]) / (now - first[0]) if now - first[0] > 0.1 else 0
        self.send('progress', done=done, total=total, percent=min(100, 100 * done / total) if total else -1,
                  speed=max(0, speed), eta=(total - done) / speed if speed > 0 and total else 0)

    def hook(self, d):
        done = d.get('downloaded_bytes') or 0
        if d['status'] == 'finished':
            self.progress(d.get('total_bytes') or done, d.get('total_bytes') or done, force=True)
        elif d['status'] == 'downloading':
            self.progress(done, d.get('total_bytes') or d.get('total_bytes_estimate') or 0)

    # yt-dlp's logger. It is called often while reading a page, which is where Stop takes effect.
    def debug(self, text):
        self.send('log', text=text)

    info = warning = debug

    def error(self, text):
        self.send('log', text=text)

    def downloader(self):
        return yt_dlp.YoutubeDL({
            'logger': self, 'progress_hooks': [self.hook], 'quiet': True, 'noprogress': True, 'color': 'never',
            'noplaylist': True, 'playlistend': MAX_ITEMS, 'ignoreerrors': False, 'extract_flat': False,
            'socket_timeout': 20, 'retries': 5, 'fragment_retries': 10, 'extractor_retries': 2,
            'concurrent_fragment_downloads': CONNECTIONS, 'hls_prefer_native': True, 'fixup': 'never',
            'cachedir': SETTINGS['cache'], 'updatetime': False, 'overwrites': True, 'js_runtimes': {}, 'windowsfilenames': False,
            'outtmpl': {'default': os.path.join(self.folder, '%(autonumber)s-%(format_id)s.%(ext)s')},
            **({'cookiefile': self.cookies} if self.cookies and os.path.exists(self.cookies) else {}),
        })

    def run(self):
        _precheck(self.url)
        os.makedirs(self.folder, exist_ok=True)
        ext = _extension(self.url)
        with self.downloader() as ydl:
            if (_on(_host(self.url), 'discordapp.com', 'discordapp.net') and '/attachments/' in self.url) or (ext in IMAGE | FILES | VIDEO | AUDIO and ext != 'ts'):
                return [self.plain(ydl, self.url)]
            try:
                info = ydl.extract_info(self.url, download=False)
            except yt_dlp.utils.DownloadError as e:
                if not isinstance((e.exc_info or [None, None])[1], yt_dlp.utils.UnsupportedError):
                    found = self.look_at_page(ydl) if 'no video' in str(e).lower() or 'no media' in str(e).lower() else None
                    if found:
                        return found
                    raise
                found = self.look_at_page(ydl)
                if not found:
                    raise
                return found
            entries = [info]
            if info.get('_type') == 'playlist' or 'entries' in info:
                if (info.get('extractor_key') or '') in ('YoutubeTab', 'SoundcloudSet', 'SoundcloudUser', 'TikTokUser'):
                    raise Problem('That is a whole playlist or profile. Open one video or song and paste its link instead.')
                entries = [e for e in (info.get('entries') or []) if e]
                if not entries:
                    raise Problem('No video, audio or image was found at this link.')
            return [r for i, e in enumerate(entries) for r in self.item(ydl, e, i, len(entries))]

    def item(self, ydl, info, index, count):
        title = (info.get('title') or info.get('id') or 'Download').strip()
        if info.get('is_live'):
            raise Problem('This is a live stream. Try again when it has ended.')
        how, picks = choose(info, self.want, self.cap)
        video = any(_codec(f, 'vcodec') != 'none' for f in picks) and how != 'extract'
        side = max((_short_side(f) for f in picks), default=0)
        self.send('info', title=title, kind='video' if video else 'audio', thumbnail=_thumbnail(info), index=index, count=count,
                  label=(f'{side}p' if video and side else ''), site=info.get('extractor_key') or '')
        self.total, self.before, self.rate = sum(_size(f) for f in picks), 0, []
        paths = []
        for n, f in enumerate(picks):
            self.current = 0
            one = {**info, **f, 'autonumber': index * 10 + n}
            one.pop('formats', None)
            one.pop('requested_formats', None)
            target = os.path.join(self.folder, f'{index:02d}-{n}.{f.get("ext") or "mp4"}')
            ok, _ = ydl.dl(target, one)
            if not ok or not os.path.exists(target) or not os.path.getsize(target):
                raise Problem('The site stopped sending the file. Try again.')
            self.before += os.path.getsize(target)
            paths.append(target)
        for p in paths:
            _apple_tag(p)
        return [{'how': how, 'files': paths, 'title': title, 'id': str(info.get('id') or ''), 'kind': 'video' if video else 'audio',
                 'thumbnail': _thumbnail(info), 'stream': _is_ts(paths[0])}]

    # ---------- Plain files and ordinary pages ----------
    def plain(self, ydl, url, title=None):
        from yt_dlp.networking import Request
        with ydl.urlopen(Request(url, headers={'Accept-Encoding': 'identity'})) as r:
            kind_header = (r.headers.get('Content-Type') or '').split(';')[0].strip()
            size = int(r.headers.get('Content-Length') or 0)
            name = _file_name(r.headers.get('Content-Disposition'), r.url or url, kind_header)
            ext = name.rsplit('.', 1)[-1].lower() if '.' in name else ''
            if kind_header == 'text/html' and ext not in ('html', 'htm'):
                raise Problem('The post seems to be gone (deleted, removed or the link is wrong).')
            kind = _kind(ext, kind_header)
            title = title or name.rsplit('.', 1)[0]
            self.send('info', title=title, kind=kind, thumbnail=url if kind == 'image' else '', index=0, count=1, label=ext.upper(), site='')
            target = os.path.join(self.folder, '00-0.' + (ext or 'bin'))
            self.total, self.before, self.rate = size, 0, []
            split = size >= SPLIT_FROM and 'bytes' in (r.headers.get('Accept-Ranges') or '').lower() and not r.headers.get('Content-Encoding')
            if not (split and self.in_parts(ydl, r.url or url, target, size)):
                self.rate = []
                with open(target, 'wb') as f:
                    done = 0
                    while chunk := r.read(1 << 18):
                        f.write(chunk)
                        done += len(chunk)
                        self.progress(done, size)
                if size and done != size:
                    raise Problem('The connection closed early. Try again.')
        _apple_tag(target)
        how = 'extract' if self.want == 'audio' and kind == 'video' else 'keep'
        return {'how': how, 'files': [target], 'title': title, 'id': '', 'kind': 'audio' if how == 'extract' else kind, 'thumbnail': url if kind == 'image' else '', 'stream': _is_ts(target)}

    def in_parts(self, ydl, url, target, total):
        """Several connections for one big file, because many hosts limit the speed of each connection."""
        from yt_dlp.networking import Request
        with open(target, 'wb') as f:
            f.truncate(total)
        size, lock, state = total // PARTS, threading.Lock(), {'done': 0, 'failed': False}

        def fetch(start, end):
            try:
                with ydl.urlopen(Request(url, headers={'Accept-Encoding': 'identity', 'Range': f'bytes={start}-{end}'})) as r, open(target, 'r+b') as f:
                    if r.status != 206 or not (r.headers.get('Content-Range') or '').startswith(f'bytes {start}-'):
                        raise OSError('range ignored')
                    f.seek(start)
                    left = end - start + 1
                    while left and not state['failed']:
                        chunk = r.read(min(1 << 18, left))
                        if not chunk:
                            raise OSError('closed early')
                        f.write(chunk)
                        left -= len(chunk)
                        with lock:
                            state['done'] += len(chunk)
            except Exception:
                state['failed'] = True

        threads = [threading.Thread(target=fetch, args=(i * size, total - 1 if i == PARTS - 1 else (i + 1) * size - 1), daemon=True) for i in range(PARTS)]
        for t in threads:
            t.start()
        try:
            while any(t.is_alive() for t in threads):
                time.sleep(0.1)
                self.progress(state['done'], total)
        except BaseException:
            state['failed'] = True
            raise
        return not state['failed'] and state['done'] == total

    def look_at_page(self, ydl):
        from yt_dlp.networking import Request
        try:
            with ydl.urlopen(Request(self.url)) as r:
                if not (r.headers.get('Content-Type') or '').startswith('text/html'):
                    return [self.plain(ydl, self.url)]
                page, base = r.read(3 << 20).decode('utf-8', 'replace'), r.url or self.url
        except (Stopped, Problem):
            raise
        except Exception:
            return None
        import html
        meta = {}
        for tag in re.findall(r'<meta\s[^>]*>', page, re.I):
            name = re.search(r'(?:property|name)\s*=\s*["\']([^"\']+)', tag, re.I)
            value = re.search(r'content\s*=\s*(?:"([^"]*)"|\'([^\']*)\')', tag, re.I)
            if name and value:
                meta.setdefault(name[1].lower(), html.unescape(value[1] or value[2] or ''))
        source = re.search(r'<(?:video|audio|source)\s[^>]*?src\s*=\s*["\']([^"\']+)', page, re.I)
        choices = [meta.get(k) for k in ('og:video:secure_url', 'og:video:url', 'og:video', 'twitter:player:stream', 'og:audio')] + [html.unescape(source[1]) if source else None, meta.get('og:image')]
        for found in choices:
            if not found or found.startswith(('data:', 'blob:')):
                continue
            try:
                return [self.plain(ydl, urllib.parse.urljoin(base, found), title=meta.get('og:title') or None)]
            except (Stopped, KeyboardInterrupt):
                raise
            except Exception:
                continue
        return None


def _thumbnail(info):
    for t in reversed(info.get('thumbnails') or []):
        u = t.get('url') or ''
        if u.startswith('http') and '.webp' not in u and '/vi_webp/' not in u:
            return u
    return info.get('thumbnail') or ''


def _file_name(disposition, url, content_type):
    name = ''
    if disposition:
        m = re.search(r"filename\*\s*=\s*[^']*''([^;]+)", disposition) or re.search(r'filename\s*=\s*"?([^";]+)', disposition)
        name = urllib.parse.unquote(m[1]).strip() if m else ''
    name = name or urllib.parse.unquote(urllib.parse.urlsplit(url).path.rsplit('/', 1)[-1]) or 'download'
    known = IMAGE | VIDEO | AUDIO | FILES
    if '.' not in name or name.rsplit('.', 1)[-1].lower() not in known:
        ext = {'image/jpeg': 'jpg', 'image/png': 'png', 'image/webp': 'webp', 'image/gif': 'gif', 'video/mp4': 'mp4', 'video/quicktime': 'mov', 'video/webm': 'webm',
               'audio/mpeg': 'mp3', 'audio/mp4': 'm4a', 'audio/wav': 'wav', 'audio/x-wav': 'wav', 'audio/ogg': 'ogg', 'application/pdf': 'pdf', 'application/zip': 'zip'}.get(content_type)
        name += '.' + ext if ext else ''
    return re.sub(r'[\\/:*?"<>|\x00-\x1f]', '_', name)[-150:]


def _is_ts(path):
    with open(path, 'rb') as f:
        head = f.read(377)
    return len(head) == 377 and head[0] == head[188] == head[376] == 0x47


def _apple_tag(path):
    """Apple only plays H.265 labelled 'hvc1'. Some sites label the same data 'hev1', so the label is corrected in place."""
    with open(path, 'r+b') as f:
        end, at = f.seek(0, 2), 0
        while at + 8 <= end:
            f.seek(at)
            head = f.read(16)
            size, name, header = int.from_bytes(head[:4], 'big'), head[4:8], 8
            if at == 0 and name != b'ftyp':
                return
            if size == 1:
                size, header = int.from_bytes(head[8:16], 'big'), 16
            elif size == 0:
                size = end - at
            if size < header:
                return
            if name == b'moov' and size < 64 << 20:
                f.seek(at)
                box = f.read(size)
                spot = box.find(b'hev1')
                while spot >= 0:
                    if b'hvcC' in box[spot:spot + 400]:
                        f.seek(at + spot)
                        f.write(b'hvc1')
                    spot = box.find(b'hev1', spot + 4)
                return
            at += size


# ---------- Keeping yt-dlp fresh ----------
def _update(a):
    """Sites change often. yt-dlp is plain Python, so a newer one can be fetched from PyPI and used at the next start."""
    current = yt_dlp.version.__version__
    with yt_dlp.YoutubeDL({'quiet': True, 'socket_timeout': 20, 'cachedir': False, 'js_runtimes': {}}) as ydl:
        def get(url):
            with ydl.urlopen(url) as r:
                return r.read()

        def wheel(project, version=None):
            data = json.loads(get(f'https://pypi.org/pypi/{project}/{version + "/" if version else ""}json'))
            f = next(u for u in data['urls'] if u['packagetype'] == 'bdist_wheel')
            return data['info'], f

        info, main = wheel('yt-dlp')
        version = info['version']
        if _numbers(version) <= _numbers(current):
            return {'version': current, 'updated': False}
        solver = next((m[1] for r in info.get('requires_dist') or [] if (m := re.match(r'yt-dlp-ejs\s*\(?==\s*([\d.]+)', r))), None)
        wheels = [main] + ([wheel('yt-dlp-ejs', solver)[1]] if solver else [])
        folder = 'engine-' + re.sub(r'[^\d.]', '', version)
        target = os.path.join(SETTINGS['support'], folder)
        shutil.rmtree(target, ignore_errors=True)
        os.makedirs(target)
        for w in wheels:
            if not w['url'].startswith('https://files.pythonhosted.org/'):
                raise Problem('The update came from an unexpected address, so it was not installed.')
            data = get(w['url'])
            if hashlib.sha256(data).hexdigest() != w['digests']['sha256']:
                raise Problem("The update didn't download correctly. Try again.")
            path = os.path.join(target, 'download.zip')
            with open(path, 'wb') as f:
                f.write(data)
            with zipfile.ZipFile(path) as z:
                z.extractall(target)
            os.remove(path)
        shutil.copytree(os.path.join(SETTINGS['bundled'], 'certifi'), os.path.join(target, 'certifi'), dirs_exist_ok=True)
    with open(os.path.join(SETTINGS['support'], 'engine.json'), 'w', encoding='utf-8') as f:
        json.dump({'version': version, 'folder': folder}, f)
    for old in os.listdir(SETTINGS['support']):
        if old.startswith('engine-') and old != folder and not any(os.path.join(SETTINGS['support'], old) == p for p in sys.path):
            shutil.rmtree(os.path.join(SETTINGS['support'], old), ignore_errors=True)
    return {'version': version, 'updated': True}


# ---------- What Swift calls ----------
def _answer(work, arg, url=''):
    a = json.loads(arg)
    try:
        return json.dumps({'ok': True, **work(a)})
    except Stopped:
        return json.dumps({'ok': False, 'stopped': True, 'error': 'Stopped.'})
    except Problem as e:
        return json.dumps({'ok': False, 'error': str(e)})
    except BaseException as e:
        # yt-dlp wraps an exception raised inside its hooks, so look underneath for Stop.
        inner = e
        while inner is not None:
            if isinstance(inner, Stopped):
                return json.dumps({'ok': False, 'stopped': True, 'error': 'Stopped.'})
            inner = inner.__cause__ or inner.__context__
        return json.dumps({'ok': False, 'error': _friendly(e, a.get('url', ''), bool(a.get('cookies'))), 'detail': traceback.format_exc()[-3000:]})


def setup(arg):
    return _answer(_setup, arg)


def download(arg):
    return _answer(lambda a: {'items': Job(a).run()}, arg)


def update(arg):
    return _answer(_update, arg)


def _solve(a):
    """Self-check: solves the puzzle of a known YouTube player. Used by the automatic test (../test.sh)."""
    from yt_dlp.extractor.youtube.jsc.provider import JsChallengeRequest, JsChallengeType, NChallengeInput
    with yt_dlp.YoutubeDL({'quiet': True, 'js_runtimes': {}, 'cachedir': SETTINGS['cache']}) as ydl:
        ie = ydl.get_info_extractor('Youtube')
        ie.initialize()
        ie._get_player = lambda video_id, url: ydl.urlopen(url).read().decode()
        began = time.monotonic()
        request = JsChallengeRequest(JsChallengeType.N, NChallengeInput(a['player'], a['challenges']))
        found = {}
        for _, response in ie._jsc_director.bulk_solve([request]):
            found.update(response.output.results)
        return {'results': found, 'seconds': round(time.monotonic() - began, 2)}


def solve(arg):
    return _answer(_solve, arg)
