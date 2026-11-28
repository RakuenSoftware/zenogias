#!/bin/bash
# SPDX-License-Identifier: AGPL-3.0-only
# sbs.sh <ref image> <ours image> <out.png> [label] : side by side, both shown at 4:3 (640x480), ref left
magick \( "$1" -alpha off -resize 640x480! -gravity north -background black -splice 0x20 -fill white -pointsize 14 -annotate +0+2 "retail (longplay)" \) \
       \( "$2" -alpha off -resize 640x480! -gravity north -background black -splice 0x20 -fill white -pointsize 14 -annotate +0+2 "ours (disc path)" \) +append \
       \( -size 1280x24 xc:black -fill yellow -pointsize 15 -gravity center -annotate +0+0 "${4:-}" \) -append "$3"
