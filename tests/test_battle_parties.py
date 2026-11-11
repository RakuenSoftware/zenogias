"""Battle rosters: who the installer links for a formation, and what the formation itself decides."""
import struct
from types import SimpleNamespace
import unittest

from asset_pipeline.battle_assets import BattleAssetImporter,CAVE_FIELDS
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.character_assets import CharacterAssetImporter
from asset_pipeline.battle_parties import BattleRoster,CASTLE_FIELDS,ESCORT_FLAG,halt_only_event,story_roster


def event(actors,first):
    """A battle event script: actor count at 0x40, eight routine offsets per actor, then the code."""
    return bytes(0x40)+struct.pack('<I',actors)+bytes(actors*16)+bytes([first,0x1c])


def importer(flags=0x80,roster=None,gears=None):
    subject=BattleAssetImporter.__new__(BattleAssetImporter)
    subject.field,subject.battle,subject.roster=83,3,roster
    subject.configuration=bytes([14,flags,15,0,0,0,0,0])+bytes([0x83,0x83]+[0xff]*6)+bytes(16)
    subject.disc=SimpleNamespace(initial_campaign_state=lambda:dict(assigned_gears=gears or {'0':0,'2':3,'3':4,'1':2,'7':-1}))
    return subject


class StoryRosterTests(unittest.TestCase):
    def test_qualified_battles_keep_the_parties_they_were_linked_with(self):
        self.assertEqual(story_roster(2,2),BattleRoster((0,),True))
        self.assertEqual((story_roster(2,1).scene,story_roster(2,3).scene),('opening','cinematic'))
        self.assertEqual(story_roster(24,15),BattleRoster((0,),both_forms=(0,)))
        for field,battle in ((54,0),(55,1),(62,2)):self.assertEqual(story_roster(field,battle),BattleRoster((0,),True))
        for field in CAVE_FIELDS:
            for battle in (1,5,15):self.assertEqual(story_roster(field,battle),BattleRoster((0,3),True))
        for field in (15,53,57,58):self.assertEqual(story_roster(field,7),BattleRoster((0,2)))
        for source in (0x800,0x80f,0x810,0x812,0x81f):self.assertEqual(story_roster(source,0),BattleRoster((0,2)))
        for source in (0x820,0x821,0x82f):self.assertEqual(story_roster(source,1),BattleRoster((0,3,2),True))
        self.assertIsNone(story_roster(0x830,0))
        for field in (22,23,24):self.assertEqual(story_roster(field,0),BattleRoster((0,1,2)))

    def test_lair_parties_follow_the_launching_field_and_formation(self):
        self.assertEqual(story_roster(84,1).members,(2,))
        self.assertEqual(story_roster(83,3).members,(2,3))
        self.assertEqual(story_roster(83,4).members,(0,3,2))  # fe 18 order: Fei, Bart, Citan
        self.assertEqual(story_roster(82,2).members,(0,))
        self.assertTrue(all(story_roster(field,battle).mounted for field,battle in ((84,1),(83,3),(83,4),(82,2),(79,0))))

    def test_tournament_is_the_frame_masked_party_and_the_castle_a_library(self):
        for field in CASTLE_FIELDS:
            self.assertEqual(story_roster(field,3),BattleRoster((0,)))
            self.assertEqual(story_roster(field,5),BattleRoster((0,2,3)))
        # The Ramsus and Miang parties are not established; nothing is declared for them.
        self.assertIsNone(story_roster(152,13));self.assertIsNone(story_roster(152,14));self.assertIsNone(story_roster(278,4))

    def test_kislev_segments_declare_the_parties_their_field_scripts_form(self):
        for field in (172,173,174,175):self.assertEqual(story_roster(field,15),BattleRoster((0,2),True))
        for field,battle in ((180,0),(181,3),(193,14),(185,15),(224,14),(245,13),(245,12),(245,11),(245,8)):self.assertEqual(story_roster(field,battle),BattleRoster((0,),True))
        for field,battle in ((190,13),(192,12)):self.assertEqual(story_roster(field,battle),BattleRoster((3,),True,gears={3:4}))
        for battle in (3,4,5,6,7):self.assertEqual(story_roster(199,battle),BattleRoster((0,)))
        self.assertEqual(story_roster(223,15),BattleRoster((0,)))
        for field,battle in ((239,0),(240,15),(241,2)):self.assertEqual(story_roster(field,battle),BattleRoster((0,2,5)))
        for field,battle in ((252,3),(256,0),(259,10)):self.assertEqual(story_roster(field,battle),BattleRoster((0,2)))
        # Rico is unmasked for the Wandknights and Hecht only; Elly is masked in front of Hecht.
        self.assertEqual(story_roster(245,10),BattleRoster((0,5),True));self.assertEqual(story_roster(247,15),BattleRoster((0,5),True))
        self.assertEqual(story_roster(270,15),BattleRoster((0,1,5),True))
        for field,battle in ((311,9),(311,10),(323,8)):self.assertEqual(story_roster(field,battle).members,(0,1,3))
        # The factory floors are fought by a party no field script of the area forms.
        for field,battle in ((260,0),(262,7),(268,14),(193,0),(185,0)):self.assertIsNone(story_roster(field,battle))

    def test_roster_rejects_bodies_it_cannot_link(self):
        for arguments,options in ((((),),{}),(((0,0),),{}),(((11,),),{}),(((0,1,2,3),True),{}),(((0,),True),dict(both_forms=(0,))),(((0,),),dict(both_forms=(2,))),(((0,),True),dict(gears={2:3})),(((0,),True),dict(gears={0:20})),(((0,),),dict(scene='duel'))):
            with self.assertRaises(ValueError):BattleRoster(*arguments,**options)

    def test_halt_only_event_has_one_actor_whose_entry_halts(self):
        self.assertTrue(halt_only_event(event(1,0x20)))
        self.assertFalse(halt_only_event(event(1,0x25)))  # Dan's event 9 starts live.
        self.assertFalse(halt_only_event(event(8,0x20)))  # Wiseman's event 16 halts, then runs seven more actors.
        with self.assertRaises(ValueError):halt_only_event(bytes(0x40))


class RosterInstallTests(unittest.TestCase):
    def test_gear_bodies_follow_the_roster_not_fei(self):
        subject=importer(roster=BattleRoster((2,3),True))
        self.assertEqual(subject.gear_slots(),((0,2,3),(1,3,4)))
        self.assertEqual(subject.party_characters,(2,3))
        subject.roster=BattleRoster((0,3),True,gears={0:1})
        self.assertEqual(subject.gear_slots(),((0,0,1),(1,3,4)))
        # A character outside the roster still resolves through the New Game record (tests, fixtures).
        self.assertEqual(subject.assigned_gear(2),3)

    def test_guest_gear_formation_mounts_slot_zero_beside_character_ten_in_gear_eleven_hex(self):
        # 801e5488: fighters are party slot 0, then character 10 twice; 801e5534 gives slots 1 and 2 Gear 0x11.
        subject=importer(flags=0xb0,roster=BattleRoster((3,),True))
        self.assertTrue(subject.escort)
        self.assertEqual(subject.gear_slots(),((0,3,4),(1,10,0x11),(2,10,0x11)))
        for roster in (BattleRoster((0,3),True),BattleRoster((3,)),BattleRoster((0,),both_forms=(0,))):
            with self.assertRaisesRegex(ValueError,'exactly one mounted party member'):importer(flags=0xb0,roster=roster).gear_slots()
        self.assertFalse(importer(flags=0xa0,roster=BattleRoster((3,),True)).escort)

    def test_on_foot_library_owns_no_gear_body_and_boarding_members_keep_their_slot(self):
        self.assertEqual(importer(roster=BattleRoster((0,2,3))).gear_slots(),())
        self.assertEqual(importer(roster=BattleRoster((0,),both_forms=(0,))).gear_slots(),((0,0,0),))
        with self.assertRaisesRegex(ValueError,'boards during the battle'):importer(roster=BattleRoster((0,2),both_forms=(2,))).gear_slots()
        with self.assertRaisesRegex(ValueError,'no assigned Gear'):importer(roster=BattleRoster((7,),True)).gear_slots()

    def test_install_refuses_what_the_formation_does_not_support(self):
        with self.assertRaisesRegex(ValueError,'guest Gears'):importer(flags=0xa0|ESCORT_FLAG,roster=BattleRoster((3,))).install('unused')
        with self.assertRaisesRegex(ValueError,'No story party'):importer().install('unused')
        with self.assertRaisesRegex(ValueError,'No story party'):importer().rig_importers()
        scripted=importer(flags=0xe0,roster=BattleRoster((0,)));scripted.on_foot_event=lambda:None
        with self.assertRaisesRegex(ValueError,'beyond its halt prelude'):scripted.install('unused')
        with self.assertRaisesRegex(ValueError,'normal encounter formation data'):importer(roster=BattleRoster((0,),True)).install('unused',encounters=(0,))

    def test_constructor_takes_only_a_declared_roster(self):
        with self.assertRaisesRegex(ValueError,'BattleRoster'):BattleAssetImporter(None,2,2,roster=(0,3))


class PartyBodyTests(unittest.TestCase):
    def test_death_playback_binds_any_party_member(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        clip=compiler.party_death(3,1,dict(voice_tick=12,voice_sample=3+0x52,voice_enabled=True))
        self.assertEqual(clip['flow']['id'],'battle.party_death.1.character.3')
        self.assertIn(('sprite_sound',3+0x52,'sound/battle.sprite.85'),compiler.audio_requests)
        for character in (11,-1,True,'3'):
            with self.assertRaisesRegex(ValueError,'Unverified party death'):compiler.party_death(character,0,dict(voice_tick=12,voice_sample=85,voice_enabled=True))

    def test_death_drawing_without_a_voice_instruction_plays_silently(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        clip=compiler.party_death(6,2,dict(voice_tick=None,voice_sample=None,voice_enabled=False))
        self.assertFalse(compiler.audio_requests)
        commands=[command['type'] for node in clip['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertIn('actor.animation',commands);self.assertNotIn('sound.play',commands)
        with self.assertRaisesRegex(ValueError,'Unverified party death'):compiler.party_death(6,1,dict(voice_tick=None,voice_sample=None,voice_enabled=True))

    def test_attack_programs_come_from_each_members_own_bundle(self):
        requested=[]
        def file(index):
            requested.append(index);raise LookupError
        compiler=BattleEffectCompiler(SimpleNamespace(dirs={45:1000},file=file),clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        for character in (0,1,2,3):
            with self.assertRaises(LookupError):compiler.on_foot_action(character,0,3,0,0,profile=character)
        # Battle sprite file numbers 1, 2, 4 and 3 (Fei, Elly, Citan, Bart), each +15.
        self.assertEqual(requested,[1016,1017,1019,1018])
        with self.assertRaisesRegex(ValueError,'Unverified on-foot sprite program'):compiler.on_foot_action(11,0,3,0,0,profile=11)
        with self.assertRaisesRegex(ValueError,'Unverified on-foot sprite program'):compiler.on_foot_action(True,0,3,0,0,profile=1)
        # A sprite bank that was never installed is refused instead of borrowing another member's bundle.
        with self.assertRaisesRegex(ValueError,'not installed: party.base.3'):compiler.on_foot_action('party.base.3',0,3,17,0,profile=3)

    def test_on_foot_technique_resource_follows_the_retail_tables(self):
        # 800b9978..800b99f4 with the bases 800c3630 and thresholds 800c3648 of Fei, Elly, Citan and Bart.
        drawing=BattleAssetImporter.technique_drawing
        # The drawing number is the technique's record index 22+n (tests/validate_technique_drawings.py runs 8008add0).
        self.assertEqual(drawing(22,0,6),dict(effect=6,prepare=17))     # Fei, Raijin (record 22)
        self.assertEqual(drawing(23,0,6),dict(effect=7,prepare=17))     # Fei, ability 1 (record 23)
        self.assertEqual(drawing(16,0,6),dict(effect=0,prepare=28))     # Fei's first deathblow resource
        self.assertEqual(drawing(22,22,26),dict(effect=28,prepare=17))  # Elly, first Ether
        self.assertEqual(drawing(22,47,55),dict(effect=53,prepare=28))  # Citan, first technique: below the threshold
        self.assertEqual(drawing(22,74,78),dict(effect=80,prepare=17))  # Bart, first technique
        with self.assertRaisesRegex(ValueError,'ability resource'):drawing(6,0,6)

    def test_render_mode_14_is_an_ordinary_sprite_task(self):
        # 80023468 / 80024730 / 80025224: sprite layout, no mode setup and mode 0's draw callback. Only the
        # scratch texture strip of 8001dc74 differs, which a decoded frame image does not need.
        def link(flags):
            compiler=BattleEffectCompiler(None)
            compiler.sources['bank']=struct.pack('<2H',flags,2)+bytes.fromhex('30 8e')
            compiler.sprites['bank']=CharacterAssetImporter.__new__(CharacterAssetImporter)
            root=compiler.controller('drawing','bank',0,None,dict(color=[128,128,128],scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='4')))
            return root['flow'],root['enter_commands'],compiler.actors
        self.assertEqual(link(0x4600),link(0x0000))
        self.assertTrue(link(0x4600)[2][0]['sprite'])
        with self.assertRaisesRegex(ValueError,'render mode 6'):link(0x0600)


if __name__=='__main__':unittest.main()


def model_roster(*entries):
    """An enemy model roster: count, first texture column, then (control, model, Gear byte, byte 11) entries."""
    return bytes([len(entries),0,0,0])+struct.pack('<I',0)+b''.join(struct.pack('<2I4B',control,model,gear,0,0,last) for control,model,gear,last in entries)+bytes(0x400)


class SharedGearModelTests(unittest.TestCase):
    """Retail 801e6314: a Gear entry whose model word is below 8 stands in the model of the entry it names."""
    def test_shared_entries_resolve_to_the_entry_their_model_word_names(self):
        # Enemy set 14: four knights with their own models, then their R variants.
        roster=model_roster((0x68,0x100,1,0),(0x80,0x140,1,0),(0x90,0x180,1,0),(0xa0,0x1c0,1,0),(0,0,1,0),(1,1,1,1),(2,2,1,2),(3,3,1,3))
        self.assertEqual(BattleAssetImporter.gear_roster_models(roster),{0:0,1:1,2:2,3:3,4:0,5:1,6:2,7:3})

    def test_on_foot_entries_own_no_gear_model(self):
        # Enemy set 11: three Gears, one on-foot enemy, two shared Rankar entries.
        roster=model_roster((0x50,0x100,1,0),(0x60,0x140,1,0),(0x70,0x180,1,0),(0x80,0x1c0,0,0),(0,0,1,0),(0,0,1,0))
        self.assertEqual(BattleAssetImporter.gear_roster_models(roster),{0:0,1:1,2:2,4:0,5:0})

    def test_roster_shapes_the_loader_would_not_load_are_refused(self):
        with self.assertRaisesRegex(ValueError,'does not name a loaded model'):BattleAssetImporter.gear_roster_models(model_roster((0x20,0x100,1,0),(1,1,1,1)))
        with self.assertRaisesRegex(ValueError,'does not name a loaded model'):BattleAssetImporter.gear_roster_models(model_roster((0x38,0x100,1,0),(0x40,0x140,0,0),(1,1,1,1)))
        with self.assertRaisesRegex(ValueError,'never loaded'):BattleAssetImporter.gear_roster_models(model_roster((0x38,0x100,1,0),(0,0,1,0),(0x40,0x140,1,0)))
        with self.assertRaisesRegex(ValueError,'Invalid Gear resource offsets'):BattleAssetImporter.gear_roster_models(model_roster((0x8,0x100,1,0)))
        with self.assertRaisesRegex(ValueError,'Invalid battle model roster'):BattleAssetImporter.gear_roster_models(bytes(8))

    def test_mounted_enemy_of_a_shared_type_uses_the_named_rig(self):
        roster=model_roster((0x38,0x100,1,0),(0x40,0x140,1,0),(0x50,0x180,1,0),(1,1,1,1))
        subject=importer(roster=BattleRoster((0,),True));subject.disc.dirs=[0]*14;subject.disc.file=lambda index:roster
        self.assertEqual([subject.enemy_gear_model(index) for index in range(4)],[0,1,2,1])
        with self.assertRaisesRegex(ValueError,'exceeds its original model roster'):subject.enemy_gear_model(4)


class PartyCharacterTests(unittest.TestCase):
    def test_result_unlock_tables_cover_every_character(self):
        from asset_pipeline.battle_rules import BattleRulesCompiler
        resource=bytes(range(256))*16
        tables=BattleRulesCompiler.result_tables(resource,(0,5,6))
        self.assertEqual(sorted(tables['unlock_profiles']),['0','5','6'])
        base=5*0x110
        self.assertEqual(tables['unlock_profiles']['5']['levels'],list(resource[base+0x100:base+0x10d]))
        self.assertEqual(tables['unlock_profiles']['5']['primary'][1][0],struct.unpack_from('<H',resource,base+14)[0])
        for character in (11,-1,True):
            with self.assertRaisesRegex(ValueError,'original roster'):BattleRulesCompiler.result_tables(resource,(character,))

    def test_result_unlock_routines_follow_the_retail_dispatcher(self):
        from asset_pipeline.battle_rules import BattleRulesCompiler
        routines={character:BattleRulesCompiler.result_unlock_routines(character) for character in range(11)}
        self.assertEqual([c for c,r in routines.items() if not r['primary']],[7,8])
        self.assertEqual([c for c,r in routines.items() if not r['secondary']],[10])
        self.assertEqual([c for c,r in routines.items() if r['derived_physical']],[0,1,2,3,4,5,6,9])
        self.assertEqual([c for c,r in routines.items() if r['derived_ether']],[0,1,2,3,4,5,6,7])
        self.assertEqual([c for c,r in routines.items() if r['gear_deathblow_levels']],[8])
        self.assertEqual([(c,r['scaled_gear']) for c,r in routines.items() if r['scaled_gear']>=0],[(7,7)])
        tables=BattleRulesCompiler.result_tables(bytes(range(256))*16,tuple(range(11)))
        self.assertEqual(sorted(tables['unlock_profiles'],key=int),[str(c) for c in range(11)])


class OnFootEventLinkTests(unittest.TestCase):
    @staticmethod
    def program(*commands):
        return dict(catalog=[dict(id='e',nodes={'a':dict(transitions=[dict(automatic=True,commands=[dict(type='battle.character_animation',args=dict(character=c,animation=a),**{'await':False}) for c,a in commands])])})],source={})

    def test_op3a_resolves_the_participant_like_801e5a98(self):
        program=self.program((0,1),(5,6),(0x10,2),(0x12,4))
        BattleAssetImporter.link_on_foot_event(program,(0,))
        commands=program['catalog'][0]['nodes']['a']['transitions'][0]['commands']
        # A lone party member holds slot 0, and 801e5a98 falls back to slot 0 for an absent character.
        self.assertEqual([(c['type'],c['args']) for c in commands],[('actor.animation',dict(actor='0',animation=1)),('actor.animation',dict(actor='0',animation=6)),('actor.animation',dict(actor='3',animation=2)),('actor.animation',dict(actor='5',animation=4))])
        self.assertEqual(program['source']['event_drawings'],{'0':[1,6],'3':[2],'5':[4]})

    def test_op3a_rejects_live_party_order_attack_banks_and_absent_slots(self):
        for commands,party,message in ((((0,1),),(0,2),'live party order'),(((0,1),),None,'live party order'),(((0,-1),),(0,),'attack-bank'),(((0x1e,1),),(0,),'participant')):
            with self.assertRaisesRegex(ValueError,message):BattleAssetImporter.link_on_foot_event(self.program(*commands),party)

class EventSpriteTravelLinkTests(unittest.TestCase):
    def program(self):
        import struct
        from asset_pipeline.battle_events import BattleEventCompiler
        # 131:4 event 16 actor 3 routine 2 in miniature: a literal-variable jump (OP3F) and a walk (OP3E).
        code=bytes.fromhex('06 00 02 51 ff 40 3f 00 80 34 83 00 02 20 83 3e 10 80 ac 83 00 02 20 83 00')
        source=bytearray(0x54);struct.pack_into('<I',source,0x40,1);source=bytes(source)+b'\x00'+code
        source=bytearray(source);struct.pack_into('<H',source,0x44+2*2,1)
        flow=BattleEventCompiler(bytes(source),131,4,0,2,party=(0,)).compile()
        return dict(catalog=[flow],source={})

    def test_travels_start_their_drawing_and_wait_for_its_release(self):
        program=self.program()
        travels=BattleAssetImporter.event_sprite_travels(program)
        self.assertEqual([(c['args']['actor'],c['args']['animation'],c['args']['turn']) for c,_,_,_ in travels],[('0',3,False),('3',2,True)])
        BattleAssetImporter.link_event_sprite_travels(program,[['battle_effects','jump','requested'],['battle_effects','walk','requested']])
        nodes=program['catalog'][0]['nodes']
        self.assertFalse(BattleEventCompilerRequests(program))
        jump=nodes['pc.0007']['transitions'][0]
        self.assertEqual(jump['commands'],[])
        self.assertEqual(jump['effects'][-4:],[dict(op='set',path=['battle','movement_goal','x'],value=820/64),dict(op='set',path=['battle','movement_goal','y'],value=175/64),dict(op='set',path=['battle','movement_goal','z'],value=800/64),dict(op='add',path=['battle_effects','jump','requested'],value=1)])
        self.assertEqual(nodes['pc.0007.waiting']['transitions'][0]['when'],dict(path=['battle_effects','jump','completed'],op='gte',value_path=['battle_effects','jump','requested']))
        self.assertTrue(nodes['pc.0007.waiting']['transitions'][0]['automatic'])
        walk=nodes['pc.0010.waiting']['transitions'][0]['when']
        # The walk releases the routine at its first cycle callback (800c1e5c) or when the drawing ends first.
        self.assertEqual(walk['any'][1],{'all':[dict(path=['battle_effects','walk','running'],value_path=['battle_effects','walk','requested']),dict(path=['battle_effects','walk','cycles'],op='gt',value=0)]})
        with self.assertRaisesRegex(ValueError,'needs its drawing'):BattleAssetImporter.link_event_sprite_travels(self.program(),[])

    def test_an_unresolved_participant_is_refused(self):
        program=self.program()
        program['catalog'][0]['nodes']['pc.0007']['transitions'][0]['commands'][0]['args'].pop('actor')
        with self.assertRaisesRegex(ValueError,'live party order'):BattleAssetImporter.event_sprite_travels(program)


def BattleEventCompilerRequests(program):
    from asset_pipeline.battle_events import BattleEventCompiler
    return BattleEventCompiler.link_requests(program)


class MountedPartyChoiceTests(unittest.TestCase):
    def test_orderings_keep_locked_members_in_their_slots(self):
        from asset_pipeline.battle_parties import MountedPartyChoice
        choice=MountedPartyChoice((0,2,3,5),locked={0:0})
        self.assertEqual(choice.orderings(),((0,2,3),(0,2,5),(0,3,2),(0,3,5),(0,5,2),(0,5,3)))
        self.assertEqual(MountedPartyChoice((0,2),sizes=(2,)).orderings(),((0,2),(2,0)))
        self.assertEqual(len(MountedPartyChoice((0,1,2,3,4,5)).orderings()),120)
        rosters=MountedPartyChoice((0,3,4),locked={1:3},gears={4:5}).rosters()
        self.assertEqual([roster.members for roster in rosters],[(0,3,4),(4,3,0)])
        self.assertTrue(all(roster.mounted for roster in rosters))
        self.assertEqual([roster.gears for roster in rosters],[{4:5},{4:5}])

    def test_invalid_choices_are_refused(self):
        from asset_pipeline.battle_parties import MountedPartyChoice
        for arguments,options in (((),{}),((0,0),{}),((0,11),{}),((0,2),dict(sizes=(3,))),((0,2,3),dict(locked={0:4})),((0,2,3),dict(locked={2:0},sizes=(2,3))),((0,2),dict(gears={3:4}))):
            with self.assertRaises(ValueError):MountedPartyChoice(arguments,**options)

    def test_party_keys_name_the_slot_order(self):
        from asset_pipeline.battle_parties import party_key
        self.assertEqual(party_key((2,0)),'.party.2-0')
        self.assertEqual(party_key((0,3,4)),'.party.0-3-4')

    def test_a_choice_is_not_a_single_linked_roster(self):
        from asset_pipeline.battle_parties import MountedPartyChoice
        subject=importer(roster=MountedPartyChoice((0,2),sizes=(2,)))
        with self.assertRaisesRegex(ValueError,'linked once per ordering'):subject.declared_roster()
        with self.assertRaisesRegex(ValueError,'one formation at a time'):subject.install_party_choice('/nonexistent',encounters=(0,))


class SlotLinkingTests(unittest.TestCase):
    def test_slot_pilots_list_every_body_each_slot_can_hold(self):
        from asset_pipeline.battle_parties import MountedPartyChoice
        choice=MountedPartyChoice((0,2,5),locked={0:0},gears={0:0,2:3,5:6})
        self.assertEqual(choice.slot_pilots(None),{0:((0,0),),1:((2,3),(5,6)),2:((2,3),(5,6))})
        self.assertEqual(MountedPartyChoice((0,5),sizes=(2,),gears={0:0,5:6}).slot_pilots(None),{0:((0,0),(5,6)),1:((0,0),(5,6))})
        self.assertTrue(choice.mounted);self.assertEqual(choice.both_forms,());self.assertIsNone(choice.scene)
        with self.assertRaisesRegex(ValueError,'party sizes'):MountedPartyChoice((0,2),sizes=(1,2),gears={0:0,2:3}).slot_pilots(None)
        with self.assertRaisesRegex(ValueError,'one Gear'):MountedPartyChoice((0,2),sizes=(1,),gears={0:3,2:3}).slot_pilots(None)

    def test_a_link_reads_only_the_party_slots_it_names(self):
        from copy import deepcopy
        from asset_pipeline.battle_cinematic import SlotBodies
        bodies=SlotBodies({'0':dict(rig='a',position=1),'1':dict(rig='b',position=2),'3':dict(rig='e',position=3)},blocked={'1'})
        self.assertEqual(bodies['0']['rig'],'a');self.assertIn('1',bodies)
        self.assertEqual({key:value['position'] for key,value in bodies.items()},{'0':1,'1':2,'3':3})
        for read in (lambda:bodies['1'],lambda:bodies.get('1'),lambda:deepcopy(bodies).get('1',{})):
            with self.assertRaisesRegex(ValueError,'does not name'):read()

    def test_requests_resolve_unfixed_player_filled_slots_by_the_live_gear(self):
        from asset_pipeline.battle_cinematic import BattleCinematicCompiler
        compiler=BattleCinematicCompiler.__new__(BattleCinematicCompiler)
        compiler.gear_choices={'0':{0:dict(rig='weltall'),6:dict(rig='gear6')}}
        compiler.context=dict(actors={'0':dict(rig='weltall'),'3':dict(rig='enemy')})
        compiler.rigs={name:type('Rig',(),dict(basic_attack_bank=None))() for name in ('weltall','gear6','enemy')}
        compiler.variants={};compiler.pending=[];compiler._gears={};compiler.program=dict(world={})
        flow=dict(id='battle.drawing.attack.3.0.32.0',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor='3',origin='3',target='0',action=33,damage_type=0))],to='finished')]),finished=dict(transitions=[dict(action='event.complete',end='complete')])))
        compiler.request(flow,'start',flow['nodes']['start']['transitions'][0],0,flow['nodes']['start']['transitions'][0]['commands'][0]['args'],True)
        dispatch=flow['nodes']['start.invoke.0']['transitions']
        self.assertEqual([edge['when'] for edge in dispatch],[{'all':[dict(path=['battle_slots','0','gear_id'],value=gear)]} for gear in (0,6)])
        self.assertEqual(sorted(compiler.variants),['gear.3.from.3.to.0.action.33.damage.0.gear.0.0','gear.3.from.3.to.0.action.33.damage.0.gear.0.6'])
        # Under a link that fixes slot 0 (a drawing of one Gear, or a variant naming it) no dispatch is made.
        compiler._gears={'0':6};flow['nodes']['again']=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor='0',origin='0',target='3',action=32,damage_type=0))],to='finished')])
        compiler.request(flow,'again',flow['nodes']['again']['transitions'][0],0,flow['nodes']['again']['transitions'][0]['commands'][0]['args'])
        self.assertEqual(flow['nodes']['again.invoke.0']['transitions'][0]['effects'][0]['value'],'gear.0.from.0.to.3.action.32.damage.0.gear.0.6')
        with self.assertRaisesRegex(ValueError,'exactly the player-filled slots'):compiler.variant('3','3','0',33,0)
        with self.assertRaisesRegex(ValueError,'does not name'):compiler.body('0',{})
