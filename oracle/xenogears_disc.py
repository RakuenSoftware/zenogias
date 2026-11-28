# SPDX-License-Identifier: AGPL-3.0-only
"""Read Xenogears' disc table, raw STR movies and title image.

The FAT uses 2048-byte reads for normal files, but movie lengths count 2336-byte
XA sectors. Preserve entire 2352-byte sectors when handing movies to FFmpeg.
No PlayStation renderer or emulator is used by the game.
"""
from pathlib import Path
import struct


def unpack(b):
 n=struct.unpack_from('<I',b,0)[0]
 b=b+bytes(32)
 if n>16000000: raise ValueError('implausible output size')
 out=bytearray(); p=4
 while len(out)<n:
  flags=b[p];p+=1
  for bit in range(8):
   if flags&(1<<bit):
    lo,hi=b[p:p+2];p+=2; off=lo+((hi&15)<<8); length=(hi>>4)+3
    if off==0 or off>len(out):raise ValueError('invalid backreference')
    for _ in range(length):out.append(out[-off])
   else:out.append(b[p]);p+=1
   if len(out)>=n:break
 return bytes(out[:n])

class XenogearsDisc:
    # Loaded-ammunition counters: 96 bytes before the locked mask. The Equip screen indexes them by character
    # weapon id from +0x2286 (801df188; ids 50..99), the Gear screens from +0x22b6.
    AMMUNITION_COUNTERS=(0x22b8,96)
    INVENTORY_BANKS=((0,0x2026,0x1f90,150),(1,0x1d9c,0x1d38,100),(2,0x1ec8,0x1e00,200),(3,0x2120,0x20bc,100),(4,0x221a,0x2184,150))
    DROP_CATEGORIES=(1,2,0,3,4)
    # Kernel A4 records are also the base of enemy battle records. Preserve
    # storage widths here; individual battle rules choose signed arithmetic.
    CHARACTER_STATS = {
        'hp':(0x4c,'H'),'max_hp':(0x4e,'H'),'ep':(0x50,'H'),'max_ep':(0x52,'H'),
        'armour':(0x2d,'B'),'command_loadout':(0x56,'B'),
        'weapon_id':(0x6a,'B'),**{f'accessory_{slot}':(0x74+slot,'B') for slot in range(3)},
        **{f'power_trait{slot}':(4+slot*8,'B') for slot in range(4)},
        'attack':(0x58,'B'),'defence':(0x59,'B'),'agility':(0x5a,'B'),
        'ether':(0x5b,'B'),'ether_defence':(0x5c,'B'),'hit':(0x5e,'B'),'evade':(0x5f,'B'),'special_accuracy':(0x60,'B'),
        'learning_rate':(0x55,'B'),'learning_modifier':(0xa1,'B'),
        **{f'proficiency_{i}':(0x90+i*2,'H') for i in range(7)},
        'physical_exp':(0x3c,'I'),'ether_exp':(0x40,'I'),
        'physical_exp_remaining':(0x44,'i'),'ether_exp_remaining':(0x48,'i'),
        'ether_level':(0x63,'B'),'level':(0x62,'B'),'kill_tracker':(0x3a,'H'),'commands_enabled':(0x7a,'H'),
        'weight_base':(0x77,'B'),'weight_extra':(0x78,'B'),
        # Equipment-derived bytes the menu's recalculation (801e36d4) rebuilds, the weapon words it copies,
        # Billy's four ammunition rows and the weight's tenths digit (801d78b8).
        'attack_bonus':(0x28,'B'),'defence_bonus':(0x29,'B'),'agility_bonus':(0x2a,'B'),'ether_bonus':(0x2b,'B'),'ether_defence_bonus':(0x2c,'B'),
        'hit_bonus':(0x2e,'B'),'evade_bonus':(0x2f,'B'),'bonus30':(0x30,'B'),'bonus31':(0x31,'B'),
        'weapon_trait0':(0x0,'H'),'weapon_trait2':(0x2,'B'),'weapon_trait3':(0x3,'B'),
        'second_weapon_trait0':(0x18,'H'),'second_weapon_trait2':(0x1a,'B'),'second_weapon_trait3':(0x1b,'B'),
        **{f'ammunition_{slot}':(0x6f+slot,'B') for slot in range(4)},'weight_tenths':(0x79,'B'),
        # A gun user's further guns (+0x6b..0x6e): the Equip screen pairs ammunition rows 1..3 with +0x6b..0x6d (801dea08).
        **{f'extra_gun_{slot}':(0x6b+slot,'B') for slot in range(4)},
        **{f'status{offset:x}':(offset,'H') for offset in (0x32,0x34,0x36,0x38,0x7c,0x7e,0x80,0x82,0x84,0x86,0x88,0x8a,0x8c,0x8e)},
    }
    # Original Gear records begin at kernel offset 0x978. The retail
    # damage/item routines access fuel as adjacent u16 words at 0x38/0x3a;
    # Noah's partial C++ header currently labels these as s32 fields.
    GEAR_STATS={'gear_hp':(0x60,'I'),'gear_max_hp':(0x64,'I'),
                'gear_fuel':(0x38,'H'),'gear_max_fuel':(0x3a,'H'),
                'gear_status7c':(0x7c,'H'),'gear_agility':(0x98,'B'),
                'gear_engine_output':(0x3c,'B'),'gear_power_scale':(0x3f,'B'),'gear_armour':(0x70,'H'),
                'gear_power_trait0':(0x12,'B'),'gear_power_trait1':(0x1a,'B'),'gear_power_trait2':(0x22,'B'),
                'gear_status80':(0x80,'H'),'gear_status82':(0x82,'H'),'gear_status84':(0x84,'H'),'gear_status86':(0x86,'H')}
    GEAR_STATS.update({
        'gear_frame_id':(0x2,'B'),
        'gear_engine_id':(0x3,'B'),
        'gear_primary_weapon_id':(0x4,'B'),
        'gear_secondary_weapon_id':(0x5,'B'),
        'gear_tertiary_weapon_id':(0x7,'B'),
        'gear_armour_id':(0x8,'B'),
        # The second gun of Gears 5 and 13 and the attack term the menu's Gear page multiplies by (801e3c2c).
        'gear_second_gun_id':(0xf,'B'),'gear_attribute74':(0x74,'B'),
        'gear_weapon_id':(0xc,'B'),
        'gear_engine_scale':(0x3d,'B'),
        'gear_engine_response':(0x3e,'B'),
        'gear_armour_bonus':(0x40,'H'),
        'gear_ether_defence_bonus':(0x42,'H'),
        'gear_accessory_weight':(0x44,'H'),
        'gear_ability_flags':(0x48,'H'),
        'gear_weight_penalty':(0x4a,'B'),
        'gear_accuracy_bonus':(0x4c,'B'),
        'gear_power_bonus':(0x4d,'B'),
        'gear_attribute4e':(0x4e,'B'),
        'gear_special_options':(0x4f,'B'),
        'gear_element_fire':(0x50,'B'),
        'gear_element_water':(0x51,'B'),
        'gear_element_wind':(0x52,'B'),
        'gear_element_earth':(0x53,'B'),
        'gear_attribute54':(0x54,'B'),
        'gear_attribute55':(0x55,'B'),
        'gear_attribute56':(0x56,'B'),
        'gear_attribute57':(0x57,'B'),
        'gear_weapon_flags0':(0x5c,'B'),
        'gear_weapon_flags1':(0x5d,'B'),
        'gear_weapon_flags2':(0x5e,'B'),
        'gear_weapon_flags3':(0x5f,'B'),
        'gear_weight':(0x68,'H'),
        'gear_ailment_mask':(0x6e,'H'),
        'gear_ether_defence':(0x72,'H'),
        'gear_weight_capacity':(0x75,'B'),
        'gear_status7e':(0x7e,'H'),
        'gear_frame_attribute9c':(0x9c,'B'),
        'gear_frame_attribute9d':(0x9d,'B'),
        'gear_frame_attribute9e':(0x9e,'B'),
        'gear_frame_attribute9f':(0x9f,'B'),
        'gear_weapon_status_mask0':(0x10,'H'),
        'gear_weapon_accuracy0':(0x13,'B'),
        'gear_weapon_status_chance0':(0x14,'B'),
        'gear_weapon_status_mask1':(0x18,'H'),
        'gear_weapon_accuracy1':(0x1b,'B'),
        'gear_weapon_status_chance1':(0x1c,'B'),
        'gear_weapon_status_mask2':(0x20,'H'),
        'gear_weapon_accuracy2':(0x23,'B'),
        'gear_weapon_status_chance2':(0x24,'B'),
        **{f'gear_accessory_{slot}':(0x9+slot,'B') for slot in range(3)},
        **{f'gear_status_duration_{slot}':(0x88+slot,'B') for slot in range(16)},
    })
    def __init__(self, path):
        self.path = Path(path)
        if self.path.suffix.lower() == '.cue':
            import re
            tracks = re.findall(r'^\s*FILE\s+"([^"\n]+)"\s+BINARY\s*$', self.path.read_text(), re.MULTILINE | re.IGNORECASE)
            if len(tracks) != 1:
                raise ValueError('Provide a single-track raw BIN/CUE disc image.')
            self.path = self.path.parent / tracks[0]
        self.f = self.path.open('rb')
        try:
            if self.f.read(12) != bytes.fromhex('00ffffffffffffffffffff00'):
                raise ValueError('A raw 2352-byte BIN is required, including XA movie sectors.')
            if self.path.stat().st_size % 2352:
                raise ValueError('Truncated raw disc: size is not a multiple of 2352.')
            self.identifier = self.read(23, 32).split(b'\0', 1)[0].decode('ascii')
            if self.identifier not in ('DS01_XENOGEARS', 'DS02_XENOGEARS'):
                raise ValueError('This is not a recognized Xenogears disc.')
            table = self.read(24, 32768)
            self.entries = [(int.from_bytes(table[i:i + 3], 'little'),
                             struct.unpack_from('<i', table, i + 3)[0])
                            for i in range(0, len(table) - 6, 7)]
            self.dirs = struct.unpack('<61h', self.read(40, 122))
        except Exception:
            self.f.close()
            raise

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.f.close()

    def read(self, sector, size):
        if sector < 0 or size < 0:
            raise ValueError('Negative disc range.')
        result = bytearray()
        while size:
            count = min(size, 2048)
            self.f.seek(sector * 2352 + 24)
            data = self.f.read(count)
            if len(data) != count:
                raise ValueError('Disc range runs past the image.')
            result.extend(data)
            size -= count
            sector += 1
        return bytes(result)

    def file(self, index):
        sector, size = self.entries[index]
        if size < 0 or sector in (0, 0xffffff):
            return b''
        return self.read(sector, size)

    def field(self, index):
        return self.file(self.dirs[4] + index * 2 + 182)

    def executable(self):
        """Read the root boot executable named by the disc's SYSTEM.CNF.

        The boot program is an ISO9660 file, outside Xenogears' private FAT.
        Disc 1 and Disc 2 use different names and sector locations.
        """
        import re
        volume=self.read(16,2048)
        if volume[:7]!=b'\x01CD001\x01' or struct.unpack_from('<H',volume,128)[0]!=2048:raise ValueError('Invalid boot ISO9660 volume.')
        root=self.read(struct.unpack_from('<I',volume,158)[0],struct.unpack_from('<I',volume,166)[0])
        files={};offset=0
        while offset<len(root):
            length=root[offset]
            if not length:offset=(offset//2048+1)*2048;continue
            if length<34 or offset+length>len(root):raise ValueError('Truncated boot directory record.')
            record=root[offset:offset+length];count=record[32]
            if 33+count>length:raise ValueError('Truncated boot directory name.')
            if not record[25]&2:
                files[record[33:33+count].upper()]=(struct.unpack_from('<I',record,2)[0],struct.unpack_from('<I',record,10)[0])
            offset+=length
        if b'SYSTEM.CNF;1' not in files:raise ValueError('Missing disc boot configuration.')
        configuration=self.read(*files[b'SYSTEM.CNF;1'])
        boot=re.search(rb'(?im)^\s*BOOT\s*=\s*cdrom:\\([^\\\r\n]+)\s*$',configuration)
        if boot is None or boot[1].strip().upper() not in files:raise ValueError('Missing root boot executable.')
        raw=self.read(*files[boot[1].strip().upper()])
        if len(raw)<2048 or raw[:8]!=b'PS-X EXE' or struct.unpack_from('<I',raw,28)[0]>len(raw)-2048:raise ValueError('Truncated original boot executable.')
        return raw

    def initial_campaign_state(self):
        """Decode the kernel's New Game party, not a guessed opening roster.

        Directory 0x10/file3 and offsets follow kernel/gameState.cpp/.h in
        Noah. Read combat stats alongside the party and assigned Gears.
        """
        data = self.file(self.dirs[16] + 1)
        if len(data)<0x231c:raise ValueError('Truncated initial campaign state.')
        party = [member for member in data[0x1d34:0x1d37] if member!=255]
        if not party or any(member>10 for member in party):raise ValueError('Invalid initial party.')
        available = struct.unpack_from('<H',data,0x1d30)[0]
        gears={str(i):struct.unpack_from('<b',data,0x26c+i*0xa4+0xa0)[0] for i in range(11)}
        characters={str(i):dict({name:struct.unpack_from('<'+encoding,data,0x26c+i*0xa4+offset)[0] for name,(offset,encoding) in self.CHARACTER_STATS.items()},ap_per_turn=data[0x16c0+i*0x20+0x17],gear_command_flags=struct.unpack_from('<H',data,0x16da+i*0x20)[0],**{f'abilities_{word}':struct.unpack_from('<H',data,0x16c0+i*0x20+word*2)[0] for word in range(4)}) for i in range(11)}
        locked=struct.unpack_from('<H',data,0x2318)[0]
        for character,stats in characters.items():stats['party_locked']=bool(locked&(1<<int(character)))
        for character,gear in gears.items():
            if gear not in range(-1,20):raise ValueError('Invalid initial Gear assignment.')
            if gear>=0:characters[character].update({name:struct.unpack_from('<'+encoding,data,0x978+gear*0xa4+offset)[0] for name,(offset,encoding) in self.GEAR_STATS.items()})
        return dict(party=party,party_frame_mask=struct.unpack_from('<H',data,0x1d32)[0],available_party=[i for i in range(11) if available&(1<<i)],
                    assigned_gears=gears,
                    inventory={str(category*256+data[ids+slot]):min(99,data[quantity+slot]) for category,ids,quantity,count in self.INVENTORY_BANKS for slot in range(count) if data[ids+slot]!=255 and data[quantity+slot]>0},
                    inventory_slots={str(category):[category*256+data[ids+slot] if data[ids+slot]!=255 and data[quantity+slot]>0 else -1 for slot in range(count)] for category,ids,quantity,count in self.INVENTORY_BANKS},
                    gold=struct.unpack_from('<I',data,0x1924)[0],
                    ammunition_counters=list(data[self.AMMUNITION_COUNTERS[0]:sum(self.AMMUNITION_COUNTERS)]),
                    character_stats=characters)

    def movie(self, file_number):
        index = self.dirs[25] + file_number - 2
        sector, size = self.entries[index]
        if size <= 0 or size % 2336:
            raise ValueError('Movie entry has an invalid XA sector count.')
        length = size // 2336 * 2352
        self.f.seek(sector * 2352)
        data = self.f.read(length)
        if len(data) != length or data[24:28] != bytes.fromhex('60010180'):
            raise ValueError('Movie entry is truncated or is not an STR stream.')
        return data, dict(fat_index=index, sector=sector, xa_bytes=size,
                          raw_bytes=length, directory=25, file_number=file_number)

    def install_movie(self, destination, file_number, *, first_frame=1, final_frame=None, sector_offset=0):
        """Convert an original STR range, keeping its frame numbers in provenance."""
        import hashlib
        import json
        import subprocess
        import tempfile
        data, source = self.movie(file_number)
        frame_numbers = [struct.unpack_from('<I',data,offset+32)[0] for offset in range(0,len(data),2352)
                         if data[offset+24:offset+28]==bytes.fromhex('60010180') and struct.unpack_from('<H',data,offset+28)[0]==0]
        if not frame_numbers or frame_numbers!=sorted(set(frame_numbers)):raise ValueError('Invalid STR frame sequence.')
        if final_frame is None:final_frame=frame_numbers[-1]
        if first_frame not in frame_numbers or final_frame not in frame_numbers or first_frame>final_frame:raise ValueError('Movie range is outside the original STR stream.')
        if not 0<=sector_offset<len(data)//2352:raise ValueError('Invalid movie sector offset.')
        destination=Path(destination);destination.parent.mkdir(parents=True,exist_ok=True)
        start=first_frame-frame_numbers[0];end=final_frame-frame_numbers[0]+1
        with tempfile.TemporaryDirectory(prefix='xeno-str-') as temporary:
            original=Path(temporary)/'movie.str';original.write_bytes(data)
            subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-y','-i',str(original),
                            '-map','0:v:0','-map','0:a:0?',
                            '-vf',f'trim=start_frame={start}:end_frame={end},setpts=PTS-STARTPTS',
                            '-af',f'atrim=start={start/15}:end={end/15},asetpts=PTS-STARTPTS',
                            '-c:v','libtheora','-q:v','8','-pix_fmt','yuv420p','-c:a','libvorbis','-q:a','5',str(destination)],check=True)
        probe=json.loads(subprocess.check_output(['ffprobe','-v','error','-count_packets','-show_streams','-show_format','-of','json',str(destination)]))
        video=next(stream for stream in probe['streams'] if stream['codec_type']=='video')
        if (video['width'],video['height'],int(video['nb_read_packets']))!=(320,224,end-start):raise ValueError('Converted movie changed its dimensions or frame range.')
        audio=next((stream for stream in probe['streams'] if stream['codec_type']=='audio'),{})
        source.update(disc_identifier=self.identifier,sha256=hashlib.sha256(data).hexdigest(),first_frame=first_frame,final_frame=final_frame,sector_offset=sector_offset)
        return dict(file=destination.name,sha256=hashlib.sha256(destination.read_bytes()).hexdigest(),source=source,
                    duration=float(probe['format']['duration']),size=[320,224],audio_channels=audio.get('channels',0))

    def movie_frames(self, file_number, *, first_frame, final_frame, sector_offset=0):
        """Decode STR frames first..final as the 16-bit words a texture movie (fe 67) writes.

        The decoder (801d3538 with mode 0) asks the MDEC for 15-bit output
        without the STP bit (801d46a0), so each channel keeps its top five bits
        and bit 15 is clear. Reading starts sector_offset sectors into the file
        and the sector filter (801d6040) drops sectors until the first frame;
        a frame is complete once its last sector has arrived. Returns the words
        (frames, 224, 320) and, per frame, the sectors read up to its end.
        """
        import subprocess
        import tempfile
        import numpy as np
        data, _ = self.movie(file_number)
        sectors = len(data)//2352
        if not 0 <= sector_offset < sectors:raise ValueError('Invalid movie sector offset.')
        video = [(index, struct.unpack_from('<I', data, index*2352+32)[0]) for index in range(sectors)
                 if data[index*2352+24:index*2352+28] == bytes.fromhex('60010180')]
        numbers = sorted({number for _, number in video})
        if any(number for index, number in video if index < sector_offset and number >= first_frame):raise ValueError('A texture movie reads its first frame before the sector offset.')
        if first_frame not in numbers or final_frame not in numbers or first_frame > final_frame:raise ValueError('Texture movie range is outside the original STR stream.')
        ends = {number: index for index, number in video}
        with tempfile.TemporaryDirectory(prefix='xeno-str-') as temporary:
            original = Path(temporary)/'movie.str';original.write_bytes(data)
            raw = subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-i',str(original),'-map','0:v:0',
                                  '-f','rawvideo','-pix_fmt','rgb24','-'],check=True,capture_output=True).stdout
        frames = np.frombuffer(raw, dtype=np.uint8)
        if frames.size % (320*224*3) or frames.size//(320*224*3) != len(numbers):raise ValueError('Decoded movie frames do not match the STR frame numbers.')
        frames = frames.reshape(-1, 224, 320, 3)[numbers.index(first_frame):numbers.index(final_frame)+1].astype(np.uint16)
        words = (frames[..., 0] >> 3) | ((frames[..., 1] >> 3) << 5) | ((frames[..., 2] >> 3) << 10)
        return words.astype(np.uint16), [ends[number]+1-sector_offset for number in range(first_frame, final_frame+1)]

    def install_archive(self, destination):
        """Preserve every positive FAT resource and raw XA movie sectors."""
        import hashlib
        import json
        import zipfile
        records = []
        with zipfile.ZipFile(destination, 'w', compression=zipfile.ZIP_STORED, allowZip64=True) as archive:
            for index, (sector, size) in enumerate(self.entries):
                if sector == 0xffffff:
                    break
                if sector == 0 or size <= 0:
                    continue
                movie = self.dirs[25] - 1 <= index < self.dirs[26] - 1
                if movie:
                    data, _ = self.movie(index - self.dirs[25] + 2)
                else:
                    data = self.file(index)
                name = f'fat/{index:04d}.bin'
                archive.writestr(name, data)
                records.append(dict(file=name, fat_index=index, sector=sector, table_size=size,
                                    bytes=len(data), raw_xa=movie,
                                    sha256=hashlib.sha256(data).hexdigest()))
            metadata = dict(schema=1, disc=self.identifier, directories=self.dirs, files=records)
            archive.writestr('index.json', json.dumps(metadata, separators=(',', ':')))
        return dict(disc=self.identifier, resources=len(records), format='ZIP_STORED FAT resources; XA movies retain raw2352 sectors')

    def title_image(self):
        from PIL import Image

        index = self.dirs[4] + 183 + 490 * 2
        data = self.file(index)
        # Field490's first upload is the full RGB555 title at VRAM(512,0).
        kind, x, y, move_x, move_y, width, nominal_height = struct.unpack_from('<H2x6H', data)
        chunks = struct.unpack_from('<H', data, 18)[0]
        if (kind, x, y, move_x, move_y, width, nominal_height, chunks) != (
                0x1200, 512, 0, 0, 0, 320, 3, 75):
            raise ValueError('Unrecognized title texture layout; this importer targets the US release.')
        heights = struct.unpack_from(f'<{chunks}H', data, 28)
        if sum(heights) != 224 or any(h <= 0 or h > 3 for h in heights):
            raise ValueError('Invalid title upload heights.')
        offset = (28 + chunks * 2 + 2047) // 2048 * 2048
        pixels = []
        for height in heights:
            size = width * height * 2
            if offset + size > len(data):
                raise ValueError('Truncated title pixels.')
            for value in struct.unpack_from(f'<{width * height}H', data, offset):
                pixels.append(tuple(((value >> shift) & 31) * 255 // 31 for shift in (0, 5, 10)))
            offset += (size + 2047) // 2048 * 2048
        image = Image.new('RGB', (320, 224))
        image.putdata(pixels)
        return image, dict(fat_index=index, field=490, source_bytes=len(data),
                           format='RGB555 chunked VRAM upload', size=[320, 224])
