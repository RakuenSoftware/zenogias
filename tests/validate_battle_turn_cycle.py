"""Exercise native normal turn phases with explicit playback acknowledgements.

The leaf playback boundary is deliberately supplied by fixture-only actions.
This proves timer ownership and turn handshakes, not playable encounter combat.
"""
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        program=BattleRulesCompiler.from_disc(disc,15,0,party=(0,))
    program['configuration']['transition_budget']=8192
    actions=copy.deepcopy(program['actions'])
    actions['test.finish_turn']=dict(effects=[dict(op='copy',path=['battle','cycle','turn_completed'],value_path=['battle','cycle','turn_requested'])])
    actions['test.finish_last_enemy']=dict(effects=actions['test.finish_turn']['effects']+[dict(op='set',path=['battle_slots','3','hp'],value=0)])
    state=copy.deepcopy(program['initial_world']);state.update(random_seed=0,presentation=dict(actor_tick=1))
    state['battle_slots']['0']['agility']=255;state['battle_slots']['3']['agility']=1
    checks=[dict(path=['battle','phase'],value='player'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_slot'],value=0),dict(path=['battle','cycle','turn_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','chain'],value=0)]
    cases=[dict(name='first_player_turn',world=copy.deepcopy(state),expected=checks)]
    ticks=[dict(action='battle.tick',facts=dict(actor_tick=tick,frame_extents={'0':0,'3':0},frame_scales={'0':8192,'3':8192})) for tick in range(2,52)]
    frozen=checks+[dict(path=['battle','time_request'],value=1),dict(path=['battle','time_completed'],value=1)]
    cases.append(dict(name='awaiting_playback_freezes_source_timers',world=copy.deepcopy(state),dispatches=ticks,expected=frozen))
    cases.append(dict(name='completion_reloads_and_resumes_source_timers',world=copy.deepcopy(state),dispatches=ticks+[dict(action='test.finish_turn')],expected=[dict(path=['battle','cycle','turn_completed'],value=1),dict(path=['battle','cycle','result'],value=''),dict(path=['battle','time_request'],value=2),dict(path=['battle','time_completed'],value=2),dict(path=['battle_slots','0','readiness_ready'],value=0)]))
    cases.append(dict(name='victory_after_playback_acknowledgement',world=copy.deepcopy(state),dispatches=ticks+[dict(action='test.finish_last_enemy')],expected=[dict(path=['battle','phase'],value='victory'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','result'],value='victory')]))
    enemy=copy.deepcopy(state);enemy['battle_slots']['0']['agility']=1;enemy['battle_slots']['3']['agility']=255
    cases.append(dict(name='enemy_turn_publishes_original_contexts',world=enemy,dispatches=ticks,expected=[dict(path=['battle','phase'],value='enemy'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_slot'],value=3),dict(path=['battle','cycle','turn_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle_ai','ready_slot'],value=3),dict(path=['battle_ai','ready_program'],value='turn')]))
    dead=copy.deepcopy(state);dead['battle_slots']['0']['hp']=0
    cases.append(dict(name='defeat_stops_source_timers',world=dead,dispatches=ticks,expected=[dict(path=['battle','phase'],value='defeat'),dict(path=['battle','cycle','result'],value='defeat'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_requested'],value=0)]))
    for case in cases:case.update(catalog_id='normal',action='battle.start',actions=actions,configuration=program['configuration'])
    with tempfile.TemporaryDirectory(prefix='xeno-turn-cycle-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=dict(normal=program['catalog']),cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_BATTLE_TURN_CYCLE_PASS cases=6 native_scheduler=1 source_timers=1 explicit_playback_boundary=1 player_ap=1 enemy_contexts=1 victory=1 defeat=1')


if __name__=='__main__':main()
