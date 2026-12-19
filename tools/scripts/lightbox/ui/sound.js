"use strict";

// Route sound to one player in the window, whether it is a video or a standalone recording.
class PlaybackAudio {
  static video = null;
  static onReplaced = null;
  static volume = 0.7;

  static select(video, onReplaced = null) {
    if (PlaybackAudio.video === video) return;
    const previous = PlaybackAudio.onReplaced;
    PlaybackAudio.clear(PlaybackAudio.video);
    previous?.();
    PlaybackAudio.video = video;
    PlaybackAudio.onReplaced = onReplaced;
    video.muted = false;
    PlaybackAudio.applyVolume(video);
  }

  static clear(video) {
    if (!video || PlaybackAudio.video !== video) return;
    video.muted = true;
    PlaybackAudio.video = null;
    PlaybackAudio.onReplaced = null;
  }

  static bindVolume(slider) {
    slider.value = PlaybackAudio.volume;
    slider.addEventListener("input", () => {
      PlaybackAudio.volume = Number(slider.value);
      for (const other of document.querySelectorAll("input.volume")) other.value = slider.value;
      if (PlaybackAudio.video) PlaybackAudio.applyVolume(PlaybackAudio.video);
    });
    slider.addEventListener("pointerup", () => slider.blur());
    slider.addEventListener("change", () => slider.blur());
  }

  // WebKit's GStreamer backend can lose volume changes while paused and only forwards a change to PipeWire.
  static applyVolume(video) {
    const volume = PlaybackAudio.volume;
    video.volume = volume > 0.5 ? volume - 0.01 : volume + 0.01;
    video.volume = volume;
  }
}

// The player of a sound under its picture: play / pause, a position slider, the clock and the volume. Every sound has
// its own player and its own position; one sound plays at a time (starting one pauses the one that played), and the
// volume is shared by all of them. The sound repeats until paused: by the player, not by the loop attribute (a looping
// element of the GStreamer player of WebKit jumps to the start about 2 s into its first playback).
class SoundBar {
  static active = null;

  constructor(element, viewport) {
    this.element = element;
    this.viewport = viewport;
    this.video = viewport.video;
    this.button = element.querySelector(".play");
    this.seek = element.querySelector(".seek");
    this.clock = element.querySelector(".clock");
    this.wanted = null;   // {time, play} asked before the file was loaded
    this.timer = 0;
    this.renderedPlaying = null;
    this.button.addEventListener("click", () => { this.toggle(); this.button.blur(); });
    this.seek.addEventListener("input", () => this.moveTo(Number(this.seek.value)));
    PlaybackAudio.bindVolume(element.querySelector(".volume"));
    // The arrows and the space of the keyboard stay the keys of the window, not of the sliders.
    this.seek.addEventListener("pointerup", () => this.seek.blur());
    this.seek.addEventListener("change", () => this.seek.blur());
    this.video.addEventListener("loadedmetadata", () => this.loaded());
    for (const event of ["play", "pause", "seeked"]) this.video.addEventListener(event, () => this.render());
    this.video.addEventListener("ended", () => {
      if (this.viewport.media?.kind !== "audio") return;
      this.video.currentTime = 0;
      this.play();
    });
  }

  // A new sound in the viewport: from the start, paused.
  show(duration) {
    this.element.hidden = false;
    this.seek.max = duration;
    this.wanted = null;
    this.render();
  }

  hide() {
    this.pause();
    if (SoundBar.active === this) SoundBar.active = null;
    this.element.hidden = true;
  }

  get playing() { return !this.video.paused; }
  get ready() { return this.video.readyState >= 1; }
  get time() { return this.wanted ? this.wanted.time : this.video.currentTime; }

  // Go on from the moment t, playing or paused (the large view takes over from its tile and back).
  start(time, play) {
    if (!this.ready) {
      this.wanted = { time, play };
      if (play) this.play();
      else this.render();
      return;
    }
    this.video.currentTime = time;
    if (play) this.play();
    else this.render();
  }

  loaded() {
    if (!this.wanted) return;
    const { time, play } = this.wanted;
    this.wanted = null;
    this.start(time, play);
  }

  toggle() { if (this.playing || this.wanted?.play) this.pause(); else this.play(); }

  play() {
    SoundBar.active = this;
    PlaybackAudio.select(this.video, () => this.pause());
    if (!this.ready) { this.wanted = { time: this.time, play: true }; this.render(); return; }
    // A pause right after the start interrupts it; nothing else is expected to fail.
    this.video.play().catch((error) => { if (error.name !== "AbortError") throw error; });
    clearInterval(this.timer);
    // The window paints on the CPU: the line and the slider move ten times a second, not every frame.
    this.timer = setInterval(() => this.render(), 100);
  }

  pause() {
    if (this.wanted) this.wanted.play = false;
    clearInterval(this.timer);
    if (this.viewport.media?.kind === "audio") {
      this.video.pause();
      PlaybackAudio.clear(this.video);
    }
    this.render();
  }

  moveTo(time) {
    if (this.ready) this.video.currentTime = time;
    else this.wanted = { time, play: Boolean(this.wanted?.play) };
    this.render();
  }

  render() {
    const time = this.time, playing = this.playing || Boolean(this.wanted?.play);
    if (playing !== this.renderedPlaying) {
      this.renderedPlaying = playing;
      this.button.title = playing ? "Пауза" : "Слушать";
      this.button.setAttribute("aria-label", this.button.title);
      this.button.setAttribute("aria-pressed", String(playing));
      this.element.classList.toggle("playing", playing);
    }
    this.seek.value = time;
    this.clock.textContent = `${formatSeconds(time)} / ${formatSeconds(Number(this.seek.max))} с`;
    this.viewport.placePlayhead(time);
  }
}

function soundBarElement() {
  const element = document.createElement("div");
  element.className = "soundbar";
  element.hidden = true;
  element.innerHTML = '<button class="play"></button><input class="seek" type="range" min="0" step="any" value="0">'
    + '<span class="clock"></span><span class="speaker">🔉</span>'
    + '<input class="volume" type="range" min="0" max="1" step="0.01" title="Громкость (общая)">';
  return element;
}
