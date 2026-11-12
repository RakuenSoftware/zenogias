# WoL branding

`wol.svg` is the existing WoL shield/sword emblem from `RakuenSoftware/X`'s
`icon.svg`, reused for the requested WoL startup logo. It is the one source of the
emblem; everything below is drawn from it. Original Xenogears logos come from the
user's local disc movie.

- `wol_splash.svg` -> `wol_splash.png` (1920x1080): the launch splash, the emblem over
  "Wol engine" on black. `project.godot` shows it as Godot's boot splash
  (`application/boot_splash/*`) in place of Godot's own splash; Godot reads the PNG
  straight from the file before any script runs, so it must stay a PNG.
- `wol_icon.png` (256x256): the window and taskbar icon (`application/config/icon`;
  on Wayland Godot sends it with xdg-toplevel-icon, on X11 as _NET_WM_ICON).

Regenerate both after changing `wol.svg` or the splash:

    rsvg-convert -w 1920 -h 1080 wol_splash.svg -o wol_splash.png
    rsvg-convert -w 256 -h 256 wol.svg -o wol_icon.png
