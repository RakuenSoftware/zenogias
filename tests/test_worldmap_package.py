import struct
import unittest
from unittest.mock import patch

import numpy as np

from asset_pipeline.worldmap_package import EXIT_KINDS,UNCONVERTED,WORLD_MAP_ENCOUNTER_SOURCE,WorldMapPackage,WorldMapRules


def rules():
    """The tables of the retail program (private FAT file 37), as the oracle reads them from the disc."""
    value=WorldMapRules.__new__(WorldMapRules)
    value.progress_thresholds=(24,54,135,149,186,198,204,237)
    value.configurations=tuple((43+index*11,16,16,2) for index in range(9))
    value.encounter_stages=(54,201,340)
    value.split_origins=((65535,0),(0,0),(32768,0),(32767,0),(65535,32768),(0,32768),(0,0),(65535,0),(65535,0),(0,0),(32768,0),(0,32768),(32767,0),(32768,0),(0,32768),(65535,32768))
    value.split_normals=((3664,1832),(-3664,1832),(3664,-1832),(-3664,-1832),(1832,3664),(-1832,3664),(1832,-3664),(-1832,-3664),(2896,2896),(-2896,2896),(4096,0),(0,-4096),(-2896,-2896),(2896,-2896),(-2896,2896),(2896,2896))
    value.slide_normals=((-1832,3664),(1832,3664),(1832,3664),(-1832,3664),(-3664,1832),(3664,1832),(3664,1832),(-3664,1832),(-2896,2896),(2896,2896),(0,4096),(4096,0),(-2896,2896),(2896,2896),(2896,2896),(-2896,2896))
    value.passability=((0,)*8,(1,0,0,1,1,0,0,0),(1,0,0,1,0,0,0,0),(1,0,0,1,0,0,0,0),(0,0,0,1,0,0,0,0),(0,0,1,1,0,0,0,0),(1,1,1,1,1,0,0,0),(1,1,1,1,1,0,0,0))
    value.remapped_terrain=4;value.region_remap=(3,)*6+(10,)*10
    value.foot_period,value.aboard_period,value.fade_frames=0x180,0x300,63
    value.landmark_collision_flag=1
    return value


def metadata(entries=((29947,1,11075,0),),groups=(((30095,10342,253,169,15,2,2,0),(29792,10572,365,354,1,9,1,0)),(),(),()),weights=None,count=0x1a,region_size=0x260,placements=b'\0'*8):
    # Table section: entry list offset, group table offset; four group offsets; the entry list; the groups.
    records=b''.join(struct.pack('<4h',*entry) for entry in entries)+struct.pack('<4h',0,-1,0,0)
    offsets=[];body=bytearray()
    for group in groups:
        offsets.append(24+len(records)+len(body))
        for exit in group:body+=struct.pack('<8h',*exit)
        body+=struct.pack('<8h',0,0,0,0,-1,0,0,0)
    tables=struct.pack('<2I',24,8)+struct.pack('<4I',*offsets)+records+bytes(body)
    sections=[bytes(tables)]+[b'\0'*8]*2+[placements]+[b'\0'*8]*6
    for region in range(16):
        block=bytearray(region_size)
        for formation in range(16):block[formation*32:formation*32+4]=bytes((formation+1,0,0x2c,0))
        if weights and region in weights:
            for row,values in enumerate(weights[region]):block[0x200+row*16:0x200+row*16+len(values)]=bytes(values)
        sections.append(bytes(block))
    data=bytearray(0x70);struct.pack_into('<I',data,0,count)
    for index,section in enumerate(sections):struct.pack_into('<I',data,4+index*4,len(data));data+=section
    struct.pack_into('<I',data,4+26*4,len(data))
    return bytes(data)


def terrain(cells=()):
    """256 chunks; cells is ((cell x, cell z), material halfword, region)."""
    raw=bytearray(256*2048)
    for (x,z),material,region in cells:
        chunk=(z>>4)*16+(x>>4);local_x,local_z=x&15,z&15
        struct.pack_into('<H',raw,chunk*2048+0x510+(local_z*16+local_x)*2,material)
        tile=(local_x>>3)|(local_z>>3)<<1
        struct.pack_into('<I',raw,chunk*2048+tile*0x144+((local_z&7)*9+(local_x&7))*4,region<<26|0x1234)
    return raw


NAMES=[dict(text=name) for name in (' ','Lahan Village','Mountain Path','Border')]


def package(**arguments):
    cells=arguments.pop('cells',())
    with patch('asset_pipeline.text.messages',return_value=NAMES):return WorldMapPackage.from_parts(rules(),arguments.pop('configuration',0),metadata(**arguments),bytes(terrain(cells)))


class WorldMapPackageTests(unittest.TestCase):
    def test_progress_selects_the_nine_story_maps_and_the_four_weight_rows(self):
        value=rules()
        self.assertEqual([value.configuration(progress) for progress in (0,23,24,53,54,134,135,148,149,185,186,197,198,203,204,236,237,1000)],[0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8])
        self.assertEqual([value.encounter_row(progress) for progress in (0,53,54,200,201,339,340,5000)],[0,0,1,1,2,2,3,3])

    def test_entries_and_four_exit_groups_keep_their_records_and_kinds(self):
        value=package(entries=((29947,1,11075,0),(30352,4095,10852,0)),groups=(((30095,10342,253,169,15,2,2,0),(25872,9587,180,5436,53,0,0,1)),((1,2,3,4,0x4000|79,2,1,0),),((18634,8127,229,277,96,0,2,2),(23936,7936,2816,640,0,0,3,4)),()))
        self.assertEqual(value.entries,[dict(id=1,x=29947,z=11075),dict(id=4095,x=30352,z=10852)])
        self.assertEqual([[exit['kind'] for exit in group] for group in value.exit_groups],[['confirm','contact'],['confirm'],['dock','message'],[]])
        self.assertEqual(value.exit_groups[1][0],dict(x=1,z=2,width=3,depth=4,field=79,field_flags=0x4000,entry=2,name=1,kind='confirm'))
        self.assertEqual(value.entry(4095),(30352<<12,0,10852<<12))
        self.assertEqual(value.entry(7),(0,0,0))
        document=value.document()
        self.assertEqual([group['travel'] for group in document['exit_groups']],['foot','gear','yggdrasil','progress'])
        self.assertEqual(document['progress'],dict(first=0,before=24))
        self.assertEqual(document['unconverted_sections'],sorted(UNCONVERTED))

    def test_exit_rectangles_include_both_edges_and_the_first_record_wins(self):
        value=package(groups=(((100,200,10,20,15,2,2,0),(105,205,50,50,1,9,1,0),(400,400,8,8,0,0,3,4)),(),(),()))
        at=lambda x,z:value.exit_at(0,x<<12|0xfff,z<<12)
        self.assertEqual([at(x,z) and at(x,z)[0] for x,z in ((99,200),(100,200),(110,220),(111,220),(110,221),(108,210),(120,230),(408,408),(409,408))],[None,0,0,1,1,0,1,2,None])
        self.assertIsNone(value.exit_at(1,100<<12,200<<12))

    def test_unproven_records_and_sections_are_refused(self):
        with self.assertRaisesRegex(ValueError,'Unknown world-map exit kind 5'):package(groups=(((1,1,1,1,15,0,0,5),),(),(),()))
        with self.assertRaisesRegex(ValueError,'progress exits'):package(groups=((),(),(),((1,1,1,1,15,0,0,0),)))
        with self.assertRaisesRegex(ValueError,'progress exits'):package(groups=(((1,1,1,1,15,0,0,3),),(),(),()))
        with self.assertRaisesRegex(ValueError,'message region names a destination'):package(groups=(((1,1,1,1,15,0,0,4),),(),(),()))
        with self.assertRaisesRegex(ValueError,'unknown fourth word'):package(entries=((1,1,1,7),))
        with self.assertRaisesRegex(ValueError,'Duplicate world-map entry'):package(entries=((1,1,1,0),(2,1,2,0)))
        with self.assertRaisesRegex(ValueError,'26 sections'):package(count=0x19)
        with self.assertRaisesRegex(ValueError,'region 0 is not 0x260'):package(region_size=0x240)
        hidden=struct.pack('<H2H6h2H6h',2,5,4,1,2,3,0,0,0,6,0,1,2,3,0,0,0)
        self.assertEqual(package(placements=hidden).landmark_collision['enabled_placements'],[])
        with self.assertRaisesRegex(ValueError,r'placements \[1\] enable landmark collision'):package(placements=struct.pack('<H2H6h2H6h',2,5,4,1,2,3,0,0,0,6,1,1,2,3,0,0,0))
        value=package()
        for name in UNCONVERTED:
            with self.assertRaisesRegex(ValueError,'is not converted'):value.section(name)
        with self.assertRaisesRegex(ValueError,r'\+0x14 \(0x6800 bytes'):value.section('section_14')
        with self.assertRaisesRegex(ValueError,'configuration 9'):WorldMapPackage(None,9)

    def test_unknown_terrain_bits_are_refused(self):
        for bit in (24,25,30,31):
            raw=terrain();struct.pack_into('<I',raw,0,1<<bit)
            with patch('asset_pipeline.text.messages',return_value=NAMES),self.assertRaisesRegex(ValueError,'bits 24, 25, 30 or 31'):WorldMapPackage.from_parts(rules(),0,metadata(),bytes(raw))
        raw=terrain();struct.pack_into('<H',raw,0x510,1<<10)
        with patch('asset_pipeline.text.messages',return_value=NAMES),self.assertRaisesRegex(ValueError,'bits 10..15'):WorldMapPackage.from_parts(rules(),0,metadata(),bytes(raw))
        with patch('asset_pipeline.text.messages',return_value=NAMES),self.assertRaisesRegex(ValueError,'256 chunks'):WorldMapPackage.from_parts(rules(),0,metadata(),bytes(2048))

    def test_cells_address_chunks_tiles_and_rows_like_the_program(self):
        # Cell (x 37, z 200) is chunk (2, 12), tile 2 of that chunk (x 5 < 8, z 8 >= 8), row 0, column 5.
        value=package(cells=(((37,200),2<<7|3<<4|10,7),((255,255),4<<7|4<<4,15),((0,0),1<<4|1<<7,1)))
        self.assertEqual(value.cells.shape,(256,256,4))
        self.assertEqual(value.cells[200,37].tolist(),[10,3,2,7])
        self.assertEqual(value.cells[255,255].tolist(),[0,4,4,15])
        x,z=(37*128)<<12,(200*128)<<12
        # Split 10: origin (32768, 0), normal (4096, 0): the positive terrain lies beyond half the cell in x.
        self.assertEqual([value.terrain_type(x+(offset<<12),z) for offset in (0,63,64,65,127)],[2,2,2,3,3])
        self.assertEqual(value.region(x,z),7)
        self.assertEqual(value.document()['cells'],dict(asset='worldmap.0.cells',width=256,depth=256,layout=['split','positive_terrain','negative_terrain','region']))

    def test_split_nine_is_the_program_diagonal(self):
        # 0x8009b364+9*16 holds (-2896, 2896) with origin (0, 0): terrain changes across z = x.
        value=package(cells=(((5,6),9|0<<4|2<<7,0),))
        x,z=(5*128)<<12,(6*128)<<12
        at=lambda dx,dz:value.terrain_type(x+(dx<<12),z+(dz<<12))
        self.assertEqual([at(10,90),at(90,10),at(64,64),at(0,127),at(127,0)],[0,2,2,0,2])

    def test_terrain_four_replaces_the_encounter_region(self):
        value=package(cells=(((1,1),4<<4|4<<7,2),((2,1),4<<4|4<<7,9),((3,1),0,9),((4,1),10|4<<4|0<<7,5)))
        at=lambda cell,offset=0:value.encounter_region((cell*128+offset)<<12,128<<12)
        self.assertEqual([at(1),at(2),at(3),at(4,10),at(4,100)],[3,10,9,5,3])

    def test_foot_regions_follow_passable_cells_from_the_entries(self):
        cells=[((x,z),2<<4|2<<7,0) for x in range(256) for z in range(3)]
        cells+=[((0,0),0,1),((1,0),3<<4|3<<7,2),((2,0),4<<4|4<<7,7),((3,0),1<<4|1<<7,8),((4,0),0,9),((0,1),10|2<<4|0<<7,4)]
        value=package(entries=((10,1,10,0),),cells=cells)
        # Cells (0..2, 0) and the walkable half of (0, 1) connect; (3, 0) is a wall, so (4, 0) is never reached.
        # Everything else is the default terrain 0 in region 0, cut off by the sea rows.
        self.assertEqual(value.foot_regions(),[1,2,4,10])

    def test_regions_publish_weight_rows_and_used_formations(self):
        value=package(weights={0:((1,1,1),(1,1,1),(0,0,0,0,0,0,0,0,0,8),(2,)),3:((16,16,16),)},configuration=1)
        document=value.document();region=document['encounters']['regions'][0]
        self.assertEqual(region['source'],WORLD_MAP_ENCOUNTER_SOURCE+16)
        self.assertEqual([row[:10] for row in region['weights']],[[1,1,1,0,0,0,0,0,0,0],[1,1,1,0,0,0,0,0,0,0],[0,0,0,0,0,0,0,0,0,8],[2,0,0,0,0,0,0,0,0,0]])
        self.assertEqual([formation['index'] for formation in region['formations']],[0,1,2,9])
        self.assertEqual({key:region['formations'][3][key] for key in ('enemy_set','flags','arena','events')},dict(enemy_set=10,flags=0,arena=0x2c,events=0))
        self.assertEqual(document['encounters']['regions'][1]['formations'],[])
        self.assertEqual((document['encounters']['foot_period'],document['encounters']['aboard_period'],document['encounters']['stages'],document['encounters']['fade_frames']),(0x180,0x300,[54,201,340],63))
        self.assertEqual(document['passability'][1],[1,0,0,1,1,0,0,0])
        self.assertEqual(EXIT_KINDS,('confirm','contact','dock','progress','message'))

    def test_selectable_formations_follow_the_weight_rows_of_the_map_progress_range(self):
        from asset_pipeline.worldmap_assets import WorldMapAssetImporter
        weights={0:((1,1,1),(0,0,0,5),(0,0,0,0,7),(0,0,0,0,0,9)),1:((4,),)}
        # The default terrain is walkable region 0 everywhere, so region 1 is never under the party.
        self.assertEqual(WorldMapAssetImporter.selectable_formations(package(weights=weights)),[(0,0),(0,1),(0,2)])
        self.assertEqual(WorldMapAssetImporter.selectable_formations(package(weights=weights,configuration=1)),[(0,0),(0,1),(0,2)])
        self.assertEqual(WorldMapAssetImporter.selectable_formations(package(weights=weights,configuration=2)),[(0,3)])
        # Configuration 6 spans progress 198..203, which crosses the stage threshold 201.
        self.assertEqual(WorldMapAssetImporter.selectable_formations(package(weights=weights,configuration=6)),[(0,3),(0,4)])
        self.assertEqual(WorldMapAssetImporter.selectable_formations(package(weights=weights,configuration=8)),[(0,4),(0,5)])

    def test_map_battles_read_the_encounter_region_block(self):
        from asset_pipeline.battle_assets import BattleAssetImporter
        with patch.object(WorldMapPackage,'region_block',return_value=b'block') as region:
            self.assertEqual(BattleAssetImporter.encounter_block('disc',WORLD_MAP_ENCOUNTER_SOURCE+16+3),b'block')
        region.assert_called_once_with('disc',1,3)


if __name__=='__main__':unittest.main()


class PlayerControlRulesTests(unittest.TestCase):
    """The Yggdrasil and map Gear control constants read from the owned program (FAT file 37); needs XENO_DISC1."""
    def test_control_tables_match_the_program(self):
        import os
        path=os.environ.get('XENO_DISC1')
        if not path:self.skipTest('XENO_DISC1 is not set.')
        from asset_pipeline.xenogears_disc import XenogearsDisc
        with XenogearsDisc(path) as disc:
            rules=WorldMapRules.load(disc)
        # 80070bb4: up keeps the camera heading, right +0x400, up+right +0x200, ...; impossible pairs keep the heading.
        self.assertEqual(rules.controls['directions'],[0,0x400,0x200,0x800,None,0x600,None,-0x400,-0x200,None,None,-0x600])
        self.assertEqual((rules.controls['ship_turn'],rules.controls['disembark_distance'],rules.controls['descent'],rules.controls['gear_walk_out']),(0x80,0x68000,0x800,0x60))
        self.assertEqual(rules.slide_normals[10],(0,4096))
        self.assertEqual([row[3] for row in rules.passability[1:5]],[1,1,1,1])
