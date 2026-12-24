## Lightbox

Show images to the user **only in Lightbox**, unless they explicitly request another channel. This applies to
previews, screenshots, renders, generated art and final results in every project. Save media locally first.
No inline images, chat galleries, image artifacts or contact sheets as substitutes. Internal inspection is private.

- Alternatives, comparison, approval or any choice (even one candidate) require ONE blocking command with
  individual files: `lightbox-pick --title "Выбор" --from "source" "A=/path/a.png:idea" "B=/path/b.png:idea"`.
  Never use separate shows, a sheet or a text poll. A single informational preview uses
  `lightbox-show --from "source" /path/image.png`. Commands live in `~/.local/bin`.
- Stay in the same turn until the command exits. No final reply or dependent edits while waiting. Codex:
  run exec_command in foreground, then write_stdin with the same session_id, empty chars and yield_time_ms
  30000 repeatedly until exit. Antigravity: use the LIGHTBOX_SESSION prefix supplied at session start for
  every command, follow the same command ID with command_status until exit. No shell backgrounding or timeout.
  If interrupted, run `lightbox-pick --wait TICKET` with the printed ticket and keep waiting.
- Read JSON, acknowledge with `lightbox-pick --ack TICKET` when prompted, then follow all selected labels
  and the note. State the choice briefly. Empty selection with feedback means revise. Exit 3 means cancelled.
  Never infer approval from silence, cancellation or failure. Report launch errors in text without embedding images.
