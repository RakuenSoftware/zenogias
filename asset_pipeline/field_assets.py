"""Offline conversion of original field models/textures/walkmeshes to native scene data.

Noah's MIT field/model loaders are the format reference. Runtime rendering uses
ordinary Godot mesh/material/collision primitives through the shared WoL engine.
"""
import hashlib
import json
import math
from pathlib import Path
import struct
import numpy as np
from PIL import Image
from .xenogears_disc import unpack

# S01 Yggdrasil rooms beyond the first visits (278/280/281/287/293 are already
# on the route) and S02 Bart's Lair, entered after field 73 sets progress 54.
# Field 290 (bridge) carries the 'Franz Collection' (actor 19 script 2): a random
# sound from the resident sequence. The script draws again for 0, 300, 335..350,
# 408 and 409, exactly the sounds whose sample banks no bridge load supplies
# (sound 300 -> bank 198), so they are never played (narrow_variable_sounds).
YGGDRASIL_FIELDS=(282,288,289,290,291,292,295,299,301,302,304)
LAIR_FIELDS=(74,75,76,77,78,79,80,81,82,83,84)


# Segment S03 (Bledavik, festival and tournament) fields whose scripts and assets convert and that load and run
# idle from an earned campaign (tests/validate_field_load.tscn). See field_events.VERIFIED_FIELDS for the rest.
# 147 (assault planning, entered at 1 from 130): actor 23 script 1 polls actor 8's surface material in a loop with no
# yielding instruction (pc 0794..0839, back-jump 01 9407); like retail (800a2030 -> 800a1ec8 with limit 8) it runs
# 8 instructions a frame under the per-actor instruction budget (FieldEventCompiler.meter_instructions).
S03_FIELDS=(103,104,105,106,107,108,109,110,111,112,113,114,115,116,117,118,119,120,121,122,123,124,125,126,127,128,130,131,147,148,149,305,306,307)


# Disc 1 after the Thames, route segments S10 to S17 of the disc 1 route, whose event scripts compile with no
# rejected slot and whose field assets install with no gap. Left out: 488 (debug dialogue past the message block),
# 489 (movie parameters from variables), 490 (the title field), 496-500 and 503 (Gear boost jump), 514 (the retail
# sound driver refuses to load field sample bank 189 beside the resident banks for its sounds 178 and 181:
# 80037fd8 -> 1f).
LATE_DISC1_FIELDS=(326,327,328,329,330,331,332,333,334,335,336,337,338,339,340,341,342,343,344,345,346,347,348,349,350,351,352,353,354,355,356,357,358,359,360,361,362,363,364,365,366,367,368,369,370,371,372,373,374,375,376,377,378,379,380,381,382,383,384,385,386,387,388,405,406,407,408,409,410,412,413,414,415,416,417,418,419,420,421,422,423,424,425,426,427,428,429,430,431,432,433,434,435,436,437,438,439,440,441,442,443,444,445,446,447,448,449,450,451,452,453,454,455,456,459,460,461,462,463,464,465,466,470,471,472,473,474,475,476,477,478,479,480,481,482,484,485,486,487,492,151,163,303,483,494,495,501,502,504,506,507,508,509,510,511,512,513,516,518,519,520,521,522,523,524,526,527,528,529,530,531,532,533,534,535,536,537,538,539,540,541,542,543,544,545,546,547,548,549,550,551,552,553,554,555,556,557,558,559,560,561,562,563,564,565,566,567,568,569,570,571,572,574,575,576,577,578,580,581,582,583,584,585,586,587,588,589,590,591,592,593,594,595,596,597,598,599,600,601,602,603,604,605,606,607,608,609,610,611,457,458,467,468,469,283,411,491,505,525,573,579)
# Their rigs carry field mecha commands with no converted handler, which a lost guard (92639f6) used to skip as
# two bytes: rig 18 (326, 335) and rig 67 (491) OP64, which stores a word at mecha +3e (801e5868) whose readers
# (801dd4f0, 801dd8e4, 801dd954) are not traced; rig 36 (456) OP1A, a VRAM rectangle copy (801e44e4 -> 8004495c).
LATE_DISC1_FIELDS=tuple(field for field in LATE_DISC1_FIELDS if field not in (326,335,456,491))
# (field, formations) of those fields whose every reachable formation converts; the first is the one the
# importer opens. Each field's formation table is installed under its own key, as the route's earlier fields.
# None yet. Every Aquvy on-foot formation scans complete except for party and effect programs: Bart's (f9, ec)
# and Rico's (90) on-foot attack drawings, which the Aquvy library holds, and the enemy-side gaps listed in the
# s10s17 lane hand-off (effect c3/2f, 88, TMD primitive forms of sets 25 and 50).
LATE_DISC1_BATTLES=()


class FieldAssetImporter:
    @classmethod
    def install_party_drawings(cls,disc,destination,identities=range(12)):
        """Install the on-foot drawing bank of each party identity.

        Retail 0x8001ad4c/0x8008a7dc address directory 4 at identity+5
        (one-based files) for every identity a party slot can hold: the eleven
        character records and identity 11, the field guest Margie.
        """
        from .character_assets import CharacterAssetImporter,SPECIAL_ANIMATION_LAYERS
        assets={}
        for character in identities:
            if character not in range(12):raise ValueError('Invalid party identity.')
            identifier='fei' if character==0 else 'citan' if character==2 else f'party-{character}'
            assets.update(CharacterAssetImporter(unpack(disc.file(disc.dirs[4]+character+3))).install(destination,identifier))
        return assets

    @classmethod
    def install_intro(cls, disc, destination, *, audio_cache=None):
        """Install the opening through Blackmoon Forest and Dazil privately.

        Publish native catalogs for the opening, scripted Gear battle and verified
        village fields. Unsupported source commands remain installation errors.
        """
        import tempfile
        from .character_assets import CharacterAssetImporter,SPECIAL_ANIMATION_LAYERS
        from .field_events import compile_disc_field
        from .text import DialogueFontImporter, DialoguePortraitImporter
        from .rig_assets import RigAssetImporter
        from .battle_assets import BattleAssetImporter,CAVE_FIELDS
        from .shop_assets import ShopAssetImporter
        from .audio_assets import AudioAssetImporter
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        assets = {}; audio_cache = {} if audio_cache is None else audio_cache
        font = DialogueFontImporter.export(disc,destination)
        assets.update(DialoguePortraitImporter.install(disc,destination))
        assets.update(ShopAssetImporter(disc).install(destination))
        from .main_menu import MainMenuImporter
        assets.update(MainMenuImporter(disc).install(destination))
        for key,filename in [('font.dialogue','dialogue-font.json'),('graphics/dialogue.font','dialogue-font.png')]:
            assets[key] = dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
        with tempfile.TemporaryDirectory(prefix='xeno-fields-') as temporary:
            temporary = Path(temporary)
            assets.update(cls.install_fields(disc,destination,(4,2,3,14,13,1,5,6,7,8,9,10,11,12,15,16,17,18,19,20,21,22,25,23,27,28,24,26,29,30,31,32,33,34,35,36,37,38,39,40,45,49,50,53,54,55,63,56,515,287,280,278,60,58,57,59,61,62,72,281,*CAVE_FIELDS,71,293,*YGGDRASIL_FIELDS,*LAIR_FIELDS,*S03_FIELDS)))
            from . import route_s06_s09
            assets.update(cls.install_fields(disc,destination,route_s06_s09.FIELDS))
            from .castle_nisan_route import FIELDS as castle_nisan_fields,FIELD_PARTIES as castle_nisan_parties,BATTLES as castle_nisan_battles
            assets.update(cls.install_fields(disc,destination,castle_nisan_fields))
            assets.update(cls.install_party_drawings(disc,destination))
            assets.update(BattleAssetImporter(disc,2,1).install(destination))
            from .worldmap_assets import WorldMapAssetImporter
            assets.update(WorldMapAssetImporter.install_packages(disc,destination))
            assets.update(WorldMapAssetImporter(disc).install(destination,audio_cache=audio_cache))
            assets.update(WorldMapAssetImporter(disc).install(destination,configuration=1,audio_cache=audio_cache))
            programs = [compile_disc_field(disc,4)]+[compile_disc_field(disc,field,initial_progress=progress,party=disc.initial_campaign_state()['party'] if field in (2,14) else [0],reachable_only=True) for field,progress in [(2,3),(14,3),(14,7),(13,6),(13,7),(1,6),(1,7),(5,None),(6,None),(7,None),(8,None),(10,7),(11,7),(17,7)]]
            # Keep the opening's specialized profiles, and install complete
            # native room scripts for persistent story progress on this route.
            initial_party=disc.initial_campaign_state()['party']
            programs += [compile_disc_field(disc,field,party=initial_party if field==3 else [0],reachable_only=True) for field in (1,2,3,9,10,11,12,15,16,17,18,19,20,21,22,25,23,27,28,24,26)]
            programs += [compile_disc_field(disc,field,party=[0,2],reachable_only=True) for field in (29,30,31,32,33,34,35,36,37,38,39,40,45,49,50,53,54,55,63,56,515,287,280,278,60,58,57,59,61,72,281,*CAVE_FIELDS,71,293,*YGGDRASIL_FIELDS,*LAIR_FIELDS,*S03_FIELDS)]
            programs.append(compile_disc_field(disc,62,initial_progress=43,party=[0,2],reachable_only=True))
            programs += route_s06_s09.programs(disc)
            programs += [compile_disc_field(disc,field,party=list(party),reachable_only=True) for field,party in castle_nisan_parties]
            special_resources={command['args']['asset'] for program in programs for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.special_animation'}
            for resource in sorted(special_resources):
                assets.update(CharacterAssetImporter(disc.file(disc.dirs[4]+0x77a+resource-2),drawing_layers=SPECIAL_ANIMATION_LAYERS).install(destination,f'special-{resource}'))
            field_rigs={}
            for program in programs:
                bindings={};animations=[]
                for flow in program['catalog']:
                    for node in flow['nodes'].values():
                        for edge in node['transitions']:
                            for command in edge.get('commands',[]):
                                args=command.get('args',{})
                                if command['type']=='actor.rig':
                                    resource=int(args['asset']);field_rigs.setdefault(resource,set());bindings.setdefault(args['actor'],set()).add(resource)
                                elif command['type']=='rig.animation':animations.append(args)
                for args in animations:
                    resources=bindings.get(args['actor'],set())
                    for resource in resources:field_rigs[resource].add(int(args['animation']))
            for resource,animations in sorted(field_rigs.items()):
                rig=RigAssetImporter(disc,resource)
                available=rig.parts(rig.data2[-2])
                rig.animation_ids=tuple(sorted(set(rig.animation_ids)|{animation for animation in animations if animation+1<len(available) and available[animation+1]}))
                assets.update(rig.install(destination))
            for program in programs:
                if program['errors']:raise ValueError(f"Unconverted installed field events: {program['source']['field']}: {program['errors']}")
                field,progress = program['source']['field'],program['source']['initial_progress']
                suffix = '' if progress is None else f'.{progress}'
                filename = f'field-{field}-events{suffix}.json'
                data = (json.dumps(program,separators=(',',':'))+'\n').encode()
                (destination/filename).write_bytes(data)
                assets[f'field.{field}.events{suffix}'] = dict(file=filename,sha256=hashlib.sha256(data).hexdigest(),source=program['source'])
            requests = {(command['type'].split('.')[0],int(command['args']['asset']))
                        for program in programs for flow in program['catalog'] for node in flow['nodes'].values()
                        for edge in node['transitions'] for command in edge.get('commands',[])
                        if str(command['args'].get('asset','')).isdigit() and ((command['type']=='music.play' and int(command['args']['asset'])!=255) or (command['type']=='sound.play' and int(command['args']['asset'])!=0))}
            requests.update(tuple(request) for program in programs for request in program.get('audio_requests',[]))
            # Room 20 also contains later-disc scenes under entry IDs 2/3.
            # This route reaches its normal upstairs entrances 0/1; retain the
            # source graph without importing those unrelated late-game movies.
            # Field 290 actor 30 script 1 (entry 7, set by its script 0 at
            # 0x1ae3) is the Yggdrasil bridge explosion with Billy that leaves
            # for field 618: no disc-1 field changes to 290 entry 7. Its fe60
            # asks file 5 frames 1-537; disc 1's file 5 holds 263 frames and
            # disc 2's 540. The movie module (FAT file 19 at 801d3000) only
            # ends at the requested frame number (801d401c..801d4050) and its
            # CdlReadS (801d42d4) runs on past the file into the next STR
            # (disc 1 file 6 restarts at frame 1), so the scene needs disc 2.
            other_disc={(290,'field.290.actor.30.script.1')}
            movies={command['args']['asset']:command['args']
                    for program in programs if program['source']['field']!=20
                    for flow in program['catalog'] if (program['source']['field'],flow['id']) not in other_disc
                    for node in flow['nodes'].values()
                    for edge in node['transitions'] for command in edge.get('commands',[])
                    if command['type']=='movie.play' and command['args']['asset'].startswith('fmv/')}
            for asset,args in sorted(movies.items()):
                assets[asset]=disc.install_movie(destination/(asset.replace('/','-')+'.ogv'),args['file_number'],
                    first_frame=args.get('first_frame',1),final_frame=args.get('frames') or None,sector_offset=args.get('sector_offset',0))
            assets.update(BattleAssetImporter(disc,2,2).install(destination,audio_cache=audio_cache))
            assets.update(BattleAssetImporter(disc,2,3).install(destination,audio_cache=audio_cache))
            mountain_battles=BattleAssetImporter(disc,15,0)
            assets.update(mountain_battles.install(destination,audio_cache=audio_cache,encounters=tuple(index for index,weight in enumerate(mountain_battles.encounter_weights) if weight)))
            for field,scripted in ((22,(8,9)),(23,(14,)),(24,())):
                forest_battles=BattleAssetImporter(disc,field,0)
                encounters=tuple(sorted(set(scripted)|{index for index,weight in enumerate(forest_battles.encounter_weights) if weight}))
                assets.update(forest_battles.install(destination,audio_cache=audio_cache,encounters=encounters))
            assets.update(BattleAssetImporter(disc,24,15).install(destination,audio_cache=audio_cache))
            assets.update(BattleAssetImporter(disc,54,0).install(destination,audio_cache=audio_cache))
            assets.update(BattleAssetImporter(disc,55,1).install(destination,audio_cache=audio_cache))
            desert_battles=BattleAssetImporter(disc,53,0)
            assets.update(desert_battles.install(destination,audio_cache=audio_cache,encounters=tuple(index for index,weight in enumerate(desert_battles.encounter_weights) if weight)))
            for field,encounters in ((58,(0,1,2)),(57,(0,1,2,3))):
                assets.update(BattleAssetImporter(disc,field,0).install(destination,audio_cache=audio_cache,encounters=encounters))
            assets.update(BattleAssetImporter(disc,62,2).install(destination,audio_cache=audio_cache))
            for field in CAVE_FIELDS:
                encounters=BattleAssetImporter(disc,field,0)
                for formation,weight in enumerate(encounters.encounter_weights):
                    if formation and weight:assets.update(BattleAssetImporter(disc,field,formation).install(destination,audio_cache=audio_cache))
            for field,formation in castle_nisan_battles:assets.update(BattleAssetImporter(disc,field,formation).install(destination,audio_cache=audio_cache))
            # Field 70's script plays the Calamity (battle 15) after main power.
            assets.update(BattleAssetImporter(disc,70,15).install(destination,audio_cache=audio_cache))
            # Field 131 launches the first tournament round (Gonzalez) itself.
            assets.update(BattleAssetImporter(disc,131,0).install(destination,audio_cache=audio_cache))
            # Disc 1 after the Thames: the fields of S10 to S17 that convert completely.
            assets.update(cls.install_late_disc1(disc,destination,audio_cache=audio_cache))
            assets.update(route_s06_s09.install_battles(disc,destination,audio_cache=audio_cache))
            cinematic=json.loads((destination/assets['battle.2.1.cinematic']['file']).read_text())
            requests.update(tuple(request) for request in cinematic['audio_requests'])
            # The title field takes music 14 when it starts after a lost battle (8007908c).
            requests.add(('music',14))
            assets.update(AudioAssetImporter.install(disc,destination,requests,cache=audio_cache))
        return assets

    @classmethod
    def install_late_disc1(cls, disc, destination, fields=None, *, audio_cache=None, battles=True):
        """Install the disc 1 fields after the Thames (route segments S10 to S17) whose events convert.

        The same stages as `install_intro` for its field list: drawings and textures, the complete event
        program (reachable slots), script-selected special animations and rigs, music, sounds and movies.
        """
        import tempfile
        from .character_assets import CharacterAssetImporter,SPECIAL_ANIMATION_LAYERS
        from .field_events import compile_disc_field
        from .rig_assets import RigAssetImporter
        from .audio_assets import AudioAssetImporter
        fields=LATE_DISC1_FIELDS if fields is None else tuple(fields)
        destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        assets=cls.install_fields(disc,destination,fields)
        programs=[compile_disc_field(disc,field,party=[0,2],reachable_only=True) for field in fields]
        for program in programs:
            if program['errors']:raise ValueError(f"Unconverted installed field events: {program['source']['field']}: {program['errors']}")
        commands=[(edge,command) for program in programs for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        for resource in sorted({command['args']['asset'] for _,command in commands if command['type']=='actor.special_animation'}):
            assets.update(CharacterAssetImporter(disc.file(disc.dirs[4]+0x77a+resource-2),drawing_layers=SPECIAL_ANIMATION_LAYERS).install(destination,f'special-{resource}'))
        field_rigs={}
        for program in programs:
            bindings={};animations=[]
            for flow in program['catalog']:
                for node in flow['nodes'].values():
                    for edge in node['transitions']:
                        for command in edge.get('commands',[]):
                            if command['type']=='actor.rig':
                                resource=int(command['args']['asset']);field_rigs.setdefault(resource,set());bindings.setdefault(command['args']['actor'],set()).add(resource)
                            elif command['type']=='rig.animation':animations.append(command['args'])
            for args in animations:
                for resource in bindings.get(args['actor'],()):field_rigs[resource].add(int(args['animation']))
        for resource,animations in sorted(field_rigs.items()):
            rig=RigAssetImporter(disc,resource)
            available=rig.parts(rig.data2[-2])
            rig.animation_ids=tuple(sorted(set(rig.animation_ids)|{animation for animation in animations if animation+1<len(available) and available[animation+1]}))
            assets.update(rig.install(destination))
        for program in programs:
            field=program['source']['field'];filename=f'field-{field}-events.json'
            data=(json.dumps(program,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(data)
            assets[f'field.{field}.events']=dict(file=filename,sha256=hashlib.sha256(data).hexdigest(),source=program['source'])
        requests={(command['type'].split('.')[0],int(command['args']['asset'])) for _,command in commands
                  if str(command['args'].get('asset','')).isdigit() and ((command['type']=='music.play' and int(command['args']['asset'])!=255) or (command['type']=='sound.play' and int(command['args']['asset'])!=0))}
        requests.update(tuple(request) for program in programs for request in program.get('audio_requests',[]))
        movies={command['args']['asset']:command['args'] for _,command in commands if command['type']=='movie.play' and command['args']['asset'].startswith('fmv/')}
        for asset,args in sorted(movies.items()):
            assets[asset]=disc.install_movie(destination/(asset.replace('/','-')+'.ogv'),args['file_number'],
                first_frame=args.get('first_frame',1),final_frame=args.get('frames') or None,sector_offset=args.get('sector_offset',0))
        assets.update(AudioAssetImporter.install(disc,destination,requests,cache=audio_cache))
        if battles:
            from .battle_assets import BattleAssetImporter
            from .battle_parties import MountedPartyChoice,story_roster
            for field,formations in LATE_DISC1_BATTLES:
                if field not in fields:continue
                # A mounted story fight (a fixed party or one linked per ordering) is installed one formation at a time.
                if isinstance(story_roster(field,formations[0]),MountedPartyChoice) or getattr(story_roster(field,formations[0]),'mounted',False):
                    for formation in formations:assets.update(BattleAssetImporter(disc,field,formation).install(destination,audio_cache=audio_cache))
                else:assets.update(BattleAssetImporter(disc,field,formations[0]).install(destination,audio_cache=audio_cache,encounters=formations))
        return assets

    @classmethod
    def install_fields(cls, disc, destination, fields):
        """Convert selected fields and their complete original sprite banks."""
        import tempfile
        from .character_assets import CharacterAssetImporter,SPECIAL_ANIMATION_LAYERS
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-fields-') as temporary:
            temporary = Path(temporary)
            for field in fields:
                folder = temporary / str(field)
                importer = cls(disc, field)
                document = importer.export(folder)
                for gear,identifier in document.get('gear_assets',{}).items():
                    key='character.'+identifier
                    if key not in assets:
                        bank=unpack(disc.file(disc.dirs[4]+int(gear)+0x10+3));animations=(0,1,2,3,4,6,9)
                        # Animation 4 is the fe ae launch. Gear 6's steps its fifth
                        # view from table frame 54 past the bank's 55 drawings; that
                        # bank installs without a launch, which the runtime then
                        # rejects explicitly.
                        try:CharacterAssetImporter(bank).export(temporary/'launch-probe',(4,))
                        except ValueError as error:
                            if str(error)!='Sprite frame index out of bounds.':raise
                            animations=(0,1,2,3,6,9)
                        assets.update(CharacterAssetImporter(bank).install(destination,identifier,animations))
                banks = importer.component(0x13c)
                count = struct.unpack_from("<I",banks)[0]
                offsets = list(struct.unpack_from(f"<{count}I",banks,4))+[len(banks)]
                for bank in range(count):
                    origin = struct.unpack_from("<2h",importer.bundle,bank*8)
                    character = CharacterAssetImporter(banks[offsets[bank]:offsets[bank+1]],np.asarray(importer.vram,dtype=np.uint16).reshape(512,1024),origin,model_context=importer,page_origins=importer.sprite_page_tables.get(bank))
                    assets.update(character.install(destination,f"field-{field}-{bank}"))
                    palette_count,variants=struct.unpack_from('<2H',character.data,character.palette)
                    if variants>15 or character.palette+4+palette_count*(variants+1)*32>len(character.data):raise ValueError('Invalid field sprite palette variants.')
                    for variant in range(1,variants+1):
                        character.palette_variant=variant
                        character.images.clear()
                        assets.update(character.install(destination,f"field-{field}-{bank}-variant-{variant}"))
                document['textures'] = {}
                for image in sorted(folder.glob('*.png')):
                    key = f'graphics/field.{field}.{image.stem}'
                    filename = f'field-{field}-{image.name}'
                    (destination / filename).write_bytes(image.read_bytes())
                    assets[key] = dict(file=filename, sha256=hashlib.sha256(image.read_bytes()).hexdigest())
                    document['textures'][image.stem] = key
                # Live-composed VRAM words and texture movie frames (export_vram).
                for blob in sorted(folder.glob('*.gz')):
                    key = f'data/field.{field}.{blob.stem}'
                    filename = f'field-{field}-{blob.name}'
                    (destination / filename).write_bytes(blob.read_bytes())
                    assets[key] = dict(file=filename, sha256=hashlib.sha256(blob.read_bytes()).hexdigest())
                    document.setdefault('data', {})[blob.stem] = key
                filename = f'field-{field}.json'
                data = (json.dumps(document, separators=(',', ':')) + '\n').encode()
                (destination / filename).write_bytes(data)
                key = f'field.{field}'
                assets[key] = dict(file=filename, sha256=hashlib.sha256(data).hexdigest(), source=document['source'])
        return assets

    def __init__(self, disc, field):
        self.disc, self.field = disc, field
        self.bundle = disc.field(field)
        self.vram = [0] * (1024 * 512)
        self.textures = {}

    def component(self, offset):
        return unpack(self.bundle[struct.unpack_from('<I', self.bundle, offset)[0]:])

    # Retail 800776fc..80077754 uploads the eight shared TIMs through 80070340
    # with the rows of 800adc44: pixel x,y, palette x,y and a palette
    # width,height that replace the TIM's own rectangle size when nonzero.
    # Image 4 stores a 16x16 palette block but only its first row is
    # transferred (16,1); uploading all sixteen would overwrite rows 245..259
    # at x 256, the compass letter palette (image 2, row 245) among them.
    SHARED_PLACEMENTS=((672,448,0,251,0,0),(640,480,256,243,16,1),(668,448,256,245,0,0),(640,448,256,242,0,0),
                       (640,496,256,244,16,1),(960,320,256,247,16,1),(664,448,256,246,16,1),(648,448,256,246,16,1))

    def load_textures(self, data=None):
        if data is None:
            # The shared compass bundle also owns the field particle atlas. These
            # uploads precede map-specific uploads in the original field loader.
            common = self.disc.file(self.disc.dirs[4]+0xa7-2)
            for index,(ix,iy,cx,cy,cw,ch) in enumerate(self.SHARED_PLACEMENTS):
                base = struct.unpack_from('<I',common,4+index*4)[0]
                magic,flags = struct.unpack_from('<2I',common,base)
                if magic!=16:raise ValueError('Invalid shared field TIM.')
                offset = base+8
                for palette in ([True,False] if flags&8 else [False]):
                    size,x,y,width,height = struct.unpack_from('<I4H',common,offset)
                    if size!=12+2*width*height:raise ValueError('Invalid shared field texture bounds.')
                    x,y = (cx,cy) if palette else (ix,iy)
                    # 800703e8/80070400 replace the palette rectangle's size
                    # before LoadImage, which then takes that many words
                    # from the start of the stored block.
                    stored = width*height
                    if palette:width,height = cw or width,ch or height
                    if x+width>1024 or y+height>512 or width*height>stored:raise ValueError('Invalid shared field texture bounds.')
                    for row in range(height):
                        start = (y+row)*1024+x
                        self.vram[start:start+width] = struct.unpack_from(f'<{width}H',common,offset+12+row*width*2)
                    offset+=size
            data = self.disc.file(self.disc.dirs[4] + 183 + self.field * 2)
        offset = 0
        while offset + 28 <= len(data):
            kind, x, y, mx, my, width, height = struct.unpack_from('<H2x6H', data, offset)
            chunks = struct.unpack_from('<H', data, offset + 18)[0]
            if not width or not height:
                break
            if kind not in (0x1200, 0x1201) or width > 1024 or height > 1024 or chunks > 1024:
                raise ValueError(f'Unrecognized field texture upload at {offset:#x}')
            # Height is rows per transfer sector, not the image height. A
            # one-word-wide strip can advertise 1024 rows while uploading 24.
            heights = struct.unpack_from(f'<{chunks}H', data, offset + 28)
            offset += (28 + chunks * 2 + 2047) & ~2047
            for h in heights:
                if h > height or width*h*2>2048 or x + mx + width > 1024 or y + my + h > 512:
                    raise ValueError('Field texture upload out of VRAM bounds.')
                for row in range(h):
                    start = (y + my + row) * 1024 + x + mx
                    self.vram[start:start + width] = struct.unpack_from(f'<{width}H', data, offset + row * width * 2)
                y += h
                offset += (width * h * 2 + 2047) & ~2047
        self.texture_words = np.asarray(self.vram, dtype=np.uint16).reshape(512, 1024)

    def upload_tim(self, file, x, y, clut):
        """Apply field instruction FE77 to the decoded VRAM words.

        US80070340: directory-4 file 0x7fb+file is a TIM. Its pixels go to
        (x,y); a palette goes to (0,0xe8+clut), or stays at the TIM's own
        rectangle when clut is 0xff. Returns the written rectangles, pixels first.
        """
        tim=self.disc.file(self.disc.dirs[4]+0x7fb+file-2)
        if len(tim)<20 or struct.unpack_from('<I',tim)[0]!=16:raise ValueError('A field texture upload is not a TIM.')
        flags=struct.unpack_from('<I',tim,4)[0];offset=8;written=[]
        if flags&~0xb or flags&3==3:raise ValueError('Unsupported field texture upload format.')
        for palette in ((True,False) if flags&8 else (False,)):
            if offset+12>len(tim):raise ValueError('Truncated field texture upload.')
            size,left,top,width,height=struct.unpack_from('<I4H',tim,offset)
            if palette:
                if clut!=0xff:left,top=0,0xe8+clut
            else:left,top=x,y
            if size!=12+2*width*height or offset+size>len(tim) or not width or not height or left+width>1024 or top+height>512:raise ValueError('Invalid field texture upload bounds.')
            self.texture_words[top:top+height,left:left+width]=np.frombuffer(tim,dtype='<u2',count=width*height,offset=offset+12).reshape(height,width)
            written.append((left,top,width,height));offset+=size
        return tuple(reversed(written))

    def screen_picture(self, file):
        """Decode the screen picture a field instruction FE77 uploads to (704,256).

        US800a663c draws VRAM (704,256,320,224) as five 64-wide 16-bit columns
        after US800a5774 has set bit 15 of every word, so every pixel blends
        and the picture has no transparent colour. Each 5-bit channel c is
        stored as (c<<3)|(c>>2), a round trip through c=byte>>3.
        """
        tim=self.disc.file(self.disc.dirs[4]+0x7fb+file-2)
        if len(tim)<20 or struct.unpack_from('<2I',tim)!=(16,2):raise ValueError('A screen picture upload is not a 16-bit TIM.')
        size,_,_,width,height=struct.unpack_from('<I4H',tim,8)
        if (width,height)!=(320,224) or size!=12+2*width*height or 8+size>len(tim):raise ValueError('A screen picture upload does not fill the 320x224 picture.')
        words=np.frombuffer(tim,dtype='<u2',count=width*height,offset=20).reshape(height,width)
        pixels=np.empty((height,width,3),dtype=np.uint8)
        for channel,shift in enumerate((0,5,10)):
            value=(words>>shift)&31;pixels[:,:,channel]=(value<<3)|(value>>2)
        return Image.fromarray(pixels,'RGB')

    @staticmethod
    def scale_palette(words, factor):
        """Scale 15-bit colours as field instruction FEDD does.

        US80026f44: each 5-bit channel becomes (channel*min(factor,32))>>5
        (GTE GPF with IR0=factor<<7). A non-zero word whose colour scales to
        zero keeps red 1, so it never turns into transparent zero; bit 15 stays.
        """
        words=np.asarray(words,dtype=np.uint16);scale=min(int(factor),32);result=np.zeros_like(words)
        if scale<0:raise ValueError('Invalid palette scale.')
        for shift in (0,5,10):result|=((((words>>shift)&31).astype(np.uint32)*scale)>>5).astype(np.uint16)<<shift
        result[(words!=0)&(result==0)]=1
        return result|(words&0x8000)

    @staticmethod
    def atomic_texture_runs(program):
        """Group e1 copies that execute in one script step.

        Returns {patch: run} where run is the ordered tuple of fixed-operand
        texture patches reached through single unconditional edges that carry
        only one textures.patch command each.
        """
        edges={}
        for flow in program['catalog']:
            for name,node in flow['nodes'].items():
                for edge in node['transitions']:
                    commands=edge.get('commands',[])
                    if len(commands)==1 and commands[0]['type']=='textures.patch' and 'patch' in commands[0]['args'] and not commands[0].get('args_from'):
                        edges[(flow['id'],name)]=(commands[0]['args']['patch'],edge.get('to'),len(node['transitions'])==1 and not edge.get('when'))
        runs={};starts=set(edges)-{(key[0],target) for key,(_,target,_) in edges.items()}
        for start in starts:
            run=[];key=start
            while key in edges:
                patch,target,single=edges[key];run.append(patch)
                if not single:break
                key=(key[0],target)
            for patch in run:
                if patch in runs and runs[patch]!=tuple(run):raise ValueError('A texture copy belongs to two different script steps.')
                runs[patch]=tuple(run)
        return runs

    def compose_texture_runs(self,texture,groups,runs,operations,clean_words,originals):
        """Whole pictures for runs that rewrite every rectangle this picture reads, or None."""
        targets=set(groups);patches={patch for members in groups.values() for patch in members}
        if not all(patch in runs for patch in patches):return None
        for patch in patches:
            if not targets<={target for target,members in groups.items() for member in members if member in runs[patch]}:return None
        composed={};saved_words,saved_textures=self.texture_words,self.textures
        try:
            for run in {runs[patch] for patch in patches}:
                self.texture_words=clean_words.copy()
                for patch in run:
                    operation=operations[patch]
                    if not isinstance(operation,bytes) or operation[0]!=0xe1:raise ValueError('A composed texture run holds an upload.')
                    sx,sy,width,height,dx,dy=struct.unpack_from('<6H',operation,1)
                    if sx+width>1024 or dx+width>1024 or sy+height>512 or dy+height>512:raise ValueError('Texture animation exceeds its atlas.')
                    self.texture_words[dy:dy+height,dx:dx+width]=self.texture_words[sy:sy+height,sx:sx+width].copy()
                self.textures={}
                _,status,clut,*region=texture.split('-')
                if region and region[0]=='atlas':self.texture(int(status,16),int(clut,16),layout=self.texture_layouts[texture])
                else:self.texture(int(status,16),int(clut,16),tuple(map(int,region)) if region else None)
                image=self.textures[texture]
                for patch in run:
                    if patch in patches:composed[patch]=image
        finally:self.texture_words,self.textures=saved_words,saved_textures
        return composed

    @staticmethod
    def page_tables(program):
        """Sprite sheet page tables per bank, from the fe a6/a7 placements of the actors that select the bank.

        The table belongs to the actor's sprite object; a bank is converted once, so every actor that selects
        it and sets a table must agree, and a placement read from a variable cannot be converted.
        """
        banks={}
        for flow in program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    for command in edge.get('commands',[]):
                        if command['type']=='actor.sprite' and isinstance(command['args'].get('asset'),int):banks.setdefault(int(command['args']['actor']),set()).add(command['args']['asset'])
        tables={}
        for entry in program.get('source',{}).get('sprite_pages',[]):
            for bank in banks.get(entry['actor'],()):
                if entry['pages'] is None:raise ValueError(f'Sprite bank {bank} page table is read from script variables.')
                if tables.setdefault(bank,entry['pages'])!=entry['pages']:raise ValueError(f'Actors of sprite bank {bank} place its sheet pages differently.')
        return tables

    def strip_picture(self, status, clut, sx, sy, width, height):
        """Decode the VRAM word rectangle a strip animation (da) scrolls, with the drawing texture's depth and palette.

        The source is a plain MoveImage rectangle and may run on across 64-word texture pages (187, 283, 285 read
        128 words from x=704); each page is decoded alone and the columns are joined in VRAM order. The decode is
        fresh, so it reflects the current texture words.
        """
        packing=4>>((status>>7)&3);pieces=[];x=sx
        while x<sx+width:
            words=min(64-x%64,sx+width-x);source_status=(status&~31)|(x//64)|((sy//256)<<4)
            rectangle=((x%64)*packing,sy%256,words*packing,height)
            cached=f'texture-{source_status:04x}-{clut:04x}'+''.join(f'-{value}' for value in rectangle);kept=self.textures.pop(cached,None)
            pieces.append(self.textures.pop(self.texture(source_status,clut,rectangle)))
            if kept is not None:self.textures[cached]=kept
            x+=words
        if len(pieces)==1:return pieces[0]
        joined=Image.new('RGBA',(width*packing,height));offset=0
        for piece in pieces:joined.paste(piece.convert('RGBA'),(offset,0));offset+=piece.width
        return joined

    def texel_words(self, texture):
        """VRAM word column and row each pixel of an installed texture reads.

        A page texture reads (tx + u // packing, ty + v); an atlas pastes each
        region tile with an 8-texel edge copy, whose texels read the clamped
        edge of the tile.
        """
        _,status,clut,*region=texture.split('-');status=int(status,16)
        tx,ty,depth=(status&15)*64,((status>>4)&1)*256,(status>>7)&3;packing={0:4,1:2,2:1}[depth]
        def page(u,v,width,height):
            x=np.arange(u,u+width,dtype=np.int32)[None,:];y=np.arange(v,v+height,dtype=np.int32)[:,None]
            return np.broadcast_to(tx+x//packing,(height,width)),np.broadcast_to(ty+y,(height,width))
        if region and region[0]=='atlas':
            width,height,regions=self.texture_layouts[texture]
            columns=np.full((height,width),-1,dtype=np.int32);rows=np.full((height,width),-1,dtype=np.int32)
            for u,v,w,h,x,y in regions:
                tile_columns,tile_rows=page(u,v,w,h)
                padded_columns=np.pad(tile_columns,8,mode='edge');padded_rows=np.pad(tile_rows,8,mode='edge')
                bottom,right=min(height,y+h+16),min(width,x+w+16)
                columns[y:bottom,x:right]=padded_columns[:bottom-y,:right-x];rows[y:bottom,x:right]=padded_rows[:bottom-y,:right-x]
            return columns,rows
        u,v,width,height=tuple(map(int,region)) if region else (0,0,256,256)
        return page(u,v,width,height)

    @staticmethod
    def uploads(operation):
        """True for a fe 77 TIM upload, False for an e1 MoveImage copy."""
        return isinstance(operation,bytes) and operation[:3]==bytes((0xfe,0x77,1))

    @staticmethod
    def copy_rectangle(operation):
        return tuple(struct.unpack_from('<6H',operation,1)) if isinstance(operation,bytes) else tuple(operation)

    @staticmethod
    def movies(program):
        return [command['args'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='textures.movie']

    def texel_sources(self, texture):
        """VRAM word column, row and texel-within-word of every pixel of an installed texture (-1 outside its regions)."""
        _,status,clut,*region=texture.split('-');status=int(status,16)
        packing={0:4,1:2,2:1}[(status>>7)&3];columns,rows=self.texel_words(texture)
        def sub(u,v,width,height):return np.broadcast_to(np.arange(u,u+width,dtype=np.int32)[None,:]%packing,(height,width))
        if region and region[0]=='atlas':
            width,height,regions=self.texture_layouts[texture];subs=np.full((height,width),-1,dtype=np.int32)
            for u,v,w,h,x,y in regions:
                padded=np.pad(sub(u,v,w,h),8,mode='edge');bottom,right=min(height,y+h+16),min(width,x+w+16)
                subs[y:bottom,x:right]=padded[:bottom-y,:right-x]
            return columns,rows,subs
        u,v,width,height=tuple(map(int,region)) if region else (0,0,256,256)
        return columns,rows,sub(u,v,width,height)

    def picture_footprint(self, texture):
        """Pixel words and palette words (column, row arrays) an installed texture reads."""
        _,status,clut,*_=texture.split('-');status=int(status,16);clut=int(clut,16)
        columns,rows=self.texel_words(texture);inside=columns>=0
        depth=(status>>7)&3
        palette=None if depth==2 else ((clut&63)*16,clut>>6,16 if depth==0 else 256)
        return columns[inside],rows[inside],palette

    def reads(self, texture, rectangles):
        """Whether an installed texture reads a pixel or palette word of any of the rectangles."""
        columns,rows,palette=self.picture_footprint(texture)
        if not len(columns):return False
        read=np.zeros((512,1024),dtype=bool);read[rows,columns]=True
        if palette is not None:read[palette[1],palette[0]:palette[0]+palette[2]]=True
        return any(read[y:y+height,x:x+width].any() for x,y,width,height in rectangles)

    @staticmethod
    def compose_picture(words, source, depth, palette):
        """Decode a live-composed picture from VRAM words and its texel map as the runtime does (RGBA8 array)."""
        words=np.asarray(words,dtype=np.uint16).reshape(-1);inside=source>=0;texels=np.where(inside,source,0)
        word=words[texels>>2].astype(np.int64)
        if depth==2:colour=word
        else:
            bits=4 if depth==0 else 8
            colour=words[palette[1]*1024+palette[0]+((word>>((texels&3)*bits))&((1<<bits)-1))].astype(np.int64)
        colour=np.where(inside,colour,0);pixels=np.zeros(source.shape+(4,),dtype=np.uint8)
        for channel,shift in enumerate((0,5,10)):pixels[...,channel]=((colour>>shift)&31)*255//31
        pixels[...,3]=np.where(colour==0,0,255);return pixels

    def old_frame_pictures(self):
        """Pictures that read the mode-5 field change rectangle and no installed word at all.

        800a62a4 moves the old frame to (320,255) after the new field has been
        loaded (fields 131-154 change into 155 so). A picture with installed
        words would show them overwritten only after a change into this field
        in that mode, which the installed field cannot know; a picture whose
        every word is unwritten exists only for such a copy, so it is composed.
        """
        x,y,width,height=self.OLD_FRAME;found=[]
        for texture in self.textures:
            if not texture.startswith('texture-'):continue
            columns,rows,palette=self.picture_footprint(texture)
            inside=(columns>=x)&(columns<x+width)&(rows>=y)&(rows<y+height)
            if inside.any() and not self.texture_words[rows,columns].any():found.append(texture)
        return found

    def vram_active(self, program, operations):
        """Whether this field composes pictures from VRAM words at run time."""
        if getattr(self,'_vram_active',None) is None:
            frame_copies=any(not self.uploads(operation) and any(self.overlaps(self.copy_rectangle(operation)[:4],buffer) for buffer in self.DRAW_BUFFERS) for operation in operations.values())
            # fe cb / fe cc read the movie state the composer owns, with or without a movie of this field.
            controls=any(command['type'] in ('textures.movie','textures.movie_stop','textures.movie_wait') for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]))
            self._vram_active=bool(getattr(self,'compose_copies',False) or frame_copies or controls or self.old_frame_pictures())
        return self._vram_active

    @staticmethod
    def overlaps(a, b):
        return a[0]<b[0]+b[2] and b[0]<a[0]+a[2] and a[1]<b[1]+b[3] and b[1]<a[1]+a[3]

    def export_vram(self, destination, document, program, operations, atlas_key):
        """Install the VRAM words, the copies and the per-texel word map of every live-composed picture.

        The runtime applies each e1 copy (80091bbc -> MoveImage 80091adc) to its
        words in execution order, writes the frames a texture movie (fe 67)
        decodes and the old frame of a mode-5 field change, and decodes every
        picture that reads a written word or palette entry again, as the GPU
        samples the page: 4/8-bit texels through their palette row (a zero colour
        is transparent), 16-bit texels directly (a zero word is transparent).
        """
        import gzip
        copies={patch:self.copy_rectangle(operation) for patch,operation in operations.items() if not self.uploads(operation)}
        for sx,sy,width,height,dx,dy in copies.values():
            if sx+width>1024 or dx+width>1024 or sy+height>512 or dy+height>512:raise ValueError('Texture animation exceeds its atlas.')
        captures=sorted(patch for patch,(sx,sy,width,height,_,_) in copies.items() if any(self.overlaps((sx,sy,width,height),buffer) for buffer in self.DRAW_BUFFERS))
        movies={}
        for movie in self.movies(program):
            if movie['movie'] in movies:continue
            words,ends=self.disc.movie_frames(movie['file_number'],first_frame=movie['first_frame'],final_frame=movie['frames'],sector_offset=movie['sector_offset'])
            name='vram-movie-'+movie['movie'].replace('.','-');(destination/(name+'.gz')).write_bytes(gzip.compress(words.astype('<u2').tobytes(),6,mtime=0))
            # CdlModeSpeed (801d4298): 150 sectors a second, five a field frame.
            movies[movie['movie']]=dict(data=name,rectangle=movie['rectangle'],frames=len(ends),ticks=[(end+4)//5 for end in ends])
        rectangles=[(dx,dy,width,height) for _,_,width,height,dx,dy in copies.values()]+[tuple(movie['rectangle']) for movie in movies.values()]
        old_frame=self.old_frame_pictures()
        pictures=sorted(set(old_frame)|{texture for texture in self.textures if texture.startswith('texture-') and self.reads(texture,rectangles)})
        if atlas_key in pictures:raise ValueError('A live-composed texture write reaches the shared particle page.')
        for texture in pictures:
            if any(texture in replacements for replacements in document['texture_patches'].values()):raise ValueError('A texture upload changes a live-composed picture.')
            if any(region['texture']==texture for regions in document.get('texture_regions',{}).values() for region in regions):raise ValueError('A texture region changes a live-composed picture.')
            if any(texture in names for names in document.get('palette_rows',{}).values()):raise ValueError('A palette fade reaches a live-composed picture.')
        if document.get('texture_strip_sources') or any(drawing['texture'] in pictures for strip in document.get('texture_strips',{}).values() for drawing in strip['drawings']):raise ValueError('Texture strips and live-composed pictures need one composed drawing.')
        blobs=[self.texture_words.astype('<u2').tobytes()];entries=[]
        for texture in pictures:
            _,status,clut,*_=texture.split('-');status=int(status,16);clut=int(clut,16)
            columns,rows,subs=self.texel_sources(texture);inside=columns>=0
            source=np.where(inside,((rows*1024+columns)<<2)|np.maximum(subs,0),-1).astype('<i4')
            blobs.append(source.tobytes())
            entries.append(dict(texture=texture,size=[int(source.shape[1]),int(source.shape[0])],depth=(status>>7)&3,palette=[(clut&63)*16,clut>>6]))
        (destination/'vram.gz').write_bytes(gzip.compress(b''.join(blobs),6,mtime=0))
        document['vram']=dict(data='vram',pictures=entries,copies={patch:list(rectangle) for patch,rectangle in sorted(copies.items())},captures=captures,
                              old_frame=bool(old_frame),movies=movies)

    def texture(self, status, clut, rect=None, *, layout=None):
        if layout is not None:
            width,height,regions=layout
            key=f'texture-{status:04x}-{clut:04x}-atlas-'+hashlib.sha256(repr(layout).encode()).hexdigest()[:16]
            if key in self.textures:return key
            if not hasattr(self,'texture_layouts'):self.texture_layouts={}
            self.texture_layouts[key]=layout
            image=Image.new('RGBA',(width,height))
            for u,v,w,h,x,y in regions:
                tile=np.asarray(self.textures[self.texture(status,clut,(u,v,w,h))].convert('RGBA'))
                image.paste(Image.fromarray(np.pad(tile,((8,8),(8,8),(0,0)),mode='edge')),(x,y))
            self.textures[key]=image
            return key
        if rect is not None and (len(rect)!=4 or any(not isinstance(value,int) for value in rect) or min(rect[:2])<0 or min(rect[2:])<1 or rect[0]+rect[2]>256 or rect[1]+rect[3]>256):raise ValueError('Invalid source texture rectangle.')
        u,v,width,height=rect if rect is not None else (0,0,256,256)
        key = f'texture-{status:04x}-{clut:04x}'+(''.join(f'-{value}' for value in rect) if rect is not None else '')
        if key in self.textures:
            return key
        tx, ty, depth = (status & 15) * 64, ((status >> 4) & 1) * 256, (status >> 7) & 3
        px, py = (clut & 63) * 16, clut >> 6
        if depth > 2 or py >= 512:
            raise ValueError('Unsupported field texture page.')
        x = np.arange(u,u+width, dtype=np.int32)[None, :]
        y = np.arange(v,v+height, dtype=np.int32)[:, None]
        if depth in (0, 1):
            packing = 4 if depth == 0 else 2
            bits = 4 if depth == 0 else 8
            words = self.texture_words[y + ty, tx + x // packing]
            indices = ((words >> ((x % packing) * bits)) & ((1 << bits) - 1)).astype(np.uint8)
            palette = self.texture_words[py, px:px + (1 << bits)]
            colors = np.zeros((256, 3), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):
                colors[:len(palette), channel] = (((palette >> shift) & 31) * 255 // 31).astype(np.uint8)
            image = Image.fromarray(indices).convert('P')
            image.putpalette(colors.tobytes())
            alpha = np.full(256, 255, dtype=np.uint8)
            alpha[:len(palette)][palette == 0] = 0
            image.info['transparency'] = alpha.tobytes()
        else:
            values = self.texture_words[y + ty, tx + x]
            pixels = np.empty((height, width, 4), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):
                pixels[:, :, channel] = ((values >> shift) & 31) * 255 // 31
            pixels[:, :, 3] = np.where(values == 0, 0, 255)
            image = Image.fromarray(pixels)
        self.textures[key] = image
        return key

    def tmd_model(self, data, *, vertex_scale, primitive_indices=False):
        """A TMD's objects as model blocks. With primitive_indices each group also lists, per drawn vertex, the index of
        the object's primitive it comes from (`primitives`), for drawings that move primitives apart."""
        if not math.isfinite(vertex_scale) or vertex_scale<=0:raise ValueError('Invalid TMD model-unit scale.')
        if len(data)<12:raise ValueError('Truncated TMD header.')
        magic,flags,count=struct.unpack_from('<3I',data)
        if magic!=0x41 or flags!=0 or not 1<=count<=256 or 12+count*28>len(data):raise ValueError('Unsupported TMD header.')
        blocks=[];scales=[]
        for part in range(count):
            header=12+part*28
            vertices_offset,vertices_count,normals_offset,normals_count,primitives_offset,primitives_count,scale=struct.unpack_from('<6Ii',data,header)
            vertices_offset+=header;normals_offset+=header;primitives_offset+=header
            if not 1<=vertices_count<=65535 or vertices_offset<12+count*28 or vertices_offset+vertices_count*8>len(data):raise ValueError('Invalid TMD vertex table.')
            if normals_count and (normals_offset<12+count*28 or normals_offset+normals_count*8>len(data)):raise ValueError('Invalid TMD normal table.')
            if primitives_count>65535 or primitives_offset<12+count*28:raise ValueError('Invalid TMD primitive table.')
            vertices=[struct.unpack_from('<3h',data,vertices_offset+index*8) for index in range(vertices_count)]
            groups={};cursor=primitives_offset
            for primitive in range(primitives_count):
                if cursor+4>len(data):raise ValueError('Truncated TMD primitive header.')
                output_words,input_words,primitive_flags,mode=struct.unpack_from('<4B',data,cursor)
                end=cursor+4+input_words*4
                if end>len(data):raise ValueError('Truncated TMD primitive.')
                # Unlit textured and Gouraud-coloured primitives share the
                # native strip diagonal; colour-only geometry has no UV bank.
                quad=bool(mode&8);textured=bool(mode&4);corners=4 if quad else 3
                expected=((9,7) if quad else (7,6)) if textured else ((8,6) if quad else (6,5))
                if (output_words,input_words)!=expected:raise ValueError('Invalid TMD primitive word counts.')
                if primitive_flags!=1 or mode&~3 not in (0x24,0x2c,0x30,0x38):raise ValueError(f'Unsupported TMD primitive flags/mode: {primitive_flags:#x}/{mode:#x}.')
                if not textured and mode&2:raise ValueError('Untextured TMD blending needs its original draw-mode page.')
                raw=data[cursor+4:end]
                indices=struct.unpack_from('<'+str(corners)+'H',raw,corners*4+(4 if textured else 0))
                if any(index>=vertices_count for index in indices):raise ValueError('TMD vertex index exceeds its table.')
                texture='';page=0;uv=[(0,0)]*corners;left=top=0;width=height=1
                if textured:
                    uv=[tuple(raw[index*4:index*4+2]) for index in range(corners)]
                    clut=struct.unpack_from('<H',raw,2)[0];page=struct.unpack_from('<H',raw,6)[0]
                    left=min(p[0] for p in uv);top=min(p[1] for p in uv);width=max(p[0] for p in uv)-left+1;height=max(p[1] for p in uv)-top+1
                    texture=self.texture(page,clut,(left,top,width,height))
                blend_mode=(page>>5)&3 if mode&2 else -1
                blend={-1:'opaque',0:'mix',1:'add',2:'subtract',3:'add'}[blend_mode]
                opacity=.5 if blend_mode==0 else 1.0;gain=.25 if blend_mode==3 else 1.0
                if textured:
                    color=[gain,gain,gain,1] if mode&1 else [channel/128*gain for channel in raw[corners*4:corners*4+3]]+[1]
                    colors=[color]*corners
                else:colors=[[channel/255 for channel in raw[corner*4:corner*4+3]]+[1] for corner in range(corners)]
                group=groups.setdefault((texture,blend,opacity),dict(texture=texture,blend=blend,opacity=opacity,unshaded=True,vertices=[],normals=[],uv=[],colors=[],morphs=[]))
                points=[[vertices[index][0]*vertex_scale,-vertices[index][1]*vertex_scale,vertices[index][2]*vertex_scale] for index in indices]
                a=[points[1][axis]-points[0][axis] for axis in range(3)];b=[points[2][axis]-points[0][axis] for axis in range(3)]
                normal=[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];length=math.sqrt(sum(v*v for v in normal))
                normal=[v/length for v in normal] if length else [0,1,0]
                for corner in ((0,1,2,1,3,2) if quad else (0,1,2)):
                    if primitive_indices:group.setdefault('primitives',[]).append(primitive)
                    group['vertices'].append(points[corner]);group['normals'].append(list(normal));group['colors'].append(list(colors[corner]))
                    group['uv'].append([(uv[corner][0]-left+.5)/width,(uv[corner][1]-top+.5)/height] if textured else [0,0])
                cursor=end
            blocks.append(dict(groups=list(groups.values())));scales.append(scale)
        return dict(blocks=blocks,source=dict(format='tmd',object_scales=scales,vertex_scale=vertex_scale))

    def model(self, data, *, double_sided=False, single_part=False, texture_origin=None, full_texture_pages=False):
        blocks = []
        count = 1 if single_part else struct.unpack_from('<I', data)[0]
        for index in range(count):
            # Sprite-model instructions reference one standalone model block,
            # whose pointers are relative to that block rather than a file.
            header = 0 if single_part else 0x10 + index * 0x38
            flags, vertices_count, primitives_count, mesh_count = struct.unpack_from('<4H', data, header)
            vertices_offset, normals_offset, mesh_offset, commands_offset = struct.unpack_from('<4I', data, header + 8)
            vertices = [struct.unpack_from('<3h', data, vertices_offset + i * 8) for i in range(vertices_count)]
            morphs = []
            dynamic = struct.unpack_from('<I',data,header+0x1c)[0]
            if dynamic:
                for shape in range(struct.unpack_from('<I',data,dynamic)[0]):
                    amount,offset,_ = struct.unpack_from('<3I',data,dynamic+4+shape*12)
                    values = [[0,0,0] for _ in vertices]
                    for entry in range(amount):
                        x,y,z,index = struct.unpack_from('<3hH',data,offset+entry*8)
                        values[index] = [x/64,-y/64,z/64]
                    morphs.append(values)
            groups = {}
            mp, dp, remaining, tpage, clut = mesh_offset, commands_offset, 0, 0, 0
            parsed = 0
            while remaining or mesh_count:
                if not remaining:
                    mesh_type, _, remaining = struct.unpack_from('<BBH', data, mp)
                    mp += 4
                    mesh_count -= 1
                    # The kernel indexes its 17 forty-byte mesh records at
                    # 8004fe50 with this byte (8002c7d0, 8002ca58).
                    if mesh_type > 0x10:
                        raise ValueError(f'Unrecognized model mesh type {mesh_type:#x}')
                    if not remaining:continue
                command = struct.unpack_from('<I', data, dp)[0]
                dp += 4
                if mesh_type == 0x10:
                    # Environment-mapped mesh. Record 0x10 advances 8 index
                    # bytes and one 4-byte command word per triangle into a
                    # 32-byte POLY_FT3. Its builder 8002dafc never reads the
                    # command word, so no state words occur here: it sets
                    # code 0x25 (opaque, texture drawn unmodulated), tpage =
                    # GetTPage(1,0,0x280,0) and clut = GetClut(0,0x1e0) with
                    # the position bits replaced by the caller's page. The
                    # drawer 80030750 reads u16 i0, i1, i2 (the fourth word is
                    # unused), takes each normal at the vertex's own index and
                    # writes u = 0x40 + (MAC1 >> 6), v = 0x40 + (MAC2 >> 6) of
                    # the GTE rotation matrix applied to that normal; 80030988
                    # patches both shifts and both offsets. UVs are therefore
                    # view dependent: the group carries the unnormalised
                    # normals (4096 = 1) and its 128-texel map instead.
                    indices = struct.unpack_from('<3H', data, mp)
                    mp += 8
                    remaining -= 1
                    parsed += 1
                    if any(i >= len(vertices) for i in indices):
                        raise ValueError('Field model vertex index out of bounds.')
                    status = 0x8a
                    if texture_origin is not None:status=(status&~31)|((texture_origin[0]//64)&15)|((texture_origin[1]&256)>>4)
                    texture = self.texture(status, 0x7800, (0, 0, 128, 128))
                    group = groups.setdefault((texture,'environment'), dict(texture=texture,blend='opaque',opacity=1.0,vertices=[], normals=[], uv=[], colors=[],morphs=[[] for _ in morphs],environment=dict(normals=[],origin=[0.0,0.0],size=[1.0,1.0],texels=[128,128])))
                    face = np.asarray([vertices[i] for i in indices],dtype=float)
                    normal = np.cross(face[1]-face[0],face[2]-face[0])
                    normal = normal/np.linalg.norm(normal) if np.linalg.norm(normal)>0 else np.array([0,1,0])
                    flat_normal = [float(-normal[0]),float(normal[1]),float(-normal[2])]
                    for vertex in indices:
                        x, y, z = vertices[vertex]
                        nx,ny,nz=struct.unpack_from('<3h',data,normals_offset+vertex*8)
                        length=math.sqrt(nx*nx+ny*ny+nz*nz)
                        group['vertices'].append([x / 64, -y / 64, z / 64])
                        group['normals'].append([nx/length,-ny/length,nz/length] if length else flat_normal)
                        group['environment']['normals'].append([nx/4096,-ny/4096,nz/4096])
                        # A zero view normal samples texel (0x40, 0x40).
                        group['uv'].append([64.5/128,64.5/128])
                        group['colors'].append([1, 1, 1, 1])
                        for shape,values in enumerate(morphs):group['morphs'][shape].append(values[vertex])
                    continue
                kind = (command >> 24) & ~(16 | 2 | 1)
                if kind == 0xc4:
                    tpage = command & 0xffff
                    if texture_origin is not None:tpage=(tpage&~31)|((texture_origin[0]//64)&15)|((texture_origin[1]&256)>>4)
                    continue
                if kind == 0xc8:
                    clut = command & 0xffff
                    continue
                if kind not in (0x20, 0x24, 0x28, 0x2c):
                    raise ValueError(f'Unrecognized model primitive {kind:#x}')
                quad, textured = bool(kind & 8), bool(kind & 4)
                n = 4 if quad else 3
                indices = struct.unpack_from('<4H', data, mp)
                mp += 8
                remaining -= 1
                parsed += 1
                if any(i >= len(vertices) for i in indices[:n]):
                    raise ValueError('Field model vertex index out of bounds.')
                uv = [(0, 0)] * n
                if textured:
                    if quad:
                        uv = list(zip(data[dp:dp + 8:2], data[dp + 1:dp + 8:2]))
                        dp += 8
                    else:
                        uv = list(zip(data[dp:dp + 4:2], data[dp + 1:dp + 4:2])) + [(command & 255, (command >> 8) & 255)]
                        dp += 4
                # PS1 UV endpoints name inclusive texels. Isolate primitive
                # regions before padded packing so filtering stays inside their
                # artwork at terrain and tiled-backdrop joins.
                left,top=min(u for u,v in uv),min(v for u,v in uv)
                width,height=max(u for u,v in uv)-left+1,max(v for u,v in uv)-top+1
                if full_texture_pages:left=top=0;width=height=256
                texture = self.texture(tpage, clut, (left,top,width,height)) if textured else ''
                blend_mode=(tpage>>5)&3 if (command>>24)&2 else -1
                blend={-1:'opaque',0:'mix',1:'add',2:'subtract',3:'add'}[blend_mode]
                opacity=0.5 if blend_mode==0 else 1.0
                gain=0.25 if blend_mode==3 else 1.0
                color = [1, 1, 1, 1] if textured else [(command >> s & 255) / 255 for s in (0, 8, 16)] + [1]
                color=[component*gain for component in color[:3]]+[color[3]]
                group = groups.setdefault((texture,blend,opacity), dict(texture=texture,blend=blend,opacity=opacity,vertices=[], normals=[], uv=[], colors=[],morphs=[[] for _ in morphs]))
                order = (0, 1, 2, 3, 2, 1) if quad else (0, 1, 2)
                face = np.asarray([vertices[i] for i in indices[:3]],dtype=float)
                normal = np.cross(face[1]-face[0],face[2]-face[0])
                normal = normal/np.linalg.norm(normal) if np.linalg.norm(normal)>0 else np.array([0,1,0])
                # Reflecting Y reverses winding; negate the source face normal
                # to retain the native triangle's geometric front orientation.
                flat_normal = [float(-normal[0]),float(normal[1]),float(-normal[2])]
                for corner in order:
                    x, y, z = vertices[indices[corner]]
                    group['vertices'].append([x / 64, -y / 64, z / 64])
                    if flags&0x10 and normals_offset!=vertices_offset:
                        nx,ny,nz=struct.unpack_from('<3h',data,normals_offset+indices[corner]*8)
                        length=math.sqrt(nx*nx+ny*ny+nz*nz)
                        group['normals'].append([nx/length,-ny/length,nz/length] if length else flat_normal)
                    else:group['normals'].append(flat_normal)
                    group['uv'].append([(uv[corner][0]-left+0.5)/width,(uv[corner][1]-top+0.5)/height] if textured else [0,0])
                    group['colors'].append(color)
                    for shape,values in enumerate(morphs):group['morphs'][shape].append(values[indices[corner]])
            if parsed != primitives_count:
                raise ValueError('Field primitive count mismatch.')
            render_groups=list(groups.values())
            if double_sided:
                faces={}
                for gi,group in enumerate(render_groups):
                    for start in range(0,len(group['vertices']),3):
                        points=group['vertices'][start:start+3]
                        normal=np.cross(np.subtract(points[1],points[0]),np.subtract(points[2],points[0]))
                        faces.setdefault(tuple(sorted(map(tuple,points))),[]).append((gi,start,normal))
                paired=set()
                for records in faces.values():
                    for gi,start,normal in records:
                        if any(float(normal@other)<0 for _,_,other in records):paired.add((gi,start))
                split=[]
                for gi,group in enumerate(render_groups):
                    for backed in (False,True):
                        indices=[i for start in range(0,len(group['vertices']),3) if ((gi,start) in paired)==backed for i in range(start,start+3)]
                        if not indices:continue
                        item=dict(group,cull='front' if backed else 'none')
                        for name in ('vertices','normals','uv','colors'):item[name]=[group[name][i] for i in indices]
                        if 'environment' in group:item['environment']=dict(group['environment'],normals=[group['environment']['normals'][i] for i in indices])
                        item['morphs']=[[shape[i] for i in indices] for shape in group['morphs']]
                        split.append(item)
                render_groups=split
            blocks.append(dict(groups=render_groups, flags=flags))
        if full_texture_pages:return dict(blocks=blocks)
        # Pack isolated source rectangles with edge gutters, then merge page
        # groups again. This retains batching and stays below Godot's surface
        # limit while preventing bilinear/mip footprints crossing atlas cells.
        pages={}
        for block in blocks:
            for group in block['groups']:
                if not group['texture']:continue
                _,page,palette,*rect=group['texture'].split('-')
                pages.setdefault((int(page,16),int(palette,16)),{})[group['texture']]=tuple(map(int,rect))
        packed={}
        for (page,palette),tiles in pages.items():
            ordered=sorted(tiles.items(),key=lambda entry:(-entry[1][3],entry[0]))
            area=sum((w+16)*(h+16) for u,v,w,h in tiles.values())
            width=1<<(max(max(w+16 for u,v,w,h in tiles.values()),math.ceil(math.sqrt(area)))-1).bit_length()
            x=y=row=0;regions=[];positions={}
            for key,(u,v,w,h) in ordered:
                if x+w+16>width:x=0;y+=row;row=0
                positions[key]=(x+8,y+8,w,h);regions.append((u,v,w,h,x,y));x+=w+16;row=max(row,h+16)
            height=1<<max(1,y+row-1).bit_length()
            atlas=self.texture(page,palette,layout=(width,height,tuple(regions)))
            for key,(x,y,w,h) in positions.items():packed[key]=(atlas,x,y,w,h,width,height)
        for block in blocks:
            merged={}
            for group in block['groups']:
                if group['texture']:
                    atlas,x,y,w,h,width,height=packed[group['texture']]
                    group['uv']=[[(x+u*w)/width,(y+v*h)/height] for u,v in group['uv']]
                    group['texture']=atlas
                    if 'environment' in group:group['environment'].update(origin=[x/width,y/height],size=[w/width,h/height])
                key=(group['texture'],group['blend'],group['opacity'],group.get('cull'),'environment' in group)
                if key not in merged:merged[key]=group;continue
                target=merged[key]
                for name in ('vertices','normals','uv','colors'):target[name].extend(group[name])
                if 'environment' in group:target['environment']['normals'].extend(group['environment']['normals'])
                for dest,source in zip(target['morphs'],group['morphs']):dest.extend(source)
            block['groups']=list(merged.values())
        for texture in packed:self.textures.pop(texture,None)
        return dict(blocks=blocks)

    def walkmesh(self):
        data = self.component(0x134)
        count = struct.unpack_from('<I', data)[0]
        if not 0 <= count <= 4:
            raise ValueError('Invalid walkmesh layer count.')
        layers = []
        material_offset = struct.unpack_from('<I', data, 20)[0]
        for index in range(count):
            size = struct.unpack_from('<I', data, 4 + index * 4)[0]
            triangles_offset, vertices_offset = struct.unpack_from('<2I', data, 24 + index * 8)
            triangles, maximum = [], -1
            for i in range(size // 14):
                a, b, c, ab, bc, ca, material, flags = struct.unpack_from('<6h2B', data, triangles_offset + i * 14)
                maximum = max(maximum, a, b, c)
                material_flags = struct.unpack_from('<I', data, material_offset + material * 4)[0]
                triangles.append(dict(vertices=[a, b, c], neighbours=[ab, bc, ca], material_index=material, material=material_flags, blocked_classes=(material_flags >> 5) & 7, jump_blocked_classes=(material_flags >> 3) & 3, jump_uphill=bool(material_flags & 0x400000), walkable=not bool(material_flags & 0x800000), flags=flags,
                    # Retail 80082620 slides a grounded body down flag 0x400000 (steep) and 0x20000 (slip)
                    # triangles at half its accumulated fall speed, capped at 0x18 or 0x0c: 12 or 6
                    # source units per 30 Hz frame.
                    **(dict(slide_speed=(12 if material_flags & 0x400000 else 6)*30/64) if material_flags & 0x420000 else {}),
                    # The same routine carries a body over a pushing triangle (800826cc -> 8007b614): bits 9..10
                    # index the speeds 4/8/16/32 source units per 30 Hz frame (800adfc4), bits 11..13 the eight
                    # 12-bit directions 0xc00, 0xe00, 0, 0x200 .. 0xa00 (800adfa8) whose step is (cos, -sin).
                    # Bit 0x8000 pushes a grounded body, bit 0x4000 a jumping one (flags0 & 0x41800).
                    **(dict(surface_push=dict(speed=(4<<((material_flags>>9)&3))*30/64,heading=(((material_flags>>11)&7)*0x200+0xc00&0xfff)*math.tau/4096+math.pi/2,grounded=bool(material_flags&0x8000),airborne=bool(material_flags&0x4000))) if material_flags & 0xc000 else {})))
            vertices = []
            for i in range(maximum + 1):
                x, y, z = struct.unpack_from('<3h', data, vertices_offset + i * 8)
                vertices.append([x / 64, -y / 64, z / 64])
            # 8007c9ec stops a body at a 0x800000 triangle only while its walkmesh layer (+0x10) is 0; on the
            # other layers it crosses the triangle, which has no height there (8007d6f8..8007d780), and the layer
            # selection (80084b88) moves it to another surface.
            layers.append(dict(vertices=vertices, triangles=triangles, unwalkable_blocks=index == 0))
        return layers

    def export_compass(self, destination):
        """The field compass 80074108 draws at GTE offset (266,166), H=128.

        80070cc8 prepares 25 textured quads on the y=0 plane from the tables
        at 800adce0..800ade70: a 4x4 dial (+-1024), N/E/S/W billboards 1280
        out (+z north, +x east), the player pointer (512 wide, 768 long) and
        four subtractive shadow quarters (+-1536). All sit 0x80+0x1000 in
        front of the eye. fe 52/54 (800b21d1) hide it. The dial, glyph strip
        and shadow are shared TIMs 0, 2 and 3, decoded here with their own
        palettes: the same words load_textures leaves on VRAM rows 251, 245
        and 242, which no later shared upload overwrites (SHARED_PLACEMENTS).
        """
        common = self.disc.file(self.disc.dirs[4]+0xa7-2)
        def image(index, bits):
            base = struct.unpack_from('<I',common,4+index*4)[0]
            magic,flags = struct.unpack_from('<2I',common,base)
            if magic!=16 or not flags&8 or flags&7!=(1 if bits==8 else 0):raise ValueError('Invalid shared compass TIM.')
            size,_,_,colors,rows = struct.unpack_from('<I4H',common,base+8)
            if colors*rows<(1<<bits) or size!=12+2*colors*rows:raise ValueError('Invalid shared compass palette.')
            palette = np.frombuffer(common,dtype='<u2',count=1<<bits,offset=base+20)
            offset = base+8+size
            size,_,_,words,height = struct.unpack_from('<I4H',common,offset)
            if size!=12+2*words*height:raise ValueError('Invalid shared compass image.')
            data = np.frombuffer(common,dtype='<u2',count=words*height,offset=offset+12).reshape(height,words)
            packing = 16//bits
            x = np.arange(words*packing)
            indices = (data[:,x//packing]>>((x%packing)*bits))&((1<<bits)-1)
            values = palette[indices]
            pixels = np.empty(values.shape+(4,),dtype=np.uint8)
            for channel,shift in enumerate((0,5,10)):pixels[:,:,channel] = ((values>>shift)&31)*255//31
            pixels[:,:,3] = np.where(values==0,0,255)
            return Image.fromarray(pixels)
        dial,glyphs,shadow = image(0,8),image(2,4),image(3,4)
        if dial.size!=(64,64) or glyphs.size!=(16,64) or shadow.size!=(32,32):raise ValueError('Unexpected shared compass artwork.')
        dial.save(destination/'compass-dial.png')
        glyphs.crop((0,0,16,40)).save(destination/'compass-letters.png')
        glyphs.crop((0,40,16,64)).save(destination/'compass-pointer.png')
        shadow.save(destination/'compass-shadow.png')
        return dict(center=[266,166],projection=128,distance=0x1080,dial_radius=1024,letter_radius=1280,letter_size=[16,10],
                    pointer_half_width=256,pointer_length=768,shadow_radius=1536,turn_step=0x40/4096,startup_ticks=4,
                    dial='compass-dial',letters='compass-letters',pointer='compass-pointer',shadow='compass-shadow')

    # Retail state that the field's own scripts or a field change write while it
    # runs, and that installed pictures cannot hold once copies depend on each
    # other: such pictures are composed from VRAM words at run time.
    COMPOSED_COPY_ERRORS = frozenset(('A texture copy reads a rectangle another copy writes.','Interacting texture animation regions need combined conversion.'))
    # The draw buffers (800a8124..8148 clear (0, parity<<8, 320+, 224)).
    DRAW_BUFFERS = ((0,0,320,224),(0,256,320,224))
    # Field change mode 5 (800a62a4 -> 8004495c) moves (704,256,320,255) to here.
    OLD_FRAME = (320,255,320,255)

    def export(self, destination):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        existing = set(destination.iterdir())
        try:
            return self._export(destination)
        except ValueError as error:
            if str(error) not in self.COMPOSED_COPY_ERRORS or getattr(self,'compose_copies',False):raise
        # Copies that read each other's rectangles: every e1 copy then runs on
        # the VRAM composer and the pictures it changes are composed live.
        for path in set(destination.iterdir())-existing:path.unlink()
        self.__init__(self.disc,self.field);self.compose_copies=True;self._vram_active=None
        return self._export(destination)

    def _export(self, destination):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        self.load_textures()
        from .field_events import compile_disc_field
        program=compile_disc_field(self.disc,self.field,party=[0],reachable_only=True,tolerate_unsupported=True)
        self.sprite_page_tables=self.page_tables(program)
        uv_actors={int(command['args']['actor']) for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='model.uv_shift'}
        uv_models={struct.unpack_from('<H',self.bundle,0x190+actor*16+14)[0] for actor in uv_actors}
        raw = self.component(0x138)
        count = struct.unpack_from('<I', raw)[0]
        offsets = list(struct.unpack_from(f'<{count}I', raw, 4)) + [len(raw)]
        models = [self.model(raw[offsets[i]:offsets[i + 1]],double_sided=self.field==1 and i in (42,44),full_texture_pages=i in uv_models) for i in range(count)]
        objects = []
        count = struct.unpack_from('<H', self.bundle, 0x18c)[0]
        for i in range(count):
            flags, rx, ry, rz, x, y, z, model = struct.unpack_from('<H6hH', self.bundle, 0x190 + i * 16)
            objects.append(dict(id=i, flags=flags, model=model, position=[x / 64, -y / 64, z / 64], rotation_radians=[-rx * math.tau / 4096, ry * math.tau / 4096, -rz * math.tau / 4096], sprite=bool(flags & 0x40), grounded=bool(flags & 0x40) and not bool(flags & 0x80)))
        for item in objects:
            if item['id'] in uv_actors:item['texture_uv_period']=[1,1]
            if item['sprite'] or not item['flags'] & 0x10:continue
            points = [vertex for block in models[item['model']]['blocks'] for group in block['groups'] for vertex in group['vertices']]
            if points and max(p[1] for p in points)-min(p[1] for p in points)<1/4096:
                # These authored horizontal overlays share their floor's exact
                # depth. A visual offset replaces PS1 draw-order precedence;
                # event origins and walkmesh/collision data remain unchanged.
                item['surface_offset'] = 0.005
        for name, image in self.textures.items():
            image.save(destination / (name + '.png'))
        script = self.component(0x144)
        actors = struct.unpack_from('<I', script, 0x80)[0]
        code = script[0x84 + 64 * actors:]
        first_init = struct.unpack_from('<H', script, 0x84)[0]
        entries = []
        if code[0] == 0xff and first_init > 0 and (first_init - 1) % 7 == 0:
            for index in range((first_init - 1) // 7):
                x, z, layer, camera, facing = struct.unpack_from('<hh3B', code, 1 + index * 7)
                entries.append(dict(position=[x / 64, 0, z / 64], layer=layer, camera=camera, facing=facing))
        document = dict(schema=1, field=self.field, models=models, objects=objects, entries=entries, walkmeshes=self.walkmesh(), source=dict(bundle_sha256=hashlib.sha256(self.bundle).hexdigest()))
        if any(command['type']=='party.graphics' for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):
            document['gear_assets']={str(gear):f'field-gear-{gear}' for gear in sorted(set(self.disc.initial_campaign_state()['assigned_gears'].values())) if gear>=0 and self.disc.file(self.disc.dirs[4]+gear+0x10+3)}
        from .field_events import compile_disc_field
        # Background resources can first be selected by a conversation or a
        # requested script. Geometry export discovers every reachable converted
        # flow; campaign installation separately requires an error-free program.

        if any(command['type']=='screen.overlay' and command['args']['key']=='observer' for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):
            # US800a8ba4: original POLY_FT4 layout, with additive/subtractive
            # texture pages. Rendering receives ordinary prepared screen quads.
            overlay=unpack(self.disc.file(36))
            if hashlib.sha256(overlay).hexdigest()!='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc':raise ValueError('Unverified observer layout source.')
            tim=self.disc.file(self.disc.dirs[4]+0xaa-2)
            if struct.unpack_from('<2I',tim)!=(16,8):raise ValueError('Invalid observer TIM.')
            palette_size,_,_,palette_width,palette_height=struct.unpack_from('<I4H',tim,8)
            if (palette_width,palette_height)!=(16,1):raise ValueError('Invalid observer palette.')
            palette=np.array(struct.unpack_from('<16H',tim,20),dtype=np.uint16)
            pixel_start=8+palette_size;size,_,_,width,height=struct.unpack_from('<I4H',tim,pixel_start)
            if size!=12+width*height*2:raise ValueError('Invalid observer texture bounds.')
            words=np.frombuffer(tim,dtype='<u2',count=width*height,offset=pixel_start+12).reshape(height,width)
            indices=((words[:,:,None]>>np.arange(0,16,4,dtype=np.uint16))&15).reshape(height,width*4)
            colors=palette[indices];pixels=np.empty((height,width*4,4),dtype=np.uint8)
            for channel,shift in enumerate((0,5,10)):pixels[:,:,channel]=((colors>>shift)&31)*255//31
            pixels[:,:,3]=np.where(colors==0,0,255);image=Image.fromarray(pixels)
            drawings=[]
            for index in range(109):
                x,y,tile,flags=struct.unpack_from('<4H',overlay,0x800aef10-0x8006faf0+index*8)
                if flags&~0x13:raise ValueError('Untranslated observer tile flags.')
                u,v,w,h=struct.unpack_from('<4H',overlay,0x800aeb68-0x8006faf0+tile*8)
                if not w or not h or u+w>image.width or v+h>image.height:raise ValueError('Invalid observer tile extent.')
                key=f'observer-tile-{tile}'
                if key not in self.textures:
                    self.textures[key]=image.crop((u,v,u+w,v+h));self.textures[key].save(destination/(key+'.png'))
                drawings.append(dict(texture=key,offset=[x,y],size=[w,h],flip_x=bool(flags&1),flip_y=bool(flags&2),blend='subtract' if flags&16 else 'add'))
            document['screen_drawings']=[dict(id='observer',drawings=drawings)]
        if any(command['type']=='screen.sprites' for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):
            # US800aac08: 33 SPRTs on page (960,256), CLUT (256,247), all at
            # (160,112). Entry 0 is the 16x16 pointer at UV (224,112); entries
            # 1..32 are the 8x8 marker at UV (224,96).
            page=self.textures[self.texture(31,15824)].convert('RGBA')
            for key,(u,v,size) in (('screen-sprite-pointer',(224,112,16)),('screen-sprite-marker',(224,96,8))):
                self.textures[key]=page.crop((u,v,u+size,v+size));self.textures[key].save(destination/(key+'.png'))
            document.setdefault('screen_drawings',[]).append(dict(id='field.sprites',drawings=[dict(texture='screen-sprite-marker' if index else 'screen-sprite-pointer',offset=[160,112],size=[8,8] if index else [16,16]) for index in range(33)]))
        panoramas={command['args']['asset']:command['args'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='background.texture'}
        if panoramas:
            document['background_layers']=[]
            for resource,settings in panoramas.items():
                x,y=settings['origin'];width,height=settings['size'];depth=settings['depth'];palette_x,palette_y=settings['palette']
                packing=4>>depth
                if x<0 or x+(width+packing-1)//packing>1024 or y<0 or y+height>512:raise ValueError('Original panorama exceeds VRAM.')
                image=Image.new('RGBA',(width,height));offset=0
                while offset<width:
                    word=x+offset//packing;u=(word%64)*packing;v=y%256
                    count=min(width-offset,256-u)
                    if v+height>256:raise ValueError('Original panorama crosses a texture-page row.')
                    status=(word//64)|((y//256)<<4)|(depth<<7)
                    key=self.texture(status,(palette_y<<6)|(palette_x//16),(u,v,count,height))
                    image.paste(self.textures[key].convert('RGBA'),(offset,0));offset+=count
                image.save(destination/(resource+'.png'))
                document['background_layers'].append(dict(resource=resource,mode='panorama',texture=resource,enabled=False,reference_size=[320,224],pixel_size=[width,height],distance=64,height=0,turns=settings['turns'],priority=-127))
        if panoramas or any(command['type']=='background.colors' for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):
            document.setdefault('background_layers',[]).append(dict(resource='field.gradient',mode='gradient',enabled=False,reference_size=[320,224],distance=64,height=0,colors=[[0,0,0]]*3,priority=-128))
        for model in models:
            for block in model['blocks']:
                for group in block['groups']:group.setdefault('cull','front')
        # Thin fence rails can be single faces, or separately textured front/
        # back pairs. The model converter keeps single faces two-sided and
        # culls each member of a coplanar pair to its own side to avoid z-fighting.
        document['presentation_hz'] = 30
        document['movement_classes'] = dict(player=4,actor=1)
        # Retail movement evaluates every layer except the final camera mesh.
        document['movement_layers'] = list(range(max(0,len(document['walkmeshes'])-1)))
        # Retail m76 defaults to 0x100: (0x4000000 / m76) is 16.16
        # source displacement, i.e. 4 units each 30 Hz field update.
        document['actor_speed'] = 4 * 30 / 64
        document['lighting'] = dict(color_space='linear',ambient=[30/255]*3,lights=[dict(color_space='linear',id='0',direction=[504/4096,4033/4096,-504/4096],color=[0.5]*3)])
        # Original character-shadow UVs in the shared field TIM uploads.
        shadow = self.textures[self.texture(26|(2<<5),243*64+16)].crop((0,224,16,240))
        shadow.save(destination/'actor-shadow.png')
        document['shadow'] = dict(texture='actor-shadow',size=[0.75,0.75])
        document['compass'] = self.export_compass(destination)
        atlas_key = self.texture(31,15824)
        atlas = self.textures[atlas_key]
        # Shape dimensions and UVs: Noah field/particles/particles.cpp (MIT).
        shapes = [(64,64,0,0,0,0),(64,64,0,-64,64,0),(64,64,0,-64,64,0),(32,32,0,0,32,64),(32,32,0,0,64,64),(254,31,256,0,0,96),(16,32,0,-32,224,0),(16,96,0,-96,240,0),(96,16,-96,0,240,1),(64,64,0,0,128,0),(32,32,0,0,96,64),(64,64,0,0,0,128),(64,64,0,0,64,128),(32,32,0,0,128,64),(32,32,0,0,160,64),(32,32,0,0,192,0),(32,32,0,0,192,32),(64,64,0,-64,128,128),(32,32,0,0,192,64),(64,64,0,0,192,128),(16,16,0,0,224,32)]
        document['particle_shapes'] = {}
        for index,(width,height,dx,dy,u,v) in enumerate(shapes):
            image = atlas.crop((u,v+64,u+width,v+64+height))
            name = f'particle-{index}'
            image.save(destination/(name+'.png'))
            document['particle_shapes'][str(index)] = dict(texture=name,size=[width/2,height/2],offset=[dx/4,-dy/4],filter='linear')
        # FE77 uploads to (704,256) are whole screen pictures for FE9D/FE9C.
        pictures=sorted({command['args']['picture'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='screen.picture.load'})
        # FE9B copies the displayed frame into the picture instead (800a4748).
        captured=any(command['type']=='screen.picture' and command['args'].get('mode')=='dissolve' for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]))
        if captured:document['screen_capture']=True
        if pictures or captured:
            document['screen_pictures']={}
            for picture in pictures:
                name='picture-'+picture.replace('.','-');self.textures[name]=self.screen_picture(int(picture.split('.')[1]))
                self.textures[name].save(destination/(name+'.png'));document['screen_pictures'][picture]=name
        document['texture_patches'] = {}
        operations = {}
        for flow in program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    for command in edge.get('commands',[]):
                        if command['type']!='textures.patch':continue
                        # A variable copy (e1) names one installed rectangle per value of its operands.
                        if 'patches' in command['args']:operations.update({patch:program['source']['texture_patches'][patch] for patch in command['args']['patches'].values()})
                        elif command.get('args_from'):raise ValueError('A variable texture copy has no proven operand values.')
                        else:operations[command['args']['patch']] = bytes.fromhex(edge['source']['bytes'])
        palette_uploads = {}
        targets = {}
        clean_words = self.texture_words
        def write(patch):
            """Apply one patch to a copy of the installed VRAM words; return what it wrote."""
            operation=operations[patch];self.texture_words = clean_words.copy()
            if isinstance(operation,bytes) and operation[:3]==bytes((0xfe,0x77,1)):
                # US8008a2e8/80070340: one directory-4 TIM replaces a
                # pixel rectangle and, when it has one, a palette row.
                return self.upload_tim(*struct.unpack_from('<4h',operation,3))
            sx,sy,width,height,dx,dy = struct.unpack_from('<6H',operation,1) if isinstance(operation,bytes) else operation
            if sx+width>1024 or dx+width>1024 or sy+height>512 or dy+height>512:raise ValueError('Texture animation exceeds its atlas.')
            self.texture_words[dy:dy+height,dx:dx+width] = clean_words[sy:sy+height,sx:sx+width]
            return (dx,dy,width,height)
        if operations:
            originals = dict(self.textures)
            words = self.texture_words.copy()
            decoded = {}
            for patch,operation in operations.items():
                target=write(patch)
                if getattr(self,'compose_copies',False) and not self.uploads(operation):
                    # Copies run on the live VRAM words (export_vram): nothing to decode here.
                    decoded[patch]={};targets[patch]=target;document['texture_patches'][patch]={};continue
                if isinstance(target[0],tuple):palette_uploads[patch]=[row for x,y,width,height in target[1:] for row in range(y,y+height)]
                self.textures = {}
                changed = {}
                for texture in originals:
                    if not texture.startswith('texture-'):continue
                    _,status,clut,*region = texture.split('-')
                    if region and region[0]=='atlas':self.texture(int(status,16),int(clut,16),layout=self.texture_layouts[texture])
                    else:self.texture(int(status,16),int(clut,16),tuple(map(int,region)) if region else None)
                    # A copy moves pixel words only; an upload can also replace the palette.
                    if patch not in palette_uploads and self.textures[texture].tobytes()==originals[texture].tobytes():continue
                    if patch in palette_uploads and self.textures[texture].convert('RGBA').tobytes()==originals[texture].convert('RGBA').tobytes():continue
                    # Particles and screen sprites are installed from this
                    # page once; only screen pictures, which are installed
                    # apart, overwrite it (US800a915c saves it).
                    if texture==atlas_key:raise ValueError('A texture upload overwrites the shared particle page.')
                    changed[texture]=self.textures[texture]
                if patch in palette_uploads and not changed:raise ValueError('A texture upload reaches no installed field texture.')
                decoded[patch]=changed;targets[patch]=target
                document['texture_patches'][patch] = {}
            self.texture_words = words
            self.textures = originals
            atomic_runs = self.atomic_texture_runs(program)
            writers = {}
            for patch,changed in decoded.items():
                for texture in changed:writers.setdefault(texture,{}).setdefault(targets[patch],[]).append(patch)
            composed_live = self.vram_active(program,operations)
            for texture,groups in writers.items():
                if composed_live and any(not self.uploads(operations[patch]) for patches in groups.values() for patch in patches):
                    if any(self.uploads(operations[patch]) for patches in groups.values() for patch in patches):raise ValueError('A texture upload changes a live-composed picture.')
                    continue
                if len(groups)==1:
                    # One written rectangle: each patch is the whole picture.
                    for patch in next(iter(groups.values())):
                        name = f'patch-{patch}-{texture}'
                        decoded[patch][texture].save(destination/(name+'.png'))
                        document['texture_patches'][patch][texture] = name
                    continue
                # e1 (80091bbc) copies with MoveImage (80091adc) and advances
                # pc by 0xe (80091dd4) without yielding, so consecutive copies
                # land in one script step before the next frame is drawn. When
                # every write to this picture belongs to such a run and each
                # run rewrites every rectangle the picture reads, the picture
                # after a run is independent of earlier writes: each patch of
                # the run installs the whole composed picture.
                composed=self.compose_texture_runs(texture,groups,atomic_runs,operations,clean_words,originals)
                if composed is not None:
                    for patch,image in composed.items():
                        name=f'patch-{patch}-{texture}';image.save(destination/(name+'.png'))
                        document['texture_patches'][patch][texture]=name
                    continue
                # Several rectangles of one picture change independently, so
                # the picture holds the last copy to each: a patch is then the
                # pixels its rectangle can change, drawn into the live picture.
                if any(patch in palette_uploads for patches in groups.values() for patch in patches):raise ValueError('Interacting texture uploads need combined conversion.')
                base=np.asarray(originals[texture].convert('RGBA'));masks=[]
                columns_of,rows_of=self.texel_words(texture)
                for target,patches in groups.items():
                    mask=np.zeros(base.shape[:2],dtype=bool)
                    for patch in patches:mask|=(np.asarray(decoded[patch][texture].convert('RGBA'))!=base).any(axis=2)
                    # A copy (e1, 80091bbc) rewrites every word of its rectangle,
                    # so where rectangles overlap the picture keeps the copy made
                    # last: the region is then the texels read from the written
                    # words, drawn in execution order. That holds while no copy
                    # changes a palette (the texels outside its words) and none
                    # reads a rectangle another copy writes.
                    dx,dy,width,height=target
                    footprint=(columns_of>=dx)&(columns_of<dx+width)&(rows_of>=dy)&(rows_of<dy+height)
                    recolours=bool((mask&~footprint).any())
                    if recolours:
                        # A palette copy recolours texels outside its words.
                        if any((mask&other).any() for other,_ in masks):raise ValueError('Interacting texture animation regions need combined conversion.')
                    else:
                        if any((footprint&other).any() for other,palette in masks if palette):raise ValueError('Interacting texture animation regions need combined conversion.')
                        if any((footprint&other).any() for other,_ in masks):
                            for patches_of in groups.values():
                                for patch in patches_of:
                                    operation=operations[patch]
                                    if isinstance(operation,bytes) and operation[:1]!=b'\xe1':continue
                                    sx,sy,w,h=(struct.unpack_from('<6H',operation,1) if isinstance(operation,bytes) else operation)[:4]
                                    if any(sx<x+wd and x<sx+w and sy<y+ht and y<sy+h for x,y,wd,ht in groups):raise ValueError('A texture copy reads a rectangle another copy writes.')
                        mask=footprint
                    if not mask.any():continue
                    masks.append((mask,recolours))
                    rows,columns=np.nonzero(mask);left,top,right,bottom=int(columns.min()),int(rows.min()),int(columns.max())+1,int(rows.max())+1
                    cover=np.zeros((bottom-top,right-left,4),dtype=np.uint8);cover[mask[top:bottom,left:right]]=255
                    cover_name=f'region-mask-{len(masks)-1}-{texture}';Image.fromarray(cover,'RGBA').save(destination/(cover_name+'.png'))
                    for patch in patches:
                        name=f'region-{patch}-{texture}'
                        decoded[patch][texture].convert('RGBA').crop((left,top,right,bottom)).save(destination/(name+'.png'))
                        document.setdefault('texture_regions',{}).setdefault(patch,[]).append(dict(texture=texture,image=name,mask=cover_name,position=[left,top]))
        # US800871b0 scales captured palette rows (0,row,256,1). Each installed
        # texture reads one palette row, so a row names the textures, and their
        # uploaded replacements, whose pixels the runtime rescales.
        captures,faded=set(),set()
        for flow in program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    for command in edge.get('commands',[]):
                        if command['type']=='textures.palette.capture':captures.add((command['args']['row'],command['args']['rows']))
                        elif command['type']=='textures.palette.fade':faded.add(command['args']['row'])
        if faded:
            document['palette_rows']={}
            for row in sorted({first+offset for first,rows in captures for offset in faded if offset<rows}):
                names=[]
                for texture in self.textures:
                    if not texture.startswith('texture-'):continue
                    _,status,clut,*_=texture.split('-');status=int(status,16);clut=int(clut,16)
                    depth=(status>>7)&3;x=(clut&63)*16
                    if depth>1 or clut>>6!=row or x>=256:continue
                    if x+(16 if depth==0 else 256)>256:raise ValueError('A palette fade covers part of a texture palette.')
                    names.append(texture)
                    for patch,replacements in document['texture_patches'].items():
                        if texture not in replacements:continue
                        if row not in palette_uploads.get(patch,()):raise ValueError('A faded texture changes pixels without replacing its palette.')
                        names.append(replacements[texture])
                if not names:raise ValueError('A palette fade reaches no installed field texture.')
                document['palette_rows'][str(row)]=names
            document['palette_uploads']={patch:rows for patch,rows in palette_uploads.items() if any(str(row) in document['palette_rows'] for row in rows)}
        document['texture_strips']={}
        for number,animation in enumerate(program.get('source',{}).get('texture_animations',[])):
            sx,sy,width,height,count,dx,dy,velocity=animation['parameters'];drawings=[]
            band_height=height//count
            for texture in tuple(self.textures):
                if not texture.startswith('texture-'):continue
                _,status,clut,*tail=texture.split('-');status=int(status,16);clut=int(clut,16)
                depth=(status>>7)&3;packing=4>>depth;page_x=(status&15)*64;page_y=((status>>4)&1)*256
                if depth<2:
                    px,py=(clut&63)*16,clut>>6
                    if dy<=py<dy+height and dx<px+(16 if depth==0 else 256) and dx+width>px:raise ValueError('Animated palette strips require palette conversion.')
                atlas=bool(tail and tail[0]=='atlas');padding=8 if atlas else 0
                regions=self.texture_layouts[texture][2] if atlas else [(*(map(int,tail) if tail else (0,0,256,256)),0,0)]
                spans=[]
                for u,v,w,h,x,y in regions:
                    relative=page_x*packing+u-dx*packing
                    for row in range(h+padding*2):
                        source_y=page_y+v+min(h-1,max(0,row-padding))-dy
                        if not 0<=source_y<height:continue
                        strip=source_y//band_height
                        if padding and 0<=relative<width*packing:spans.append([strip,x,y+row,padding,relative,source_y,packing,True])
                        first=max(0,-relative);last=min(w,width*packing-relative)
                        if first<last:spans.append([strip,x+padding+first,y+row,last-first,relative+first,source_y,packing,False])
                        if padding and 0<=relative+w-1<width*packing:spans.append([strip,x+padding+w,y+row,padding,relative+w-1,source_y,packing,True])
                if not spans:continue
                # The scene composes every animation of a picture into one
                # drawing and a palette fade scales what it composed; a
                # replaced or copied picture would need those pixels as well.
                if any(texture in replacements for replacements in document['texture_patches'].values()) or any(region['texture']==texture for regions in document.get('texture_regions',{}).values() for region in regions):raise ValueError('Interacting texture strips and replacements require one composed drawing.')
                if sy%256+height>256:raise ValueError('Texture strips cross their decoded source page.')
                def strip_source():return self.strip_picture(status,clut,sx,sy,width,height)
                source=f'strip-{number}-{status:04x}-{clut:04x}'
                self.textures[source]=strip_source();self.textures[source].save(destination/(source+'.png'))
                drawings.append(dict(texture=texture,source=source,spans=spans))
                # A copy (e1) over the scrolled picture changes what the
                # animation draws from then on; a patch that covers it wholly
                # installs the picture the animation scrolls after it.
                for patch,target in targets.items():
                    rectangles=target if isinstance(target[0],tuple) else (target,)
                    if not any(x<sx+width and x+w>sx and y<sy+height and y+h>sy for x,y,w,h in rectangles):continue
                    if isinstance(target[0],tuple) or not (target[0]<=sx and target[1]<=sy and target[0]+target[2]>=sx+width and target[1]+target[3]>=sy+height):raise ValueError('A texture write into part of an animated strip source needs composed conversion.')
                    write(patch)
                    replaced=source+'-patch-'+patch;self.textures[replaced]=strip_source()
                    self.texture_words=clean_words
                    self.textures[replaced].save(destination/(replaced+'.png'))
                    document.setdefault('texture_strip_sources',{}).setdefault(patch,[]).append(dict(animation=str(number),texture=texture,source=replaced))
            document['texture_strips'][str(number)]=dict(width_words=width,strips=count,shift=4,velocity=(velocity+128)%256-128,drawings=drawings)
        if self.vram_active(program,operations):self.export_vram(destination,document,program,operations,atlas_key)
        (destination / 'field.json').write_text(json.dumps(document, separators=(',', ':')) + '\n')
        return document
