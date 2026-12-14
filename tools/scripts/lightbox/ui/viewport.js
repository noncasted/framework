"use strict";

// A zoomable, pannable image or video inside a box. The view {k, cx, cy}: k is the zoom over "fit to the box", (cx, cy)
// the point of the image (0..1) at the centre of the box. Several viewports may share one view object (synced zoom).
// The media (store.py): {kind: "image", src} | {kind: "frames", frames, durations} | {kind: "video", src, duration, hasAudio}
// | {kind: "audio", src, duration, picture}; a Timeline (timeline.js) moves the frames and videos by seek(t). A sound
// shows its picture with a line at the moment played and plays in the hidden <video> by its own player (sound.js, the
// bar element given to the constructor), not by the timeline.
class Viewport {
  constructor(element, handlers, soundElement, videoAudioButton) {
    this.element = element;
    this.img = element.querySelector("img");
    this.video = element.querySelector("video");
    this.badge = element.querySelector(".zoom");
    this.playhead = element.querySelector(".playhead");
    this.box = null;     // where the picture is drawn in the element: {left, top, w, h}
    this.sound = new SoundBar(soundElement, this);
    this.videoAudioButton = videoAudioButton;
    this.videoAudioButton.addEventListener("click", () => {
      if (this.video.muted) this.enableVideoAudio();
      else PlaybackAudio.clear(this.video);
      this.videoAudioButton.blur();
    });
    this.video.addEventListener("volumechange", () => this.renderVideoAudio());
    this.video.addEventListener("playing", () => {
      if (!this.video.muted) PlaybackAudio.applyVolume(this.video);
    });
    this.handlers = handlers;
    this.view = initialView();
    this.size = null;
    this.media = null;
    this.ends = [];      // frames: the time each frame ends at, seconds
    this.frame = -1;
    this.preloaded = [];
    this.img.addEventListener("load", () => { if (!this.model) this.sized(this.img.naturalWidth, this.img.naturalHeight); });
    this.video.addEventListener("loadedmetadata", () => {
      if (this.media?.kind === "video") this.sized(this.video.videoWidth, this.video.videoHeight);
      this.handlers.onDuration?.();
    });
    element.addEventListener("wheel", (e) => this.onWheel(e), { passive: false });
    element.addEventListener("pointerdown", (e) => this.onPointerDown(e));
    // No autoscroll or paste of the middle button.
    element.addEventListener("mousedown", (e) => { if (e.button === 1) e.preventDefault(); });
    element.addEventListener("auxclick", (e) => e.preventDefault());
    element.addEventListener("dblclick", (e) => { e.preventDefault(); this.handlers.onDoubleClick?.(e); });
    new ResizeObserver(() => this.layout()).observe(element);
  }

  sized(w, h) {
    if (!this.size) {
      this.size = { w: w || 512, h: h || 512 };
      this.handlers.onSize?.(this.size);
    }
    this.layout();
  }

  show(media) {
    this.stop();
    this.size = null;
    this.media = media;
    const video = media.kind === "video", audio = media.kind === "audio";
    this.img.hidden = video || media.kind === "model";
    this.video.hidden = !video;
    this.renderVideoAudio();
    this.playhead.hidden = !audio;
    if (media.kind === "model") {
      this.size = { w: 1, h: 1 };  // Normalized model diameter for zoom and pan.
      this.model = new ModelView(this, media.src);
      return;
    }
    if (audio) {
      this.img.src = media.picture;
      this.sound.show(media.duration);
    }
    if (video || audio) {
      this.video.src = playbackUrl(media.src);
    } else if (media.kind === "frames") {
      let end = 0;
      this.ends = media.durations.map((d) => (end += d));
      this.preloaded = media.frames.map((src) => { const image = new Image(); image.src = src; return image; });
      this.frame = 0;
      this.img.src = media.frames[0];
    } else {
      this.img.src = media.src;
    }
  }

  stop() {
    this.model?.stop();
    this.model = null;
    this.sound.hide();
    if (this.media?.kind === "video" || this.media?.kind === "audio") {
      PlaybackAudio.clear(this.video);
      this.video.pause();
      this.video.removeAttribute("src");
      this.video.load();
    }
    this.media = null;
    this.renderVideoAudio();
    this.preloaded = [];
  }

  // Cached videos from before audio support have no hasAudio field.
  get hasVideoAudio() { return this.media?.kind === "video" && this.media.hasAudio !== false; }

  enableVideoAudio() {
    if (this.hasVideoAudio) PlaybackAudio.select(this.video);
  }

  renderVideoAudio() {
    const button = this.videoAudioButton;
    button.hidden = !this.hasVideoAudio;
    const audible = !this.video.muted;
    button.textContent = audible ? "🔊" : "🔇";
    button.title = "Звук видео";
    button.setAttribute("aria-label", button.title);
    button.setAttribute("aria-pressed", String(audible));
  }

  // Seconds of the media on the timeline; 0 for a still image and for a sound (it has a player of its own).
  duration() {
    if (this.media?.kind === "frames") return this.ends[this.ends.length - 1];
    if (this.media?.kind === "video") return Number.isFinite(this.video.duration) ? this.video.duration : this.media.duration;
    return 0;
  }

  // The moment after t (seconds) the picture changes by itself: the end of the frame shown; never for a video or an image.
  nextChange(t) {
    if (this.media?.kind !== "frames") return Infinity;
    const end = this.ends.find((e) => e > t);
    return end ?? Infinity;
  }

  // Show the moment t (seconds) of the timeline; past the end of the media, its last frame.
  seek(t, playing) {
    if (this.media?.kind === "frames") {
      let index = this.ends.findIndex((end) => end > t);
      if (index < 0) index = this.ends.length - 1;
      if (index !== this.frame) { this.frame = index; this.img.src = this.media.frames[index]; }
    } else if (this.media?.kind === "video") {
      this.seekVideo(t, playing);
    }
  }

  // The line of a sound at the moment t (seconds).
  placePlayhead(t) {
    if (!this.box || this.media?.kind !== "audio") return;
    const end = this.media.duration;
    const x = this.box.left + this.box.w * (end > 0 ? clamp(t / end, 0, 1) : 0);
    this.playhead.style.transform = `translate(${x}px, ${this.box.top}px)`;
    this.playhead.style.height = `${this.box.h}px`;
  }

  // A playing timeline lets the video play by itself and corrects it only when it drifts away; a paused one seeks.
  seekVideo(t, playing) {
    const v = this.video, end = this.duration();
    if (t >= end - 0.02) {
      if (!v.paused) v.pause();
      if (!v.ended && !v.seeking && end - v.currentTime > 0.05) v.currentTime = Math.max(0, end - 0.001);
      return;
    }
    if (!playing) {
      if (!v.paused) v.pause();
      if (Math.abs(v.currentTime - t) > 0.001) v.currentTime = t;
      return;
    }
    if (!v.seeking && Math.abs(v.currentTime - t) > 0.25) v.currentTime = t;
    if (v.paused) {
      // A pause of the timeline before the start of the playback interrupts it; nothing else is expected to fail.
      v.play().catch((error) => { if (error.name !== "AbortError") throw error; });
    }
  }

  fit() { return this.size ? Math.min(this.element.clientWidth / this.size.w, this.element.clientHeight / this.size.h) : 1; }
  scale() { return this.fit() * this.view.k; }

  layout() {
    if (this.model) return this.model.layout();
    if (!this.size) return;
    const s = this.scale();
    const w = this.size.w * s, h = this.size.h * s;
    const left = this.element.clientWidth / 2 - this.view.cx * w;
    const top = this.element.clientHeight / 2 - this.view.cy * h;
    const shown = this.media?.kind === "video" ? this.video : this.img;
    shown.style.width = `${w}px`;
    shown.style.height = `${h}px`;
    shown.style.transform = `translate(${left}px, ${top}px)`;
    this.box = { left, top, w, h };
    this.placePlayhead(this.sound.time);
    const devicePercent = s * devicePixelRatio * 100;
    shown.classList.toggle("pixelated", devicePercent >= 199.5);
    if (this.badge) this.badge.textContent = `${this.size.w}×${this.size.h}  ${formatPercent(devicePercent)}`;
  }

  // Zoom by factor keeping the image point under (x, y) of the box in place.
  zoomAt(factor, x, y) {
    if (!this.size) return;
    const s = this.scale();
    const k = clamp(this.view.k * factor, 0.05, 400);
    const s2 = this.fit() * k;
    const w = this.size.w, h = this.size.h;
    const left = this.element.clientWidth / 2 - this.view.cx * w * s;
    const top = this.element.clientHeight / 2 - this.view.cy * h * s;
    const ix = (x - left) / s, iy = (y - top) / s;
    const left2 = x - ix * s2, top2 = y - iy * s2;
    this.view.k = k;
    this.view.cx = (this.element.clientWidth / 2 - left2) / (w * s2);
    this.view.cy = (this.element.clientHeight / 2 - top2) / (h * s2);
    this.handlers.onChange?.();
  }

  zoomCenter(factor) { this.zoomAt(factor, this.element.clientWidth / 2, this.element.clientHeight / 2); }

  reset() { Object.assign(this.view, initialView()); this.handlers.onChange?.(); }

  pixel() {
    if (this.model) return;
    if (!this.size) return;
    this.view.k = 1 / (this.fit() * devicePixelRatio);
    this.handlers.onChange?.();
  }

  onWheel(e) {
    e.preventDefault();
    const delta = e.deltaY * (e.deltaMode === 1 ? 16 : 1);
    const rect = this.element.getBoundingClientRect();
    this.zoomAt(Math.exp(-delta * 0.0015), e.clientX - rect.left, e.clientY - rect.top);
  }

  // Left button: drag orbits a model or pans, a click without a move is a click. Middle button (the wheel pressed): drag pans only.
  onPointerDown(e) {
    if (e.button !== 0 && e.button !== 1) return;
    const middle = e.button === 1;
    e.preventDefault();
    const startX = e.clientX, startY = e.clientY;
    let lastX = startX, lastY = startY, moved = false;
    this.element.setPointerCapture(e.pointerId);
    const move = (m) => {
      if (!moved && Math.hypot(m.clientX - startX, m.clientY - startY) < 4) return;
      moved = true;
      this.element.classList.add("dragging");
      if (this.model && !middle) {
        this.view.yaw -= (m.clientX - lastX) * 0.01;
        this.view.pitch = clamp(this.view.pitch + (m.clientY - lastY) * 0.01, -1.57, 1.57);
        this.handlers.onChange?.();
      } else if (this.size) {
        const s = this.scale();
        this.view.cx -= (m.clientX - lastX) / (this.size.w * s);
        this.view.cy -= (m.clientY - lastY) / (this.size.h * s);
        this.handlers.onChange?.();
      }
      lastX = m.clientX;
      lastY = m.clientY;
    };
    const up = (u) => {
      this.element.removeEventListener("pointermove", move);
      this.element.removeEventListener("pointerup", up);
      this.element.classList.remove("dragging");
      if (!moved && !middle) this.handlers.onClick?.(u);
    };
    this.element.addEventListener("pointermove", move);
    this.element.addEventListener("pointerup", up);
  }
}

function clamp(v, lo, hi) { return Math.min(hi, Math.max(lo, v)); }
function formatPercent(p) { return p >= 10 ? `${Math.round(p)}%` : `${p.toFixed(1)}%`; }
function post(message) { window.webkit.messageHandlers.cv.postMessage(message); }
const $ = (id) => document.getElementById(id);
function viewportElement() {
  const element = document.createElement("div");
  element.className = "viewport";
  element.innerHTML = '<img alt=""><video muted playsinline preload="auto" hidden></video><div class="playhead" hidden></div><span class="zoom"></span>';
  return element;
}

function videoAudioButton() {
  const button = document.createElement("button");
  button.className = "video-audio";
  button.hidden = true;
  return button;
}

// "12 кадров, 1.2 с" for a tile, "" for a still image.
function mediaSummary(media) {
  if (media.kind === "model") return "3D";
  if (media.kind === "frames") return `${media.frames.length} кадров, ${formatSeconds(media.durations.reduce((a, b) => a + b, 0))} с`;
  if (media.kind === "video") return `видео, ${formatSeconds(media.duration)} с`;
  if (media.kind === "audio") return `звук, ${formatSeconds(media.duration)} с, по кругу`;
  return "";
}

function formatSeconds(t) { return t.toFixed(2); }
