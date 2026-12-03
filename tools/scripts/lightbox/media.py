"""What the page plays: a still image, frames with their durations (a folder of PNGs, a decoded GIF) or a video.

A GIF is decoded by ffmpeg into PNG frames and the durations of its frames, so the page shows any moment of it (the
timeline); a browser plays an <img> GIF on its own clock. A video stays a file played by a <video>; ffprobe gives its
duration and a poster frame for the strip of thumbnails.
"""
import json
import subprocess
from pathlib import Path

VIDEO_SUFFIXES = {".mp4", ".webm", ".mov", ".mkv", ".m4v"}
# Browsers play the frames of a GIF that ask for 10 ms or less at 100 ms; the frames here look the same.
MIN_GIF_DELAY = 0.02
SHORT_GIF_DELAY = 0.1


def run(*command):
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout


def gif_frames(path, folder):
    """Decode an animated GIF into folder/00001.png...; the durations of its frames in seconds. A still GIF gives None."""
    probe = run("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries", "frame=duration_time",
                "-of", "csv=p=0", str(path))
    durations = [float(line) if line.strip() not in ("", "N/A") else 0.0 for line in probe.split()]
    if len(durations) < 2:
        return None
    folder.mkdir(parents=True)
    run("ffmpeg", "-v", "error", "-i", str(path), "-fps_mode", "passthrough", "-pix_fmt", "rgba",
        str(folder / "%05d.png"))
    frames = sorted(folder.glob("*.png"))
    if len(frames) != len(durations):
        raise RuntimeError(f"{path}: ffprobe saw {len(durations)} frames, ffmpeg wrote {len(frames)}")
    return frames, [d if d > MIN_GIF_DELAY else SHORT_GIF_DELAY for d in durations]


def video_info(path, poster):
    """The duration of a video in seconds and its first frame written to poster (a PNG)."""
    info = json.loads(run("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                          "stream=width,height:format=duration", "-of", "json", str(path)))
    if not info.get("streams"):
        raise RuntimeError(f"{path}: no video stream")
    run("ffmpeg", "-v", "error", "-i", str(path), "-frames:v", "1", str(poster))
    return float(info["format"]["duration"])


def is_video(path):
    return Path(path).suffix.lower() in VIDEO_SUFFIXES
