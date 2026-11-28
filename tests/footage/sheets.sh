#!/bin/bash
# SPDX-License-Identifier: AGPL-3.0-only
# sheets.sh <idx dir> <out prefix> <seconds per thumb> : labelled 10x10 contact sheets
cd "$1"; step=$3; n=$(ls i*.jpg | wc -l)
for ((s=0; s*100<n; s++)); do
  args=()
  for ((i=s*100+1; i<=s*100+100 && i<=n; i++)); do
    f=$(printf i%04d.jpg $i); t=$(( (i-1)*step ))
    args+=(-label "$(printf %d:%02d:%02d $((t/3600)) $(((t%3600)/60)) $((t%60)))" "$f")
  done
  montage "${args[@]}" -tile 10x10 -geometry +1+1 -pointsize 10 "$2$s.jpg"
done
