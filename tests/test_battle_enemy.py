"""Synthetic enemy compiler boundaries; no original game data."""
import struct
import unittest
from types import SimpleNamespace
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_enemy import BattleEnemyCompiler


class BattleEnemyTests(unittest.TestCase):
    def compile(self,hexadecimal):
        source=bytes.fromhex(hexadecimal)
        return BattleEnemyCompiler(source,0,len(source),3).compile()

    def test_default_animation_context_keeps_its_native_pose_dependency(self):
        flow=self.compile('01 04 06 00 01 00 03 00 fd ff ff ff')
        self.assertEqual(flow['source']['default_animation_ids'],[6])
        effect=next(effect for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('command')=='xenogears.ai.append_action')
        self.assertEqual(effect['arguments'],dict(cursor=0,kind='default_animation'))

    def test_failed_clause_retains_later_condition_and_context_cursor(self):
        flow=self.compile('81 00 01 00 01 00 04 00 fd ff ff ff 80 00 00 00 01 00 0e 00 fd ff ff ff')
        choices=flow['nodes']['pc.0000.context.0']['transitions']
        self.assertEqual(choices[1]['to'],'pc.000c.context.0')
        self.assertIn('pc.0014.context.1',flow['nodes'])
        self.assertFalse(any(edge.get('commands') for node in flow['nodes'].values() for edge in node['transitions']))

    def test_damage_records_and_animation_numbers_remain_separate(self):
        flow=self.compile('01 01 03 00 01 02 1f 00 01 00 01 00 01 02 ff 00 01 00 04 00 fd ff ff ff 01 02 40 00')
        self.assertEqual(flow['source']['attack_ids'],[3])
        self.assertEqual(flow['source']['animation_ids'],[-1,31])
        self.assertEqual(flow['source']['context_types'],[1,4])

    def test_unknown_reachable_instruction_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'opcode 7e'):self.compile('7e 00 00 00 fd ff ff ff')
        with self.assertRaisesRegex(ValueError,'action context 5'):self.compile('01 00 05 00 fd ff ff ff')
        # Bytes after a reachable return need not belong to this routine.
        self.compile('fd ff ff ff 7e 00 00 00')

    def edges(self,flow):
        return [(name,edge) for name,node in flow['nodes'].items() for edge in node['transitions']]

    def test_word_literal_and_dispatcher_exit(self):
        # 05 (8007a92c) writes b|c<<8; 62 has no handler and reads nothing.
        flow=self.compile('05 01 10 00 62 07 08 09 05 07 ff ff fd ff ff ff')
        effects=[effect for _,edge in self.edges(flow) for effect in edge.get('effects',[]) if effect['op']=='set']
        self.assertEqual([(effect['path'][-2:],effect['value']) for effect in effects],[(['words','1'],0x10),(['words','7'],0xffff)])
        self.assertEqual(sum(len(edge.get('effects',[])) for _,edge in self.edges(flow)),3)
        with self.assertRaises(ValueError):self.compile('05 08 00 00 fd ff ff ff')

    def test_party_survivor_count_tests_status_only(self):
        # 58 (8007d5b0) has no filled or hidden test, unlike 59.
        flow=self.compile('58 02 00 00 fd ff ff ff')
        counted=[edge for name,edge in self.edges(flow) if '.select' in name and edge.get('when')]
        self.assertEqual([edge['when'] for edge in counted],[{'all':[{'not':dict(path=['battle_slots',str(slot),'status7c'],op='mask',value=0xc000)}]} for slot in range(3)])
        self.assertTrue(all(edge['effects']==[dict(op='math',path=['battle_ai','enemies','3','bytes','2'],operator='add',bits=32,signed=False,value=1)] for edge in counted))
        enemies=self.compile('59 02 00 00 fd ff ff ff')
        self.assertEqual(len([edge for name,edge in self.edges(enemies) if '.select' in name and edge.get('when') and len(edge['when']['all'])==3]),8)
        with self.assertRaises(ValueError):self.compile('58 10 00 00 fd ff ff ff')

    def test_weakest_party_member_orders_by_hp_and_defaults_to_slot_zero(self):
        flow=self.compile('47 01 01 00 fd ff ff ff')
        lowest=['battle_ai','scratch','quotient'];output=['battle_ai','enemies','3','words','1']
        start=flow['nodes']['pc.0000.context.0']['transitions']
        self.assertEqual(start,[dict(automatic=True,effects=[dict(op='set',path=lowest,value=65535),dict(op='set',path=output,value=1)],to='pc.0000.context.0.lowest.0')])
        for slot in range(3):
            chosen,skipped=flow['nodes'][f'pc.0000.context.0.lowest.{slot}']['transitions']
            actor=['battle_slots',str(slot)]
            self.assertEqual(chosen['when'],{'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc002)},dict(path=actor+['hp'],op='lte',value_path=lowest)]})
            self.assertEqual(chosen['effects'],[dict(op='copy',path=lowest,value_path=actor+['hp']),dict(op='set',path=output,value=1<<slot)])
            self.assertEqual(chosen['to'],skipped['to']);self.assertNotIn('when',skipped)
        # The protected-slot filter (+84 bit 20) is not readable by decisions.
        with self.assertRaisesRegex(ValueError,'protected'):self.compile('47 01 00 00 fd ff ff ff')
        with self.assertRaises(ValueError):self.compile('47 08 01 00 fd ff ff ff')

    def test_word_property_selects_hp_or_status_only(self):
        flow=self.compile('2c 03 02 01 fd ff ff ff')
        choices=flow['nodes']['pc.0000.context.0']['transitions']
        output=['battle_ai','enemies','3','words','3']
        self.assertEqual(len(choices),12)
        for slot,edge in enumerate(choices[:11]):
            self.assertEqual(edge['when'],dict(path=['battle_ai','enemies','3','words','1'],op='mask',value=1<<slot))
            self.assertEqual(edge['effects'][0],dict(op='copy',path=output,value_path=['battle_slots',str(slot),'status7c']))
        self.assertNotIn('when',choices[11]);self.assertEqual(choices[11]['effects'],[dict(op='set',path=output,value=0)])
        hp=self.compile('2c 03 01 01 fd ff ff ff')['nodes']['pc.0000.context.0']['transitions']
        self.assertEqual(hp[11]['effects'][0]['value_path'],['battle_slots','11','hp'])
        for selector in (0,3,23):
            with self.subTest(selector=selector),self.assertRaisesRegex(ValueError,'word-property'):self.compile(f'2c 03 {selector:02x} 01 fd ff ff ff')

    def test_story_opcodes_needing_unbound_runtime_state_stay_rejected(self):
        # 74 readiness reset, 4f party row count, 69 damage packet, 28/29/2b
        # stat writes and 63 formation removal have no decision binding.
        for opcode in (0x74,0x4f,0x69,0x28,0x29,0x2b,0x63):
            with self.subTest(opcode=opcode),self.assertRaisesRegex(ValueError,f'opcode {opcode:02x}'):self.compile(f'{opcode:02x} 01 01 00 fd ff ff ff')

    def test_bad_operands_and_incomplete_clauses_are_rejected(self):
        for code in ('0c 00 00 00 fd ff ff ff','04 10 00 00 fd ff ff ff','52 07 00 00 fd ff ff ff','3d 07 00 00 fd ff ff ff','01 00','81 00 01 00 fd ff ff ff'):
            with self.subTest(code=code),self.assertRaises(ValueError):self.compile(code)

    def test_context_capacity_and_full_word_write(self):
        with self.assertRaisesRegex(ValueError,'overflow'):
            self.compile('01 00 04 00 '*33+'fd ff ff ff')
        flow=self.compile('3d 04 34 12 01 00 04 00 fd ff ff ff')
        effects=flow['nodes']['pc.0000.context.0']['transitions'][0]['effects']
        self.assertEqual([effect['value'] for effect in effects],[0x34,0x12])

    def test_enemy_selector_indexes_the_outer_table_once(self):
        source=bytearray(0x92)
        struct.pack_into('<8H',source,0,0x32,0x42,0x52,0x62,0x72,0x82,65535,65535)
        struct.pack_into('<H',source,0x30,len(source))
        for table in (0x32,0x42,0x52,0x62,0x72,0x82):
            struct.pack_into('<4H',source,table,8,65535,65535,65535)
            source[table+8:table+12]=bytes.fromhex('fd ff ff ff')
        self.assertEqual(BattleEnemyCompiler.from_enemy_set(source,1,4).entry,0x4a)
        self.assertEqual(BattleEnemyCompiler.from_enemy_set(source,4,4).entry,0x7a)
        self.assertEqual(BattleEnemyCompiler.from_enemy_set(source,5,4).limit,0x92)

    def test_optional_lifecycle_routines_keep_distinct_entries(self):
        source=bytearray(0x62);struct.pack_into('<8H',source,0,0x32,*([65535]*7));struct.pack_into('<H',source,0x30,len(source))
        struct.pack_into('<4H',source,0x32,8,65535,65535,12)
        source[0x3a:0x42]=bytes.fromhex('fdffffff fdffffff')
        self.assertIsNone(BattleEnemyCompiler.from_enemy_set(source,0,3,program=2))
        compiler=BattleEnemyCompiler.from_enemy_set(source,0,3,program=3)
        self.assertEqual(compiler.entry,0x3e);self.assertEqual(compiler.compile()['id'],'battle.enemy.3.end_turn')

    def test_turn_subentry_and_routine_bounds(self):
        source=bytearray(0x62)
        struct.pack_into('<16h',source,0,0x32,0x42,0x52,-1,*([-1]*12))
        struct.pack_into('<H',source,0x30,0x62)
        struct.pack_into('<h',source,0x32,8)
        source[0x3a:0x3e]=bytes.fromhex('fd ff ff ff')
        compiler=BattleEnemyCompiler.from_enemy_set(source,0,3)
        self.assertEqual((compiler.entry,compiler.limit),(0x3a,0x42))
        compiler.compile()
        struct.pack_into('<h',source,0x32,4)
        with self.assertRaises(ValueError):BattleEnemyCompiler.from_enemy_set(source,0,3)

    def test_encounter_installer_gates_each_turn_and_preserves_enemy_variables(self):
        source=bytearray(0x52)
        struct.pack_into('<8H',source,0,0x32,0x42,*([65535]*6))
        struct.pack_into('<H',source,0x30,len(source))
        for table in (0x32,0x42):
            struct.pack_into('<4H',source,table,8,65535,65535,65535)
            source[table+8:table+12]=bytes.fromhex('fd ff ff ff')
        importer=BattleAssetImporter.__new__(BattleAssetImporter)
        config=bytearray(32);config[0]=1;config[8:16]=bytes([0,1]+[127]*6)
        importer.configuration=bytes(config)
        loaded=[]
        def read(index):loaded.append(index);return bytes(source)
        importer.disc=SimpleNamespace(dirs=[2000]*61,file=read)
        package=importer.enemy_decisions()
        self.assertEqual(loaded,[2002])
        self.assertEqual([flow['when']['value'] for flow in package['catalog']],[3,4])
        self.assertTrue(all(flow['repeatable'] for flow in package['catalog']))
        self.assertEqual(package['initial_world']['battle_ai']['turn_slot'],-1)
        self.assertEqual(set(package['initial_world']['battle_ai']['enemies']),{'3','4'})
        for flow in package['catalog']:
            reset=flow['nodes']['start']['transitions'][0]['effects']
            self.assertTrue(all('enemies' not in effect['path'] for effect in reset))
