"use strict";

// The grid of the variants of the open pick, and one variant at a time, large.

// --------------------------------------------------------------------------------------------------------- the pick

let pick = null;   // {id, title, from, items, closed}
let tiles = [];    // {item, element, viewport, check}
let columns = 3;
let shared = initialView();
// One timeline for the tiles and the large view: the same moment of every variant.
const pickTimeline = new Timeline([$("pick-timeline"), $("detail-timeline")]);

function startPick(next) {
  closeDetail();
  for (const tile of tiles) tile.viewport.stop();
  pick = { ...next, closed: false };
  shared = initialView();
  $("pick").classList.remove("closed");
  $("sent").hidden = true;
  $("note").value = "";
  $("pick-title").textContent = pick.title;
  $("pick-meta").textContent = `${pick.from}  ·  ${pick.time}  ·  вариантов: ${pick.items.length}`;
  const tab = $("pick-tab");
  tab.hidden = false;
  tab.textContent = `Выбор: ${pick.title}`;
  columns = defaultColumns(pick.items.length);
  const grid = $("grid");
  grid.replaceChildren();
  tiles = pick.items.map((item) => buildTile(item));
  for (const tile of tiles) grid.append(tile.element);
  for (const tile of tiles) tile.viewport.show(tile.item.media);
  const modelsOnly = tiles.every((t) => t.viewport.model);
  grid.classList.toggle("models", modelsOnly);
  $("zoom-pixel").hidden = modelsOnly;
  pickTimeline.start(tiles.map((t) => t.viewport));
  applyColumns();
  renderMarked();
  if (activePane === "pick") enablePickVideoAudio();
  else showPane("pick");
}

function enablePickVideoAudio() {
  if (pick && !pick.closed) tiles.find((t) => t.viewport.hasVideoAudio)?.viewport.enableVideoAudio();
}

function defaultColumns(count) {
  const box = $("grid").getBoundingClientRect();
  const aspect = (box.width || innerWidth) / (box.height || innerHeight - 140);
  let best = 1, bestScore = -1;
  for (let c = 1; c <= count; c++) {
    const rows = Math.ceil(count / c);
    const cell = Math.min(aspect / c, 1 / rows);   // side of a square cell in units of the grid height
    if (cell > bestScore + 1e-9) { best = c; bestScore = cell; }
  }
  return best;
}

function buildTile(item) {
  const element = document.createElement("div");
  element.className = "tile";
  const head = document.createElement("div");
  head.className = "tile-head";
  const check = document.createElement("input");
  check.type = "checkbox";
  const label = document.createElement("span");
  label.className = "label";
  label.textContent = item.label;
  const text = document.createElement("span");
  text.className = "text";
  text.textContent = item.caption;
  text.title = item.caption;
  const choose = document.createElement("button");
  choose.textContent = "Выбрать";
  const videoAudio = videoAudioButton();
  head.append(check, label, text, videoAudio, choose);
  const port = viewportElement();
  const sound = soundBarElement();
  const foot = document.createElement("div");
  foot.className = "tile-foot";
  // Marks of left to right order keep the slashes in place when the start of the path is cut (direction: rtl).
  const summary = mediaSummary(item.media);
  foot.textContent = `\u200E${item.path}${summary ? `  (${summary})` : ""}\u200E`;
  foot.title = item.path;
  element.append(head, port, sound, foot);

  const tile = { item, element, check, viewport: null };
  tile.viewport = new Viewport(port, {
    onChange: () => syncedChange(tile),
    onClick: () => toggleMark(tile),
    onDoubleClick: () => openDetail(tiles.indexOf(tile)),
    onDuration: () => pickTimeline.measure(),
  }, sound, videoAudio);
  tile.viewport.view = $("sync").checked ? shared : { ...shared };
  check.addEventListener("change", () => renderMarked());
  label.addEventListener("click", () => toggleMark(tile));
  choose.addEventListener("click", () => submit([item.label]));
  return tile;
}

function syncedChange(tile) {
  if ($("sync").checked) for (const t of tiles) t.viewport.layout();
  else tile.viewport.layout();
}

$("sync").addEventListener("change", () => {
  const on = $("sync").checked;
  for (const tile of tiles) tile.viewport.view = on ? shared : { ...shared };
  for (const tile of tiles) tile.viewport.layout();
});

function applyColumns() {
  const count = tiles.length;
  columns = clamp(columns, 1, Math.max(1, count));
  $("grid").style.gridTemplateColumns = `repeat(${columns}, minmax(0, 1fr))`;
  $("grid").style.setProperty("--rows", Math.ceil(count / columns));
  $("cols-value").textContent = columns;
}
$("cols-less").addEventListener("click", () => { columns--; applyColumns(); });
$("cols-more").addEventListener("click", () => { columns++; applyColumns(); });
$("grid").addEventListener("wheel", (e) => {
  if (e.ctrlKey) {
    // Ctrl + wheel over the grid changes the size of the tiles instead of the zoom.
    e.preventDefault();
    e.stopPropagation();
    columns += e.deltaY > 0 ? 1 : -1;
    applyColumns();
    return;
  }
  if (e.shiftKey) {
    // Shift + wheel scrolls the grid vertically instead of zooming the hovered tile.
    // On Linux/WebKit, Shift + vertical wheel may arrive in deltaX instead of deltaY.
    e.preventDefault();
    e.stopPropagation();
    const grid = $("grid");
    const raw = Math.abs(e.deltaY) >= Math.abs(e.deltaX) ? e.deltaY : e.deltaX;
    const unit = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? grid.clientHeight : 1;
    grid.scrollTop += raw * unit;
  }
}, { capture: true, passive: false });

function eachZoomTarget(action) {
  if ($("sync").checked) {
    action((tiles.find((t) => !t.viewport.model) ?? tiles[0]).viewport);
    return;
  }
  for (const tile of tiles) action(tile.viewport);
}
$("zoom-fit").addEventListener("click", () => eachZoomTarget((v) => v.reset()));
$("zoom-pixel").addEventListener("click", () => eachZoomTarget((v) => v.pixel()));

function toggleMark(tile) {
  if (pick.closed) { flashClosed(); return; }
  tile.check.checked = !tile.check.checked;
  renderMarked();
}

function markedLabels() { return tiles.filter((t) => t.check.checked).map((t) => t.item.label); }

function renderMarked() {
  for (const tile of tiles) tile.element.classList.toggle("marked", tile.check.checked);
  const marked = markedLabels();
  $("marked").textContent = `Отмечено: ${marked.length ? marked.join(", ") : "—"}`;
  renderSubmit();
  if (detailIndex >= 0) $("detail-check").checked = tiles[detailIndex].check.checked;
}

// The answer is the marked variants, a comment, or both: a comment alone says none of them fits and why.
function renderSubmit() {
  const marked = markedLabels().length > 0;
  const note = $("note").value.trim() !== "";
  $("submit").disabled = !marked && !note;
  $("submit").textContent = marked || !note ? "Отправить отмеченные" : "Отправить комментарий без выбора";
}

function submit(labels) {
  const note = $("note").value.trim();
  if (!pick || pick.closed || (labels.length === 0 && note === "")) return;
  post({ type: "pick-result", id: pick.id, selected: labels, note });
}
$("submit").addEventListener("click", () => submit(markedLabels()));
$("cancel").addEventListener("click", () => { if (pick && !pick.closed) post({ type: "pick-cancel", id: pick.id }); });
$("note").addEventListener("input", renderSubmit);
$("note").addEventListener("keydown", (e) => {
  if (e.key === "Enter") { e.preventDefault(); submit(markedLabels()); }
  e.stopPropagation();
});

function closePick(id, answer) {
  if (!pick || pick.id !== id) return;
  pick.closed = true;
  closeDetail();
  for (const tile of tiles) tile.check.disabled = true;
  for (const button of document.querySelectorAll(".tile-head button:not(.video-audio)")) button.disabled = true;
  for (const tile of tiles) {
    tile.viewport.sound.pause();
    PlaybackAudio.clear(tile.viewport.video);
  }
  $("pick").classList.add("closed");
  const sent = $("sent");
  sent.hidden = false;
  if (answer.selected) {
    const chosen = answer.selected.length ? answer.selected.join(", ") : "без выбора";
    sent.textContent = `Ответ сохранён: ${chosen}${answer.note ? ` — «${answer.note}»` : ""}. `
      + "Этот выбор закрыт, следующий откроется здесь же.";
  } else {
    const reasons = {
      "the user cancelled the pick": "отменён",
    };
    sent.textContent = `Этот выбор закрыт (${reasons[answer.cancelled] ?? answer.cancelled}), ответ на него уже не ждут: `
      + "отметить здесь ничего нельзя. Следующий выбор откроется здесь же.";
  }
  $("pick-tab").textContent = `Выбор: ${pick.title} (закрыт)`;
}

function flashClosed() {
  const sent = $("sent");
  sent.classList.remove("flash");
  void sent.offsetWidth;
  sent.classList.add("flash");
}

// ------------------------------------------------------------------------------------------- one variant, large

let detailIndex = -1;
let gridAudio = null;
const detail = new Viewport($("detail-port"), {
  onChange: () => detail.layout(),
  onClick: () => { toggleMark(tiles[detailIndex]); },
  onDoubleClick: () => closeDetail(),
  onDuration: () => pickTimeline.measure(),
}, $("detail-sound"), $("detail-video-audio"));

// A sound goes on in the view that opens, from the same moment, playing if it played.
function handOver(from, to) {
  if (from.media?.kind !== "audio") return;
  const play = from.sound.playing || Boolean(from.sound.wanted?.play);
  const time = from.sound.time;
  from.sound.pause();
  to.sound.start(time, play);
}

function openDetail(index) {
  if (!tiles.length) return;
  const previous = detailIndex >= 0 ? null : tiles[(index + tiles.length) % tiles.length].viewport;
  if (previous) {
    gridAudio = tiles.find((t) => t.viewport.hasVideoAudio && t.viewport.video === PlaybackAudio.video)?.viewport;
    if (gridAudio) PlaybackAudio.clear(gridAudio.video);
  }
  detailIndex = (index + tiles.length) % tiles.length;
  const tile = tiles[detailIndex];
  $("detail").hidden = false;
  $("detail-label").textContent = tile.item.label;
  $("detail-caption").textContent = tile.item.caption;
  $("detail-meta").textContent = `${tile.item.path}  ·  ${detailIndex + 1}/${tiles.length}  ·  ←/→ — соседние`;
  $("detail-check").checked = tile.check.checked;
  $("detail-check").disabled = pick.closed;
  $("detail-choose").disabled = pick.closed;
  if (tile.viewport.model) {
    if (!detail.model) detail.view = { ...tile.viewport.view };
  } else detail.reset();
  detail.show(tile.item.media);
  if (previous) handOver(previous, detail);
  detail.enableVideoAudio();
  pickTimeline.attach([...tiles.map((t) => t.viewport), detail]);
}

function closeDetail() {
  if (detailIndex < 0) return;
  if (detail.media) handOver(detail, tiles[detailIndex].viewport);
  detailIndex = -1;
  detail.stop();
  $("detail").hidden = true;
  if (!PlaybackAudio.video) gridAudio?.enableVideoAudio();
  gridAudio = null;
  pickTimeline.attach(tiles.map((t) => t.viewport));
}
$("detail-close").addEventListener("click", closeDetail);
$("detail-check").addEventListener("change", () => { toggleMark(tiles[detailIndex]); });
$("detail-choose").addEventListener("click", () => submit([tiles[detailIndex].item.label]));

