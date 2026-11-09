"""Synthetic battle instruction contracts; no retail event data or text."""
import struct
import unittest
from asset_pipeline.battle_events import BattleEventCompiler


class BattleEventsTests(unittest.TestCase):
    def source(self,code):
        header=bytearray(0x54)
        struct.pack_into('<I',header,0x40,1)
        return bytes(header)+code

    def test_combat_event_boundary_pauses_only_the_original_script_slices(self):
        program=BattleEventCompiler.from_source(self.source(bytes.fromhex('1d22 0000')),[],field=24,battle=15,combat_events=True)
        self.assertEqual(program['world']['battle_script'],dict(combat_active=False,camera_mode=2))
        flow=next(flow for flow in program['catalog'] if flow['id']=='battle.24.15.actor.0.routine.0.call.0')
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['effects'][-1],dict(op='set',path=['battle_script','camera_mode'],value=1))
        camera=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(camera['type'],'camera.fit')
        self.assertTrue(camera['args']['snap'])
        self.assertEqual(camera['args_from'],dict(actors=['battle','living_camera_mask']))
        self.assertEqual(flow['nodes']['pc.0001']['transitions'][0]['commands'],[])
        self.assertEqual(flow['nodes']['pc.0001']['transitions'][0]['effects'][-1],dict(op='set',path=['battle_script','combat_active'],value=True))
        self.assertTrue(all('pause_when' in item for item in program['catalog']))

    def test_scripted_sound_gain_names_its_original_voice(self):
        flow=BattleEventCompiler(self.source(bytes.fromhex('41258018800080 00')),24,15).compile()
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(asset=37,bank='battle_event',volume=24/128,ticks=0))
        flow=BattleEventCompiler(self.source(bytes.fromhex('3125807f8040800080 00')),24,15).compile()
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(asset=37,bank='battle_event',volume=1,pan=0,channel=-1))

    def test_native_encounter_preserves_immediate_global_event_stop(self):
        # The unused routine1 is deliberately unsupported: OP20 halts before it.
        source=bytearray(self.source(bytes.fromhex('20 7e')));struct.pack_into('<H',source,0x46,1)
        program=BattleEventCompiler.from_source(bytes(source),[],native_encounter=True)
        self.assertEqual(program['catalog'],[])
        self.assertTrue(program['source']['initial_event_halted'])
        self.assertTrue(all(slot['routine']==-1 for actor in program['world']['actors'].values() for slot in actor['slots'].values()))
        with self.assertRaisesRegex(ValueError,'cinematic prelude'):
            BattleEventCompiler.from_source(self.source(bytes.fromhex('00')),[],native_encounter=True)

    def test_encounter_without_event_flag_does_not_start_the_default_script(self):
        program=BattleEventCompiler.from_source(self.source(bytes.fromhex('7e')),[],field=54,battle=0,native_encounter=True,event_enabled=False)
        self.assertEqual(program['catalog'],[])
        self.assertTrue(all(slot['routine']==-1 for actor in program['world']['actors'].values() for slot in actor['slots'].values()))

    def test_source_wait_uses_elapsed_time_and_native_actor_budget(self):
        flow=BattleEventCompiler(self.source(bytes.fromhex('2b 02 80 00')),2,1).compile()
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='wait',args=dict(ticks=4,pause_clock=False),**{'await':True})])
        self.assertEqual(edge['effects'][0],dict(op='add',path=['cadence','steps','0'],value=-1))
        self.assertEqual(flow['nodes']['pc.0003']['transitions'][0]['effects'][0],dict(op='set',path=['cadence','steps','0'],value=0))

    def test_request_allocates_first_free_slot_and_joins_original_entry(self):
        flow=BattleEventCompiler(self.source(bytes.fromhex('04 00 62 00')),2,1).compile()
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['when']['path'][-2] for edge in edges],[str(i) for i in range(1,8)])
        self.assertTrue(all(edge['effects'][-1]['value']==3 for edge in edges))
        self.assertEqual(flow['nodes']['pc.0000.joining']['transitions'][0]['when'],dict(path=['actors','0','last_entry'],value=2))

    def test_compact_invocations_keep_every_routine_and_owned_wait(self):
        source=bytearray(self.source(bytes.fromhex('03 00 02 03 00 03 00 2b 01 80 00 2b 02 80 00')))
        struct.pack_into('<8H',source,0x44,0,6,7,11,0,0,0,0)
        original=BattleEventCompiler.from_source(bytes(source),[])
        compact=BattleEventCompiler.from_source(bytes(source),[],compact_invocations=True)
        self.assertEqual((len(original['catalog']),len(compact['catalog'])),(18,6))
        self.assertEqual(compact['source']['invocation_slot_limits'],{0:2})
        for slot in range(1,3):
            identity=f'battle.2.1.actor.0.call.{slot}'
            flow=next(flow for flow in compact['catalog'] if flow['id']==identity)
            self.assertEqual([edge['when']['value'] for edge in flow['nodes']['select.routine']['transitions']],[2,3])
            waits=[command['args']['ticks'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='wait']
            self.assertEqual(waits,[2,4])
            completions=[edge for node in flow['nodes'].values() for edge in node['transitions'] if edge.get('action')=='event.complete']
            self.assertTrue(all(edge['when']['value_path']==['_event_pending',identity] for edge in completions))

    def test_recursive_source_keeps_the_complete_invocation_capacity(self):
        source=bytearray(self.source(bytes.fromhex('03 00 02 00 03 00 02 00')))
        struct.pack_into('<8H',source,0x44,0,3,4,0,0,0,0,0)
        compact=BattleEventCompiler.from_source(bytes(source),[],compact_invocations=True)
        self.assertEqual(compact['source']['invocation_slot_limits'],{0:7})
        self.assertEqual(len(compact['catalog']),11)

    def test_dialogue_defaults_keep_auto_placement_and_original_column_units(self):
        flow=BattleEventCompiler(self.source(bytes.fromhex('1a 00 80 00 80 0e 80 04 80 04 80 00')),2,1).compile()
        style=flow['nodes']['pc.0000']['transitions'][0]['effects'][-1]['value']
        self.assertEqual(style,dict(x=32767,y=32767,width=14,height=4,flags=4))

    def test_unknown_dynamic_or_truncated_instructions_fail_conversion(self):
        for code in (b'\xff',bytes.fromhex('2b 02 00 00'),bytes.fromhex('2b 02')):
            with self.assertRaises(ValueError):BattleEventCompiler(self.source(code),2,1).compile()
        with self.assertRaises(ValueError):BattleEventCompiler.from_source(b'',[])
