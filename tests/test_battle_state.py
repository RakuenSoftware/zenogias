"""Synthetic source combatant records and formation membership."""
import struct
from types import SimpleNamespace
import unittest

from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


class BattleStateTests(unittest.TestCase):
    def setUp(self):
        self.records=bytearray(0x32+8*0x170)
        for enemy,hp,maximum,attack in ((0,14,14,13),(1,15,30,254)):
            base=0x32+enemy*0x170
            struct.pack_into('<2H',self.records,base+0x4c,hp,maximum)
            self.records[base+0x58]=attack
        stats={str(character):{name:0 for name in XenogearsDisc.CHARACTER_STATS} for character in (0,2)}
        stats['0'].update(hp=50,max_hp=50,attack=15)
        stats['2'].update(hp=200,max_hp=200,attack=18)
        self.importer=BattleAssetImporter.__new__(BattleAssetImporter)
        self.importer.disc=SimpleNamespace(CHARACTER_STATS=XenogearsDisc.CHARACTER_STATS,GEAR_STATS=XenogearsDisc.GEAR_STATS,dirs={13:0},file=lambda index:bytes(self.records),initial_campaign_state=lambda:dict(character_stats=stats))
        config=bytearray(32);config[4:7]=bytes([0,1,0]);config[8:16]=bytes([1,0,1,127,127,127,127,127]);config[16]=128;config[24:27]=bytes([1,2,1])
        self.importer.configuration=config
        self.importer.config=bytearray(0x514);self.importer.config[0x140:0x340]=b'\xff'*0x200
        for row in range(4):
            for member in range(8):struct.pack_into('<2h',self.importer.config,4+row*32+member*4,(row*100+member)*64,-member*64)
        self.importer.config[0x141:0x144]=bytes([2,129,255])

    def test_roster_retains_current_hp_byte_stats_hidden_flags_and_row_members(self):
        state=self.importer.battle_state([0,2]);slots=state['battle_slots'];rows=state['battle_formations']
        self.assertEqual(len(slots),12)
        self.assertEqual([(slots[str(i)]['character'],slots[str(i)]['hp'],slots[str(i)]['attack']) for i in (0,1)],[(0,50,15),(2,200,18)])
        self.assertEqual((slots['3']['hp'],slots['3']['max_hp'],slots['3']['attack']),(15,30,254))
        self.assertTrue(slots['3']['hidden']);self.assertFalse(slots['4']['hidden'])
        self.assertEqual([(slots[str(i)]['row'],slots[str(i)]['member']) for i in (3,4,5)],[(1,0),(2,0),(1,1)])
        self.assertEqual({key:value for key,value in rows.items() if value['count']},{'0':dict(count=1,member_mask=1),'1':dict(count=1,member_mask=1),'9':dict(count=2,member_mask=3),'10':dict(count=1,member_mask=1)})
        for slot in (2,6,7,8,9,10,11):self.assertFalse(slots[str(slot)]['filled'])
        self.assertEqual(slots['11']['row'],0)
        self.assertEqual(state['character_stats']['0']['hp'],50)
        self.assertEqual(slots['3']['home'],dict(x=103,y=0,z=-3))
        self.assertEqual(slots['5']['home'],dict(x=104,y=0,z=-4))
        self.assertEqual(state['battle_layout']['routes']['0']['0'],[dict(position=dict(x=107,y=0,z=-7),animation=2),dict(position=dict(x=7,y=0,z=-7),animation=3)])

    def test_route_waypoints_reach_every_slot_the_retail_selector_addresses(self):
        # Selector & 7 indexes 32-byte steps from the arena record: 0 is the
        # central waypoint, 5..7 lie past the four formation rows (the shared
        # `01 83 84 85` template of the tournament, Lahan and castle arenas).
        struct.pack_into('<2h',self.importer.config,0,-640,320)
        for step,point in ((5,(900,-128)),(6,(64,64)),(7,(-64,1280))):struct.pack_into('<2h',self.importer.config,step*32,*point)
        self.importer.config[0x140+2*8:0x140+3*8]=bytes([0,0x01,0x83,0x84,0x85,0x06,0xff,0xff])
        self.importer.config[0x140+8:0x140+16]=bytes([0,0x80,0x7f,0xff,0xff,0xff,0xff,0xff])
        routes=self.importer.battle_state([0,2])['battle_layout']['routes']['0']
        self.assertEqual(routes['2'],[dict(position=dict(x=7,y=0,z=-7),animation=2),dict(position=dict(x=207,y=0,z=-7),animation=3),dict(position=dict(x=307,y=0,z=-7),animation=3),dict(position=dict(x=900/64,y=0,z=-2),animation=3),dict(position=dict(x=1,y=0,z=1),animation=2)])
        self.assertEqual(routes['1'],[dict(position=dict(x=-10,y=0,z=5),animation=3),dict(position=dict(x=-1,y=0,z=20),animation=2)])

    def test_mounted_enemy_uses_gear_resources_and_separate_formation_side(self):
        self.importer.configuration[8]=129;self.importer.configuration[24]=7
        base=0x32+0x170+0xa4
        struct.pack_into('<2I',self.records,base+0x60,70000,90000)
        struct.pack_into('<2H',self.records,base+0x38,40000,65000)
        self.records[base+0x3c]=7;self.records[base+0x3f]=10
        struct.pack_into('<H',self.records,base+0x70,60000)
        struct.pack_into('<4h',self.importer.config,0x100+7*8,-64,128,192,-256)
        state=self.importer.battle_state([0]);enemy=state['battle_slots']['3']
        self.assertTrue(enemy['mounted']);self.assertEqual(enemy['home'],dict(x=3,y=0,z=-4))
        self.assertEqual((enemy['gear_hp'],enemy['gear_max_hp'],enemy['gear_fuel'],enemy['gear_max_fuel']),(70000,90000,40000,65000))
        self.assertEqual((enemy['gear_engine_output'],enemy['gear_power_scale'],enemy['gear_armour']),(7,10,60000))
        self.assertEqual(state['battle_formations']['31'],dict(count=1,member_mask=1))
        self.assertEqual(state['battle_formations']['15'],dict(count=0,member_mask=0))
        self.importer.configuration[24]=8
        with self.assertRaisesRegex(ValueError,'formation row'):self.importer.battle_state([0])

    def test_mounted_party_uses_actual_slot_and_preserves_its_kernel_gear(self):
        self.importer.disc.initial_campaign_state()['character_stats']['2'].update(gear_hp=70000,gear_max_hp=90000,gear_fuel=40000,gear_max_fuel=65000)
        struct.pack_into('<4h',self.importer.config,0x108,64,128,192,256)
        state=self.importer.battle_state([0,2],mounted_party=(2,));party=state['battle_slots']['1']
        self.assertTrue(party['mounted']);self.assertEqual(party['home'],dict(x=1,y=0,z=2))
        self.assertEqual(party['gear_hp'],70000);self.assertEqual(party['gear_fuel'],40000)
        self.assertEqual(state['battle_formations']['17'],dict(count=1,member_mask=1))
        self.assertEqual(state['battle_formations']['1'],dict(count=0,member_mask=0))
        with self.assertRaisesRegex(ValueError,'absent'):self.importer.battle_state([0],mounted_party=(2,))

    def test_invalid_rosters_and_formation_rows_are_rejected(self):
        for party in ([],[0,0],[11],[0,2,3,4]):
            with self.assertRaises(ValueError):self.importer.battle_state(party)
        self.importer.configuration[8]=8
        with self.assertRaisesRegex(ValueError,'enemy type'):self.importer.battle_state([0])
        self.importer.configuration[8]=1;self.importer.configuration[24]=4
        with self.assertRaisesRegex(ValueError,'formation row'):self.importer.battle_state([0])


if __name__=='__main__':unittest.main()
