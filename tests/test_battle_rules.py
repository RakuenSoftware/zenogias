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

