"""Synthetic bounds and source selection contracts for native combat rules."""
import unittest
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_enemy import BattleEnemyCompiler


class BattleRulesTests(unittest.TestCase):
    def test_item_conversion_rejects_unknown_effect_families_and_invalid_records(self):
        import struct
        record=bytearray(16);struct.pack_into('<H',record,10,0x8000)
        for data,target,identifier in ((record[:15],0,1),(record,11,1),(record,0,0),(record,0,48)):
            with self.subTest(target=target,item=identifier,length=len(data)),self.assertRaises(ValueError):BattleRulesCompiler.item_effect(data,target,identifier)
        for flags in (0,0x40,0x80,0x101,0x1002):
            struct.pack_into('<H',record,10,flags)
            with self.subTest(flags=flags),self.assertRaises(ValueError):BattleRulesCompiler.item_effect(record,0,1)

    def test_physical_record_keeps_the_uncounterable_flag(self):
        # Id, Gebler guards, Gimmick: flags a800h; 2000h only stops the counterattack step 800968c0.
        record=bytes.fromhex('0000000000000000000000a800000000001400000000000000000000000000000200000000000000')
        # 800h also carries the record's post-hit duration selector (+1d/+1e) for 80095b44.
        self.assertEqual(BattleRulesCompiler.attack_record(record),dict(operation='physical',power=0x14,hit_modifier=0,attack_flags=0xa800,post_group=0,post_mask=0))
        with self.assertRaisesRegex(ValueError,'Physical record'):BattleRulesCompiler.attack_record(record[:10]+bytes((0,0x42))+record[12:])

    def test_billy_gun_record_zeroes_the_attack_term_and_keeps_the_weapon_status(self):
        # Billy's basic record 0: flags 8820h (sure hit, weapon status after the hit, no attack term), gun power 80h.
        record=bytes.fromhex('0020000000000000000020880000000080050000003c000100000000000000000000000000000000')
        decoded=BattleRulesCompiler.attack_record(record)
        self.assertEqual((decoded['attack_flags'],decoded['power_components'],decoded['post_group'],decoded['post_mask']),(0x8820,0x80,0,0))
        with self.assertRaisesRegex(ValueError,'Physical record'):BattleRulesCompiler.attack_record(record[:10]+bytes((0x60,0x88))+record[12:])

    def test_special_options_decode_records_37_to_40(self):
        """Weltall's option records: Fix Frame HP (Gear kind 3), System Id (kind 5, Id mode: not converted) and two ether attacks."""
        rows={37:'00 40 47 00 00 00 00 00 00 00 00 81 00 00 00 00 00 00 00 00 00 00 03 00 00 00 01 01 00 00 00 00 10 00 00 00 00 00 00 00',
              38:'00 40 48 00 00 00 00 00 00 00 00 81 00 00 00 00 00 00 00 00 00 00 05 00 00 00 01 01 00 00 00 00 10 00 00 00 e8 03 00 00',
              39:'00 10 49 00 00 00 00 00 00 00 00 81 00 00 00 00 00 32 00 00 00 00 00 00 00 00 01 01 00 00 00 00 10 00 00 00 58 02 00 00',
              40:'01 10 4a 00 00 00 00 00 00 00 00 81 00 00 00 00 00 96 00 00 00 00 00 00 00 00 01 01 00 00 00 00 10 00 00 00 b8 0b 00 00'}
        records=bytearray(41*40)
        for index,row in rows.items():records[index*40:(index+1)*40]=bytes.fromhex(row)
        decoded=[None]*22;options=BattleRulesCompiler.special_options(bytes(records),decoded)
        self.assertEqual(len(decoded),41);self.assertEqual(decoded[37],dict(operation='gear_frame_repair'));self.assertIsNone(decoded[38])
        self.assertEqual((decoded[39]['operation'],decoded[39]['power'],decoded[40]['power']),('physical',0x32,0x96))
        self.assertEqual([(entry['record'],entry['animation'],entry['descriptor'],entry['cost'],entry['disable']) for entry in options],[(37,0x47,0x4000,0,4),(38,0x48,0x4000,1000,2),(39,0x49,0x1000,600,1),(40,0x4a,0x1001,3000,0x1000)])
        self.assertEqual((options[1]['installed'],options[1]['reason']),(False,'Unconverted Gear attack result kind 5.'))
        empty=bytearray(records);empty[38*40:41*40]=bytes(120);self.assertEqual(BattleRulesCompiler.special_options(bytes(empty),[None]*22)[1:],[None,None,None])
        self.assertEqual(BattleRulesCompiler.special_options(bytes(records[:40*40]),[None]*22),[])

    def test_ability_targeting_rejects_unconverted_modes(self):
        for descriptor,actor in ((2,0),(0x2002,0),(0x10,0),(-1,0),(65536,0),(0,-1),(0,3)):
            with self.subTest(descriptor=descriptor,actor=actor),self.assertRaises(ValueError):BattleRulesCompiler.ability_targeting(descriptor,actor)

    def test_item_batches_reject_unknown_records_and_implicit_timed_context(self):
        import struct
        record=bytearray(16);struct.pack_into('<H',record,10,0x8000)
        for data,identifier in ((record[:15],1),(record,0),(record,48)):
            with self.subTest(item=identifier,length=len(data)),self.assertRaises(ValueError):BattleRulesCompiler.item_transaction(data,identifier)
        struct.pack_into('<HH',record,10,0x800,0x8000)
        for arguments in ({},{'attacker':0},{'attacker':-1,'modifier_target':3},{'attacker':0,'modifier_target':11}):
            with self.subTest(arguments=arguments),self.assertRaises(ValueError):BattleRulesCompiler.item_transaction(record,19,**arguments)

    def test_timed_items_require_valid_source_context(self):
        import struct
        record=bytearray(16);struct.pack_into('<HH',record,10,0x400,0x4000)
        for arguments in ({},{'attacker':-1},{'attacker':11},{'attacker':0,'modifier_target':11}):
            with self.subTest(arguments=arguments),self.assertRaises(ValueError):BattleRulesCompiler.item_effect(record,0,19,**arguments)
        record[8]=6;struct.pack_into('<H',record,10,8)
        with self.assertRaises(ValueError):BattleRulesCompiler.item_effect(record,0,25)

    def test_unknown_drain_selectors_and_truncated_records_fail_conversion(self):
        base=bytearray(40);base[0x16]=3
        for offset,value in ((0x16,0),(0x18,2),(0x1a,4),(0x1a,6)):
            record=base.copy();record[offset]=value
            with self.subTest(offset=offset,value=value),self.assertRaises(ValueError):BattleRulesCompiler.drain(bytes(record),4,0,9)
        with self.assertRaises(ValueError):BattleRulesCompiler.drain(bytes(base[:39]),4,0,9)
        with self.assertRaises(ValueError):BattleRulesCompiler.drain(bytes(base),11,0,9)

    def test_attack_reference_metadata_uses_reachable_plan_writes(self):
        source=bytes.fromhex('01 01 09 00 01 00 01 00 fd ff ff ff 01 01 0a 00')
        compiler=BattleEnemyCompiler(source,0,len(source),4)
        self.assertEqual(compiler.compile()['source']['attack_ids'],[9])
        self.assertEqual(compiler.compile()['source']['attack_ids'],[9])

    def test_damage_result_catalogue_waits_for_request_and_retains_completion(self):
        package=BattleRulesCompiler.damage_application();flow=package['catalog'][0]
        self.assertEqual(flow['when'],dict(path=['battle','damage_request'],op='gt',value_path=['battle','damage_completed']))
        self.assertEqual(flow['on_end'],[dict(op='copy',path=['battle','damage_completed'],value_path=['battle','damage_request'])])
        self.assertEqual(len(package['initial_world']['battle']['damage']),11)

    def test_nonbasic_physical_records_are_rejected(self):
        base=bytearray(40);base[0x11]=20
        for offset,value in ((10,2),(11,1),(0x10,8),(0x16,3),(0x1a,1),(0x1b,1),(0x22,1)):
            record=base.copy();record[offset]=value
            with self.subTest(offset=offset,value=value),self.assertRaises(ValueError):BattleRulesCompiler.physical(bytes(record),3,0,1)
        with self.assertRaises(ValueError):BattleRulesCompiler.physical(bytes(base[:39]),3,0,1)
        with self.assertRaises(ValueError):BattleRulesCompiler.physical(bytes(base),11,0,1)

    def test_basic_damage_graph_uses_native_primitives(self):
        record=bytearray(40);record[0x11]=20
        flow=BattleRulesCompiler.physical(bytes(record),3,0,1)
        self.assertEqual(flow['source']['stage'],'calculation')
        self.assertFalse(any(edge.get('commands') for node in flow['nodes'].values() for edge in node['transitions']))
        self.assertEqual(flow['on_end'][-1],dict(op='add',path=['battle','damage_request'],value=1))

    def test_on_foot_status_and_uncounterable_physical_records(self):
        # 80095a78: group +1d / mask +1e with power +11 as the 800995a0 timer; flag 2000h only stops a counter (8009693c).
        import struct
        status=bytearray(40);status[0x16]=2;status[0x1c]=100;status[0x1d]=5;status[0x11]=3;struct.pack_into('<H',status,0x1e,0x8000)
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(status)),dict(operation='status',power=3,accuracy=100,group=5,mask=0x8000))
        # Every group/mask converts (80097964's tables are ported); flag 4000h fixes the duration at 5.
        for group,mask in ((5,0x2000),(7,0x8000)):
            record=bytearray(status);record[0x1d]=group;struct.pack_into('<H',record,0x1e,mask)
            self.assertEqual(BattleRulesCompiler.attack_record(bytes(record))['group'],group)
        fixed=bytearray(status);struct.pack_into('<H',fixed,10,0x4000)
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(fixed)).get('attack_flags'),0x4000)
        physical=bytearray(40);physical[0x11]=5;struct.pack_into('<H',physical,10,0xa800);physical[0x20]=2
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(physical))['attack_flags'],0xa800)
        struct.pack_into('<H',physical,10,0x4000)
        with self.assertRaisesRegex(ValueError,'another weapon'):BattleRulesCompiler.attack_record(bytes(physical))

    def test_mounted_records_decode_through_the_gear_result_table(self):
        # Retail 800c34dc: kind1 is the Gear status handler; kind0 keeps its record element and resist mask.
        import struct
        status=bytearray(40);status[0x11]=10;status[0x16]=1;status[0x1c]=100;struct.pack_into('<H',status,0x1e,0x10);struct.pack_into('<H',status,10,0x8101)
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(status),mounted=True),dict(operation='gear_status',power=10,accuracy=100,group=0,mask=0x10))
        for mask in (0x20,0x80,0x100,0x200):
            struct.pack_into('<H',status,0x1e,mask)
            self.assertEqual(BattleRulesCompiler.attack_record(bytes(status),mounted=True)['mask'],mask)
        for mask in (0x400,0x1000):
            struct.pack_into('<H',status,0x1e,mask)
            with self.assertRaisesRegex(ValueError,'Unconverted Gear status selector'):BattleRulesCompiler.attack_record(bytes(status),mounted=True)
        struct.pack_into('<H',status,0x1e,0x10)
        plain=bytearray(status);struct.pack_into('<H',plain,10,0)
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(plain))['operation'],'healing')
        for offset,value in ((0x1d,1),(0x1e,0x40)):
            record=bytearray(status);record[offset]=value
            with self.assertRaisesRegex(ValueError,'Gear status selector'):BattleRulesCompiler.attack_record(bytes(record),mounted=True)
        record=bytearray(40);record[0x16]=2
        with self.assertRaisesRegex(ValueError,'Gear attack result kind 2'):BattleRulesCompiler.attack_record(bytes(record),mounted=True)
        deathblow=bytearray(40);deathblow[0x11]=60;deathblow[0x15]=80;deathblow[0x1a]=2;deathblow[0x22]=0x20;struct.pack_into('<H',deathblow,10,0x400);struct.pack_into('<H',deathblow,8,0x1000)
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(deathblow),mounted=True),dict(operation='physical',power=60,hit_modifier=80,attack_flags=0x400,power_mode=2,element=0x20,resist_mask=0x1000))
        with self.assertRaisesRegex(ValueError,'element selector'):BattleRulesCompiler.attack_record(bytes(deathblow))

    def test_post_result_rejects_ether_and_invalid_records(self):
        record=bytearray(40);record[0x16]=3
        with self.assertRaises(ValueError):BattleRulesCompiler.post_attack(bytes(record[:39]),3,0,9)
        with self.assertRaises(ValueError):BattleRulesCompiler.post_attack(bytes(record),11,0,9)
        record[11]=1
        with self.assertRaises(ValueError):BattleRulesCompiler.post_attack(bytes(record),3,0,9)

    def test_ether_healing_record_is_the_ordinary_healing_result(self):
        import struct
        # Shape of common-bank record 5: flags a100, kind 1, power 20.
        record=bytearray(40);struct.pack_into('<H',record,10,0xa100);record[0x11]=0x14;record[0x16]=1;record[0x1a]=record[0x1b]=1;record[0x20]=0x12
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(record)),dict(operation='healing',power=20))
        for kind in (2,3,4,5,6,7):
            record[0x16]=kind
            with self.subTest(kind=kind),self.assertRaisesRegex(ValueError,'ether result kind'):BattleRulesCompiler.attack_record(bytes(record))

    def test_status_clearing_result_keeps_only_its_accuracy_and_mask(self):
        # Kind 5 (80095bac) reads +1c and +1d; the record of battles 152:13/15 is 64 c0.
        record=bytearray(40);record[0x16]=5;record[0x1c]=0x64;record[0x1d]=0xc0;record[0x20]=0x12
        self.assertEqual(BattleRulesCompiler.attack_record(bytes(record)),dict(operation='status_clear',accuracy=100,mask=0xc0))
        for flags in (1,0x800,0x4000):
            flagged=bytearray(record);flagged[10:12]=flags.to_bytes(2,'little')
            with self.subTest(flags=flags),self.assertRaisesRegex(ValueError,'result kind 5'):BattleRulesCompiler.attack_record(bytes(flagged))

