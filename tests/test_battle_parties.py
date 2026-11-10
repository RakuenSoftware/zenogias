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
        for field in (22,23,24):self.assertEqual(story_roster(field,0),BattleRoster((0,1,2)))

    def test_lair_parties_follow_the_launching_field_and_formation(self):
        self.assertEqual(story_roster(84,1).members,(2,))
        self.assertEqual(story_roster(83,3).members,(2,3))
        self.assertEqual(story_roster(83,4).members,(0,2,3))
        self.assertEqual(story_roster(82,2).members,(0,))
        self.assertTrue(all(story_roster(field,battle).mounted for field,battle in ((84,1),(83,3),(83,4),(82,2),(79,0))))

    def test_tournament_is_the_frame_masked_party_and_the_castle_a_library(self):
        for field in CASTLE_FIELDS:
            self.assertEqual(story_roster(field,3),BattleRoster((0,)))
            self.assertEqual(story_roster(field,5),BattleRoster((0,2,3)))
        # The Ramsus and Miang parties are not established; nothing is declared for them.
        self.assertIsNone(story_roster(152,13));self.assertIsNone(story_roster(152,14));self.assertIsNone(story_roster(278,4))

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

    def test_on_foot_library_owns_no_gear_body_and_boarding_members_keep_their_slot(self):
        self.assertEqual(importer(roster=BattleRoster((0,2,3))).gear_slots(),())
        self.assertEqual(importer(roster=BattleRoster((0,),both_forms=(0,))).gear_slots(),((0,0,0),))
        with self.assertRaisesRegex(ValueError,'boards during the battle'):importer(roster=BattleRoster((0,2),both_forms=(2,))).gear_slots()
        with self.assertRaisesRegex(ValueError,'no assigned Gear'):importer(roster=BattleRoster((7,),True)).gear_slots()

    def test_install_refuses_what_the_formation_does_not_support(self):
        with self.assertRaisesRegex(ValueError,'guest Gears'):importer(flags=0xa0|ESCORT_FLAG,roster=BattleRoster((3,),True)).install('unused')
        with self.assertRaisesRegex(ValueError,'No story party'):importer().install('unused')
        with self.assertRaisesRegex(ValueError,'No story party'):importer().rig_importers()
        scripted=importer(flags=0xe0,roster=BattleRoster((0,)));scripted.halts_without_script=lambda:False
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
        self.assertEqual(drawing(30,0,6),dict(effect=14,prepare=17))    # Fei, Guided Shot
        self.assertEqual(drawing(16,0,6),dict(effect=0,prepare=28))     # Fei's first deathblow resource
        self.assertEqual(drawing(20,22,26),dict(effect=26,prepare=17))  # Elly, first Ether
        self.assertEqual(drawing(24,47,55),dict(effect=55,prepare=17))  # Citan, Renki
        self.assertEqual(drawing(20,74,78),dict(effect=78,prepare=17))  # Bart, first Ether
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
