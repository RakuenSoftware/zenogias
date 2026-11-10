"""Disc 1 route segments S06-S09: desert sortie and border fleet, Kislev, Goliath Factory, the Thames.

Field ids are grouped by the route map (`DISC1_ROUTE.md`). A field is listed once its complete reachable
event script compiles and every asset its install needs converts (textures, sprite banks, special sprites,
script-selected rigs and their programs, audio resolution, movie ranges). The fields left out are named with
the first thing that still blocks them.
"""

# S06 Two-front operation (progress 87-99). Not yet: 180 (sprite bank 2 at x=960 selects pages past VRAM
# x=1024), 184 (rig 15 animation 6: absolute OP1D tracks on four bones with their own clocks, interrupted
# by shorter waits and repeated by OP32 while one is still running), 187 (texture strips cross their decoded
# source page).
S06_FIELDS=(172,173,174,175,176,177,178,179,181,182,183,185,186,188,189,190,191,192,193,275,276,277,284,517)
# S07 Kislev (progress 99-135). Not yet: 243 (a movie decoded into field textures; sprite instruction f1),
# 250 (sprite bank 2 past VRAM x=1024).
S07_FIELDS=tuple(field for field in range(194,260) if field not in (243,250))
# S08 Goliath Factory (progress 135-138). Not yet: 260 (sprite bank 2 past VRAM x=1024), 269 (rig 10
# animation 4, a relative kind-2 track).
S08_FIELDS=(261,262,263,264,265,266,267,268,270,271,279)
# S09 Adrift and the Thames (progress 138-148). Not yet: 296 (rig 18 OP64 stores a word at mecha +3e whose
# readers are not traced; rig 36 OP1A copies a VRAM rectangle, 8004495c), 311 (rig 30 animation 7, an OP1D
# track with selector 40h), 321 (card game: a variable texture upload operand and interacting texture
# animation regions).
S09_FIELDS=(286,297,298,308,309,310,312,313,314,315,316,317,318,319,320,322,323,324,325)
FIELDS=S06_FIELDS+S07_FIELDS+S08_FIELDS+S09_FIELDS

# Formations whose complete install converts, as (field, formation): the asset key is the launching field's, so a
# formation is installed once per field that starts it.
SCRIPTED_BATTLES=(
    # Nomad Fix Bot, provoked at the repair robot (actor 5) in the desert cave.
    (172,3),(173,3),
    # Sand Tripper pair on the second fleet deck (181 launches formations 1 and 3; 3 is not converted).
    (181,1),
    # Battling initiation rounds 1-3 (Leonardo, Heinrich, Vargas); rounds 4 and 5 (199:6, 199:7) are not.
    (199,3),(199,4),(199,5),
    # Rankar R.
    (224,14),
    # Reactor ship deck, scene entries 0-2 (formations 13, 12, 11); entries 3 and 4 (10, 8) are not converted.
    (245,13),(245,12),(245,11),
    # Gear dock.
    (252,3),
)
# Random encounters of the fields whose script arms them (F7). The desert cave table (172, 173, 175: weights 8, 8,
# 4, 2 for formations 0-3) still lacks formation 2 (Edelweiss: a Gear action references an absent pose), so a roll
# of 2 there stops with the missing-battle error. Formation 3 of 172 and 173 is installed as a scripted launch.
# The Gear dock (256, 257, 258: weights 1, 2, 1) lacks formation 2 (sprite effect c3 2f, 800bf730); 259's
# formations 8-10 are not converted.
RANDOM_BATTLES=((172,0),(172,1),(173,0),(173,1),(175,0),(175,1),(175,3),(256,0),(256,1),(257,0),(257,1),(258,0),(258,1))
BATTLES=SCRIPTED_BATTLES+RANDOM_BATTLES


def programs(disc):
    """The route programs of these fields, compiled as the other route fields are (party Fei and Citan)."""
    from .field_events import compile_disc_field
    return [compile_disc_field(disc,field,party=[0,2],reachable_only=True) for field in FIELDS]


def install_battles(disc,destination,*,audio_cache=None):
    from .battle_assets import BattleAssetImporter
    assets={}
    for field,formation in BATTLES:
        assets.update(BattleAssetImporter(disc,field,formation).install(destination,audio_cache=audio_cache))
    return assets
