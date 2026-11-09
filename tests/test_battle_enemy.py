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
