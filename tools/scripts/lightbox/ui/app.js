"use strict";

// The tabs, the viewer of the shown images, the keyboard and the messages of the window (window.py).

// ------------------------------------------------------------------------------------------------------------ tabs

let activePane = "view";
function showPane(name) {
  const changed = activePane !== name;
  if (changed) {
    SoundBar.active?.pause();
    PlaybackAudio.clear(PlaybackAudio.video);
  }
  activePane = name;
  for (const tab of document.querySelectorAll(".tab")) tab.classList.toggle("active", tab.dataset.pane === name);
  for (const pane of document.querySelectorAll(".pane")) pane.classList.toggle("active", pane.id === name);
  if (name === "pick") $("pick-tab").classList.remove("attention");
  if (changed && name === "view") viewer.enableVideoAudio();
  if (changed && name === "pick") enablePickVideoAudio();
}
for (const tab of document.querySelectorAll(".tab")) tab.addEventListener("click", () => showPane(tab.dataset.pane));

// ------------------------------------------------------------------------------------------------------- the viewer

const history = [];
let current = -1;
let mediaBase;

function playbackUrl(src) {
  return new URL(new URL(src).pathname.slice(1), mediaBase).href;
}

const viewer = new Viewport($("view-port"), {
  onChange: () => viewer.layout(),
  onDoubleClick: () => (!viewer.model && viewer.view.k === 1 ? viewer.pixel() : viewer.reset()),
  onSize: (size) => { if (current >= 0) history[current].size = size; renderViewMeta(); },
  onDuration: () => viewerTimeline.measure(),
}, $("view-sound"), $("view-video-audio"));
const viewerTimeline = new Timeline([$("view-timeline")]);

function addShown(items, select) {
  for (const item of items) {
    history.push(item);
    const thumb = document.createElement("img");
    if (item.media.kind === "model") {
      thumb.alt = "3D";
      modelThumbnail(item.media, thumb).catch((error) => { thumb.alt = "Ошибка 3D"; console.error(error); });
    } else thumb.src = thumbnail(item.media);
    thumb.title = `${item.from}\n${item.path}`;
    const index = history.length - 1;
    thumb.addEventListener("click", () => selectShown(index));
    $("view-strip").append(thumb);
  }
  $("view-count").textContent = history.length;
  if (select && items.length) selectShown(history.length - 1);
}

function selectShown(index) {
  if (index < 0 || index >= history.length) return;
  current = index;
  const item = history[index];
  viewer.reset();
  viewer.show(item.media);
  if (activePane === "view") viewer.enableVideoAudio();
  viewerTimeline.start([viewer]);
  const thumbs = $("view-strip").children;
  for (let i = 0; i < thumbs.length; i++) thumbs[i].classList.toggle("current", i === index);
  thumbs[index].scrollIntoView({ inline: "nearest", block: "nearest" });
  renderViewMeta();
}

function renderViewMeta() {
  const item = history[current];
  $("view-from").textContent = item.from;
  const size = item.size && item.media.kind !== "model" ? `  ·  ${item.size.w}×${item.size.h}` : "";
  const summary = mediaSummary(item.media);
  $("view-meta").textContent = `${item.path}  ·  ${item.time}${size}${summary ? `  ·  ${summary}` : ""}  ·  `
    + `${current + 1}/${history.length}`;
}

// ----------------------------------------------------------------------------------------------------- keyboard

function zoomKeys(e, targets) {
  if (e.key === "0") targets((v) => v.reset());
  else if (e.key === "1") targets((v) => v.pixel());
  else if (e.key === "+" || e.key === "=") targets((v) => v.zoomCenter(1.25));
  else if (e.key === "-") targets((v) => v.zoomCenter(0.8));
  else return false;
  return true;
}

document.addEventListener("keydown", (e) => {
  if (e.ctrlKey || e.altKey || e.metaKey) return;
  if (detailIndex >= 0) {
    if (e.key === "Escape") closeDetail();
    else if (e.key === "ArrowLeft") openDetail(detailIndex - 1);
    else if (e.key === "ArrowRight") openDetail(detailIndex + 1);
    else if (e.key === " " && detail.media?.kind === "video") pickTimeline.toggle();
    else if (e.key === " ") toggleMark(tiles[detailIndex]);
    else if (!zoomKeys(e, (a) => a(detail))) return;
    e.preventDefault();
    return;
  }
  if (activePane === "view") {
    if (e.key === "ArrowLeft") selectShown(current - 1);
    else if (e.key === "ArrowRight") selectShown(current + 1);
    else if (e.key === " " && viewer.media?.kind === "audio") viewer.sound.toggle();
    else if (e.key === " " && viewerTimeline.moving) viewerTimeline.toggle();
    else if (!zoomKeys(e, (a) => a(viewer))) return;
    e.preventDefault();
    return;
  }
  if (!pick) return;
  if (zoomKeys(e, eachZoomTarget)) { e.preventDefault(); return; }
  if (e.key === "Enter") { submit(markedLabels()); e.preventDefault(); return; }
  // Space: the sound played last, else the timeline.
  if (e.key === " " && SoundBar.active && (!PlaybackAudio.video || PlaybackAudio.video === SoundBar.active.video)
      && tiles.some((t) => t.viewport.sound === SoundBar.active)) {
    SoundBar.active.toggle();
    e.preventDefault();
    return;
  }
  if (e.key === " " && pickTimeline.moving) { pickTimeline.toggle(); e.preventDefault(); return; }
  const tile = tiles.find((t) => t.item.label.toLowerCase() === e.key.toLowerCase());
  if (tile) { toggleMark(tile); e.preventDefault(); }
});

// ------------------------------------------------------------------------------------------------- from python

window.cv = {
  receive(message) {
    switch (message.type) {
      case "history":
        mediaBase = message.mediaBase;
        addShown(message.items, true);
        break;
      case "shown":
        addShown(message.items, true);
        if (activePane !== "view" && !(pick && !pick.closed)) showPane("view");
        break;
      case "pick": startPick(message.pick); break;
      case "pick-closed": closePick(message.id, message.answer); break;
      default: throw new Error(`unknown message ${message.type}`);
    }
  },
};
post({ type: "ready" });

// The picture of a media for a thumbnail.
function thumbnail(media) {
  if (media.kind === "frames") return media.frames[0];
  if (media.kind === "video") return media.poster;
  if (media.kind === "audio") return media.picture;
  return media.src;
}
