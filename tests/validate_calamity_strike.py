"""Why Fei's Weltall strikes Calamity (battle 70:15) for 0: retail 8009cbc4 on both party states.

The Gear driver (8009c198 -> 8009cbc4, offence 80096fbc: engine output 0x3c times power scale 0x3f;
damage 4*offence-3*armour, clamped at 0) runs offline on the owned overlay with the Calamity
combatants as the battle installer prepares them. With the new-game Weltall (engine 3, output 4,
scale 10 -> offence 40 against Calamity's armour 60) every landed basic strike is 0; with the
Weltall of an earned route save (cave workshop engine) the same strike lands. The encounter
fixture therefore has to start from the route-earned roster (--world=), not from the new-game
record. Usage: validate_calamity_strike.py DISC EARNED_SAVE.json
       validate_calamity_strike.py DISC --field=245 --battle=10 --party=0,5   (new-game Weltall only)
"""
import hashlib
import json
from pathlib import Path
import struct
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.battle_assets import BattleAssetImporter
from tests.validate_physical_damage import battle_world,retail_physical


def main():
    options=dict(argument[2:].split('=',1) for argument in sys.argv[1:] if argument.startswith('--'))
    positional=[argument for argument in sys.argv[1:] if not argument.startswith('--')]
    disc_path,save_path=Path(positional[0]),Path(positional[1]) if len(positional)>1 else None
    field,battle=int(options.get('field',70)),int(options.get('battle',15));party=tuple(map(int,options.get('party','0,3').split(',')))
    with XenogearsDisc(disc_path) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1));fei_gear=unpack(banks[16])
        calamity=BattleAssetImporter(disc,field,battle).battle_state(list(party),mounted_party=party)['battle_slots']
    earned=next(character for character in json.loads(save_path.read_text())['characters'] if character['Id']==0)['Gear'] if save_path else None
    record=fei_gear[0:40]
    results={}
    for label,gear in (('new_game',{}),)+((('earned',dict(gear_engine_id=earned['EngineId'],gear_engine_output=earned['EngineOutput'],gear_power_scale=earned['PowerScale'])),) if earned else ()):
        amounts=[]
        for seed in range(24):
            state=battle_world();state['random_seed']=seed
            for slot in (0,1,3):
                if str(slot) in calamity:state['battle_slots'][str(slot)].update(calamity[str(slot)]);state['battle_slots'][str(slot)]['entity_flags']&=0x7f
            state['battle_slots']['0'].update(gear,hit=99);state['battle_slots']['3']['evade']=0
            damage=retail_physical(overlay,record,state,0,3)['battle']['damage']['3']
            if damage['type']==0:amounts.append(damage['amount'])
        fei=dict(calamity['0'],**gear)
        results[label]=dict(output=fei['gear_engine_output'],scale=fei['gear_power_scale'],armour=calamity['3']['gear_armour'],hits=len(amounts),max=max(amounts),min=min(amounts))
    new=results['new_game']
    assert new['hits'] and new['max']==0,new
    if not earned:
        print(f"XENO_GEAR_STRIKE_PASS source=8009cbc4 battle={field}:{battle} party={options.get('party','0,3')} armour={new['armour']} new_game_offence={new['output']}*{new['scale']} new_game_damage={new['min']}..{new['max']}");return
    won=results['earned']
    assert won['hits'] and won['min']>0,won
    print(f"XENO_CALAMITY_STRIKE_PASS source=8009cbc4 armour={new['armour']} new_game_offence={new['output']}*{new['scale']} new_game_damage={new['min']}..{new['max']} earned_engine={earned['EngineId']} earned_offence={won['output']}*{won['scale']} earned_damage={won['min']}..{won['max']}")


if __name__=='__main__':main()
