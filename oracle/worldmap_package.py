# SPDX-License-Identifier: AGPL-3.0-only
"""Typed world-map packages for the nine story maps of disc 1.

The world-map program is private FAT file 37, loaded at 0x8006faf0. Every table
below is read from that program or from the map's own metadata and terrain
files; addresses name the retail routine that consumes the value. Sections and
bits whose consumer has not been established are rejected, never guessed.
"""
import hashlib
import json
import struct
from pathlib import Path
import numpy as np
from .xenogears_disc import unpack

PROGRAM_FILE=37
PROGRAM_BASE=0x8006faf0
PROGRAM_SHA256='4c15fd32b3a03d7cd5ea4403dcaabc70abaf99b6aaca65d63d6866803edaac70'
DATA_DIRECTORY=0x24
# Battles launched from the map are addressed as source 0x800 + configuration*16 + region.
WORLD_MAP_ENCOUNTER_SOURCE=0x800
EXIT_KINDS=('confirm','contact','dock','progress','message')
EXIT_GROUPS=('foot','gear','yggdrasil','progress')
# Metadata sections in header order (count word 0x1a, 26 offsets, end offset).
SECTIONS=('tables','models','collision','placements','section_14','section_18','names','section_20','section_24','section_28')
UNCONVERTED={
    'section_14':'+0x14 (0x6800 bytes, read at 0x80085f5c/0x800862d8): content not identified',
    'section_18':'+0x18 (0xa800 bytes, read by 0x80088f70..0x80089754): content not identified',
    'section_20':'+0x20 (read at 0x80074e5c): content not identified',
    'section_24':'+0x24 (read at 0x80075034): content not identified',
    'section_28':'+0x28: no reader identified',
}


class WorldMapRules:
    """Constant tables of the world-map program, read from the owned disc."""
    _cache={}

    @classmethod
    def load(cls,disc):
        key=id(disc)
        if key not in cls._cache:
            rules=cls(unpack(disc.file(PROGRAM_FILE)))
            # The kernel ratan2 octant (8004b32c reads 80057030, 1025 halfwords) that 800941c4 aims the Yggdrasil with.
            executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
            rules.yggdrasil['arctangent']=list(struct.unpack_from('<1025h',executable,2048+0x80057030-load))
            cls._cache[key]=rules
        return cls._cache[key]

    def __init__(self,program):
        if hashlib.sha256(program).hexdigest()!=PROGRAM_SHA256:raise ValueError('Unverified world-map program (FAT file 37).')
        self.program=program
        half=lambda address,count:struct.unpack_from(f'<{count}h',program,address-PROGRAM_BASE)
        word=lambda address,count:struct.unpack_from(f'<{count}i',program,address-PROGRAM_BASE)
        code=lambda address:struct.unpack_from('<I',program,address-PROGRAM_BASE)[0]
        # 0x80071b9c: the first compared threshold is 0x8009b566; the list ends with -1.
        thresholds=half(0x8009b566,9)
        if thresholds[8]!=-1 or list(thresholds[:8])!=sorted(thresholds[:8]):raise ValueError('Invalid world-map progress thresholds.')
        self.progress_thresholds=tuple(thresholds[:8])
        # 0x80071be0: record 0x8009b57c + (index+1)*8 = {base, chunks x, chunks z, exit mode}.
        self.configurations=tuple(half(0x8009b584+index*8,4) for index in range(9))
        if any(record[1:3]!=(16,16) for record in self.configurations):raise ValueError('Unsupported world-map chunk dimensions.')
        # 0x80075ecc: weight row thresholds start at 0x8009b57a and end with -1.
        rows=half(0x8009b57a,4)
        if rows[3]!=-1:raise ValueError('Invalid world-map encounter stage thresholds.')
        self.encounter_stages=tuple(rows[:3])
        # 0x80093f18: per split shape, origin {x,z} at 0x8009b464 and normal {x,z} at 0x8009b364 (16-byte records).
        self.split_origins=tuple((word(0x8009b464+shape*16,1)[0],word(0x8009b464+shape*16+8,1)[0]) for shape in range(16))
        self.split_normals=tuple((word(0x8009b364+shape*16,1)[0],word(0x8009b364+shape*16+8,1)[0]) for shape in range(16))
        # 0x80094088: the slide normal {x, z} of a split shape at 0x8009b264 (16-byte records), the retry direction of a
        # step the terrain refuses (0x800951a8).
        self.slide_normals=tuple((word(0x8009b264+shape*16,1)[0],word(0x8009b26c+shape*16,1)[0]) for shape in range(16))
        # 0x80094060: halfword [travel mode*8 + terrain] at 0x8009bac8, 1 = may enter.
        self.passability=tuple(half(0x8009bac8+mode*16,8) for mode in range(8))
        if any(value not in (0,1) for row in self.passability for value in row):raise ValueError('Invalid world-map passability table.')
        # 0x80075eb4..0x80075ec8: on terrain 4 the region is replaced through 0x8009a3a0.
        if code(0x80075eb4)!=0x24030004:raise ValueError('Unverified remapped terrain type.')
        self.remapped_terrain=4
        self.region_remap=half(0x8009a3a0,16)
        if any(not 0<=value<16 for value in self.region_remap):raise ValueError('Invalid encounter region remap.')
        # 0x80075258..0x80075264: 0x300 steps aboard the Yggdrasil (flag 0x4000 of +0x1834), 0x180 otherwise.
        if (code(0x80075258),code(0x80075260),code(0x80075264))!=(0x30424000,0x24020300,0x24020180):raise ValueError('Unverified encounter periods.')
        self.foot_period,self.aboard_period=0x180,0x300
        # 0x800923dc / 0x80072324 / 0x800928f0: the fader starts at 0xf8 and loses 4 per frame; the busy flag
        # 0x8009c178 clears on the update that takes it below zero.
        if (code(0x800923dc),code(0x80072324))!=(0x240200f8,0x24020004):raise ValueError('Unverified world-map fade.')
        self.fade_frames=0xf8//4+1
        # 0x8008a384: the party leader's speed +4a on foot, map units per 30 Hz frame (the step is scaled by it,
        # 0x8008a72c -> checkWorldmapPosition).
        if code(0x8008a384)!=0x24020008:raise ValueError('Unverified world-map walking speed.')
        self.foot_speed=8
        # 0x80091ba4..0x80091bb8 (camera task init, travel modes 1..5): distance 0x460 (16.16 at 0x8009d3f0) and
        # pitch -0x260 (0x8009bd38, 4096 per turn); 0x80072bd8 SetGeomScreen(0x100).
        if (code(0x80091ba4),code(0x80091bb0),code(0x80072bd8))!=(0x3c020046,0x2402fda0,0x24040100):raise ValueError('Unverified world-map camera.')
        self.camera_distance,self.camera_pitch,self.projection=0x460,0x260,0x100
        # 0x80084d38..0x80084d44: the landmark collision search (0x80084d00, called by the mover 0x80095414 at
        # 0x800955f4) only tests a placement whose instance flags (+4, copied from placement +2 at 0x80084698) have
        # bit 0 set. Run-time writers of those flags only clear them (0x8007956c, 0x8007a464, 0x8007cd74, ...).
        if (code(0x80084d38),code(0x80084d40),code(0x800955f4))!=(0x96220004,0x30420001,0x0c021340):raise ValueError('Unverified landmark collision gate.')
        self.landmark_collision_flag=1
        # Minimap. 80073e30 builds the background POLY_FT4: screen (0xd0,0x78)..(0x137,0xd7), uv (0,0x80)..(0x7f,0xff),
        # grey 0x80, 4-bit page (0x380,0x100) with abr 0, clut (0x100,0x1fe), semi-transparent (80043bfc). 80073fd4: eight
        # POLY_G3 of the radar (code 0x30, semi-transparent) red (0xff,0x40,0x40) at the first corner and black at the
        # others, drawn after a DR_TPAGE with abr 1 (80073fa8); 80074040: 64 TILEs 2x2 (code 0x60), colour (0x80,0x80,0x10).
        # 800740b8 draws them: the radar from the shape 8009a340 (four triangles of three SVECTORs) turned by the camera
        # heading 8009bd3a and placed at the party's map x/315 + 0x30 and z/341 + 0x78 with t.z 0x100 = H (80072bc8)
        # under the geometry offset (0xa0, 8009be0c) of 8007199c; points of interest are bits of the field variable
        # word pair 254/255 (+0x1b2c): bit 24 the saved Yggdrasil (+0x182c), 25 the drifting object (+0x184e), 26 the
        # Thames (+0x1844) at x/315 + 0xcf, z/341 + 0x77, every other bit the table 8009b6f4 + (0xd0, 0x78).
        immediate=lambda address,opcode=9:(lambda value:value&0xffff if value>>26==opcode else None)(code(address))
        if [immediate(address) for address in (0x80073e50,0x80073e5c,0x80073e60,0x80073e74,0x80073e88,0x80073e9c,0x80073eb0,0x80073e3c,0x80073f30,0x80073f44)]!=[0xd0,0x78,0x137,0xd7,0x80,0x7f,0xff,0x380,0x100,0x1fe]:raise ValueError('Unverified minimap background.')
        if [immediate(address) for address in (0x80073fe4,0x80073fe8,0x80073fec,0x80073fac,0x80074048,0x8007404c,0x80074050,0x80074054)]!=[0x30,0xff,0x40,1,0x60,0x80,0x10,2]:raise ValueError('Unverified minimap radar and points.')
        if (code(0x8007414c),code(0x80074154),code(0x80074160),code(0x8007416c),immediate(0x80074190),immediate(0x800741b4),immediate(0x800743b0),immediate(0x800743dc),immediate(0x80074488),immediate(0x80074498),immediate(0x800740cc),immediate(0x800742dc),code(0x80072bc8))!=(0x3c02d00d,0x344200d1,0x3c06300c,0x34c60301,0x30,0x78,0xcf,0x77,0xd0,0x78,0xa340,0xb6f4,0x24020100):raise ValueError('Unverified minimap placement.')
        # Yggdrasil task (init 8008e190, update 8008e76c). Speed +4a by type through the table 800709f8: type 0 keeps
        # none, 1 and 2 take 0xc (8008e23c), 3 and 4 take 0x20 (8008e244). Arrival mode 3 (8008e4bc) starts state 0x28
        # with waypoint index +7c = 0 (8008e4cc). State 0x28 (8008fc8c) aims at waypoint {x, z} of 8009b1ac (8 bytes,
        # 8008fcc8/8008fcec) through 800941c4 (heading = ratan2(dz, dx) + 0x400, direction (rsin, -rcos)), counts the
        # index and enters 0x29; at index 4 (8008fd44) it enters 0x2a with the timer +22 = 0x40 (8008fd58). State 0x29
        # moves through 8008bec8 (each axis steps direction * (speed / 2) until it is within 5 units, 8008bef8/8008bf58)
        # and returns to 0x28 when both are. Every state turns the drawn heading toward the aim by 0x10 a frame once
        # they differ by more than 0x10 (8008fda0..8008fe20, the difference wrapped beyond 0x800). State 0x2a counts
        # the timer below zero (8008fee0), then names field 0x50 entry 1 with the camera heading as the field arrival
        # (8008fef8..8008ff38) and disables encounters. 800905e8..8009066c stores position >> 12 and heading in the
        # campaign's saved Yggdrasil cells every frame.
        if [code(address) for address in (0x8008e4c0,0x8008fcc8,0x8008fcec,0x8008fd44,0x8008fd58,0x8008fef8,0x8008ff0c,0x8008fe0c,0x8008fe1c,0x8008fdc0,0x8008fdec,0x8008bef8,0x8008bf58,0x8008e240,0x8008e244)]!=[0x24020028,0x8422b1ac,0x8422b1b0,0x24020004,0x24030040,0x24020050,0x24020001,0x2442fff0,0x24420010,0x28420801,0x28420011,0x28420005,0x28420005,0x2402000c,0x24020020]:raise ValueError('Unverified Yggdrasil departure.')
        speeds={0x8008e234:None,0x8008e23c:0xc,0x8008e244:0x20};types=struct.unpack_from('<5I',program,0x800709f8-PROGRAM_BASE)
        self.yggdrasil=dict(speeds=[speeds[target] for target in types],arrive=5,turn=0x10,departures={'3':dict(waypoints=[list(half(0x8009b1ac+index*8,1)+half(0x8009b1b0+index*8,1)) for index in range(4)],wait=0x40,field=0x50,entry=1)})
        # Player control of the Yggdrasil (task 7 state 3, 8008ee78) and the map Gear (task 4 state 1, 8008c95c). The pad's
        # direction nibble (held >> 12) jumps through 80070bb4 (ship, 80090e14) and 80070b84 (Gear, 80090c68): each target
        # loads the camera heading 8009bd3a and either stores it (up) or adds the immediate of the addiu at target + 0xc;
        # targets 80090ee0 / 80090d34 keep the heading. The ship's drawn heading turns at most 0x80 a frame toward the pad's
        # (8008efcc..8008effc); the disembark search (8008e0f0, called at 8008eecc) tries headings 0..0xf00 by 0x100 at
        # distance 0x68000 for mover row 2; state 0x14 sinks the hull 0x800 a frame (8008f8d8); a step leaves the hull
        # 0x18000 below the ground's y (8008f0bc), the arrival 0x40000 above it (8008e2dc); the type-1 ship keeps state 3 on
        # terrain 3 (8008f23c). The Gear moves at 0xc (8008c57c), walks out of the ship sin/cos * 0x60 (8008d1c4..8008d1d0:
        # (s << 1) + s, << 5) and becomes travel mode 2 (8008d340); disembarking clears flags 0xc000 (8008f9a4).
        if [code(address) for address in (0x8008efcc,0x8008efec,0x8008effc,0x8008eec8,0x8008eed0,0x8008e15c,0x8008e160,0x8008e110,0x8008f8d8,0x8008f0bc,0x8008f0c0,0x8008e2dc,0x8008f23c,0x8008c57c,0x8008d1c4,0x8008d1d0,0x8008d340,0x8008f9a4)]!=[0x28420081,0x2442ff80,0x24420080,0x3c060006,0x34c68000,0x26100100,0x2a021000,0x24140002,0x2442f800,0x3c030001,0x34638000,0x3c03fffc,0x24030003,0x2403000c,0x21840,0x31940,0x24020002,0x30423fff]:raise ValueError('Unverified world-map player control.')
        def directions(table,keep):
            values=[]
            for index in range(12):
                target=struct.unpack_from('<I',program,table+index*4-PROGRAM_BASE)[0]
                if target==keep:values.append(None);continue
                if code(target)>>16!=0x3c02 or code(target+4)>>16!=0x9442:raise ValueError('Unverified pad direction target.')
                last=code(target+0xc)
                if last>>26==9:values.append(struct.unpack('<h',struct.pack('<H',last&0xffff))[0])
                elif last>>26==0x29:values.append(0)
                else:raise ValueError('Unverified pad direction target.')
            return values
        ship_directions=directions(0x80070bb4,0x80090ee0)
        if directions(0x80070b84,0x80090d34)!=ship_directions:raise ValueError('The Gear and Yggdrasil pad tables differ.')
        # Party Gears (tasks 5 and 6, update 8008d678): they walk out of the ship like the leader (8008dbb8..8008dc58, the
        # same 0x60) and then stand on the leader's trail of 32 records (8008cbc0..8008cc18, filled at 8008d2c4) 0xf and
        # 0x1f records behind its cursor (+0x58: 8008d438, 8008ddb4; read at 8008d794).
        if [code(address) for address in (0x8008d438,0x8008ddb4,0x8008dbe8,0x8008dbf4,0x8008dc20,0x8008dc2c,0x8008d2f4)]!=[0x2403000f,0x2403001f,0x21840,0x31940,0x21840,0x31940,0x2406001f]:raise ValueError('Unverified world-map party Gears.')
        self.controls=dict(follower_spacing=[0xf,0x1f],trail=32,directions=ship_directions,ship_turn=0x80,disembark_distance=0x68000,disembark_step=0x100,disembark_mover=2,descent=0x800,driving_lift=0x18000,arrival_lift=-0x40000,ship_terrain=3,gear_speed=0xc,gear_walk_out=0x60,arrive=5)
        shape=half(0x8009a340,48)
        self.minimap=dict(rect=[0xd0,0x78,0x137-0xd0+1,0xd7-0x78+1],texture=dict(page=0x1e,clut=(0x1fe<<6)|(0x100>>4),uv=[0,0x80,0x80,0x80]),grey=0x80,
            radar=dict(triangles=[[[shape[triangle*12+corner*4],shape[triangle*12+corner*4+1]] for corner in range(3)] for triangle in range(4)],origin=[0xd0,0x78],divisors=[315,341],color=[0xff,0x40,0x40]),
            points=dict(variable=254,origin=[0xd0,0x78],moving_origin=[0xcf,0x77],moving={'24':'yggdrasil','25':'drift','26':'thames'},table=[list(half(0x8009b6f4+index*4,2)) for index in range(32)],size=2,color=[0x80,0x80,0x10]))

    def configuration(self,progress):
        """0x80071b9c for arrival modes below 8."""
        return sum(progress>=threshold for threshold in self.progress_thresholds)

    def encounter_row(self,progress):
        """0x80075ecc..0x80075f04."""
        return sum(progress>=threshold for threshold in self.encounter_stages)


class WorldMapPackage:
    def __init__(self,disc,configuration):
        if not isinstance(configuration,int) or isinstance(configuration,bool) or not 0<=configuration<9:raise ValueError(f'No story world map has configuration {configuration}.')
        rules=WorldMapRules.load(disc);base=rules.configurations[configuration][0];directory=disc.dirs[DATA_DIRECTORY]
        sector,size=disc.entries[directory+base+9-2]
        if size!=256*2048:raise ValueError('World-map terrain is not 256 chunks.')
        self._build(rules,configuration,unpack(disc.file(directory+base+1-2)),disc.read(sector,size))

    @classmethod
    def from_parts(cls,rules,configuration,metadata,terrain):
        """A package over already loaded tables, metadata and the raw base+9 terrain file."""
        package=cls.__new__(cls);package._build(rules,configuration,metadata,terrain);return package

    def _build(self,rules,configuration,metadata,terrain):
        self.rules,self.configuration,self.metadata=rules,configuration,metadata
        self.base=rules.configurations[configuration][0]
        self.sections=self._sections(metadata)
        self._tables();self._regions();self._landmarks();self._terrain(terrain)

    @staticmethod
    def _sections(metadata):
        if len(metadata)<0x70 or struct.unpack_from('<I',metadata)[0]!=0x1a:raise ValueError('World-map metadata does not have 26 sections.')
        offsets=struct.unpack_from('<27I',metadata,4)
        if offsets[0]!=0x70 or list(offsets)!=sorted(offsets) or not offsets[26]<=len(metadata)<offsets[26]+8:raise ValueError('Invalid world-map metadata section table.')  # the unpacker may emit up to seven bytes of slack
        sections={name:(offsets[index],offsets[index+1]) for index,name in enumerate(SECTIONS)}
        for region in range(16):
            start,end=offsets[10+region],offsets[11+region]
            if end-start!=0x260:raise ValueError(f'World-map encounter region {region} is not 0x260 bytes.')
            sections[f'region.{region}']=(start,end)
        return sections

    def section(self,name):
        """Raw bytes of a converted section. Unidentified sections are refused."""
        if name in UNCONVERTED:raise ValueError(f'World-map metadata {name} is not converted: {UNCONVERTED[name]}.')
        start,end=self.sections[name];return self.metadata[start:end]

    def _tables(self):
        start,end=self.sections['tables'];data=self.metadata
        entries_offset,groups_offset=struct.unpack_from('<2I',data,start)
        # 0x80073448: 8-byte records {x, id, z, 0}; the first id match wins and id -1 ends the list.
        self.entries=[];cursor=start+entries_offset
        while True:
            if cursor+8>end:raise ValueError('Unterminated world-map entry table.')
            x,identifier,z,unused=struct.unpack_from('<4h',data,cursor);cursor+=8
            if identifier==-1:break
            if unused:raise ValueError('World-map entry has an unknown fourth word.')
            if any(entry['id']==identifier for entry in self.entries):raise ValueError('Duplicate world-map entry id.')
            self.entries.append(dict(id=identifier,x=x,z=z))
        # 0x80094238: four group pointers; 16-byte records {x, z, width, depth, field, entry, name, kind}, field -1 ends.
        from .text import messages
        self.names=[message['text'] for message in messages(self.section('names'))]
        self.exit_groups=[]
        for group in range(4):
            cursor=start+struct.unpack_from('<I',data,start+groups_offset+group*4)[0];exits=[]
            while True:
                if cursor+16>end:raise ValueError('Unterminated world-map exit group.')
                x,z,width,depth,field,entry,name,kind=struct.unpack_from('<8h',data,cursor);cursor+=16
                if field==-1:break
                if not 0<=kind<len(EXIT_KINDS):raise ValueError(f'Unknown world-map exit kind {kind}.')
                if not 0<=name<len(self.names) or width<0 or depth<0:raise ValueError('Invalid world-map exit record.')
                if EXIT_KINDS[kind]=='message' and (field or entry):raise ValueError('A world-map message region names a destination.')
                exits.append(dict(x=x,z=z,width=width,depth=depth,field=field&0x3fff,field_flags=field&0xc000,entry=entry,name=name,kind=EXIT_KINDS[kind]))
            self.exit_groups.append(exits)
        # Kind 3 re-resolves in group 3 by progress (0x80094364). Disc 1 has no such record, so its layout is unproven.
        if self.exit_groups[3] or any(exit['kind']=='progress' for exits in self.exit_groups for exit in exits):
            raise ValueError('World-map progress exits (group 3, kind 3) have no established layout.')

    def _landmarks(self):
        """Placements (+0x10, 16 bytes {model, flags, x, y, z, rx, ry, rz} after a count halfword) and the per-model
        collision meshes (+0x0c). The party can only stand on a landmark mesh placed with flag bit 0
        (rules.landmark_collision_flag); no story map of disc 1 has one, so every map moves over the terrain alone
        (0x800951a8). A placement with the flag needs the walk-on-mesh path 0x80095748, which is not converted."""
        start,end=self.sections['placements'];count=struct.unpack_from('<H',self.metadata,start)[0]
        if start+2+count*16>end:raise ValueError('Truncated world-map placement table.')
        self.placements=[struct.unpack_from('<2H6h',self.metadata,start+2+index*16) for index in range(count)]
        enabled=[index for index,placement in enumerate(self.placements) if placement[1]&self.rules.landmark_collision_flag]
        if enabled:raise ValueError(f'World-map placements {enabled} enable landmark collision (+0x0c); the walk-on-mesh path 0x80095748 is not converted.')
        self.landmark_collision=dict(enabled_placements=[],gate='0x80084d38',meshes_unused=True)

    def _regions(self):
        self.regions=[]
        for region in range(16):
            block=self.section(f'region.{region}')
            rows=[list(block[0x200+row*16:0x210+row*16]) for row in range(6)]
            # 0x80075f0c..0x80075f50 reads rows 0..3 only; the two rows at +0x240 have no reader in this routine.
            self.regions.append(dict(block=block,weights=rows[:4],unread_weights=rows[4:]))

    @classmethod
    def region_block(cls,disc,configuration,region):
        if not 0<=region<16:raise ValueError('Invalid world-map encounter region.')
        return cls.metadata_only(disc,configuration).section(f'region.{region}')

    @classmethod
    def metadata_only(cls,disc,configuration):
        """Sections only: enough to address an encounter region without reading the terrain."""
        package=cls.__new__(cls)
        if not isinstance(configuration,int) or isinstance(configuration,bool) or not 0<=configuration<9:raise ValueError(f'No story world map has configuration {configuration}.')
        package.configuration=configuration;package.rules=WorldMapRules.load(disc)
        package.base=package.rules.configurations[configuration][0]
        package.metadata=unpack(disc.file(disc.dirs[DATA_DIRECTORY]+package.base+1-2));package.sections=cls._sections(package.metadata)
        return package

    def _terrain(self,raw):
        if len(raw)!=256*2048:raise ValueError('World-map terrain is not 256 chunks.')
        self.terrain_sha256=hashlib.sha256(raw).hexdigest()
        chunks=np.frombuffer(raw,dtype=np.uint8).reshape(16,16,2048)
        # Four 9x9 tiles of vertex words, then 16x16 material halfwords at 0x510 (0x80093660, 0x80093e8c).
        words=chunks[:,:,:0x510].copy().view('<u4').reshape(16,16,2,2,9,9)[:,:,:,:,:8,:8]
        words=words.transpose(0,2,4,1,3,5).reshape(256,256)
        materials=chunks[:,:,0x510:0x710].copy().view('<u2').reshape(16,16,16,16).transpose(0,2,1,3).reshape(256,256)
        if np.any(words&0xc3000000):raise ValueError('World-map vertex word uses bits 24, 25, 30 or 31, which have no established meaning.')
        if np.any(materials>>10):raise ValueError('World-map material word uses bits 10..15, which no called routine reads.')
        self.vertex_words,self.materials=words,materials
        self.cells=np.stack(((materials&15),(materials>>4)&7,(materials>>7)&7,(words>>26)&15),axis=-1).astype(np.uint8)

    # Lookups over the converted tables. Positions are the retail 20.12 map coordinates.
    def terrain_type(self,x,z):
        shape,positive,negative,_=(int(value) for value in self.cells[(z>>19)&255,(x>>19)&255])
        (origin_x,origin_z),(normal_x,normal_z)=self.rules.split_origins[shape],self.rules.split_normals[shape]
        side=(((x>>3&0xffff)-origin_x)*normal_x>>12)+(((z>>3&0xffff)-origin_z)*normal_z>>12)
        return positive if side>0 else negative

    def region(self,x,z):
        return int(self.cells[(z>>19)&255,(x>>19)&255,3])

    def encounter_region(self,x,z):
        region=self.region(x,z)
        return self.rules.region_remap[region] if self.terrain_type(x,z)==self.rules.remapped_terrain else region

    def passable(self,mode,terrain):
        return bool(self.rules.passability[mode][terrain])

    def entry(self,identifier):
        for entry in self.entries:
            if entry['id']==identifier:return entry['x']<<12,0,entry['z']<<12
        return 0,0,0

    def exit_at(self,group,x,z):
        """First record containing the point, both edges inclusive: (index, record) or None."""
        x,z=(x>>12)&0xffff,(z>>12)&0xffff
        for index,exit in enumerate(self.exit_groups[group]):
            if exit['x']<=x<=exit['x']+exit['width'] and exit['z']<=z<=exit['z']+exit['depth']:return index,exit
        return None

    def foot_regions(self):
        """Encounter regions under cells a party on foot can reach from any entry point."""
        row=self.rules.passability[1];remap=self.rules.region_remap;special=self.rules.remapped_terrain
        positive,negative=self.cells[:,:,1],self.cells[:,:,2]
        table=np.array(row,dtype=bool);open_cells=table[positive]|table[negative]
        seen=np.zeros((256,256),dtype=bool);pending=[]
        for entry in self.entries:
            cell=(entry['z']>>7,entry['x']>>7)
            if open_cells[cell] and not seen[cell]:seen[cell]=True;pending.append(cell)
        while pending:
            z,x=pending.pop()
            for cell in ((z-1,x),(z+1,x),(z,x-1),(z,x+1)):
                if 0<=cell[0]<256 and 0<=cell[1]<256 and open_cells[cell] and not seen[cell]:seen[cell]=True;pending.append(cell)
        regions=set()
        for side in (positive,negative):
            walked=seen&table[side];values=self.cells[:,:,3][walked];kinds=side[walked]
            regions.update(int(value) for value in np.unique(values[kinds!=special]))
            regions.update(int(remap[value]) for value in np.unique(values[kinds==special]))
        return sorted(regions)

    def document(self):
        rules=self.rules;thresholds=rules.progress_thresholds
        regions=[]
        for index,region in enumerate(self.regions):
            block=region['block']
            used=sorted({formation for row in region['weights'] for formation,weight in enumerate(row) if weight})
            # Formation records are the 32-byte records a field carries; the battle importer reads them.
            regions.append(dict(source=WORLD_MAP_ENCOUNTER_SOURCE+self.configuration*16+index,weights=region['weights'],unread_weights=region['unread_weights'],
                formations=[dict(index=formation,enemy_set=block[formation*32],flags=block[formation*32+1],arena=block[formation*32+2],events=block[formation*32+3],record=block[formation*32:formation*32+32].hex()) for formation in used]))
        return dict(schema=1,configuration=self.configuration,base=self.base,
            progress=dict(first=thresholds[self.configuration-1] if self.configuration else 0,before=thresholds[self.configuration] if self.configuration<8 else None),
            chunks=list(rules.configurations[self.configuration][1:3]),cell_units=128,
            source=dict(program_sha256=PROGRAM_SHA256,metadata_sha256=hashlib.sha256(self.metadata).hexdigest(),terrain_sha256=self.terrain_sha256),
            entries=self.entries,exit_groups=[dict(travel=name,exits=exits) for name,exits in zip(EXIT_GROUPS,self.exit_groups)],names=self.names,
            cells=dict(asset=f'worldmap.{self.configuration}.cells',width=256,depth=256,layout=['split','positive_terrain','negative_terrain','region']),
            splits=dict(origins=[list(value) for value in rules.split_origins],normals=[list(value) for value in rules.split_normals],slides=[list(value) for value in rules.slide_normals]),
            passability=[list(row) for row in rules.passability],
            encounters=dict(foot_period=rules.foot_period,aboard_period=rules.aboard_period,stages=list(rules.encounter_stages),fade_frames=rules.fade_frames,
                remapped_terrain=rules.remapped_terrain,region_remap=list(rules.region_remap),regions=regions),
            yggdrasil=getattr(self.rules,'yggdrasil',None),controls=getattr(self.rules,'controls',None),landmark_collision=self.landmark_collision,unconverted_sections=sorted(UNCONVERTED))

    def install(self,destination):
        destination=Path(destination);assets={}
        cells=self.cells.tobytes()
        for key,filename,raw in ((f'worldmap.{self.configuration}.cells',f'worldmap-{self.configuration}-cells.bin',cells),
                                 (f'worldmap.{self.configuration}.package',f'worldmap-{self.configuration}-package.json',(json.dumps(self.document(),separators=(',',':'))+'\n').encode())):
            (destination/filename).write_bytes(raw);assets[key]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return assets
