"""Install-time audio rendering using the owner's US disc sound driver.

Only the audio subsystem runs in the offline MIPS sandbox. Godot receives Ogg
streams and loop offsets; gameplay events remain native wol-engine flows.
CPU, SPU and executable verification belong to wol-engine. Xeno selects its
original banks/sequences and supplies its game's sound-driver entry points.
"""
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile


class AudioAssetImporter:
    @classmethod
    def install(cls,disc,destination,requests,*,cache=None):
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        aliases = {}
        with tempfile.TemporaryDirectory(prefix='xeno-audio-') as temporary:
            for request in sorted(set(requests)):
                if len(request) not in (2,3):raise ValueError('Invalid audio installation request.')
                kind,identifier=request[:2]
                asset_key=request[2] if len(request)==3 else f'{kind}/{identifier}'
                if not isinstance(asset_key,str):raise ValueError('Invalid installed audio asset key.')
                if len(request)==3 and not asset_key.startswith('music/' if kind=='music' else 'sound/'):raise ValueError('Invalid installed audio asset family.')
                if not isinstance(identifier,int) or identifier<0:raise ValueError('Invalid audio identifier.')
                aliases[asset_key]=(kind,identifier)
            identities = sorted(set(aliases.values()))
            converted = {}
            for kind,identifier in identities:
                if cache is None or (disc,kind,identifier) not in cache:continue
                payload,metadata=cache[(disc,kind,identifier)]
                filename=f'{kind}-{identifier}.ogg';(destination/filename).write_bytes(payload)
                converted[(kind,identifier)]=dict(metadata,file=filename)
            jobs = [(kind,identifier,Path(temporary)/f'{kind}-{identifier}.wav') for kind,identifier in identities if (kind,identifier) not in converted]
            records = cls(disc).render(jobs)
            for (kind,identifier,original),metadata in zip(jobs,records):
                filename = f'{kind}-{identifier}.ogg'
                subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-y','-i',str(original),'-c:a','libvorbis','-q:a','6',str(destination/filename)],check=True)
                converted[(kind,identifier)] = dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest(),**metadata)
                if cache is not None:cache[(disc,kind,identifier)]=((destination/filename).read_bytes(),dict(converted[(kind,identifier)]))
            return {key:converted[identity] for key,identity in aliases.items()}

    # 80019734..80019764: directory 0 files 2..5 (banks 0, 38, 1, 2) are registered at boot.
    BOOT_RESIDENT_BANKS=frozenset((0,38,1,2))

    def __init__(self, disc):
        self.disc = disc

    def render(self,requests,maximum_seconds=900):
        """Render a batch in one shared-engine host; each request gets a fresh driver/DSP."""
        if not isinstance(maximum_seconds,int) or maximum_seconds<=0:raise ValueError('Invalid audio time budget.')
        requests=list(requests)
        if not requests:return []
        root = Path(__file__).resolve().parents[1]
        godot = os.environ.get('GODOT_BIN') or shutil.which('godot-dotnet')
        if not godot:raise ValueError('The Godot .NET executable is required for shared engine audio installation (set GODOT_BIN).')
        with tempfile.TemporaryDirectory(prefix='xeno-shared-audio-') as temporary:
            folder = Path(temporary)
            jobs,provenance = [],[]
            for request_index,(kind,identifier,destination) in enumerate(requests):
                if kind not in ('music','sound','field_sound','movie_sound','gear_sound','gear_base_sound','party_gear_sound','battle_sound','battle_voice','character_sound','sprite_sound','ability_sound'):raise ValueError('Unknown audio asset family.')
                sound_id=identifier;additional_banks=[]
                if kind in ('sound','field_sound','movie_sound'):
                    bank = self.disc.file(24)
                    sequence = self.disc.file(self.disc.dirs[4]+0xa8-2)
                    if kind=='movie_sound':
                        # 80085788: fe a0 cue list n reads sound set index 0x115+n of
                        # directory 0x1c; 80085678 plays its sounds against the movie.
                        cue_list,sound_id=divmod(identifier,65536)
                        if not 0<=cue_list<0xff:raise ValueError('Invalid original movie cue list.')
                        sequence=self.disc.file(self.disc.dirs[28]+0x115+cue_list-2)
                        if sequence[:4]!=b'seds' or len(sequence)<24:raise ValueError('Movie cue list has no original sound set.')
                        # 80085678 names a sound by the set's identifier (handle +0x14) in the high half.
                        sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
                    # The field's common sequences also select resident bank1
                    # (night insects, sound273); file26 is the same bank1 used
                    # by the original battle loader's directory2C/file6.
                    common=self.disc.file(26)
                    if common[:4]!=b'wds ' or struct.unpack_from('<H',common,32)[0]!=1:raise ValueError('Missing original common field sample bank1.')
                    additional_banks=[common]
                    if kind in ('sound','movie_sound'):
                        # The boot loader also keeps directory0/file5 resident.
                        # Field explosions (for example sound148) select bank2.
                        resident=self.disc.file(27)
                        if resident[:4]!=b'wds ' or struct.unpack_from('<H',resident,32)[0]!=2:raise ValueError('Missing original field sample bank2.')
                        additional_banks.append(resident)
                    if kind=='field_sound':
                        resource,sound_id=divmod(identifier,65536)
                        # 8008aacc: resource n < 0x80 is index n+2 of directory 0x1c,
                        # n >= 0x80 index (n&0x7f)+0x1f of directory 0x2d (80028470(0x2c,1));
                        # 8004f370, which would select directory 0x1c file 4, is never set.
                        if not 0<=resource<0x100:raise ValueError('Invalid original field sample bank.')
                        selected=self.disc.file(self.disc.dirs[28]+resource if resource<0x80 else self.disc.dirs[45]+(resource&0x7f)+0x1d)
                        if selected[:4]!=b'wds ':raise ValueError('Invalid original field sample bank.')
                        # Resource 0 is the resident bank 0 itself (byte-identical to file 24).
                        if selected!=bank:additional_banks.append(selected)
                elif kind=='battle_sound':
                    # Battle-event loader reads file4 in directory20. The disc FAT
                    # directory entry addresses file2, hence the two-file offset.
                    sequence=self.disc.file(self.disc.dirs[32]+2)
                    bank=self.disc.file(24)
                    if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                        raise ValueError('Battle sound sequence does not match the resident sample bank.')
                    sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
                elif kind in ('battle_voice','character_sound','sprite_sound','ability_sound'):
                    if kind=='battle_voice':
                        # Battle event OP48 (801e8750 -> 800b838c). The table at
                        # 800c35dc holds {first file, first sound} per voice set,
                        # in directory 0x2d (80028470(0x2c,1)): file `first` is
                        # the set's sequence and each following file one clip's
                        # sample bank. Set 8 always loads its single bank.
                        from .xenogears_disc import unpack
                        voice_set,clip=divmod(identifier,256)
                        overlay=unpack(self.disc.file(38))
                        if hashlib.sha256(overlay).hexdigest()!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified battle voice table.')
                        if not 0<=voice_set<=10:raise ValueError('Invalid battle voice set.')
                        rows=struct.unpack_from('<24H',overlay,0x800c35dc-0x8006faf0)
                        first,first_sound=rows[voice_set*2:voice_set*2+2]
                        clips=(rows[voice_set*2+2]-first-1) if voice_set<10 else 1
                        if rows[22:24]!=(0,0) or not 0<=clip<clips or voice_set==8 and clip:raise ValueError('Invalid battle voice clip.')
                        sequence=self.disc.file(self.disc.dirs[45]+first-2);embedded=self.disc.file(self.disc.dirs[45]+first-1+clip)
                        sound_id=first_sound+clip
                    elif kind=='character_sound':
                        from .battle_assets import BattleAssetImporter
                        from .rig_assets import RigAssetImporter
                        character,sound_id=divmod(identifier,256)
                        if not 0<=character<len(BattleAssetImporter.PARTY_SPRITE_FILES):raise ValueError('Unverified character attack sound resource.')
                        # Basic attack fragments use the character sprite's file
                        # number +17, in directory2D (battleSpriteLoader.cpp).
                        bundle=self.disc.file(self.disc.dirs[45]+BattleAssetImporter.PARTY_SPRITE_FILES[character]+15)
                        resources=RigAssetImporter.parts(bundle)
                        sequences=[part for part in resources[3:] if part[:4]==b'seds']
                        banks=[part for part in resources[3:] if part[:4]==b'wds ']
                        if len(sequences)!=1 or len(banks)!=1:raise ValueError('Ambiguous character attack audio resources.')
                        sequence,embedded=sequences[0],banks[0]
                    elif kind=='ability_sound':
                        from .rig_assets import RigAssetImporter
                        ability,sound_id=divmod(identifier,256)
                        if not 0<=ability<512:raise ValueError('Invalid original ability sound resource.')
                        resources=RigAssetImporter.parts(self.disc.file(self.disc.dirs[14]+ability*2+0x20))
                        sequences=[part for part in resources[3:] if part[:4]==b'seds'];banks=[part for part in resources[3:] if part[:4]==b'wds ']
                        if len(sequences)!=1 or len(banks)>1:raise ValueError('Ambiguous original ability audio resources.')
                        sequence,embedded=sequences[0],banks[0] if banks else None
                    else:
                        # mainBattleSpriteCallback_phase2 loads directory2C/file3.
                        # The on-foot enemy action path additionally loads file7.
                        sequence=self.disc.file(self.disc.dirs[44]+1)
                        embedded=self.disc.file(self.disc.dirs[44]+5)
                    bank=self.disc.file(24)
                    # Sequences start on resident bank0 and may select their
                    # separately loaded fragment/voice bank internally.
                    if len(sequence)<24 or sequence[:4]!=b'seds' or len(bank)<34 or (embedded is not None and len(embedded)<34) or bank[:4]!=b'wds ' or (embedded is not None and embedded[:4]!=b'wds ') or struct.unpack_from('<H',sequence,22)[0]!=struct.unpack_from('<H',bank,32)[0] or (embedded is not None and struct.unpack_from('<H',embedded,32)[0]==struct.unpack_from('<H',bank,32)[0]):raise ValueError('Sprite attack banks do not match the resident-plus-fragment layout.')
                    additional_banks=[] if embedded is None else [embedded]
                    sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
                elif kind in ('gear_base_sound','party_gear_sound'):
                    from .rig_assets import RigAssetImporter
                    model,sound_id=divmod(identifier,256)
                    if kind=='party_gear_sound':
                        from .xenogears_disc import unpack
                        overlay=unpack(self.disc.file(38))
                        if hashlib.sha256(overlay).hexdigest()!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified party Gear audio table.')
                        start=overlay[0x800c3508-0x8006faf0+model*2]
                        if not start:raise ValueError('Party Gear sound references an absent original model.')
                        control=self.disc.file(self.disc.dirs[41]+start)
                    elif model==0:control=self.disc.file(self.disc.dirs[41]+1)
                    elif model in (1,2,3):
                        # Verified opening enemy set: models 0 and 2. Its model and
                        # control pointers are independent within the battle bundle.
                        enemies=self.disc.file(self.disc.dirs[13]+19)
                        index={1:0,2:2,3:1}[model]
                        offset=struct.unpack_from('<I',enemies,8+index*12)[0]
                        control=enemies[offset:]
                    elif model>=4:
                        enemy_set,index=divmod(model-4,8)
                        enemies=self.disc.file(self.disc.dirs[13]+enemy_set*2+1)
                        if index>=enemies[0] or not enemies[8+index*12+8]:raise ValueError('Base Gear sound has no mounted source model.')
                        offset=struct.unpack_from('<I',enemies,8+index*12)[0];control=enemies[offset:]
                    else:raise ValueError('Unverified base Gear sound resource.')
                    container=RigAssetImporter.parts(control)
                    sequence=RigAssetImporter.parts(container[-1])[1]
                    bank=self.disc.file(24)
                    if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                        raise ValueError('Base Gear sound sequence does not match the verified sample bank.')
                    sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
                elif kind=='gear_sound':
                    from .rig_assets import RigAssetImporter
                    auxiliary,sound_id=divmod(identifier,256)
                    # Every listed bank is reached the same way: the Gear's
                    # action-26 setup runs OP04, whose selector indexes the
                    # table at Battle overlay 800c3530 and adds its operand.
                    # Party Gears use selector 0 (base 1): Weltall 2, Heimdal 5
                    # (`04 04 00 00`), Brigandier 6. Mounted enemies use
                    # selector 2 (base 164): 166/167 in the cave, Schpariel
                    # 173, Sword Seraph 194, Clawknight 198. Each resource is
                    # directory 2A file bank-2 with two members, the second a
                    # six-entry container whose entry 1 is sequence 256 on
                    # resident bank 0 (checked below). 198 carries only that
                    # sequence; its own samples are absent, not misplaced.
                    # Vierge is selector 0 operand 3 (`04 03 00 00`, bank 4) and Stier
                    # operand 7 (`04 07 00 00`, bank 8); the second Gigafoot model of
                    # enemy set 2 is selector 3 (base 99) operand 9, bank 108, which
                    # like 198 holds the sequence alone. The guest Gear 0x11 of formation flag
                    # 0x10 is selector 0 operand 0x12 (`04 12 00 00`), bank 19, also the sequence alone.
                    if auxiliary not in (2,4,5,6,8,19,108,166,167,173,194,198,220):raise ValueError('Unverified Gear sound resource.')
                    resource=RigAssetImporter.parts(self.disc.file(self.disc.dirs[42]+auxiliary-2))
                    if len(resource)!=2:raise ValueError('Gear sound resource is not a model and sound pair.')
                    members=RigAssetImporter.parts(resource[1])
                    if len(members)!=6:raise ValueError('Gear sound resource has no six-entry sound container.')
                    sequence=members[1]
                    if len(sequence)<24:raise ValueError('Gear sound resource has no sequence.')
                    bank=self.disc.file(24)
                    if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                        raise ValueError('Gear sound sequence does not match the verified sample bank.')
                    # Retail event type5 resolves the sequence ID before playing a
                    # local effect number (Battle overlay 0x800ae220..0x800ae29c).
                    sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
                else:
                    sequence = self.disc.file(self.disc.dirs[28]+18+identifier*2)
                    bank_id = struct.unpack_from('<H',sequence,22)[0]
                    bank = None
                    if bank_id==0:
                        # Bank 0 is the resident sample bank (file 24, 'wds ' id 0), always loaded; directory 28
                        # holds only the field banks. Music 36 ("zonbi") is the one sequence on disc 1 that names it.
                        resident=self.disc.file(24)
                        if resident[:4]==b'wds ' and struct.unpack_from('<H',resident,32)[0]==0:bank=resident
                    for index in range(80 if bank is None else 0):
                        candidate = self.disc.file(self.disc.dirs[28]+17+index*2)
                        if candidate[:4]==b'wds ' and struct.unpack_from('<H',candidate,32)[0]==bank_id:
                            bank = candidate
                            break
                    if bank is None:raise ValueError(f'Missing sample bank {bank_id} for music {identifier}.')
                    # Field music can switch from its own instruments to the
                    # resident effects bank (for example music16 uses FC/7C 0).
                    # The retail loader keeps bank0 resident while loading music.
                    resident=self.disc.file(24)
                    if resident[:4]!=b'wds ' or struct.unpack_from('<H',resident,32)[0]!=0:raise ValueError('Missing resident music sample bank.')
                    if bank_id!=0:additional_banks=[resident]
                if kind in ('gear_sound','gear_base_sound','party_gear_sound','battle_sound','battle_voice','sprite_sound','character_sound','ability_sound'):
                    # Sequences can select another bank with FC/7C while playing;
                    # the header's initial bank0 does not describe all instruments.
                    # Directory2C files5/6 supply the battle banks2/1. Leaving them
                    # absent makes the retail driver fall back to bank0's UI tones.
                    battle_banks=[]
                    for offset,expected in ((4,1),)+(((3,2),) if kind in ('gear_sound','gear_base_sound','party_gear_sound','battle_sound') else ()):
                        battle_bank=self.disc.file(self.disc.dirs[44]+offset)
                        if battle_bank[:4]!=b'wds ' or len(battle_bank)<34 or struct.unpack_from('<H',battle_bank,32)[0]!=expected:raise ValueError('Missing original battle sample bank '+str(expected))
                        battle_banks.append(battle_bank)
                    # On-foot fragments occupy bank2's SPU region; their own
                    # bank replaces it, while common bank1 remains resident.
                    additional_banks=battle_banks+additional_banks
                destination = Path(destination).resolve()
                bank_path,sequence_path=folder/f'bank-{request_index}.bin',folder/f'sequence-{request_index}.bin'
                bank_path.write_bytes(bank);sequence_path.write_bytes(sequence)
                additional_paths=[]
                for index,additional in enumerate(additional_banks):
                    path=folder/f'bank-{request_index}-additional-{index}.bin';path.write_bytes(additional);additional_paths.append(str(path))
                jobs.append(dict(kind=kind,sound_id=sound_id,bank=str(bank_path),sequence=str(sequence_path),additional_banks=additional_paths,
                                 destination=str(destination),maximum_seconds=maximum_seconds))
                provenance.append(dict(sequence_sha256=hashlib.sha256(sequence).hexdigest(),bank_sha256=hashlib.sha256(bank).hexdigest(),**(dict(additional_bank_sha256=[hashlib.sha256(value).hexdigest() for value in additional_banks]) if additional_banks else {})))
            pending=list(range(len(jobs)));records=[None]*len(jobs);discovered={}
            boot_banks=self.BOOT_RESIDENT_BANKS
            while pending:
                (folder/'job.json').write_text(json.dumps(dict(disc=str(self.disc.path.resolve()),requests=[jobs[index] for index in pending],result=str(folder/'result.json'))))
                (folder/'result.json').unlink(missing_ok=True)
                result = subprocess.run([godot,'--headless','--audio-driver','Dummy','--path',str(root),
                    'res://installation/audio_installation.tscn','--','--audio-job='+str(folder/'job.json')],
                    capture_output=True,text=True,timeout=max(60,maximum_seconds*len(pending)*2))
                if result.returncode or not (folder/'result.json').is_file():
                    raise ValueError('Shared WoL audio installation failed: '+result.stdout+result.stderr)
                rendered=json.loads((folder/'result.json').read_text())
                if len(rendered)!=len(pending):raise ValueError('Shared audio installation returned an incomplete batch.')
                retry=[]
                for index,record in zip(pending,rendered):
                    if 'required_sample_bank' not in record:
                        record['source'].update(provenance[index]);records[index]=record;continue
                    bank_id=record['required_sample_bank']
                    if not isinstance(bank_id,int) or isinstance(bank_id,bool) or not 0<=bank_id<256:raise ValueError('Invalid original sample-bank request.')
                    job=jobs[index]
                    for path in [job['bank']]+job['additional_banks']:
                        if struct.unpack_from('<H',Path(path).read_bytes(),32)[0]==bank_id:raise ValueError(f'Original sample bank {bank_id} was loaded but became unavailable for {job["kind"]} {job["sound_id"]}.')
                    if bank_id not in discovered:
                        payload=None
                        if bank_id==1 and job['kind']=='music':
                            # Field music can select bank1 (music24 in field 80,
                            # the Lair hangar, plays FC/7C 1). The common bank1
                            # (file26) stays resident beside bank0 in fields, as
                            # for the field's common sound sequences above.
                            common=self.disc.file(26)
                            if common[:4]==b'wds ' and struct.unpack_from('<H',common,32)[0]==1:payload=common
                        for candidate_index in range(80 if payload is None else 0):
                            candidate=self.disc.file(self.disc.dirs[28]+17+candidate_index*2)
                            if len(candidate)>=34 and candidate[:4]==b'wds ' and struct.unpack_from('<H',candidate,32)[0]==bank_id:
                                payload=candidate;break
                        if payload is None and job['kind']=='sound' and bank_id not in boot_banks:
                            # An unbanked field sound plays while slot 3 (80062524) holds bank 2: the field's
                            # start (80077f04) copies the boot bank-2 handle 800595ac into it, and only fe b0
                            # (8008aacc) replaces it. The registered banks are then the boot banks 0, 38, 1, 2
                            # (80019734..80019764), the music bank (found above) and nothing else, so a bank
                            # the music list does not supply is absent. The driver's bank opcodes 8003e44c and
                            # 8003e4f0 look the id up (800383ec) and, when it is absent, keep the list head
                            # 80059558: bank 0, registered first at boot and never released (its handle is not
                            # stored). The original sequence therefore plays those notes on bank 0.
                            if bank_id in job.setdefault('fallback_banks',[]):raise ValueError(f'Absent sample bank {bank_id} did not fall back for {job["kind"]} {job["sound_id"]}.')
                            job['fallback_banks'].append(bank_id);retry.append(index);continue
                        if payload is None:raise ValueError(f'No original sample bank {bank_id} supplies {job["kind"]} {job["sound_id"]}.')
                        path=folder/f'discovered-bank-{bank_id}.bin';path.write_bytes(payload);discovered[bank_id]=(str(path),hashlib.sha256(payload).hexdigest())
                    path,digest=discovered[bank_id];job['additional_banks'].append(path);provenance[index].setdefault('additional_bank_sha256',[]).append(digest);retry.append(index)
                # Only incomplete assets are re-rendered, each in a fresh original
                # driver/DSP. No partially rendered audio is published or restored.
                pending=retry
            return records
