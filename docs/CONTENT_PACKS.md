# Community audiovisual packs

A ZIP contains `pack.json` and its referenced assets. Install through Settings →
Install pack, or `python3 import_pack.py pack.zip --output /path/to/user/packs`.
The installer validates paths, hashes and image/container formats and never
writes over original disc content. An existing pack ID is not overwritten.
Remove that pack before replacing it with another version.

```json
{
  "schema": 1,
  "id": "community-hd",
  "name": "Community HD presentation",
  "version": "1.0",
  "author": "Pack creator",
  "assets": {
    "title": {"file": "images/title.png"},
    "opening_movie": {"file": "movies/eldridge.ogv"},
    "stars_movie": {"file": "movies/stars.ogv"},
    "music/fixture": {"file": "music/fixture.ogg"}
  }
}
```

The installer fills `sha256` for each record; if supplied it must match. Enable
multiple packs in Settings. Later enabled entries win; moving an entry changes
priority. Disabling restores the next enabled override or original asset. Invalid
or missing packs are reported and ignored. Original events are never replaced
or executed from these audiovisual packs.

Current logical IDs are `boot_movie`, `opening_movie`, `stars_movie`, `title`,
`menu_new_game`, `menu_continue`, `menu_sound`, `menu_settings`, `menu_cursor`,
`menu_orb`, `menu_orb_selected`. `music/<id>`, `sound/<id>`, `graphics/<id>` and `fmv/<id>` are
namespaces for field integration; they only take effect when the corresponding
consumer requests that logical asset. Adding a music file does not invent a
music event in a scene which has none. Model replacement is not implemented yet.

Saved pack selection is read by the asset owner before its initial load. The
first title, movie and audio bindings therefore use the selected priority order
without loading and verifying the entire installation a second time.

Images use PNG; videos use Ogg/Theora, with Vorbis audio where applicable; music
and effects use Ogg/Vorbis. Music replacements loop from zero by default; sound
replacements play once. An audio record can specify `loop_start` in sample frames
and `sample_rate` (default44100), or `loop_start: null` for finite playback.
Each replacement supplies its own loop metadata rather than inheriting the
original recording's offsets. FMV playback follows the original logical timeline, independent
of the replacement's frame rate/resolution. Source-compatible4:3 framing is
retained. A video source can be prepared with FFmpeg, for example:

```sh
ffmpeg -i upgraded.mp4 -c:v libtheora -q:v 10 -c:a libvorbis -q:a 7 upgraded.ogv
```

Raw original disc/script assets are never bundled in a sample pack. The pack
creator supplies their own replacements and provenance. A pack is data only;
there is no executable/plugin hook or runtime opcode interpreter.

For the ignored playback fixtures used by `tests/validate_packs.gd`:

```sh
mkdir -p .cache/pack-fixtures
ffmpeg -nostdin -y -f lavfi -i color=c=blue:s=640x448:r=30:d=1 -f lavfi -i anullsrc=r=44100:cl=stereo -t 1 -c:v libtheora -c:a libvorbis .cache/pack-fixtures/movie.ogv
ffmpeg -nostdin -y -f lavfi -i anullsrc=r=44100:cl=stereo -t 1 -c:a libvorbis .cache/pack-fixtures/music.ogg
```
