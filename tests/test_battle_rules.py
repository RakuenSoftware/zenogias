"""Synthetic bounds and source selection contracts for native combat rules."""
import unittest
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_enemy import BattleEnemyCompiler


class BattleRulesTests(unittest.TestCase):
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
