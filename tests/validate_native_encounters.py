"""Convert the original active mountain encounter table and exercise native WOL combat.

The eight formations come from the user's disc, without per-encounter scripts.
Generated packages stay private. This checks domain execution; it does not
qualify the game renderer, menus, rewards UI, or field-to-battle handoff.
"""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import struct
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', nargs='?', type=Path, default=Path('disc1.bin'))
    parser.add_argument('--export', type=Path)
    args = parser.parse_args()
    packages = []
    with XenogearsDisc(args.disc) as disc:
        for formation in range(16):
            importer = BattleAssetImporter(disc, 15, formation)
            if importer.encounter_weights[formation]:
                packages.append(importer.native_combat())
        # Original US isTargetValid supplies independent player-target admission.
        # This intentionally differs from the enemy AI target selector.
        from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
        from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_V0
        overlay=unpack(disc.file(disc.dirs[1]+14))
        route_config=BattleAssetImporter(disc,15,0).config
        targets=[]
        for origin in range(4):
            for destination in range(4):
                for status in (0,1,2,0x4000,0x8000,0x2000):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
                    cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,route_config)
                    cpu.mem_write(0xd3364,struct.pack('<I',0x80100000));cpu.mem_write(0xd2dcc+3,b'\x01')
                    cpu.mem_write(0xc3eb4,bytes([origin]));cpu.mem_write(0xc3eb4+3*0x1c,bytes([destination]));cpu.mem_write(0xccd64+3*0x170,struct.pack('<H',status))
                    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,3),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                    cpu.emu_start(0x80083ff4,0x801ff000,count=500)
                    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    targets.append(dict(origin=origin,destination=destination,status=status,accepted=bool(cpu.reg_read(UC_MIPS_REG_V0))))
        gear_targets=[]
        for row in range(8):
            for status in (0,1,2,0x4000,0x8000,0x2000):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xd2dcc+4,b'\x01');cpu.mem_write(0xd32a1+4*8,b'\x02');cpu.mem_write(0xc3eb4+4*0x1c,bytes([row]));cpu.mem_write(0xccce8+4*0x170+0x120,struct.pack('<H',status))
                for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,4),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x80083ff4,0x801ff000,count=500)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                gear_targets.append(dict(row=row,status=status,accepted=bool(cpu.reg_read(UC_MIPS_REG_V0))))
        wins=[]
        for party_status in (0,0x4000,0x8000):
            for enemy_status in (0,0x4000,0x8000):
                for hidden in (False,True):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                    for slot in (0,4):
                        cpu.mem_write(0xd2dcc+slot,b'\x01');cpu.mem_write(0xd32a1+slot*8,b'\x02');cpu.mem_write(0xc3eb8+slot*0x1c,b'\x01')
                        cpu.mem_write(0xc3448+slot*2,struct.pack('<H',1<<slot))
                    cpu.mem_write(0xccce8+0x7c,struct.pack('<H',party_status));cpu.mem_write(0xccce8+4*0x170+0x120,struct.pack('<H',enemy_status))
                    cpu.mem_write(0xc3eb7+4*0x1c,bytes([128 if hidden else 0]));cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,context:machine.emu_stop(),begin=0x800727bc,end=0x800727bc)
                    cpu.emu_start(0x8007252c,0x801ff000,count=5000)
                    assert cpu.reg_read(UC_MIPS_REG_PC)==0x800727bc,(party_status,enemy_status,hidden,hex(cpu.reg_read(UC_MIPS_REG_PC)))
                    wins.append(dict(party_status=party_status,enemy_status=enemy_status,hidden=hidden,result=cpu.mem_read(0xc48ea,1)[0]))
        gear=BattleAssetImporter(disc,2,2).native_combat((0,),mounted_party=(0,))
        campaign=disc.initial_campaign_state()
        fixture_data=dict(encounters=packages,targets=targets,gear_targets=gear_targets,gear_wins=wins,gear_encounters=[dict(encounter=gear,character=campaign['character_stats']['0'],gear=campaign['assigned_gears']['0'])])
        from copy import deepcopy
        mixed=BattleAssetImporter(disc,2,2).native_combat((0,2),mounted_party=(0,))
        normal=packages[0]
        for key in ('positions','routes','accessible'):mixed[key]=deepcopy(normal[key])
        foot=deepcopy(next(enemy for enemy in normal['enemies'] if enemy['slot']==3))
        mounted=deepcopy(next(enemy for enemy in gear['enemies'] if enemy['slot']==4))
        mixed['gear_positions'][7][1]=deepcopy(gear['gear_positions'][mounted['row']][1])
        mounted['row']=7;mounted['hidden']=False
        mixed['enemies']=[foot,mounted]
        mixed['decisions']=[deepcopy(flow) for source in (normal,gear) for flow in source['decisions'] if flow['source']['slot']==(3 if source is normal else 4)]
        mixed['enemy_attacks']=[next((source['enemy_attacks'][index] for source in (normal,gear) if index<len(source['enemy_attacks']) and source['enemy_attacks'][index] is not None),None) for index in range(max(len(normal['enemy_attacks']),len(gear['enemy_attacks'])))]
        mixed['party_attacks'].extend(deepcopy(profile) for profile in normal['party_attacks'] if profile['character']==0)
        fixture_data["recipient_encounters"]=[BattleAssetImporter(disc,field,formation).native_combat((0,2)) for field,formation in ((58,0),(58,1),(58,2),(57,3))]
        fixture_data.update(mixed_encounter=mixed,mixed_characters={character:campaign['character_stats'][character] for character in ('0','2')})

    if len(packages) != 8:
        raise AssertionError('The verified US mountain table must have eight active formations.')
    if args.export:
        args.export.write_text(json.dumps(fixture_data))
        print(f'XENO_NATIVE_ENCOUNTERS_EXPORTED formations={len(packages)}')
        return
    with tempfile.TemporaryDirectory(prefix='xeno-native-combat-') as temporary:
        fixture = Path(temporary) / 'encounters.json'
        fixture.write_text(json.dumps(fixture_data))
        result = subprocess.run(
            ['dotnet', 'run', '--project', 'tests/domain/XenoDomainContracts.csproj', '--', '--encounters=' + str(fixture)],
            cwd=Path(__file__).resolve().parents[1], capture_output=True, text=True, timeout=120)
        assert result.returncode == 0 and 'XENO_NATIVE_ENCOUNTERS_PASS' in result.stdout, result.stdout + result.stderr
        print(result.stdout, end='')


if __name__ == '__main__':
    main()
