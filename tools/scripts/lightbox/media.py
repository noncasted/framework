"""What the page plays: a still image, frames with their durations (a folder of PNGs, a decoded GIF), a video or a sound.

A GIF is decoded by ffmpeg into PNG frames and the durations of its frames, so the page shows any moment of it (the
timeline); a browser plays an <img> GIF on its own clock. A video stays a file played by a <video>; ffprobe gives its
duration, audio stream information and a poster frame for the strip of thumbnails. A sound is shown as its picture (a waveform
over a spectrogram, drawn by ffmpeg) and played by a <video> of its own player.
"""
import json
import shutil
import subprocess
from pathlib import Path

VIDEO_SUFFIXES = {".mp4", ".webm", ".mov", ".mkv", ".m4v"}
AUDIO_SUFFIXES = {".mp3", ".wav", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".aac"}
SOUND_PICTURE = (
    "[0:a]aformat=channel_layouts=mono,showwavespic=s=1200x120:colors=0xf0a030:draw=full,format=rgb24[wave];"
    "[0:a]showspectrumpic=s=1200x380:legend=0:scale=log:fscale=log:color=magma:stop=16000:drange=75,format=rgb24[spectrum];"
    "[wave][spectrum]vstack")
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


def streams(path):
    """The kinds of the streams of a file ("video", "audio") and its duration in seconds."""
    info = json.loads(run("ffprobe", "-v", "error", "-show_entries", "stream=codec_type:format=duration",
                          "-of", "json", str(path)))
    return {s["codec_type"] for s in info.get("streams", [])}, float(info["format"]["duration"])


def video_info(path, poster):
    """The duration of a video and whether it has sound; its first frame is written to poster (a PNG)."""
    kinds, duration = streams(path)
    if "video" not in kinds:
        raise RuntimeError(f"{path}: no video stream")
    run("ffmpeg", "-v", "error", "-i", str(path), "-frames:v", "1", str(poster))
    return duration, "audio" in kinds


def is_all_intra(path):
    """True when the probed frames are all keyframes (no P/B frames that corrupt on WebKitGTK/GStreamer seeks)."""
    probe = run("ffprobe", "-v", "error", "-select_streams", "v:0",
                "-show_entries", "frame=key_frame", "-read_intervals", "%+#12",
                "-of", "csv=p=0", str(path))
    flags = [line.strip() for line in probe.splitlines() if line.strip()]
    return bool(flags) and all(flag == "1" for flag in flags)


def prepare_video(source, target, has_audio):
    """Write a seek-safe MP4 snapshot: copy if already all-intra MP4, else transcode to all-intra baseline H.264.

    WebKitGTK's GStreamer player can render grey P-frame macroblocks when seeking or looping inter-frame videos on the
    shared timeline. Making every frame a keyframe (-g 1) eliminates seek and loop corruption.
    """
    source = Path(source)
    if source.suffix.lower() in {".mp4", ".m4v"} and is_all_intra(source):
        shutil.copyfile(source, target)
        return
    command = [
        "ffmpeg", "-y", "-v", "error", "-i", str(source),
        "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
        "-c:v", "libx264", "-profile:v", "baseline", "-level", "4.0", "-pix_fmt", "yuv420p",
        "-g", "1", "-keyint_min", "1", "-bf", "0", "-preset", "ultrafast", "-crf", "18",
        "-movflags", "+faststart",
    ]
    command.extend(["-c:a", "aac", "-b:a", "128k"] if has_audio else ["-an"])
    command.append(str(target))
    run(*command)


def audio_info(path, picture):
    """The duration of a sound in seconds; its picture (a waveform over a spectrogram) is written to picture (a PNG)."""
    kinds, duration = streams(path)
    if "audio" not in kinds:
        raise RuntimeError(f"{path}: no audio stream")
    run("ffmpeg", "-v", "error", "-i", str(path), "-filter_complex", SOUND_PICTURE, "-frames:v", "1",
        "-pix_fmt", "rgb24", str(picture))
    return duration


def is_video(path):
    return Path(path).suffix.lower() in VIDEO_SUFFIXES


def is_audio(path):
    return Path(path).suffix.lower() in AUDIO_SUFFIXES
