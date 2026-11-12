# Community audiovisual packs

A pack is a ZIP holding `pack.json` and the pictures, movies and audio it names. Install it through Settings → Install
pack (`ContentPackInstaller`, `runtime/ContentPackInstaller.cs`). The installer checks every path stays inside the pack,
every key names an audiovisual asset (never event data or anything executable), every file is the format its key needs
(PNG, Ogg/Theora, Ogg/Vorbis) and fills each record's SHA-256 (a supplied one must match). It writes the pack to its own
folder under `user://packs/` and never touches the copied discs. An installed pack ID is not overwritten: remove the
pack before installing another version.

```json
{
  "schema": 1,
  "id": "community-hd",
  "name": "Community HD presentation",
  "version": "1.0",
  "author": "Pack creator",
  "assets": {
    "opening_movie": {"file": "movies/eldridge.ogv"},
    "stars_movie": {"file": "movies/stars.ogv"},
    "fmv/1.20": {"file": "movies/disc1-20.ogv"},
    "music/14": {"file": "music/14.ogg", "loop_start": 0}
  }
}
```

Enable several packs in Settings. Later enabled packs win; moving a pack changes the priority. Disabling a pack restores
the next enabled replacement or the disc's own. An invalid or missing pack is reported and ignored as a whole.

## How a pack binds

The game reads everything from the copied discs and asks the enabled packs for a replacement by logical name at the
moment it plays something (`XenogearsAssets.Replacement`):

- **Movies.** Every movie the game plays is a file of the disc's movie directory (0x19). Its logical name is
  `boot_movie` (disc 1 file 18), `opening_movie` (disc 1 file 15, Eldridge), `stars_movie` (disc 2 file 8, Star of
  Tears) or `fmv/DISC.FILE` for any other (`XenogearsAssets.MovieKey`). When the boot program, the title or a field's
  movie loop plays a replaced movie, the movie view (`MovieView.PlayDisc`) shows the pack's Ogg/Theora stream with its
  own audio in the picture's place; the disc stream still runs underneath, silent, so frames, cues, skips, seeks and the
  end follow the original timeline whatever the replacement's frame rate or length. The 4:3 framing is kept. Movies a
  field decodes into a texture (fe 67) are not replaced.
- **Music.** A piece the sound driver opens by number N (a field's music, a battle's, the title's) is replaced by
  `music/N`. The driver still opens and runs the original sequence at volume 0, so every script word that follows the
  music keeps its retail value; the replacement (`XenoMusicReplacement`) starts with it, follows its fades (0..127 over
  driver ticks at 240 Hz), is held and resumed with it (a map battle holds the map's piece) and stops with it. A
  replacement loops from zero by default; `loop_start` (sample frames, with `sample_rate`, default 44100) sets the loop
  point and `loop_start: null` plays it once. Each replacement carries its own loop metadata. The world map's own pieces
  are files of the map program, not numbered pieces, and are not replaced.
- The keys `title`, `menu_*`, `sound/<id>` and `graphics/<id>` are accepted and kept by the installer, but nothing on the
  disc path asks for them yet: the title, its load screen and the menus are drawn from the disc's own pictures by the
  original programs, and sound effects play from the driver's banks. A pack never invents an event: adding a music file
  does not add music to a scene that has none, and replacing a movie does not change when it plays (the title's attract
  rotation, Eldridge then Star of Tears, is unchanged).

Prepare a video with FFmpeg, for example:

```sh
ffmpeg -i upgraded.mp4 -c:v libtheora -q:v 10 -c:a libvorbis -q:a 7 upgraded.ogv
```

Raw original disc data is never bundled in a pack; the pack creator supplies their own replacements and provenance.

`tests/validate_packs.tscn -- --media=DIR --root=DIR` builds two fixture packs, installs them into the scratch `DIR`
(never the player's packs) and checks ordering, refusal of event keys, the movie view's replacement over the disc
timeline and music 14's replacement through the sound service. Its media (`movie.ogv`, `music.ogg`) can be made with:

```sh
ffmpeg -nostdin -y -f lavfi -i color=c=blue:s=640x448:r=30:d=2 -f lavfi -i anullsrc=r=44100:cl=stereo -t 2 -c:v libtheora -c:a libvorbis DIR/movie.ogv
ffmpeg -nostdin -y -f lavfi -i sine=frequency=440:sample_rate=44100 -t 2 -c:a libvorbis DIR/music.ogg
```
