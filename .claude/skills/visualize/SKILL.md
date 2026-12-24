---
name: visualize
description: For visual tasks - before changing the project, produce N distinct variants of the visual (3D models, sprites, icons, UI, palettes, effects, scene looks), compose a labelled contact sheet PNG (and a GIF when animated) and show the individual variants in Lightbox for the user to compare or pick. Use when the user runs /visualize [N] [conditions / style], or asks for visual options, variants, mockups or a choice of look before implementation ("варианты визуала", "покажи варианты", "сделай N вариантов", "мокапы", "на выбор").
---

# Visualize Skill

`/visualize [N] [conditions / style]` - the visual is **not** put into the project first. Make N variants, compose
a reference sheet, open the individual files in Lightbox, and wait for the choice. Only the chosen variant goes into the project.

- `N` - number of variants, default 4 (more than 9 - split into several sheets of up to 9).
- conditions / style - everything else in the message: what to draw, palette, mood, references, limits. The subject
  may also come from the current task (`docs/tasks/current/<task>/`) or the conversation.

---

## Step 1 — Brief

1. Collect the constraints that always apply (do not repeat them to the user, just obey):
   - the look of the project: `.claude/project-skills.md` § visualize;
   - the real size in game (px, PPU) - variants are drawn at that size, the sheet only upscales them.
2. Find what exists: the current asset / screen (a render or the file), earlier research in
   `docs/media/research/<topic>/`, `docs/media/research/complete/<topic>/` and `docs/art`, so the variants do not repeat
   rejected ones.
3. Find the tools that already draw it: `.claude/project-skills.md` § visualize names the catalogue of the project's
   generators (environment, floor, walls, paths, trees, water, effects). For every element of the visual write down
   which generator draws it, or "none". An element a generator draws is varied through that generator (Step 3). A
   hand mockup of it re-implements the generator and leaves the chosen look to be built a second time.
4. Define the **axes of difference**: each variant must differ in a meaningful decision (silhouette, composition,
   colour scheme, frame style, motion), not in noise. Write one line per variant: label, idea, what it tests.
   With conditions given, all variants obey them and differ inside them.

## Step 2 — Output location

- Task in work (`docs/tasks/current/<task>/` exists and the visual belongs to it) -
  `docs/tasks/current/<task>/visualize/<topic>/`.
- Otherwise - `docs/media/research/<topic>/` (`<topic>` lowercase with underscores; if the folder exists, also under
  `complete/`, add `_v2`, `_v3` instead of overwriting). Finished research moves to `complete/`, never write there.

Inside: `<topic>_variants.png` (+ `.gif`), the variant sources `<label>_<slug>.png` (or `<label>_<slug>/` frames),
the generator scripts if any (`*.py`, like the earlier research folders), and `README.md`.

## Step 3 — Make the variants

Pick the tool by the subject (several can mix). The project's own generators come first:
- an element a project generator draws (Step 1.3): a variant is an edit of the generator's inputs (settings, recipe,
  layout) on a temporary copy, rendered by the project and **reverted** after the capture. The project stays unchanged
  until the choice, and that rule means "revert the temporary edits", not "do not use the tools". A variant that needs an
  option the generator lacks adds the option with a default that keeps the old output (a test proves the old render
  is the same). The project's guide says how, e.g. `/recreate-scene` Steps 8-9 for a location;
- an element no generator draws: a mockup by the ways below. The README lists such elements as **tool gaps** (what is
  mock, why, which generator would draw it). The implementation plan starts from that list;
- hand / exact pixel art (icons, UI frames, tiles, small sprites): a Python script (numpy, `magick`) or
  `mcp__pixellab__pixelart_workbench` - draw deterministically, keep the script next to the output;
- AI pixel art (characters, objects, concept): `mcp__pixellab__*` generators - then fix palette and size
  (`reduce_colors`, own palette mapping); check balance with `get_balance` before large batches;
- 3D models: keep the editable sources and export one model per variant with matching forward and up axes. Render
  a still from the same camera for each sheet cell. For the interactive comparison pass the model files themselves
  to Lightbox (Step 5). Check the visible geometry and materials, including from the back.
- effects / animation: `mcp__pixellab__vfx_workbench`, frame folders;
- the look of a scene / screen in game: Unity renders (`.claude/docs/UNITY_EDITOR_WORKFLOW.md`: Play without
  `OpenScene`, screenshots to `client/Temp/Screenshots`), one render per variant setup. Variants of materials, lights
  or prefabs are made in memory or on temporary copies and **reverted** after the capture - the project stays
  unchanged until the choice.
- a scene built by `/recreate-scene`: make the variants by its Step 8 (edits of the spec / recipes / palette
  on temporary copies, an albedo render each, the reference in the first cell of the sheet).

Independent variants may be made by parallel agents (one variant each, the same brief from Step 1, disjoint output
files; only one agent may use the Unity editor).

Self-check each variant before composing: look at it at 1:1 and upscaled, compare with the brief and the in-game
reference; redo the weak ones instead of padding the sheet.

## Step 4 — Compose

```
python3 .claude/skills/visualize/compose.py --out <dir>/<topic>_variants --title "<topic>: <short brief>" \
    "A=<dir>/A_<slug>.png:<caption>" "B=<dir>/B_<slug>/:<caption>" ...
```

- A variant is a PNG, a GIF or a folder of frame PNGs. Any animated variant makes a synced `<topic>_variants.gif`
  next to the PNG (static variants hold still in it).
- `--scale` 0 (default) picks the largest integer upscale (point filter) that keeps a tile within 384 px; set it
  explicitly to match the in-game zoom. `--cols` for the grid, `--delay` for the GIF speed.
- Captions: 2-4 words of the idea, not the file name.
- When context matters (an icon on the HUD, a sprite on the arena floor), compose each variant on its real
  background first, so the sheet shows them in place.

Read the result PNG yourself before showing it: labels readable, nothing cropped, variants comparable in scale.

## Step 5 — README and choice

`README.md` in the output folder:

```markdown
# <topic> - variants

Brief: <conditions, palette, size>
Sheet: <topic>_variants.png[, <topic>_variants.gif]
Tools: <element -> generator and what was varied>; gaps: <element - mockup, why, which generator should draw it>

| Variant | Idea | How it differs | Source |
|---------|------|----------------|--------|
| A | ... | ... | A_<slug>.png |

Choice: <empty until the user answers>
```

Then give one line per variant and a recommendation with the reason, and let the user choose (a mix is fine: "B with
the frame of D"). Do not implement before the answer.

- Use Lightbox exclusively for user-facing images. Keep contact sheets on disk for review. Never embed images in
  chat or use a sequence of viewer calls for alternatives. For a single informational preview only, use
  `lightbox-show --from "source" file.png`. For any choice use one foreground command with individual sources:
  ```
  lightbox-pick --title "<topic>: <short brief>" --from "/visualize <topic>: <tools that drew them>" \
      "A=<dir>/A_<slug>.png:<caption>" "B=<dir>/B_<slug>/:<caption>" ...
  ```
  Use PATH or `~/.local/bin`. The repository launchers live in `tools/scripts/lightbox` (under `tools/framework`
  in games). The window needs the local Hyprland session and runtime socket.
- Stay in the same turn. Do not send a final reply, start another picker or implement while waiting.
  In Codex Desktop use `exec_command`, then repeat `write_stdin` with the returned session_id, empty chars and
  yield_time_ms 30000 until exit. In Antigravity prefix all calls with the supplied `LIGHTBOX_SESSION` assignment
  and follow the command ID with `command_status` until exit. In Claude Code wait for the command result.
  An empty poll or a running process is no answer. If interrupted, use `lightbox-pick --wait TICKET` from stderr.
- Read JSON and run `lightbox-pick --ack TICKET` when prompted. Reflect all labels and the note in the next step.
  An empty `selected` with feedback means revise the variants according to the note.
  For 3D use the same command with `"A=<dir>/A_<slug>.blend:<caption>" "B=<dir>/B_<slug>.glb:<caption>"`.
  Lightbox runs Blender in the background for BLEND, GLB, glTF, OBJ, FBX, STL and PLY. Keep external textures
  and companion files beside the sources. The preview is static (visible active scene, glTF-compatible materials,
  studio lighting, each model fitted independently). Drag to orbit, middle-drag to pan, wheel to zoom, 0 to reset.
  The grid links rotations and zoom by default. Double-click to enlarge and use left/right to compare at that angle.
  A folder of frames plays at `--delay` ms; GIFs, videos and folders share one timeline with a slider (the longest
  sets its length, a shorter one holds its last frame). On cancellation (exit 3), stop the choice without implementing.
- If Lightbox cannot be launched after the available recovery steps, report the specific blocker in text and leave the choice open.

Under `/auto` the user is not there: take the recommended variant, record the choice and the alternatives in the
decisions file (`auto` skill), and continue - the sheet stays for the user to overrule.

## Step 6 — After the choice

1. Write the choice into `README.md` ("Choice: B, the frame of D").
2. Implement only the chosen variant in the project (assets, prefabs, settings), following the task's usual rules.
3. Verify it in game (render) against the variant on the sheet, and show the before / after.
4. Keep the sheet and the sources (the user may come back to the alternatives); delete only temporary renders from
   the scratchpad.

---

## Rules

- No project changes before the choice (temporary edits for renders are reverted).
- What a project generator draws is varied with that generator, not redrawn by hand. A mockup covers only the tool
  gaps, and the README names them. A brief for an agent says the same, never "mockups only, do not touch the tools".
- Variants differ in decisions, not in noise; each obeys the brief and the project's art rules.
- One sheet per choice, labelled A, B, C..., at a comparable scale; GIF when anything moves.
- Files go next to the task or to `docs/media/research/<topic>/`, never into `client/Assets` until chosen.
- Prose in Russian, file names and identifiers in English.
