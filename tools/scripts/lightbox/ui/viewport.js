"use strict";

// A zoomable, pannable image or video inside a box. The view {k, cx, cy}: k is the zoom over "fit to the box", (cx, cy)
// the point of the image (0..1) at the centre of the box. Several viewports may share one view object (synced zoom).
// The media (store.py): {kind: "image", src} | {kind: "frames", frames, durations} | {kind: "video", src, duration};
// a Timeline (timeline.js) moves the frames and videos by seek(t).
class Viewport {
  constructor(element, handlers = {}) {
    this.element = element;
    this.img = element.querySelector("img");
    this.video = element.querySelector("video");
    this.badge = element.querySelector(".zoom");
    this.handlers = handlers;
    this.view = { k: 1, cx: 0.5, cy: 0.5 };
    this.size = null;
    this.media = null;
    this.objectUrl = null;
    this.ends = [];      // frames: the time each frame ends at, seconds
    this.frame = -1;
    this.preloaded = [];
    this.img.addEventListener("load", () => this.sized(this.img.naturalWidth, this.img.naturalHeight));
    this.video.addEventListener("loadedmetadata", () => {
      this.sized(this.video.videoWidth, this.video.videoHeight);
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
    const video = media.kind === "video";
    this.img.hidden = video;
    this.video.hidden = !video;
    if (video) {
      // The GStreamer player of WebKit does not load from the cv: scheme of the page; a blob of the file it plays.
      fetch(media.src).then((response) => response.blob()).then((blob) => {
        if (this.media !== media) return;
        this.objectUrl = URL.createObjectURL(blob);
        this.video.src = this.objectUrl;
      });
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
    if (this.media?.kind === "video") {
      this.video.pause();
      this.video.removeAttribute("src");
      this.video.load();
      if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
      this.objectUrl = null;
    }
    this.media = null;
    this.preloaded = [];
  }

  // Seconds of the media; 0 for a still image.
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
    } else if (this.media?.kind === "video" && this.objectUrl) {
      this.seekVideo(t, playing);
    }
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
    if (!this.size) return;
    const s = this.scale();
    const w = this.size.w * s, h = this.size.h * s;
    const left = this.element.clientWidth / 2 - this.view.cx * w;
    const top = this.element.clientHeight / 2 - this.view.cy * h;
    const shown = this.media?.kind === "video" ? this.video : this.img;
    shown.style.width = `${w}px`;
    shown.style.height = `${h}px`;
    shown.style.transform = `translate(${left}px, ${top}px)`;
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

  reset() { Object.assign(this.view, { k: 1, cx: 0.5, cy: 0.5 }); this.handlers.onChange?.(); }

  pixel() {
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

  // Left button: drag pans, a click without a move is a click. Middle button (the wheel pressed): drag pans only.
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
      if (this.size) {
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
  element.innerHTML = '<img alt=""><video muted playsinline preload="auto" hidden></video><span class="zoom"></span>';
  return element;
}


// The picture of a media for a thumbnail.
function thumbnail(media) {
  return media.kind === "frames" ? media.frames[0] : media.kind === "video" ? media.poster : media.src;
}

// "12 кадров, 1.2 с" for a tile, "" for a still image.
function mediaSummary(media) {
  if (media.kind === "frames") return `${media.frames.length} кадров, ${formatSeconds(media.durations.reduce((a, b) => a + b, 0))} с`;
  if (media.kind === "video") return `видео, ${formatSeconds(media.duration)} с`;
  return "";
}

function formatSeconds(t) { return t.toFixed(2); }
