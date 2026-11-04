"""Exercise native Result sequencing independently of combat playback.

The full installed encounter check supplies actual combat victory. These bounded
outcome fixtures check input edges, silent results, ordered member pages and the
one-time return boundary without loading audiovisual assets.
"""
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root = Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv) > 1 else root / 'disc1.bin') as disc:
        rules = BattleRulesCompiler.from_disc(disc, 15, 3, character_library=(0, 2))
        campaign = disc.initial_campaign_state()['character_stats']
    world = copy.deepcopy(rules['initial_world'])
    world['random_seed'] = 12345
    world['battle']['phase'] = 'victory'
    world['battle']['results']['lifecycle']['enabled'] = True
    for slot, character in enumerate((2, 0)):
        actor = world['battle_slots'][str(slot)]
        actor.update(campaign[str(character)])
        actor.update(filled=True, character=character, mounted=False, status7c=0)
        # Valid near-level campaign and trained attacks exercise both growth and
        # newly learned ability pages after the UI snapshot is taken.
        for track in ('physical', 'ether'):
            actor[track + '_exp'] += actor[track + '_exp_remaining'] - 1
            actor[track + '_exp_remaining'] = 1
        for index in range(7):
            actor['proficiency_' + str(index)] = 255
        actor['abilities_0'] = actor['abilities_1'] = 0
        world['actors'][str(character)] = actor
        world['character_stats'][str(character)] = {'$ref': ['actors', str(character)]}
        world['battle_slots'][str(slot)] = {'$ref': ['actors', str(character)]}
        world['battle']['entry_conditions'][str(slot)] = {
            key: actor[key] for key in ('commands_enabled', 'status7c', 'status7e', 'status32', 'status34', 'status36', 'status38', 'status80', 'status82', 'status84', 'status86', 'status88', 'status8a', 'status8c', 'status8e')}
    world['battle_slots']['2']['filled'] = False
    for slot in range(3, 11):
        world['battle_slots'][str(slot)].update(filled=slot == 3, hp=0, status7c=0x8000, exp_reward=12, gold_reward=23)
    fixture = dict(world=world, catalog=[flow for flow in rules['catalog'] if flow['id'].startswith('battle.result')], actions={'input.buttons': rules['actions']['input.buttons'], 'test.begin': {}, 'test.tick': dict(effects=[dict(op='copy', path=['presentation', 'actor_tick'], scope='facts', value_path=['tick'])])}, configuration=rules['configuration'])
    with tempfile.TemporaryDirectory(prefix='xeno-result-lifecycle-') as temporary:
        path = Path(temporary) / 'fixture.json'
        path.write_text(json.dumps(fixture))
        result = subprocess.run([os.environ.get('GODOT_BIN', 'godot-dotnet'), '--headless', '--audio-driver', 'Dummy', '--path', str(root), 'res://tests/validate_result_lifecycle.tscn', '--', '--fixture=' + str(path)], timeout=90)
        assert result.returncode == 0, result.returncode


if __name__ == '__main__':
    main()
