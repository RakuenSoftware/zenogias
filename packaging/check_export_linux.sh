#!/bin/bash
# SPDX-License-Identifier: AGPL-3.0-only
# Checks the exported Linux build as a player launches it:
#
#   packaging/check_export_linux.sh --disc-root=DIR OUTDIR [VALIDATION_BUILD]
#
# VALIDATION_BUILD (default build/export/linux-validation, made by `packaging/export_linux.sh --validation`) is the
# release executable, .NET data and native library of build/export/linux with the validation pack; its override.cfg makes
# the boot validator (tests/validate_disc_title.tscn --boot) the main scene, and the validator launches the game's main
# scene. In a headless gamescope (Wayland, Forward+, 1280x720) it checks:
# - the first frame on screen is the Wol splash (a launch of the shipped build next to it, build/export/linux, with
#   gamescope screenshots every 50 ms from 0.15 to 2.5 s, compared with assets/branding/wol_splash.png as Godot draws it:
#   stretch Keep on black);
# - the build is a release build (no "(DEBUG)" title suffix) and Wol-branded (splash and icon settings, both images load);
# - the boot movie, the title, the load screen and its dialogs, New Game, the opening movie skipped with circle and field 4,
#   all reached with input events the way a player gives them (the validator's --boot mode);
# - the time from the process's start to the boot movie's first frame.
# user:// and the Mesa shader cache live under OUTDIR, so nothing of the player's is read or written. Exit 0 on success.
set -uo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
DISC=""; OUT=""; BUILD=$ROOT/build/export/linux-validation
for a in "$@"; do
  case "$a" in
    --disc-root=*) DISC=${a#*=};;
    -*) echo "usage: $0 --disc-root=DIR OUTDIR [VALIDATION_BUILD]" >&2; exit 2;;
    *) if [ -z "$OUT" ]; then OUT=$a; else BUILD=$a; fi;;
  esac
done
[ -n "$DISC" ] && [ -n "$OUT" ] || { echo "usage: $0 --disc-root=DIR OUTDIR [VALIDATION_BUILD]" >&2; exit 2; }
[ -x "$BUILD/ProjectZenogias.x86_64" ] && [ -f "$BUILD/override.cfg" ] || { echo "check_export_linux: no validation build at $BUILD" >&2; exit 2; }
mkdir -p "$OUT/shots" "$OUT/captures" "$OUT/saves" "$OUT/empty" "$OUT/userdata" "$OUT/mesa"
rm -rf "$OUT"/shots/*.png "$OUT"/captures/*.png "$OUT"/userdata "$OUT"/mesa "$OUT"/saves; mkdir -p "$OUT"/userdata "$OUT"/mesa "$OUT"/saves

SHIPPED=$(dirname "$BUILD")/$(basename "$BUILD" -validation)
[ -x "$SHIPPED/ProjectZenogias.x86_64" ] || { echo "check_export_linux: no shipped build at $SHIPPED" >&2; exit 2; }
# 1. The shipped build's first frames (screenshots stall the compositor, so this launch is not timed).
cd "$SHIPPED"
XDG_DATA_HOME=$OUT/userdata MESA_SHADER_CACHE_DIR=$OUT/mesa timeout -s KILL 30 \
  gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- bash -c '
    OUT=$1; DISC=$2; t0=$(date +%s%N)
    timeout -s INT 4 ./ProjectZenogias.x86_64 -- --disc-root="$DISC" > "$OUT/splash-game.log" 2>&1 &
    for i in $(seq 3 50); do
      while [ $(( ($(date +%s%N) - t0) / 1000000 )) -lt $((i * 50)) ]; do sleep 0.005; done
      gamescopectl screenshot "$OUT/shots/t$(printf %04d $((i * 50))).png" >> "$OUT/shots.log" 2>&1 &
    done
    wait' _ "$OUT" "$DISC" > "$OUT/splash-gamescope.log" 2>&1
# 2. The validation build, timed (the shader caches are warm from launch 1, as on a player's second launch).
cd "$BUILD"
XDG_DATA_HOME=$OUT/userdata MESA_SHADER_CACHE_DIR=$OUT/mesa timeout -s KILL 900 \
  gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- \
    ./ProjectZenogias.x86_64 -- --boot --launch-scene=res://scenes/startup.tscn --disc-root="$DISC" \
      --assets-root="$OUT/empty" --save-root="$OUT/saves" --capture-prefix="$OUT/captures/boot" > "$OUT/game.log" 2>&1

python3 -I - "$OUT" "$ROOT/assets/branding/wol_splash.png" <<'EOF'
import glob, os, re, sys
from PIL import Image, ImageChops, ImageStat
out, splash_path = sys.argv[1], sys.argv[2]
log = open(os.path.join(out, 'game.log'), errors='replace').read()
failures = []
def need(pattern, what):
    m = re.search(pattern, log)
    if not m: failures.append(what)
    return m
# The Wol splash as Godot draws it at 1280x720: the image scaled to fit (stretch Keep), centred on black.
splash = Image.open(splash_path).convert('RGB'); scale = min(1280 / splash.width, 720 / splash.height)
fitted = splash.resize((round(splash.width * scale), round(splash.height * scale)), Image.LANCZOS)
expected = Image.new('RGB', (1280, 720)); expected.paste(fitted, ((1280 - fitted.width) // 2, (720 - fitted.height) // 2))
# Compared where the splash is drawn (its emblem and text), so a dark frame cannot pass for it.
box = expected.convert('L').point(lambda v: 255 if v > 16 else 0).getbbox(); expected = expected.crop(box)
best = None
for shot in sorted(glob.glob(os.path.join(out, 'shots', '*.png'))):
    image = Image.open(shot).convert('RGB')
    if image.size != (1280, 720): image = image.resize((1280, 720))
    image = image.crop(box)
    if max(ImageStat.Stat(image).mean) < 2: continue        # the window before its first frame, or a black frame
    diff = sum(ImageStat.Stat(ImageChops.difference(image, expected)).mean) / 3
    if best is None or diff < best[0]: best = (diff, os.path.basename(shot))
if best is None or best[0] > 8: failures.append(f'no screenshot shows the Wol splash (closest {best})')
else: print(f'EXPORT_CHECK splash shot={best[1]} mean_difference={best[0]:.2f}')
m = need(r'DISC_TITLE window name="([^"]*)" debug_build=(\w+) template=(\w+)', 'no window/build line')
if m and (m.group(2) != 'False' or m.group(3) != 'True'): failures.append('not a release template build: ' + m.group(0))
elif m: print(f'EXPORT_CHECK release build window_title="{m.group(1)}" (no DEBUG suffix)')
m = need(r'startup_timing first_wol_frame_by_ms=(\d+) boot_movie_first_frame_ms=(\d+)', 'no startup timing')
if m: print(f'EXPORT_CHECK startup first_csharp_ms={m.group(1)} boot_movie_first_frame_ms={m.group(2)}')
need(r'DISC_TITLE boot_movie_end .*ended=True', 'the boot movie did not end')
need(r'DISC_TITLE title field=490', 'the title field did not start')
need(r'DISC_TITLE opening_movie field=', 'New Game did not start the opening movie')
m = need(r'DISC_TITLE new_game field=4 ', 'field 4 did not start')
if m: print('EXPORT_CHECK reached ' + log[m.start():].splitlines()[0])
for line in log.splitlines():
    if 'DISC_TITLE error' in line: failures.append(line.strip())
if failures:
    print('EXPORT_CHECK FAILED: ' + ' | '.join(failures)); sys.exit(1)
print('EXPORT_CHECK ok')
EOF
