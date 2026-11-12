# Footage comparison tools

- `res://tests/footage_driver.tscn` (`FootageDriver.cs`): the disc path from power-on with pad presses only; `--frames=N`
  captures every N ticks, `--watch-boot=N` / `--watch-opening` let the boot movie, title, attract and opening play,
  `--save-root=DIR --continue=N` loads slot N from a copied save directory, `--pad=T:ACTION[:LEN],...` presses buttons
  (ticks from the first field after the title), `--dump-at=T,...` lists drawn nodes, `--trace-ops=FROM-TO` prints every
  field instruction in that tick range. Captures can carry alpha 0 where subtractive drawing ran: flatten (`-alpha off`).
- `sbs.sh REF OURS OUT [label]`: side by side at 4:3, retail left.
- `sheets.sh IDXDIR OUTPREFIX SECONDS`: labelled 10x10 contact sheets of thumbnails (`ffmpeg -vf fps=1/10`).

Reference videos are never committed.
