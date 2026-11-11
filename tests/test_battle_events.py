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
        self.assertEqual(program['world']['battle_script'],dict(combat_active=False,camera_mode=2,halted=False,scripted_defeat=False,end_requested=False))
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

    def routine(self,code,slot=2,entry=1):
        # Entry 0 is the terminator shared by every unused table row.
        source=bytearray(self.source(b'\x00'+code));struct.pack_into('<H',source,0x44+slot*2,entry)
        return bytes(source)

    def commands(self,flow):
        return [command for _,node in sorted(flow['nodes'].items()) for edge in node['transitions'] for command in edge.get('commands',[])]

    def test_halt_defeat_policy_and_event_end_are_encounter_state_and_do_not_end_the_routine(self):
        source=self.source(bytes.fromhex('20 25 1d 22 00'))
        program=BattleEventCompiler.from_source(source,[],field=131,battle=0,combat_events=True)
        self.assertEqual(program['world']['battle_script'],dict(combat_active=False,camera_mode=2,halted=False,scripted_defeat=False,end_requested=False))
        self.assertTrue(program['source']['initial_event_halted'])
        self.assertEqual(program['source']['scripted_defeat_result'],3)
        flow=next(flow for flow in program['catalog'] if flow['id']=='battle.131.0.actor.0.routine.0.call.0')
        cost=dict(op='add',path=['cadence','steps','0'],value=-1)
        for name,following,flag in (('pc.0000','pc.0001','halted'),('pc.0001','pc.0002','scripted_defeat')):
            edge=flow['nodes'][name]['transitions'][0]
            self.assertEqual((edge['commands'],edge['to'],edge['effects']),([],following,[cost,dict(op='set',path=['battle_script',flag],value=True)]))
        # The closing run continues behind the opening's OP22: here the routine end.
        self.assertEqual(flow['nodes']['pc.0003']['transitions'][0]['to'],'pc.0004')
        native=BattleEventCompiler.from_source(source,[],field=131,battle=0,native_encounter=True)
        self.assertEqual((native['catalog'],native['source']['scripted_defeat_result']),([],3))
        live=BattleEventCompiler.from_source(self.source(bytes.fromhex('1d 22 00')),[],combat_events=True)
        self.assertFalse(live['source']['initial_event_halted'])
        self.assertNotIn('scripted_defeat_result',live['source'])
        # With the encounter both flags are live state, so a later or conditional instruction converts too;
        # without it neither is static unless the opening routine sets it.
        for code,flag in (('20 00','halted'),('25 00','scripted_defeat'),('21 00','end_requested')):
            edge=BattleEventCompiler(self.routine(bytes.fromhex(code)),2,1,0,2,combat_events=True).compile()['nodes']['pc.0001']['transitions'][0]
            self.assertEqual((edge['commands'],edge['effects'][1:]),([],[dict(op='set',path=['battle_script',flag],value=True)]))
        for code in ('20 00','25 00'):
            with self.assertRaisesRegex(ValueError,'conditional'):BattleEventCompiler(self.routine(bytes.fromhex(code)),2,1,0,2).compile()
        # Outside an encounter OP21 remains the scripted battle's own result presentation.
        self.assertEqual(self.commands(BattleEventCompiler(self.routine(bytes.fromhex('21 00')),2,1,0,2).compile()),[dict(type='battle.result_presentation',args=dict(silent=True),**{'await':False})])

    def test_scripted_sprite_travel_resolves_only_proven_literal_variables(self):
        code=bytes.fromhex('06 00 02 34 03 40 06 02 02 51 ff 40 3f 00 80 00 02 02 02 20 83 3e 10 80 00 02 02 02 20 83 00')
        flow=BattleEventCompiler(self.routine(code),131,4,0,2,party=(3,0)).compile()
        self.assertEqual(self.commands(flow),[
            dict(type='compiler.sprite_travel',args=dict(actor='1',animation=3,source_position=[820,-175,800],turn=False),**{'await':True}),
            dict(type='compiler.sprite_travel',args=dict(actor='3',animation=2,source_position=[820,-175,800],turn=True,arrival_distance=8),**{'await':True})])
        self.assertIn('pc.000d.waiting',flow['nodes'])
        unresolved=BattleEventCompiler(self.routine(code),131,4,0,2).compile()
        self.assertEqual(self.commands(unresolved)[0]['args']['actor_character'],0)
        absent=BattleEventCompiler(self.routine(code),131,4,0,2,party=(3,)).compile()
        self.assertEqual(self.commands(absent)[0]['args']['actor'],'0')
        # A second table row for the same code, a writer in another routine,
        # a variable that enemy decisions can write, a join and an
        # undecoded routine each defeat the proof.
        shared=bytearray(self.routine(code));struct.pack_into('<H',shared,0x44+3*2,1)
        other=bytearray(self.routine(code+bytes.fromhex('06 00 02 01 00 40 00')));struct.pack_into('<H',other,0x44+3*2,1+len(code))
        low=self.routine(bytes.fromhex('06 02 00 01 00 40 3f 00 80 02 00 00 80 00 80 00'))
        joined=self.routine(bytes.fromhex('06 00 02 01 00 40 3f 00 80 00 02 00 80 00 80 02 00 00 00 00 40 07 00 00'))
        undecoded=bytearray(self.routine(code+b'\x7e'));struct.pack_into('<H',undecoded,0x44+3*2,1+len(code))
        for source in (shared,other,low,joined,undecoded):
            with self.assertRaisesRegex(ValueError,'Dynamic battle-event command operand'):BattleEventCompiler(bytes(source),131,4,0,2).compile()

    def test_scripted_sprite_attack_and_playback_requests_keep_source_operands(self):
        code=bytes.fromhex('06 02 02 fe ff 40 45 00 80 10 80 02 02 04 80 3b 13 80 3c 13 80 00')
        flow=BattleEventCompiler(self.routine(code),131,4,0,2,party=(0,)).compile()
        self.assertEqual(self.commands(flow),[
            dict(type='compiler.sprite_attack',args=dict(actor='0',target='3',animation=-2,damage_type=4),**{'await':True}),
            dict(type='compiler.sprite_animation_restart',args=dict(actor='6'),**{'await':False}),
            dict(type='compiler.sprite_playback_reset',args=dict(actor='6'),**{'await':False})])
        # 801e5a98 maps any other code to slot code-13, outside the 11 slots.
        with self.assertRaisesRegex(ValueError,'participant'):BattleEventCompiler(self.routine(bytes.fromhex('3c f6 80 00')),2,1,0,2).compile()

    def test_field_return_mode_is_dropped_only_when_the_event_never_changes_it(self):
        self.assertEqual(self.commands(BattleEventCompiler(self.routine(bytes.fromhex('49 00 80 00')),84,1,0,2).compile()),[])
        changed=self.commands(BattleEventCompiler(self.routine(bytes.fromhex('49 01 80 49 00 80 00')),152,15,0,2).compile())
        self.assertEqual(changed,[dict(type='battle.field_return_mode',args=dict(mode=mode),**{'await':False}) for mode in (1,0)])
        with self.assertRaisesRegex(ValueError,'field return mode'):BattleEventCompiler(self.routine(bytes.fromhex('49 02 80 00')),2,1,0,2).compile()

    def test_chained_battle_queues_formation_and_entry_mode(self):
        # 801e7700: 24 <formation> <mode>, both through the operand decoder 801e57f8.
        flow=BattleEventCompiler(self.routine(bytes.fromhex('24 0d 80 00 80 22 00')),174,14,0,2,combat_events=True).compile()
        self.assertEqual(self.commands(flow)[0],dict(type='battle.chain',args=dict(formation=13,entry=0),**{'await':False}))
        self.assertEqual(flow['nodes']['pc.0001']['transitions'][0]['to'],'pc.0006')
        for code,message in (('24 10 80 00 80 00','chained battle formation'),('24 06 80 06 80 00','chained battle entry mode')):
            with self.assertRaisesRegex(ValueError,message):BattleEventCompiler(self.routine(bytes.fromhex(code)),2,1,0,2).compile()

    def test_damaged_pose_suppression_writes_the_combat_record(self):
        code=bytes.fromhex('4b 11 80 4b 03 80 00')
        flow=BattleEventCompiler(self.routine(code),152,13,0,2,combat_events=True,party=(3,0)).compile()
        self.assertEqual(flow['nodes']['pc.0001']['transitions'][0]['effects'][-1],dict(op='math',path=['battle_slots','4','status36'],operator='bit_or',value=1,bits=16,signed=False))
        self.assertEqual(flow['nodes']['pc.0004']['transitions'][0]['effects'][-1]['path'],['battle_slots','0','status36'])
        for options in (dict(party=(3,0)),dict(combat_events=True)):
            with self.assertRaisesRegex(ValueError,'Combat record write'):BattleEventCompiler(self.routine(code),152,13,0,2,**options).compile()

    def test_scripted_voice_blocks_only_when_nothing_else_of_the_event_can_run(self):
        flow=BattleEventCompiler(self.routine(bytes.fromhex('48 03 80 04 80 00')),79,0,0,2).compile()
        self.assertEqual(self.commands(flow),[
            dict(type='sound.play',args=dict(asset='battle.voice.3.4',bank='battle_voice',voice_set=3,clip=4,volume=1.0,pan=0.0,channel=7),**{'await':False}),
            dict(type='sound.wait',args=dict(channels=[7]),**{'await':True})])
        self.assertEqual(BattleEventCompiler.link_requests(flow),[])
        # The voice waits on its own receipt; no node of the routine is gated on a constant condition.
        self.assertFalse(any(edge.get('when') is True for node in flow['nodes'].values() for edge in node['transitions']))
        for code in ('48 08 80 01 80 00','48 0b 80 00 80 00'):
            with self.assertRaisesRegex(ValueError,'voice set'):BattleEventCompiler(self.routine(bytes.fromhex(code)),79,0,0,2).compile()
        # A request that does not join (OP03) can leave another routine running through the voice.
        with self.assertRaisesRegex(ValueError,'event activity'):BattleEventCompiler(self.routine(bytes.fromhex('03 00 63 48 03 80 04 80 00'))[:-1]+bytes.fromhex('00'),79,0,0,2).compile()
        # So can another actor whose resident routine does more than choose a portrait.
        source=bytearray(0x64);struct.pack_into('<I',source,0x40,2);struct.pack_into('<8H',source,0x44,*[0]*8);struct.pack_into('<8H',source,0x54,6,*[5]*7)
        with self.assertRaisesRegex(ValueError,'event activity'):BattleEventCompiler(bytes(source)+bytes.fromhex('48 03 80 04 80 00 2b 02 80 00'),79,0).compile()
        struct.pack_into('<8H',source,0x54,6,*[5]*7)
        flow=BattleEventCompiler(bytes(source)+bytes.fromhex('48 03 80 04 80 00 1b 03 00'),79,0).compile()
        self.assertEqual(len(self.commands(flow)),2)

    def test_surviving_link_requests_are_reported_as_gaps(self):
        flow=BattleEventCompiler(self.routine(bytes.fromhex('3c 10 80 2b 02 80 00')),79,0,0,2).compile()
        self.assertEqual(BattleEventCompiler.link_requests(flow),[('compiler.sprite_playback_reset',flow['id'],1)])
        program=BattleEventCompiler.from_source(self.source(bytes.fromhex('20 1d 22 00')),[],combat_events=True)
        self.assertEqual(BattleEventCompiler.link_requests(program),[])

    def test_unknown_dynamic_or_truncated_instructions_fail_conversion(self):
        for code in (b'\xff',bytes.fromhex('2b 02 00 00'),bytes.fromhex('2b 02')):
            with self.assertRaises(ValueError):BattleEventCompiler(self.source(code),2,1).compile()
        with self.assertRaises(ValueError):BattleEventCompiler.from_source(b'',[])
