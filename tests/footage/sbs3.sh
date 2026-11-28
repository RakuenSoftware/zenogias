#!/bin/bash
# SPDX-License-Identifier: AGPL-3.0-only
# sbs3.sh <ours> <oracle> <retail> <out.png> [label] : ours | retail window oracle | retail footage, each at 4:3 (640x480)
P() { magick "$1" -alpha off -resize 640x480! -gravity north -background black -splice 0x20 -fill white -pointsize 14 -annotate +0+2 "$2" png:-; }
magick <(P "$1" "ours (disc path)") <(P "$2" "retail routines (unicorn oracle)") <(P "$3" "retail (longplay)") +append \
       \( -size 1920x24 xc:black -fill yellow -pointsize 15 -gravity center -annotate +0+0 "${5:-}" \) -append "$4"
