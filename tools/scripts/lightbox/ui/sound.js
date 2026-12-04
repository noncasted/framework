"use strict";

// The player of a sound under its picture: play / pause, a position slider, the clock and the volume. Every sound has
// its own player and its own position; one sound plays at a time (starting one pauses the one that played), and the
// volume is shared by all of them. The sound repeats until paused: by the player, not by the loop attribute (a looping
// element of the GStreamer player of WebKit jumps to the start about 2 s into its first playback).
class SoundBar {
  static active = null;
  static volume = 0.7;

  constructor(element, viewport) {
    this.element = element;
    this.viewport = viewport;
    this.video = viewport.video;
    this.button = element.querySelector(".play");
    this.seek = element.querySelector(".seek");
    this.clock = element.querySelector(".clock");
    this.volume = element.querySelector(".volume");
    this.wanted = null;   // {time, play} asked before the file was loaded
    this.timer = 0;
    this.button.addEventListener("click", () => { this.toggle(); this.button.blur(); });
    this.seek.addEventListener("input", () => this.moveTo(Number(this.seek.value)));
    this.volume.addEventListener("input", () => SoundBar.setVolume(Number(this.volume.value)));
    // The arrows and the space of the keyboard stay the keys of the window, not of the sliders.
    for (const slider of [this.seek, this.volume]) {
      slider.addEventListener("pointerup", () => slider.blur());
      slider.addEventListener("change", () => slider.blur());
    }
    this.video.addEventListener("loadedmetadata", () => this.loaded());
    for (const event of ["play", "pause", "seeked"]) this.video.addEventListener(event, () => this.render());
    this.video.addEventListener("playing", () => this.applyVolume());
    this.video.addEventListener("ended", () => { this.video.currentTime = 0; this.play(); });
  }

  static setVolume(volume) {
    SoundBar.volume = volume;
    for (const slider of document.querySelectorAll(".soundbar .volume")) slider.value = volume;
    SoundBar.active?.applyVolume();
  }

  // The GStreamer player of WebKit does not always pass the volume of the element to its audio stream (a volume set while
  // the stream is paused is lost, and the stream may start at the volume PipeWire remembers for the application), and it
  // passes only a change: the volume is set again, through another value, whenever the sound starts or the slider moves.
  applyVolume() {
    this.video.volume = SoundBar.volume > 0.5 ? SoundBar.volume - 0.01 : SoundBar.volume + 0.01;
    this.video.volume = SoundBar.volume;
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
    this.element.hidden = true;
  }

  get playing() { return !this.video.paused; }
  get ready() { return Boolean(this.viewport.objectUrl) && this.video.readyState >= 1; }
  get time() { return this.wanted ? this.wanted.time : this.video.currentTime; }

  // Go on from the moment t, playing or paused (the large view takes over from its tile and back).
  start(time, play) {
    if (!this.ready) { this.wanted = { time, play }; this.render(); return; }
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
    if (!this.ready) { this.wanted = { time: this.time, play: true }; this.render(); return; }
    if (SoundBar.active && SoundBar.active !== this) SoundBar.active.pause();
    SoundBar.active = this;
    // A pause right after the start interrupts it; nothing else is expected to fail.
    this.video.play().catch((error) => { if (error.name !== "AbortError") throw error; });
    clearInterval(this.timer);
    // The window paints on the CPU: the line and the slider move ten times a second, not every frame.
    this.timer = setInterval(() => this.render(), 100);
  }

  pause() {
    if (this.wanted) this.wanted.play = false;
    clearInterval(this.timer);
    if (this.playing) this.video.pause();
    this.render();
  }

  moveTo(time) {
    if (this.ready) this.video.currentTime = time;
    else this.wanted = { time, play: Boolean(this.wanted?.play) };
    this.render();
  }

  render() {
    const time = this.time, playing = this.playing || Boolean(this.wanted?.play);
    this.button.textContent = playing ? "⏸" : "▶";
    this.button.title = playing ? "Пауза" : "Слушать";
    this.seek.value = time;
    this.clock.textContent = `${formatSeconds(time)} / ${formatSeconds(Number(this.seek.max))} с`;
    this.volume.value = SoundBar.volume;
    this.element.classList.toggle("playing", playing);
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
