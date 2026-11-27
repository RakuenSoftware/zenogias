#!/bin/bash
# Builds the Linux x86_64 release of Xeno (and, with --validation, the validation pack that adds the test scenes).
#
#   packaging/export_linux.sh [--validation] [--out DIR]
#
# Output (local, ignored by git): build/export/linux/ with ProjectZenogias.x86_64 (the official release template), ProjectZenogias.pck,
# data_Xeno_linuxbsd_x86_64/ (self-contained .NET, ReadyToRun) and BUILD_INFO.txt. --validation also builds
# build/export/linux-validation/: the same files plus the test scenes, run by packaging/check_export_linux.sh.
#
# Inputs, all pinned and checked:
# - the editor binary the project already runs on (SHA-256 from addons/wol_engine/.dependencies/godot-api/qualified.json);
# - the official Godot 4.7.2 .NET export templates (Godot_v4.7.2-stable_mono_export_templates.tpz, SHA-512 below from
#   the release's SHA512-SUMS.txt), downloaded once into $WOL_TOOLS_CACHE (default ~/.cache/wol-tools);
# - the .NET SDK of global.json; `dotnet publish` (run by the editor's export) restores the crossgen2 pack from NuGet.
# The editor runs with a private XDG data/config/cache home under build/export/godot-home, so the export templates and
# editor settings it sees are the pinned ones and nothing of the user's Godot setup is read or written.
# The shader baker (preset option shader_baker/enabled) needs the Forward+ renderer, so the editor runs on a display:
# inside a headless gamescope when gamescope is installed, else on the current one.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
GODOT_VERSION=4.7.2
TEMPLATES_NAME=Godot_v${GODOT_VERSION}-stable_mono_export_templates.tpz
TEMPLATES_URL=https://github.com/godotengine/godot/releases/download/${GODOT_VERSION}-stable/${TEMPLATES_NAME}
TEMPLATES_SHA512=bb5c41d72370ed743660361f6228006f808ab04ca33abdc545d740b044f3fe057f32ae8cb7873a1bc86ddcd82ae683b9f6dfdfe4179852f2c0f1acde2ff6bd5a
EDITOR=$ROOT/addons/wol_engine/.dependencies/godot-api/editor/Godot_v${GODOT_VERSION}-stable_mono_linux.x86_64
CACHE=${WOL_TOOLS_CACHE:-$HOME/.cache/wol-tools}/godot-${GODOT_VERSION}-dotnet

VALIDATION=0; OUT=$ROOT/build/export/linux
while [ $# -gt 0 ]; do
  case "$1" in
    --validation) VALIDATION=1;;
    --out) OUT=$2; shift;;
    *) echo "usage: $0 [--validation] [--out DIR]" >&2; exit 2;;
  esac
  shift
done

fail() { echo "export_linux: $*" >&2; exit 1; }
OUT=$(realpath -m "$OUT")
case "$OUT" in "$ROOT"|"$ROOT"/*/..*|/|"$HOME") fail "refusing to replace $OUT";; esac
# build/ holds the export's project copy and outputs; Godot must not scan it as part of the project.
mkdir -p "$ROOT/build"; touch "$ROOT/build/.gdignore"

# The editor: the pinned binary, unchanged.
[ -x "$EDITOR" ] || fail "missing editor $EDITOR (build the engine's pinned dependencies first)"
want=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["inputs"]["editor_sha256"])' "$ROOT/addons/wol_engine/.dependencies/godot-api/qualified.json")
have=$(sha256sum "$EDITOR" | cut -d' ' -f1)
[ "$have" = "$want" ] || fail "editor checksum $have does not match the pinned $want"

# The export templates: the official release archive, checked against the release's SHA-512.
mkdir -p "$CACHE"; TPZ=$CACHE/mono-export-templates.tpz
if [ ! -f "$TPZ" ] || [ "$(sha512sum "$TPZ" | cut -d' ' -f1)" != "$TEMPLATES_SHA512" ]; then
  echo "export_linux: downloading $TEMPLATES_URL"
  curl -fL --retry 3 -o "$TPZ.part" "$TEMPLATES_URL"
  mv "$TPZ.part" "$TPZ"
fi
have=$(sha512sum "$TPZ" | cut -d' ' -f1)
[ "$have" = "$TEMPLATES_SHA512" ] || fail "export templates checksum $have does not match the release's $TEMPLATES_SHA512"

HOME_DIR=$ROOT/build/export/godot-home
TEMPLATES=$HOME_DIR/data/godot/export_templates/${GODOT_VERSION}.stable.mono
mkdir -p "$TEMPLATES" "$HOME_DIR/config" "$HOME_DIR/cache"
for name in version.txt linux_release.x86_64 linux_debug.x86_64; do
  unzip -o -q -j "$TPZ" "templates/$name" -d "$TEMPLATES"
done
[ "$(cat "$TEMPLATES/version.txt")" = "${GODOT_VERSION}.stable.mono" ] || fail "templates are $(cat "$TEMPLATES/version.txt"), not ${GODOT_VERSION}.stable.mono"
chmod +x "$TEMPLATES"/linux_*.x86_64

# The editor rewrites project.godot and adds .uid files when it opens a project, so it exports a copy of the source:
# build/export/project (kept between runs for its import cache), with the engine's pinned dependencies linked, not
# copied, and the Godot solution file the .NET export asks for (packaging/Xeno.sln; not at the root, where it would make
# `dotnet build` ambiguous).
PROJECT=$ROOT/build/export/project
mkdir -p "$PROJECT"
rsync -a --delete --exclude=/.git --exclude=/build --exclude=/bin --exclude=/obj --exclude=/.godot --exclude='*.import' \
  --exclude=/restoration --exclude=/addons/wol_engine/.dependencies --exclude=/addons/wol_engine/.godot \
  --exclude=/addons/wol_engine/bin --exclude=/addons/wol_engine/obj --exclude='/tests/*/bin' --exclude='/tests/*/obj' \
  "$ROOT/" "$PROJECT/"
ln -sfn "$ROOT/addons/wol_engine/.dependencies" "$PROJECT/addons/wol_engine/.dependencies"
cp "$ROOT/packaging/Xeno.sln" "$PROJECT/Xeno.sln"

# A clean output directory (only this script writes it).
rm -rf "$OUT"; mkdir -p "$OUT"

run_editor() {
  local args=(--rendering-method forward_plus --audio-driver Dummy --path "$PROJECT" "$@")
  if command -v gamescope >/dev/null; then
    env XDG_DATA_HOME="$HOME_DIR/data" XDG_CONFIG_HOME="$HOME_DIR/config" XDG_CACHE_HOME="$HOME_DIR/cache" \
      gamescope --backend headless -w 640 -h 360 -W 640 -H 360 -- "$EDITOR" --display-driver x11 "${args[@]}"
  else
    env XDG_DATA_HOME="$HOME_DIR/data" XDG_CONFIG_HOME="$HOME_DIR/config" XDG_CACHE_HOME="$HOME_DIR/cache" "$EDITOR" "${args[@]}"
  fi
}

# The game assembly first, so the editor's autoloads and tool scripts load while it imports and exports.
dotnet build "$PROJECT/Xeno.csproj" -nologo -v q 2>&1 | tail -3
# Import first (a fresh checkout has no .godot/imported), then export. The editor exits non-zero on a failed export.
run_editor --import 2>&1 | tee "$ROOT/build/export/import.log" | grep -E "ERROR|error" | head -20 || true
run_editor --export-release "Linux" "$OUT/ProjectZenogias.x86_64" 2>&1 | tee "$ROOT/build/export/export.log" | tail -5
[ -x "$OUT/ProjectZenogias.x86_64" ] && [ -f "$OUT/ProjectZenogias.pck" ] && [ -d "$OUT/data_Xeno_linuxbsd_x86_64" ] || fail "export incomplete; see $ROOT/build/export/export.log"
if [ "$VALIDATION" = 1 ]; then
  # The validation build: the same executable, .NET data and native library (hard links), with the validation pack (the
  # shipped resources plus tests/) as its ProjectZenogias.pck. A release template takes no scene argument and no --main-pack, so
  # override.cfg next to the executable makes the boot validator the main scene; it launches the game's main scene
  # itself (--launch-scene=res://scenes/startup.tscn).
  VOUT=$OUT-validation; rm -rf "$VOUT"; mkdir -p "$VOUT"
  run_editor --export-pack "Linux validation" "$VOUT/ProjectZenogias.pck" 2>&1 | tee "$ROOT/build/export/export-validation.log" | tail -5
  [ -f "$VOUT/ProjectZenogias.pck" ] || fail "validation pack export failed; see $ROOT/build/export/export-validation.log"
  cp -al "$OUT/ProjectZenogias.x86_64" "$OUT/data_Xeno_linuxbsd_x86_64" "$VOUT/"
  for lib in "$OUT"/*.so; do [ -e "$lib" ] && cp -al "$lib" "$VOUT/"; done
  printf '[application]\nrun/main_scene="res://tests/validate_disc_title.tscn"\n' > "$VOUT/override.cfg"
fi

# The build's identity: what went in and what came out.
{
  echo "godot ${GODOT_VERSION}.stable.mono templates sha512=$TEMPLATES_SHA512"
  echo "editor sha256=$(sha256sum "$EDITOR" | cut -d' ' -f1)"
  echo "dotnet $(dotnet --version)"
  echo "source $(git -C "$ROOT" rev-parse HEAD 2>/dev/null || echo unknown)$(git -C "$ROOT" diff --quiet 2>/dev/null || echo -dirty)"
  (cd "$OUT" && find . -type f ! -name BUILD_INFO.txt | sort | xargs sha256sum)
} > "$OUT/BUILD_INFO.txt"
echo "export_linux: built $OUT ($(du -sh "$OUT" | cut -f1))"
