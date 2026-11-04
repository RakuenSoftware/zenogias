"""Compare native Escape with the owned US roll and persistence routines.

Original instructions run only in a bounded offline oracle. Production installs
native WoL predicates, mutations and a field-return command.
"""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack


def main():
    root = Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv) > 1 else root / 'disc1.bin') as disc:
        overlay = unpack(disc.file(disc.dirs[1] + 14))
        rules = BattleRulesCompiler.from_disc(disc, 15, 3, character_library=(0, 2))
        volume = disc.read(16, 2048); directory = disc.read(struct.unpack_from('<I', volume, 158)[0], struct.unpack_from('<I', volume, 166)[0]); cursor = 0; executable = None
        while cursor < len(directory) and directory[cursor]:
            record = directory[cursor:cursor+directory[cursor]]; cursor += record[0]
            if record[33:33+record[32]].startswith(b'SLUS_006.64'):
                executable = disc.read(struct.unpack_from('<I', record, 2)[0], struct.unpack_from('<I', record, 10)[0])
        assert executable is not None and hashlib.sha256(executable).hexdigest() == 'dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    assert hashlib.sha256(overlay).hexdigest() == '1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    templates = rules['initial_world']
    catalog = [flow for flow in rules['catalog'] if flow['id'] in ('battle.escape', 'battle.results.finalize')]
    actions = {key: value for key, value in rules['actions'].items() if key.startswith('battle.escape.')}
    # The compiler declares empty entry snapshots; obtain their exact field
    # set from the finalizer's source-selected restoration effects.
    finalizer = next(flow for flow in catalog if flow['id'] == 'battle.results.finalize')
    conditions = tuple(effect['path'][-1] for effect in finalizer['nodes']['slot.0.conditions']['transitions'][0]['effects'])
    world = dict(random_seed=0, gold=321, inventory={'1': 3}, battle_slots={}, actors={}, character_stats={}, battle=dict(phase='player', active_slot=0, formation_committed=False, time_enabled=False, action_queue=dict(sequence_requested=0, sequence_completed=0), cycle=dict(turn_requested=1, turn_completed=0, result=''), controls=dict(ready=True), escape=copy.deepcopy(templates['battle']['escape']), results=copy.deepcopy(BattleRulesCompiler.result_finalize()['initial_world']['battle']['results']), entry_conditions={}))
    world['battle']['results']['result_code'] = 1
    for slot, character in enumerate((0, 2)):
        actor = copy.deepcopy(templates['actors'][str(character)])
        actor.update(filled=True, character=character, mounted=False, hp=500 if slot == 0 else 0, max_hp=100, ep=600, max_ep=30, status7c=0 if slot == 0 else 0xc000, commands_enabled=0)
        world['actors'][str(character)] = actor
        world['battle_slots'][str(slot)] = {'$ref': ['actors', str(character)]}
        world['character_stats'][str(character)] = {'$ref': ['actors', str(character)]}
        world['battle']['entry_conditions'][str(slot)] = {name: 0 for name in conditions}
    world['battle_slots']['2'] = copy.deepcopy(templates['battle_slots']['11'])
    cases = []; retail_outcomes = {}
    seeds = list(range(128)); targets = {0, 49, 50, 99, 100, 32767}
    for seed in range(1000000):
        draw = (((seed * 1103515245 + 12345) & 0xffffffff) >> 16) & 32767
        if draw in targets:
            seeds.append(seed); targets.remove(draw)
            if not targets: break
    assert not targets
    for index, seed in enumerate(seeds):
        cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000); cpu.mem_write(0x6faf0, overlay)
        cpu.mem_write(0xc34b0, struct.pack('<I', 0x80110000))
        load, size = struct.unpack_from('<2I', executable, 24); cpu.mem_write(load & 0x1fffffff, executable[2048:2048+size]); cpu.mem_write(0x6faf0, overlay); cpu.mem_write(0x5a1fc, struct.pack('<I', seed))
        calls = [0, 0]
        def boundary(machine, address, size, context):
            if address == 0x8003fa38:
                calls[0] += 1
            else:
                calls[1] += 1; machine.reg_write(UC_MIPS_REG_PC, machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x8003fa38, 0x8009be0c): cpu.hook_add(UC_HOOK_CODE, boundary, begin=address, end=address)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000); cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000); cpu.emu_start(0x8009a9d0, 0x801ff000, count=1000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
        success = bool(cpu.reg_read(UC_MIPS_REG_V0)); assert calls == [1, int(success)]
        next_seed = struct.unpack('<I', cpu.mem_read(0x5a1fc, 4))[0]; draw = (next_seed >> 16) & 32767
        retail_outcomes[seed] = (success, next_seed)
        state = copy.deepcopy(world); state['random_seed'] = seed
        expected = [dict(path=['random_seed'], value=next_seed), dict(path=['gold'], value=321), dict(path=['inventory'], value={'1': 3})]
        for key, value in dict(requested=1, completed=1, roll=draw % 100, succeeded=success, stage='returning' if success else 'failed').items(): expected.append(dict(path=['battle', 'escape', key], value=value))
        expected += [dict(path=['battle', 'phase'], value='escaped' if success else 'player'), dict(path=['battle', 'cycle', 'turn_completed'], value=0 if success else 1), dict(path=['battle', 'results', 'finalized'], value=success), dict(path=['battle', 'results', 'result_code'], value=0x40 if success else 1)]
        for slot, character in enumerate((0, 2)):
            expected += [dict(path=['actors', str(character), 'hp'], value=(100 if slot == 0 else 1) if success else (500 if slot == 0 else 0)), dict(path=['actors', str(character), 'ep'], value=30 if success else 600)]
        cases.append(dict(name=f'retail_escape_roll_{index}', catalog_id='escape', actions=actions, world=state, action='battle.escape.0', expected=expected, expected_command_counts={'battle.script_return': int(success)}, expected_command_args={'battle.script_return': dict(result=0x40)}))
    # Run the actual success-time persistence function, not the Result function,
    # to verify their on-foot resource and battle-only-condition semantics.
    for index in range(24):
        cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000); cpu.mem_write(0x6faf0, overlay); cpu.mem_write(0xd2d24, bytes([0, 2, 0x7f]))
        state = copy.deepcopy(world); state['random_seed'] = 0 # First draw is zero: a genuine successful attempt.
        expected = []
        for slot, character in enumerate((0, 2)):
            actor = state['actors'][str(character)]; maximum = 50 + character * 75; maximum_ep = 10 + character * 15
            actor.update(hp=(1, maximum-1, maximum, 60000)[(index+slot)%4], max_hp=maximum, ep=(0, maximum_ep-1, maximum_ep, 65535)[(index//4+slot)%4], max_ep=maximum_ep, status7c=0 if slot == 0 else (0, 0x4000, 0x8000, 0xc000)[index%4])
            persistent = bytearray(0xa4); live = bytearray(0x170)
            for key, (offset, encoding) in XenogearsDisc.CHARACTER_STATS.items():
                if key in actor: struct.pack_into('<'+encoding, live, offset, actor[key])
            for key in conditions:
                value = (index*17 + slot*3) & 65535
                state['battle']['entry_conditions'][str(slot)][key] = value
                if key in XenogearsDisc.CHARACTER_STATS:
                    offset, encoding = XenogearsDisc.CHARACTER_STATS[key]; struct.pack_into('<'+encoding, persistent, offset, value)
            struct.pack_into('<H', persistent, 0x4e, maximum); struct.pack_into('<H', persistent, 0x52, maximum_ep)
            live[0x56] = character; live[0xa0] = 255
            cpu.mem_write(0x6d8a0 + character*0xa4, bytes(persistent)); cpu.mem_write(0xccce8 + slot*0x170, bytes(live))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000); cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000); cpu.emu_start(0x8009be0c, 0x801ff000, count=5000); assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
        for slot, character in enumerate((0, 2)):
            raw = bytes(cpu.mem_read(0x6d8a0 + character*0xa4, 0xa4))
            for key in ('hp', 'ep', 'kill_tracker', *(f'proficiency_{i}' for i in range(7)), *conditions):
                offset, encoding = XenogearsDisc.CHARACTER_STATS[key]; expected.append(dict(path=['actors', str(character), key], value=struct.unpack_from('<'+encoding, raw, offset)[0]))
        cases.append(dict(name=f'retail_escape_resources_{index}', catalog_id='escape', actions=actions, world=state, action='battle.escape.0', expected=expected))
    for active, character in ((0, 0), (0, 2), (1, 0), (1, 2)):
        for seed in (0, 5):
            state = copy.deepcopy(world); state['random_seed'] = seed; state['battle']['active_slot'] = active
            for actor in state['actors'].values(): actor.update(hp=50, status7c=0)
            for slot, member in enumerate((character, 2-character) if active == 0 else (2-character, character)):
                state['battle_slots'][str(slot)] = {'$ref': ['actors', str(member)]}
            success, next_seed = retail_outcomes[seed]
            cases.append(dict(name=f'escape_live_member_{active}_{character}_{seed}', catalog_id='escape', actions=actions, world=state, action=f'battle.escape.{active}', expected=[dict(path=['battle','escape','succeeded'],value=success),dict(path=['battle','escape','actor'],value=active),dict(path=['random_seed'],value=next_seed)], expected_command_counts={'battle.script_return':int(success)}))
    for name, patches in (
        ('disabled', {('actors','0','commands_enabled'): 0x80}), ('inactive', {('battle','active_slot'): 1}),
        ('dead', {('actors','0','status7c'): 0x8000}), ('zero_hp', {('actors','0','hp'): 0}),
        ('mounted', {('actors','0','mounted'): True}), ('committed', {('battle','formation_committed'): True}),
        ('playback', {('battle','action_queue','sequence_requested'): 1}), ('spent_turn', {('battle','cycle','turn_completed'): 1}),
        ('busy', {('battle','escape','requested'): 1}), ('outside_turn', {('battle','phase'): 'waiting'}),
    ):
        state = copy.deepcopy(world)
        for path, value in patches.items():
            target = state
            for part in path[:-1]: target = target[part]
            target[path[-1]] = value
        cases.append(dict(name='escape_rejected_'+name, catalog_id='escape', actions=actions, world=state, action='battle.escape.0', rejected=True))
    with tempfile.TemporaryDirectory(prefix='xeno-escape-') as temporary:
        path = Path(temporary)/'cases.json'; path.write_text(json.dumps(dict(catalogs=dict(escape=catalog), cases=cases)))
        result = subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'), '--headless', '--audio-driver', 'Dummy', '--path', str(root), 'res://tests/validate_field_values.tscn', '--', '--cases='+str(path)], capture_output=True, text=True, timeout=90)
        assert result.returncode == 0, result.stdout + result.stderr
        print(result.stdout.strip())
    print(f'XENO_ESCAPE_RULES_PASS cases={len(cases)} retail_rng=1 boundary_rolls=1 failure_spends_turn=1 success_resources=1 no_rewards=1 no_gui=1 guarded=1')


if __name__ == '__main__': main()
