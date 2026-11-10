"""Compare the installed world-map packages with ports of the retail routines.

The ports below follow the world-map program (private FAT file 37, loaded at
0x8006faf0) instruction by instruction and read its tables and the map files
straight from the owned disc. The other side reads only the installed package
files, as the runtime does. Every cell of all nine story maps is compared.
"""
import argparse
import json
import struct
import sys
import tempfile
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack

BASE=0x8006faf0


def s32(value):
    value&=0xffffffff
    return value-0x100000000 if value&0x80000000 else value


def sdiv8(value):
    """bgez / addiu 7 / sra 3: the compiler's signed division by eight."""
    return (value+7 if value<0 else value)>>3


class RetailMap:
    """Memory model of one loaded map: program tables, metadata and the chunk pointer table."""
    def __init__(self,disc,program,progress_index):
        self.program=program
        self.base=self.half(0x8009b584+progress_index*8)
        self.width=self.half(0x8009b584+progress_index*8+2)    # 0x80071cbc -> 0x8009d160
        directory=disc.dirs[0x24]
        self.metadata=unpack(disc.file(directory+self.base+1-2))
        sector,size=disc.entries[directory+self.base+9-2]
        raw=disc.read(sector,size)
        # 0x8009c184[chunk]: chunk z*width+x is sector z*width+x of file base+9 (file base+10 holds the transposed order).
        self.chunks=[raw[index*2048:(index+1)*2048] for index in range(256)]
        other_sector,other_size=disc.entries[directory+self.base+10-2];other=disc.read(other_sector,other_size)
        if any(other[(x*16+z)*2048:(x*16+z+1)*2048]!=self.chunks[z*16+x] for x in range(16) for z in range(16)):raise AssertionError('Terrain files base+9 and base+10 disagree.')
        table=struct.unpack_from('<I',self.metadata,4)[0]
        self.entries=table+struct.unpack_from('<I',self.metadata,table)[0]                       # 0x8009d3f4
        groups=table+struct.unpack_from('<I',self.metadata,table+4)[0]
        self.groups=[table+struct.unpack_from('<I',self.metadata,groups+index*4)[0] for index in range(4)]   # 0x8009bd00
        self.regions=struct.unpack_from('<16I',self.metadata,0x2c)                                # 0x8009d73c

    def half(self,address):return struct.unpack_from('<h',self.program,address-BASE)[0]
    def word(self,address):return struct.unpack_from('<i',self.program,address-BASE)[0]
    def meta_half(self,offset):return struct.unpack_from('<h',self.metadata,offset)[0]

    def material(self,x,z):
        """0x80093e8c."""
        chunk=s32(sdiv8(z>>20)*self.width+sdiv8(x>>20))
        cell=((z&0x7ff000)>>19)<<4|(x&0x7ff000)>>19
        return struct.unpack_from('<h',self.chunks[chunk],0x510+cell*2)[0]

    def terrain_type(self,x,z):
        """0x80093f18."""
        material=self.material(x,z);shape=(material&15)<<4
        first=s32(((sdiv8(x)&0xffff)-self.word(0x8009b464+shape))*self.word(0x8009b364+shape))
        second=s32(((sdiv8(z)&0xffff)-self.word(0x8009b46c+shape))*self.word(0x8009b36c+shape))
        return ((material&0xffffffff)>>4 if s32((first>>12)+(second>>12))>0 else (material&0xffffffff)>>7)&7

    def vertex_word(self,x,z):
        """0x80093660: the chunk and the offset of the vertex word under the point."""
        chunk=s32(sdiv8(z>>20)*self.width+sdiv8(x>>20))
        local_x,local_z,tile=(x>>12)&0x7ff,(z>>12)&0x7ff,0
        if local_x>=0x400:tile=1;local_x-=0x400
        if local_z>=0x400:tile|=2;local_z-=0x400
        row=sdiv8(local_z>>4);column=sdiv8(local_x>>4)
        return chunk,tile*0x144+(row*9+column)*4

    def region(self,x,z):
        """0x80094028."""
        chunk,offset=self.vertex_word(x,z)
        return (self.chunks[chunk][offset+3]>>2)&15

    def may_enter(self,mode,terrain):
        """0x80094060."""
        return self.half(0x8009bac8+(mode<<4)+(terrain<<1))

    def encounter_region(self,x,z):
        """0x80075e94..0x80075ec8."""
        region=self.region(x,z)
        if self.terrain_type(x,z)==4:region=self.half(0x8009a3a0+(region<<1))
        return region

    def entry(self,identifier):
        """0x80073448 with flag 0x2000 of the travel word clear."""
        cursor=self.entries
        while self.meta_half(cursor+2)!=-1:
            if self.meta_half(cursor+2)==identifier:return self.meta_half(cursor)<<12,0,self.meta_half(cursor+4)<<12
            cursor+=8
        return 0,0,0

    def exit_hit(self,x,z,group):
        """0x80094238: (record offset or -1, exit name or -1, message or -1)."""
        x,z=(x&0xffffffff)>>12&0xffff,(z&0xffffffff)>>12&0xffff
        record=self.groups[group]
        while self.meta_half(record+8)!=-1:
            left,top,width,depth=(self.meta_half(record+offset) for offset in (0,2,4,6))
            if x>=left and left+width>=x and z>=top and top+depth>=z:
                name=struct.unpack_from('<H',self.metadata,record+12)[0]
                if self.meta_half(record+14)==4:return -1,-1,name
                return record,name,-1
            record+=16
        return -1,-1,-1


class InstalledMap:
    """Reads only the installed package: the JSON document and its cell table."""
    def __init__(self,folder,assets,configuration):
        self.document=json.loads((folder/assets[f'worldmap.{configuration}.package']['file']).read_text())
        cells=self.document['cells'];self.cells=(folder/assets[cells['asset']]['file']).read_bytes()
        if cells['layout']!=['split','positive_terrain','negative_terrain','region'] or len(self.cells)!=cells['width']*cells['depth']*4:raise AssertionError('Unexpected cell layout.')
        self.width=cells['width'];self.unit=self.document['cell_units']
        self.origins,self.normals=self.document['splits']['origins'],self.document['splits']['normals']

    def cell(self,x,z):
        index=((z>>12)//self.unit*self.width+(x>>12)//self.unit)*4
        return self.cells[index:index+4]

    def terrain_type(self,x,z):
        split,positive,negative,_=self.cell(x,z)
        local_x,local_z=(x>>3)&0xffff,(z>>3)&0xffff
        side=((local_x-self.origins[split][0])*self.normals[split][0]>>12)+((local_z-self.origins[split][1])*self.normals[split][1]>>12)
        return positive if side>0 else negative

    def region(self,x,z):return self.cell(x,z)[3]

    def encounter_region(self,x,z):
        rules=self.document['encounters'];region=self.region(x,z)
        return rules['region_remap'][region] if self.terrain_type(x,z)==rules['remapped_terrain'] else region

    def may_enter(self,mode,terrain):return self.document['passability'][mode][terrain]

    def entry(self,identifier):
        for entry in self.document['entries']:
            if entry['id']==identifier:return entry['x']<<12,0,entry['z']<<12
        return 0,0,0

    def exit_hit(self,x,z,group):
        """(index or -1, exit name or -1, message or -1)."""
        x,z=(x>>12)&0xffff,(z>>12)&0xffff
        for index,exit in enumerate(self.document['exit_groups'][group]['exits']):
            if exit['x']<=x<=exit['x']+exit['width'] and exit['z']<=z<=exit['z']+exit['depth']:
                return (-1,-1,exit['name']) if exit['kind']=='message' else (index,exit['name'],-1)
        return -1,-1,-1


def compare(disc,program,folder,assets,configuration,materials):
    retail=RetailMap(disc,program,configuration);installed=InstalledMap(folder,assets,configuration)
    if installed.document['base']!=retail.base:raise AssertionError('Wrong map set.')
    # 0x80071b9c: this configuration is the one the program selects across its whole progress range.
    progress=installed.document['progress'];bounds=[progress['first'],(progress['before'] or 0x7fff)-1]
    for value in bounds:
        index,cursor=1,0x8009b566
        while not value<struct.unpack_from('<H',program,cursor-BASE)[0]:cursor+=2;index+=1
        if index-1!=configuration:raise AssertionError(('Progress range',configuration,value))
    samples=0
    points=((0,0),(127,0),(0,127),(127,127),(64,64),(63,64),(64,63),(1,126),(126,1))
    for cell_z in range(256):
        for cell_x in range(256):
            for offset_x,offset_z in points:
                for fraction in (0,0xfff):
                    x=(cell_x*128+offset_x)<<12|fraction;z=(cell_z*128+offset_z)<<12|(0xfff-fraction)
                    terrain=retail.terrain_type(x,z)
                    if terrain!=installed.terrain_type(x,z) or retail.region(x,z)!=installed.region(x,z):
                        raise AssertionError(('Cell',configuration,cell_x,cell_z,offset_x,offset_z,terrain,installed.terrain_type(x,z),retail.region(x,z),installed.region(x,z)))
                    if terrain==4 and retail.encounter_region(x,z)!=installed.encounter_region(x,z):raise AssertionError(('Remapped region',configuration,cell_x,cell_z))
                    samples+=1
            material=retail.material(cell_x<<19,cell_z<<19)
            if material not in materials:materials[material]=(configuration,cell_x,cell_z)
    for mode in range(8):
        for terrain in range(8):
            if retail.may_enter(mode,terrain)!=installed.may_enter(mode,terrain):raise AssertionError(('Passability',mode,terrain))
    entries=0
    for identifier in range(-2,4100):
        if retail.entry(identifier)!=installed.entry(identifier):raise AssertionError(('Entry',configuration,identifier))
        entries+=retail.entry(identifier)!=(0,0,0)
    if entries!=len(installed.document['entries']):raise AssertionError(('Entry count',configuration))
    hits=tests=0
    for group in range(4):
        records=installed.document['exit_groups'][group]['exits'];offsets={}
        cursor=retail.groups[group]
        for index in range(len(records)):offsets[cursor+index*16]=index
        if retail.meta_half(cursor+len(records)*16+8)!=-1:raise AssertionError(('Exit count',configuration,group))
        places=[(x,z) for x in range(0,32768,192) for z in range(0,32768,192)]
        for exit in records:
            xs=(exit['x']-1,exit['x'],exit['x']+1,exit['x']+exit['width']//2,exit['x']+exit['width']-1,exit['x']+exit['width'],exit['x']+exit['width']+1)
            zs=(exit['z']-1,exit['z'],exit['z']+1,exit['z']+exit['depth']//2,exit['z']+exit['depth']-1,exit['z']+exit['depth'],exit['z']+exit['depth']+1)
            places.extend((x,z) for x in xs for z in zs)
        for x,z in places:
            for fraction in (0,0xfff):
                expected=retail.exit_hit(x<<12|fraction,z<<12|fraction,group);actual=installed.exit_hit(x<<12|fraction,z<<12|fraction,group)
                expected=(offsets[expected[0]] if expected[0]!=-1 else -1,)+expected[1:]
                if expected!=actual:raise AssertionError(('Exit',configuration,group,x,z,expected,actual))
                if expected[0]!=-1:
                    record=records[expected[0]];destination=struct.unpack_from('<2h',retail.metadata,retail.groups[group]+expected[0]*16+8)
                    if (record['field']|record['field_flags'],record['entry'])!=(destination[0]&0xffff,destination[1]):raise AssertionError(('Exit destination',configuration,group,expected[0]))
                hits+=expected!=(-1,-1,-1);tests+=1
    # Encounter regions: the installed weights and formation records are the block the program copies.
    stages=installed.document['encounters']['stages']
    if [struct.unpack_from('<H',program,0x8009b57a+index*2-BASE)[0] for index in range(4)]!=stages+[0xffff]:raise AssertionError('Encounter stages')
    formations=0
    for region,record in enumerate(installed.document['encounters']['regions']):
        block=retail.metadata[retail.regions[region]:retail.regions[region]+0x260]
        if [list(block[0x200+row*16:0x210+row*16]) for row in range(6)]!=record['weights']+record['unread_weights']:raise AssertionError(('Weights',configuration,region))
        used=sorted({index for row in record['weights'] for index,weight in enumerate(row) if weight})
        if [formation['index'] for formation in record['formations']]!=used:raise AssertionError(('Formations',configuration,region))
        for formation in record['formations']:
            raw=block[formation['index']*32:formation['index']*32+32]
            if raw.hex()!=formation['record'] or (formation['enemy_set'],formation['flags'],formation['arena'],formation['events'])!=tuple(raw[:4]):raise AssertionError(('Formation',configuration,region,formation['index']))
            formations+=1
    print(f'XENO_WORLDMAP_PACKAGE_MAP configuration={configuration} base={retail.base} cells=65536 samples={samples} entries={entries} exits={[len(group["exits"]) for group in installed.document["exit_groups"]]} exit_tests={tests} exit_hits={hits} regions=16 formations={formations}',flush=True)
    return retail,installed,samples,tests


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--installation',type=Path,help='Folder holding installed worldmap.<n>.package assets and assets.json; converted afresh when omitted.')
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc,tempfile.TemporaryDirectory(prefix='xeno-worldmap-') as temporary:
        if args.installation:folder=args.installation;assets=json.loads((folder/'assets.json').read_text())
        else:
            from asset_pipeline.worldmap_assets import WorldMapAssetImporter
            folder=Path(temporary);assets=WorldMapAssetImporter.install_packages(disc,folder)
        program=unpack(disc.file(37))
        materials={};samples=tests=0;maps=[]
        for configuration in range(9):
            retail,installed,count,exit_tests=compare(disc,program,folder,assets,configuration,materials)
            samples+=count;tests+=exit_tests;maps.append((retail,installed))
        # Every distinct material word, sampled densely across its cell: the half-plane split of 0x80093f18.
        dense=0
        for material,(configuration,cell_x,cell_z) in sorted(materials.items()):
            retail,installed=maps[configuration]
            for offset_z in range(0,128,3):
                for offset_x in range(0,128,3):
                    for fraction in (0,0x555,0xfff):
                        x=(cell_x*128+offset_x)<<12|fraction;z=(cell_z*128+offset_z)<<12|fraction
                        if retail.terrain_type(x,z)!=installed.terrain_type(x,z):raise AssertionError(('Split',material,offset_x,offset_z,fraction))
                        dense+=1
        splits=sorted({material&15 for material in materials if (material>>4&7)!=(material>>7&7)})
        print(f'XENO_WORLDMAP_PACKAGE_PASS maps=9 cells={9*65536} cell_samples={samples} distinct_materials={len(materials)} split_shapes={len(splits)} split_samples={dense} exit_tests={tests} passability_rows=8 routines=80093e8c,80093f18,80093660,80094028,80094060,80073448,80094238,80071b9c',flush=True)


if __name__=='__main__':main()
