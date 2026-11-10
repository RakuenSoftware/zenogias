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
    'collision':'per-model collision meshes (+0x0c): layout known only from Noah, no retail reader traced',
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
        if key not in cls._cache:cls._cache[key]=cls(unpack(disc.file(PROGRAM_FILE)))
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
        self._tables();self._regions();self._terrain(terrain)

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
            splits=dict(origins=[list(value) for value in rules.split_origins],normals=[list(value) for value in rules.split_normals]),
            passability=[list(row) for row in rules.passability],
            encounters=dict(foot_period=rules.foot_period,aboard_period=rules.aboard_period,stages=list(rules.encounter_stages),fade_frames=rules.fade_frames,
                remapped_terrain=rules.remapped_terrain,region_remap=list(rules.region_remap),regions=regions),
            unconverted_sections=sorted(UNCONVERTED))

    def install(self,destination):
        destination=Path(destination);assets={}
        cells=self.cells.tobytes()
        for key,filename,raw in ((f'worldmap.{self.configuration}.cells',f'worldmap-{self.configuration}-cells.bin',cells),
                                 (f'worldmap.{self.configuration}.package',f'worldmap-{self.configuration}-package.json',(json.dumps(self.document(),separators=(',',':'))+'\n').encode())):
            (destination/filename).write_bytes(raw);assets[key]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return assets
