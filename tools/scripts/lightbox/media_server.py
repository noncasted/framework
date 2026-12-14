"""Serve cached video and audio over loopback with byte ranges.

WebKit's GStreamer backend can stall or misread WebM when seeking inside a blob URL.
"""
import os
import re
import secrets
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from media import AUDIO_SUFFIXES, VIDEO_SUFFIXES
from store import MIME


class MediaServer(ThreadingHTTPServer):
    def __init__(self, images):
        self.images = images
        self.token = secrets.token_urlsafe(24)
        super().__init__(("127.0.0.1", 0), MediaRequest)

    @property
    def base_url(self):
        return f"http://127.0.0.1:{self.server_port}/{self.token}/"


class MediaRequest(BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_media(include_body=True)

    def do_HEAD(self):
        self.send_media(include_body=False)

    def log_message(self, _message, *_args):
        # Media players routinely cancel requests during a seek.
        pass

    def send_media(self, include_body):
        directory, _, name = self.path.rpartition("/")
        if directory != f"/{self.server.token}" or not re.fullmatch(r"[0-9]+\.[a-z0-9]+", name):
            self.send_error(404)
            return
        path = self.server.images / name
        if path.suffix not in VIDEO_SUFFIXES | AUDIO_SUFFIXES:
            self.send_error(404)
            return
        try:
            file = path.open("rb")
        except FileNotFoundError:
            self.send_error(404)
            return
        try:
            with file:
                self.send_file(file, MIME[path.suffix], include_body)
        except (BrokenPipeError, ConnectionResetError):
            return  # The player moved to another byte range or closed the file.

    def send_file(self, file, mime, include_body):
        length = os.fstat(file.fileno()).st_size
        header = self.headers.get("Range")
        start, end = 0, length - 1
        if header is not None:
            match = re.fullmatch(r"bytes=([0-9]{0,20})-([0-9]{0,20})", header)
            if match:
                first, last = match.groups()
                if first:
                    start = int(first)
                    end = min(end, int(last)) if last else end
                elif last:
                    start = max(0, length - int(last))
            if not match or not any(match.groups()) or start > end:
                self.send_response(416)
                self.send_header("Content-Range", f"bytes */{length}")
                self.end_headers()
                return

        self.send_response(206 if header is not None else 200)
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(end - start + 1))
        if header is not None:
            self.send_header("Content-Range", f"bytes {start}-{end}/{length}")
        self.end_headers()
        if include_body:
            file.seek(start)
            remaining = end - start + 1
            while remaining > 0 and (chunk := file.read(min(remaining, 256 * 1024))):
                self.wfile.write(chunk)
                remaining -= len(chunk)
