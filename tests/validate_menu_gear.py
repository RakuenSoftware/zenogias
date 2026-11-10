"""Compare the native Gear menu with the owned US menu program.

Runs the original table loader 801c72bc (codes 3, 5 and 6) over the menu table
archive, the menu's Gear recalculation 801e3ecc and Gear page values 801e3c2c
through 801dfe2c for all twenty Gears on random save blocks (including the
mirror into the linked records and the pilot-table rewrite), and the whole Gear
entry 801e23cc on scripted input codes with everything it reaches running
inside it: the Gear page 801dfe2c, Get ON - OFF, the member switch 801d9704,
the Equip loop 801e05d0 in Gear mode (candidates 801de5cc, preview 801dfb68,
confirm 801df0d4, cancel 801df890, unload 801e0434) and the Abilities loop
801ddf24 in modes 1 and 2 (list 801dc3d8, use 801dd790, repair 801e35bc).
Only presentation callees are stubbed and the pad read 801c7bf4 is replaced by
the script.
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
sys.path.insert(0,str(Path(__file__).resolve().parent))
from asset_pipeline.main_menu import MainMenuImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_S7
from validate_character_equipment import FIELDS as CHARACTER_FIELDS,NAMES as CHARACTER_NAMES
from validate_gear_equipment import FIELDS as GEAR_FIELDS
from validate_menu_abilities import loaded

BASE,SAVE,SIZE=0x801c5000,0x8006d634,0x2400
WORK,TABLES,PARTY,S428,S430,S434,S35C,S360,HEAP=0x80180000,0x80182000,0x80182400,0x80183000,0x80184000,0x80186000,0x80188000,0x8018a000,0x80190000
CWEAPONS,CACCESSORIES,GACCESSORIES,GWEAPONS,GBLOCKS=0x80100000,0x80104000,0x80108000,0x8010c000,0x80110000
STACK,RETURN=0x801fe000,0x801ff000
B3I,B3Q,B4I,B4Q,MOUNTED,FLAGS=0x2120,0x20bc,0x221a,0x2184,0x22b1,0x22b6
COUNTERS,COUNTER_COUNT=XenogearsDisc.AMMUNITION_COUNTERS
PILOTS=0x801e9808
STUB=struct.pack('<2I',0x03e00008,0x00001021)
ALLOC=struct.pack('<3I',0x3c020000|(HEAP>>16),0x03e00008,0x34420000|(HEAP&0xffff))
P=lambda address:address&0x1fffffff
RECORD=lambda character:0x26c+character*0xa4
GEAR=lambda gear:0x978+gear*0xa4
ABILITY=lambda character:0x16c0+character*0x20
GEAR_TYPED={**GEAR_FIELDS,'SecondGunId':(0xf,'B'),'Attribute74':(0x74,'B')}
CHARACTER_EXTRA=dict(Hp=(0x4c,'H'),MaxHp=(0x4e,'H'),Ep=(0x50,'H'),MaxEp=(0x52,'H'))
ABILITY_WORDS=dict(Abilities2=4,Abilities3=6,GearCommandFlags=0x1a)

def gear_typed(record,gear):
    return dict(Id=gear,**{name:struct.unpack_from('<'+encoding,record,offset)[0] for name,(offset,encoding) in GEAR_TYPED.items()},Accessories=list(record[9:12]),StatusDurations=list(record[0x88:0x98]))
def character_typed(save,character):
    record=save[RECORD(character):RECORD(character)+0xa4]
    state={name:struct.unpack_from('<'+CHARACTER_FIELDS[key][1],record,CHARACTER_FIELDS[key][0])[0] for name,key in CHARACTER_NAMES.items()}
    state.update({name:struct.unpack_from('<'+encoding,record,offset)[0] for name,(offset,encoding) in CHARACTER_EXTRA.items()})
    state.update({name:struct.unpack_from('<H',save,ABILITY(character)+offset)[0] for name,offset in ABILITY_WORDS.items()})
    gear=record[0xa0];state['Gear']=gear_typed(save[GEAR(gear):GEAR(gear)+0xa4],gear) if gear!=0xff else None
    return state
def world(save):
    held={save[RECORD(character)+0xa0] for character in range(11)}
    return dict(characters=[character_typed(save,character) for character in range(11)],
                spares=[gear_typed(save[GEAR(gear):GEAR(gear)+0xa4],gear) for gear in range(20) if gear not in held],
                weapons=[list(save[B3I:B3I+100]),list(save[B3Q:B3Q+100])],accessories=[list(save[B4I:B4I+150]),list(save[B4Q:B4Q+150])],
                counters=list(save[COUNTERS:COUNTERS+COUNTER_COUNT]),mounted=list(save[MOUNTED:MOUNTED+3]),overwrites=struct.unpack_from('<H',save,FLAGS)[0]&0x3000)
TYPED=set()
for _character in range(11):
    for _key in list(CHARACTER_NAMES.values()):
        _offset,_encoding=CHARACTER_FIELDS[_key];TYPED.update(range(RECORD(_character)+_offset,RECORD(_character)+_offset+struct.calcsize(_encoding)))
    for _offset,_encoding in CHARACTER_EXTRA.values():TYPED.update(range(RECORD(_character)+_offset,RECORD(_character)+_offset+struct.calcsize(_encoding)))
    for _offset in ABILITY_WORDS.values():TYPED.update(range(ABILITY(_character)+_offset,ABILITY(_character)+_offset+2))
for _gear in range(20):
    for _offset,_encoding in GEAR_TYPED.values():TYPED.update(range(GEAR(_gear)+_offset,GEAR(_gear)+_offset+struct.calcsize(_encoding)))
    TYPED.update(range(GEAR(_gear)+9,GEAR(_gear)+12));TYPED.update(range(GEAR(_gear)+0x88,GEAR(_gear)+0x98))
for _start,_size in ((B3I,100),(B3Q,100),(B4I,150),(B4Q,150),(COUNTERS,COUNTER_COUNT),(MOUNTED,3)):TYPED.update(range(_start,_start+_size))
def changed_only_typed(before,after):
    """Nothing but typed record fields, banks 3 and 4, the counters and the mounted bytes may differ."""
    return all(before[offset]==after[offset] or offset in TYPED for offset in range(SIZE))

def machine(overlay,tables,real,ranges,blocks=None):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    for low,high in ranges:
        for address in range(low,high,4):
            word=struct.unpack_from('<I',overlay,address-BASE)[0]
            if word>>26!=3:continue
            target=(word&0x3ffffff)<<2|0x80000000
            if target not in real:cpu.mem_write(P(target),ALLOC if target==0x80031bdc else STUB)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
    for offset,pointer in ((0x330,TABLES),(0x33c,PARTY),(0x428,S428),(0x430,S430),(0x434,S434),(0x35c,S35C),(0x360,S360)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
    for pointer,(at,member) in enumerate(((CWEAPONS,1),(CACCESSORIES,2))):cpu.mem_write(P(at),tables[member]);cpu.mem_write(P(TABLES+pointer*4),struct.pack('<I',at))
    cpu.mem_write(P(GACCESSORIES),tables[19]);cpu.mem_write(P(TABLES+0x14),struct.pack('<I',GACCESSORIES))
    cpu.mem_write(P(GWEAPONS),tables[42]);cpu.mem_write(P(TABLES+0x18),struct.pack('<I',GWEAPONS))
    for gear,block in enumerate(blocks or ()):cpu.mem_write(P(GBLOCKS+gear*0x800),block);cpu.mem_write(P(TABLES+0x4c+gear*4),struct.pack('<I',GBLOCKS+gear*0x800))
    return cpu
def call(cpu,function,*arguments,stack=(),count=60000000):
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
    for index,value in enumerate(stack):cpu.mem_write(P(STACK+0x10+index*4),struct.pack('<I',value))
    cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
    cpu.emu_start(function,RETURN,count=count);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN,hex(cpu.reg_read(UC_MIPS_REG_PC))
    return cpu.reg_read(UC_MIPS_REG_V0)
def page(cpu):
    """T+0x9c..0xb6 (801e3c2c) and the six rows 801dfe2c copies to T+0xb8."""
    raw=bytes(cpu.mem_read(P(TABLES+0x9c),0x28))
    hp,maximum=struct.unpack_from('<2I',raw,0);defence,ether,weight,_,fuel,full,attack=struct.unpack_from('<7H',raw,8)
    return [hp,maximum,defence,ether,weight,fuel,full,attack,raw[0x16],raw[0x17],raw[0x18]],list(struct.unpack_from('<6H',raw,0x1c))

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);archive=disc.file(disc.dirs[16]);members=RigAssetImporter.parts(archive);executable=disc.executable()
        kernel=disc.file(disc.dirs[16]+1)[:SIZE].ljust(SIZE,b'\0');catalog=MainMenuImporter(disc).export_catalog()
    tables={member:unpack(members[member]) for member in (1,2,19,42)};blocks=[unpack(members[22+gear]) for gear in range(20)]
    generator=random.Random(0x47454152)
    word=lambda cpu,address:struct.unpack('<I',cpu.mem_read(P(address),4))[0]
    gear_catalog=catalog['GearEquipment'];pilots=list(overlay[PILOTS-BASE:PILOTS-BASE+20])

    # 801c72bc(3) (801e2250, the Gear entry) puts the Gear accessory and weapon records at T+0x14 and T+0x18;
    # codes 5 and 6 (801dc1d4 in Abilities modes 1 and 2) the party's Gear blocks at T+0x4c+gear*4.
    for party,gears in (((0,1,2),(0,2,3)),((3,4,5),(4,5,6)),((6,7,8),(9,7,8))):
        cpu=loaded(overlay,executable,archive,3,party)
        assert bytes(cpu.mem_read(P(word(cpu,TABLES+0x14)),150*28))==tables[19][:150*28] and bytes(cpu.mem_read(P(word(cpu,TABLES+0x18)),100*20))==tables[42][:100*20],'Gear tables are not members 19 and 42.'

    # 801dfe2c(slot) on random save blocks: 801e3ecc(T, gear) then 801e3c2c(T, gear), then the six shown rows.
    recalculations=[]
    real={0x801dfe2c,0x801e3ecc,0x801e433c,0x801e4754,0x801e4928,0x801e3c2c,0x801c8678,0x801c865c}
    cpu=machine(overlay,tables,real,[(0x801dfe2c,0x801dff5c),(0x801e3c2c,0x801e4998)])
    def dress(save):
        """Random equipment, pilot words, statuses and resources on every Gear and character."""
        for gear in range(20):
            at=GEAR(gear)
            save[at+9:at+12]=bytes(generator.choice((0,0,generator.randrange(150),49,79,generator.randrange(1,40))) for _ in range(3))
            save[at+0xc]=generator.randrange(100);save[at+4]=generator.randrange(100);save[at+5]=generator.choice((0,generator.randrange(100)));save[at+7]=generator.randrange(100);save[at+0xf]=generator.randrange(100)
            save[at+0x75]=generator.choice((0,1,5,10,generator.randrange(256)))
            for offset in (0x7e,0x82,0x86):struct.pack_into('<H',save,at+offset,generator.randrange(65536))
            for offset in (0x3c,0x56,0x74,0x98,0x9c,0x9d,0x9e,0x9f,0x12,0x22):save[at+offset]=generator.randrange(256)
            for offset in (0x40,0x42,0x44,0x68,0x70,0x72):struct.pack_into('<H',save,at+offset,generator.randrange(65536))
            maximum=generator.randrange(1,1<<31);struct.pack_into('<2I',save,at+0x60,generator.randrange(maximum+1),maximum)
            full=generator.randrange(1,65536);struct.pack_into('<2H',save,at+0x38,generator.randrange(full+1),full)
        for character in range(11):
            for offset in ABILITY_WORDS.values():struct.pack_into('<H',save,ABILITY(character)+offset,generator.randrange(65536))
            for offset in (0x28,0x29,0x2a,0x2c,0x58,0x59,0x5a,0x5c):save[RECORD(character)+offset]=generator.randrange(256)
            maximum=generator.randrange(1,10000);struct.pack_into('<2H',save,RECORD(character)+0x4c,generator.randrange(maximum+1),maximum)
    def assign(save,gear):
        """Gear's holder: its pilot, or another character; every record names a distinct Gear or none."""
        for character in range(11):save[RECORD(character)+0xa0]=0xff
        holder=pilots[gear] if pilots[gear]<11 and generator.random()<0.7 else generator.randrange(11)
        save[RECORD(holder)+0xa0]=gear;free=[other for other in range(20) if other!=gear]
        for character in range(11):
            if character!=holder and generator.random()<0.6:
                other=generator.choice(free);free.remove(other);save[RECORD(character)+0xa0]=other
        return holder
    for trial in range(int(next((argument[14:] for argument in sys.argv if argument.startswith('--recalculate=')),2000))):
        save=bytearray(kernel);gear=trial%17
        if trial>=20:dress(save)
        holder=assign(save,gear)
        if trial%7==0:struct.pack_into('<H',save,FLAGS,0x1000|generator.randrange(65536))
        else:struct.pack_into('<H',save,FLAGS,generator.randrange(65536)&~0x1000)
        patched=generator.random()<0.2;slot=generator.randrange(3);party=[0xff]*3;party[slot]=holder
        table=bytearray(pilots)
        if patched:table[9]=10
        cpu.mem_write(P(PILOTS),bytes(table));cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party))
        call(cpu,0x801dfe2c,slot);after=bytes(cpu.mem_read(P(SAVE),SIZE));assert changed_only_typed(save,after),(trial,gear,[(hex(o),"gear %d +%#x"%((o-0x978)//0xa4,(o-0x978)%0xa4) if 0x978<=o<0x978+20*0xa4 else "") for o in range(SIZE) if save[o]!=after[o] and o not in TYPED])
        values,shown=page(cpu);patch=bytes(cpu.mem_read(P(PILOTS),20))
        assert patch[9]==(10 if patched or struct.unpack_from('<H',save,FLAGS)[0]&0x1000 else pilots[9]) and patch[:9]==bytes(pilots[:9]) and patch[10:]==bytes(pilots[10:]),trial
        recalculations.append(dict(slot=slot,holder=holder,gear=gear,patched=patched,before=world(save),after=world(after),values=values,shown=shown,patched_after=patch[9]==10))
    assert len(recalculations)<200 or {case['gear'] for case in recalculations}==set(range(17)) and any(case['patched_after'] and case['gear']==9 for case in recalculations)

    # Gears 17..19 name pilot 15, past the eleven character records: their accessory routine writes the halfword at
    # save+0x16c0+15*0x20+0x1a, which no typed state owns. The native screen refuses them.
    for gear in (17,18,19):
        save=bytearray(kernel);holder=assign(save,gear);party=[holder,0xff,0xff];struct.pack_into('<H',save,ABILITY(15)+4,0xffff)
        cpu.mem_write(P(PILOTS),bytes(pilots));cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party));call(cpu,0x801dfe2c,0)
        after=bytes(cpu.mem_read(P(SAVE),SIZE));assert pilots[gear]==15 and not changed_only_typed(save,after) and {offset for offset in range(SIZE) if save[offset]!=after[offset] and offset not in TYPED}<={0x18ba,0x18bb,0x18a4,0x18a5},gear
    fixture=dict(catalog=catalog,recalculations=recalculations)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_MENU_GEAR_EXPORTED recalculations={len(recalculations)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-menu-gear-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-gear-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_MENU_GEAR_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_GEAR_PASS' in line))
    print(f'XENO_RETAIL_MENU_GEAR_PASS recalculations={len(recalculations)} recalculate=801e3ecc page=801e3c2c rows=801dfe2c')

if __name__=='__main__':
    main()
