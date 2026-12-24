"""Snapshots of the shown images, videos and sounds and the history of the viewer, kept in the cache folder of the terminal."""
import json
import os
import shutil
import time
from pathlib import Path

from media import audio_info, gif_frames, is_audio, is_video, prepare_video, video_info

MIME = {
    ".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".gif": "image/gif", ".webp": "image/webp",
    ".bmp": "image/bmp", ".svg": "image/svg+xml", ".tif": "image/tiff", ".tiff": "image/tiff",
    ".mp4": "video/mp4", ".m4v": "video/mp4", ".webm": "video/webm", ".mov": "video/quicktime",
    ".mkv": "video/x-matroska",
    ".mp3": "audio/mpeg", ".wav": "audio/wav", ".ogg": "audio/ogg", ".oga": "audio/ogg", ".opus": "audio/ogg",
    ".flac": "audio/flac", ".m4a": "audio/mp4", ".aac": "audio/aac",
    ".glb": "model/gltf-binary", ".html": "text/html", ".js": "text/javascript", ".css": "text/css",
}


class Store:
    """The snapshots: a later edit of a file does not change what the history shows."""

    def __init__(self, folder):
        self.folder = folder
        self.images = folder / "images"
        self.images.mkdir(parents=True, exist_ok=True)
        self.index_file = folder / "history.json"
        self.history = json.loads(self.index_file.read_text()) if self.index_file.exists() else []
        # The history of a window started before the timeline (a terminal outlives a restart of its window).
        for entry in self.history:
            if "src" in entry:
                entry["media"] = {"kind": "image", "src": entry.pop("src")}
        self.next_id = max((int(name.split(".")[0]) for name in os.listdir(self.images)), default=0) + 1

    def new_name(self, suffix):
        name = f"{self.next_id}{suffix}"
        self.next_id += 1
        return name

    def snapshot(self, path):
        source = Path(path)
        name = self.new_name(source.suffix.lower())
        shutil.copyfile(source, self.images / name)
        return f"cv://img/{name}"

    def media(self, item, delay):
        """What the page plays for a file or a folder of frames (media.py); delay: seconds per frame of a folder."""
        if "model" in item:
            name = self.new_name(".glb")
            item["model"].rename(self.images / name)
            return {"kind": "model", "src": f"cv://ui/models/{name}"}
        source = Path(item["path"])
        if source.is_dir():
            frames = [self.snapshot(p) for p in sorted(p for p in source.iterdir() if p.suffix.lower() == ".png")]
            return {"kind": "frames", "frames": frames, "durations": [delay] * len(frames)}
        if is_video(source):
            poster = self.new_name(".png")
            duration, has_audio = video_info(source, self.images / poster)
            name = self.new_name(".mp4")
            prepare_video(source, self.images / name, has_audio)
            return {"kind": "video", "src": f"cv://img/{name}", "duration": duration,
                    "poster": f"cv://img/{poster}", "hasAudio": has_audio}
        if is_audio(source):
            picture = self.new_name(".png")
            duration = audio_info(source, self.images / picture)
            return {"kind": "audio", "src": self.snapshot(source), "duration": duration,
                    "picture": f"cv://img/{picture}"}
        if source.suffix.lower() == ".gif":
            shutil.rmtree(self.folder / "decode", ignore_errors=True)
            decoded = gif_frames(source, self.folder / "decode")
            if decoded:
                frames = []
                for frame in decoded[0]:
                    name = self.new_name(".png")
                    frame.rename(self.images / name)
                    frames.append(f"cv://img/{name}")
                (self.folder / "decode").rmdir()
                return {"kind": "frames", "frames": frames, "durations": decoded[1]}
        return {"kind": "image", "src": self.snapshot(source)}

    def add_shown(self, items):
        added = []
        for item in items:
            entry = {"media": self.media(item, 0), "path": item["path"], "from": item["from"],
                     "time": time.strftime("%H:%M:%S")}
            self.history.append(entry)
            added.append(entry)
        self.index_file.write_text(json.dumps(self.history, ensure_ascii=False))
        return added

    def read(self, name):
        path = self.images / name
        if path.parent != self.images:
            raise PermissionError(name)
        return path.read_bytes(), MIME[path.suffix.lower()]
