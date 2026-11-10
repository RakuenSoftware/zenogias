"""Field contact shadows follow the sprite body initializers of actor records (800764bc)."""
import unittest
from asset_pipeline.field_events import bind_contact_shadows


class ContactShadowTests(unittest.TestCase):
    def test_sprite_initializers_show_and_gear_models_hide_the_shadow(self):
        edge = lambda *commands: dict(automatic=True, commands=[dict(type=kind, args=dict(actor=actor), **{'await': False}) for kind, actor in commands], to='next')
        catalog = [dict(id='field.1.actor.0.script.0', nodes={'a': dict(transitions=[
            edge(('actor.sprite', '0'), ('actor.visible', '0')),
            edge(('actor.character', '2')),
            edge(('actor.rig', '0')),
            edge(('actor.sprite', '5')),
            dict(automatic=True, to='next')])})]
        bind_contact_shadows(catalog, {0, 2})
        transitions = catalog[0]['nodes']['a']['transitions']
        kinds = [[(command['type'], command['args']) for command in transition.get('commands', [])] for transition in transitions]
        self.assertEqual(kinds[0], [('actor.sprite', dict(actor='0')), ('actor.shadow', dict(actor='0', visible=True)), ('actor.visible', dict(actor='0'))])
        self.assertEqual(kinds[1], [('actor.character', dict(actor='2')), ('actor.shadow', dict(actor='2', visible=True))])
        self.assertEqual(kinds[2], [('actor.rig', dict(actor='0')), ('actor.shadow', dict(actor='0', visible=False))])
        # Actor 5 is a model record (no 0x40): 800764bc never draws its shadow.
        self.assertEqual(kinds[3], [('actor.sprite', dict(actor='5'))])
        self.assertEqual(kinds[4], [])
        self.assertFalse(transitions[1]['commands'][1]['await'])

    def test_gear_graphics_fields_keep_their_bodies_without_the_full_size_shadow(self):
        # 800768ec: a quarter-size quad for an on-foot body once fe 1e has set 800b2268.
        catalog = [dict(id='field.496.actor.0.script.0', nodes={'a': dict(transitions=[dict(automatic=True, commands=[
            dict(type='party.graphics', args=dict(gears=True, shadow_scale=4), **{'await': False}),
            dict(type='actor.sprite', args=dict(actor='0'), **{'await': False})], to='a')])})]
        bind_contact_shadows(catalog, {0})
        self.assertEqual([command['type'] for command in catalog[0]['nodes']['a']['transitions'][0]['commands']], ['party.graphics', 'actor.sprite'])


if __name__ == '__main__':
    unittest.main()
