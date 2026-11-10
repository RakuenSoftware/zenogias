"""Compare the native character equipment recalculation with the owned US menu program.

Runs the original stored recalculation 801e36d4 and displayed-stat routine
801e3a80 on random character records over the real weapon and accessory
tables (every weapon and accessory id), on the kernel's eleven initial records,
and the weight conversion of the status page (801d7884 up to its draw call).
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.main_menu import MainMenuImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_V1

BASE,SAVE,WORK,TABLES,WEAPONS,ACCESSORIES,PARTY=0x801c5000,0x8006d634,0x80180000,0x80181000,0x80100000,0x80110000,0x80182000
P=lambda address:address&0x1fffffff
FIELDS=XenogearsDisc.CHARACTER_STATS
NAMES=dict(Attack='attack',Defence='defence',Agility='agility',Ether='ether',EtherDefence='ether_defence',Hit='hit',Evade='evade',Armour='armour',CommandLoadout='command_loadout',WeaponId='weapon_id',
           AttackBonus='attack_bonus',DefenceBonus='defence_bonus',AgilityBonus='agility_bonus',EtherBonus='ether_bonus',EtherDefenceBonus='ether_defence_bonus',HitBonus='hit_bonus',EvadeBonus='evade_bonus',Bonus30='bonus30',Bonus31='bonus31',
           WeaponTrait0='weapon_trait0',WeaponTrait2='weapon_trait2',WeaponTrait3='weapon_trait3',SecondWeaponTrait0='second_weapon_trait0',SecondWeaponTrait2='second_weapon_trait2',SecondWeaponTrait3='second_weapon_trait3',
           PowerTrait0='power_trait0',PowerTrait3='power_trait3',LearningModifier='learning_modifier',Status32='status32',Status7e='status7e',Status82='status82',Status86='status86',Status8a='status8a',Status8e='status8e',
           WeightBase='weight_base',WeightExtra='weight_extra',WeightTenths='weight_tenths',
           Accessory0='accessory_0',Accessory1='accessory_1',Accessory2='accessory_2',Ammunition0='ammunition_0',Ammunition1='ammunition_1',Ammunition2='ammunition_2',Ammunition3='ammunition_3',
           ExtraGun0='extra_gun_0',ExtraGun1='extra_gun_1',ExtraGun2='extra_gun_2',ExtraGun3='extra_gun_3')
def typed(record):return {name:struct.unpack_from('<'+FIELDS[key][1],record,FIELDS[key][0])[0] for name,key in NAMES.items()}

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);tables=RigAssetImporter.parts(disc.file(disc.dirs[16]));weapons=unpack(tables[1]);accessories=unpack(tables[2])
        kernel=disc.file(disc.dirs[16]+1);catalog=MainMenuImporter(disc).export_catalog()
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    cpu.mem_write(P(WEAPONS),weapons);cpu.mem_write(P(ACCESSORIES),accessories);cpu.mem_write(P(TABLES),struct.pack('<2I',WEAPONS,ACCESSORIES))
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK));cpu.mem_write(P(WORK+0x33c),struct.pack('<I',PARTY))
    for address in range(0x801d7884,0x801d7984,4):
        if struct.unpack_from('<I',overlay,address-BASE)[0]>>26==3:cpu.mem_write(P(address),bytes(4))
    def call(function,a0,a1,stop=0x801ff000):
        cpu.reg_write(UC_MIPS_REG_A0,a0);cpu.reg_write(UC_MIPS_REG_A1,a1);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(function,stop,count=400000);assert cpu.reg_read(UC_MIPS_REG_PC)==stop,hex(cpu.reg_read(UC_MIPS_REG_PC))
    generator=random.Random(0x45515549);cases=[]
    def run(record,character,name):
        cpu.mem_write(P(SAVE),bytes(0x2400));cpu.mem_write(P(SAVE+0x26c+character*0xa4),bytes(record));before=bytes(cpu.mem_read(P(SAVE),0x2400))
        call(0x801e36d4,TABLES,character);after=bytes(cpu.mem_read(P(SAVE),0x2400));stored=after[0x26c+character*0xa4:0x26c+character*0xa4+0xa4]
        # Only the typed fields of that one record may differ from the input.
        expected=bytearray(before)
        for key in NAMES.values():
            offset,encoding=FIELDS[key];size=struct.calcsize(encoding);expected[0x26c+character*0xa4+offset:0x26c+character*0xa4+offset+size]=stored[offset:offset+size]
        assert bytes(expected)==after,name
        cpu.mem_write(P(TABLES+0xb8),bytes(range(1,19)));call(0x801e3a80,TABLES,character)
        assert bytes(cpu.mem_read(P(SAVE),0x2400))==after and bytes(cpu.mem_read(P(TABLES+0xc6),4))==bytes(range(15,19))
        shown=list(struct.unpack('<7H',cpu.mem_read(P(TABLES+0xb8),14)))
        # 801d7984 draws the whole pounds (a0); its delay slot forms the tenth as v0 - v1.
        weight=[]
        def drawn(emulator,address,size,_):weight.extend((emulator.reg_read(UC_MIPS_REG_A0),(emulator.reg_read(UC_MIPS_REG_V0)-emulator.reg_read(UC_MIPS_REG_V1))&0xffffffff));emulator.emu_stop()
        hook=cpu.hook_add(UC_HOOK_CODE,drawn,begin=0x801d7984,end=0x801d7984)
        cpu.mem_write(P(PARTY+0x30),bytes((character,0xff,0xff)));cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801d7884,0x801ff000,count=400000);cpu.hook_del(hook);assert len(weight)==2
        cases.append(dict(name=name,before=typed(record),after=typed(stored),shown=shown,weight=weight))
    for character in range(11):run(kernel[0x26c+character*0xa4:0x26c+character*0xa4+0xa4],character,f'kernel_{character}')
    for index in range(1500):
        record=bytearray(generator.randbytes(0xa4));character=generator.randrange(11)
        record[0x6a]=index%100;record[0x6f]=generator.randrange(100);record[0x72]=generator.randrange(100)
        for slot in range(3):record[0x74+slot]=(index*(slot+1)+slot*7)%200 if slot==0 else generator.randrange(200)
        record[0x56]=4 if index%3==0 else generator.randrange(16)
        if index%4==0:
            for offset in (0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f):record[offset]=generator.choice((0,5,20,21,90,99,200,250,255))
        if index%5==0:record[0x5a]=generator.randrange(25)
        run(record,character,f'random_{index}')
    assert {case['before']['WeaponId'] for case in cases}>=set(range(100)) and {case['before']['Accessory0'] for case in cases}>=set(range(200))
    assert any(case['shown'][6]==16 and case['before']['Agility']+case['after']['AgilityBonus']>20 for case in cases)
    fixture=dict(catalog=catalog,cases=cases)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_CHARACTER_EQUIPMENT_EXPORTED cases={len(cases)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-character-equipment-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--character-equipment-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=300)
        assert result.returncode==0 and 'XENO_NATIVE_CHARACTER_EQUIPMENT_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_CHARACTER_EQUIPMENT_PASS' in line))
    print(f'XENO_RETAIL_CHARACTER_EQUIPMENT_PASS cases={len(cases)} kernel_records=11 weapons=100 accessories=200 recalculation=801e36d4 display=801e3a80 weight=801d7884')

if __name__=='__main__':
    main()
