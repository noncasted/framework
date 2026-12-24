"use strict";

// One clock for the frames and videos of several viewports: the slider spans the longest of them, a shorter one stays on
// its last frame until the clock reaches the end and all of them start over together. A timeline may have several bars
// (the grid of a pick and its large view); the bars of a timeline without moving media are hidden.
class Timeline {
  constructor(bars) {
    this.bars = bars.map((element) => this.bindBar(element));
    this.targets = [];
    this.length = 0;
    this.time = 0;
    this.playing = false;
    this.renderedPlaying = null;
    this.last = 0;
    this.timer = 0;
  }

  bindBar(element) {
    const bar = {
      element,
      play: element.querySelector(".play"),
      slider: element.querySelector(".seek"),
      clock: element.querySelector(".clock"),
      volume: element.querySelector(".volume"),
    };
    PlaybackAudio.bindVolume(bar.volume);
    bar.play.addEventListener("click", () => { this.toggle(); bar.play.blur(); });
    // Moving the slider pauses the clock: the moment stays on screen to be compared.
    bar.slider.addEventListener("input", () => {
      const t = Number(bar.slider.value);
      this.pause();
      this.seek(t);
    });
    // The arrows of the keyboard stay the arrows of the window (the neighbours), not of the slider.
    bar.slider.addEventListener("pointerup", () => bar.slider.blur());
    bar.slider.addEventListener("change", () => bar.slider.blur());
    return bar;
  }

  // Play these viewports from the start.
  start(viewports) {
    this.time = 0;
    this.attach(viewports);
    if (this.length > 0) this.play();
    else this.pause();
  }

  // Follow these viewports from the current moment (a viewport shown or closed in the middle of the playback).
  attach(viewports) {
    this.targets = viewports;
    this.measure();
    this.apply();
    if (this.playing) { clearTimeout(this.timer); this.schedule(); }
  }

  // The length of a video is known only when its metadata is loaded: the viewports call it again then.
  measure() {
    this.length = Math.max(0, ...this.targets.map((v) => v.duration()));
    this.time = Math.min(this.time, this.length);
    if (this.length === 0) this.pause();
    for (const bar of this.bars) {
      bar.element.hidden = this.length === 0;
      bar.slider.max = this.length;
      bar.volume.hidden = !this.targets.some((v) => v.hasVideoAudio);
    }
    this.render();
  }

  play() {
    if (this.playing || this.length === 0) return;
    if (this.time >= this.length) this.time = 0;
    this.playing = true;
    this.last = performance.now();
    this.apply();
    this.schedule();
  }

  pause() {
    if (!this.playing) return;
    this.playing = false;
    clearTimeout(this.timer);
    this.apply();
  }

  toggle() { if (this.playing) this.pause(); else this.play(); }

  get moving() { return this.length > 0; }

  seek(t) {
    this.time = clamp(t, 0, this.length);
    this.apply();
  }

  tick() {
    const now = performance.now();
    this.time += (now - this.last) / 1000;
    this.last = now;
    if (this.time >= this.length) this.time %= this.length;
    this.apply();
    this.schedule();
  }

  // The window paints on the CPU and every repaint of it costs the same, whatever changed: the clock wakes up only when
  // a frame changes (videos play by themselves) and at least four times a second for the bars and the drift of videos,
  // and changes the frames and the bars in one task, one repaint.
  schedule() {
    const next = Math.min(this.length, this.time + 0.25, ...this.targets.map((v) => v.nextChange(this.time)));
    this.timer = setTimeout(() => this.tick(), Math.max(4, (next - this.time) * 1000));
  }

  apply() {
    for (const viewport of this.targets) viewport.seek(this.time, this.playing);
    this.render();
  }

  render() {
    const stateChanged = this.playing !== this.renderedPlaying;
    if (stateChanged) this.renderedPlaying = this.playing;
    for (const bar of this.bars) {
      if (stateChanged) {
        bar.play.title = this.playing ? "Пауза" : "Играть";
        bar.play.setAttribute("aria-label", bar.play.title);
        bar.play.setAttribute("aria-pressed", String(this.playing));
      }
      bar.slider.value = this.time;
      bar.clock.textContent = `${formatSeconds(this.time)} / ${formatSeconds(this.length)} с`;
    }
  }
}
