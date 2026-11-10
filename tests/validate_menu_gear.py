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
    # 801c72bc(5 / 6) with the save block: each listed member's Gear block lands at T+0x4c+gear*4 and 801e4998 writes the
    # Fix Frame HP fuel of option row 0 (+0x5c8+0x24) from that Gear's maximum HP.
    repair_fuel=lambda maximum:((maximum//10*2//9)&0xffff)//10*10
    fuel_cases=0
    for code in (5,6):
        for trial in range(24):
            save=bytearray(kernel);gears=generator.sample(range(17),3);party=generator.sample(range(11),3)
            for character in range(11):save[RECORD(character)+0xa0]=0xff
            for character,gear in zip(party,gears):
                save[RECORD(character)+0xa0]=gear;struct.pack_into('<I',save,GEAR(gear)+0x64,generator.choice((generator.randrange(1<<32),generator.randrange(100000),3000)))
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
            load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(P(load),executable[2048:2048+size]);cpu.mem_write(P(BASE),overlay);cpu.mem_write(P(SAVE),bytes(save))
            cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
            for offset,pointer in ((0x330,TABLES),(0x33c,PARTY),(0x430,S430)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
            cpu.mem_write(P(PARTY+0x30),bytes(party));heap=[0x80100000]
            allowed=((0x801c72bc,0x801c7b0c),(0x80032e88,0x80032f54),(0x8003342c,0x80033474),(0x801e4998,0x801e4a40))
            def hook(emulator,address,size,_,heap=heap):
                if address==RETURN or any(low<=address<high for low,high in allowed):return
                result=0
                if address==0x80031bdc:result=heap[0];heap[0]+=(emulator.reg_read(UC_MIPS_REG_A0)+0x13)&~3
                elif address==0x800295d8:emulator.mem_write(P(emulator.reg_read(UC_MIPS_REG_A1)),archive)
                elif address==0x800288ec:result=len(archive)
                emulator.reg_write(UC_MIPS_REG_V0,result);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
            cpu.hook_add(UC_HOOK_CODE,hook);call(cpu,0x801c72bc,code)
            for character,gear in zip(party,gears):
                block=bytes(cpu.mem_read(P(word(cpu,TABLES+0x4c+gear*4)),0x5c8+4*0x28));expected=bytearray(blocks[gear][:0x5c8+4*0x28])
                struct.pack_into('<H',expected,0x5c8+0x24,repair_fuel(struct.unpack_from('<I',save,GEAR(gear)+0x64)[0]))
                assert block==bytes(expected),(code,gear);fuel_cases+=1
            assert bytes(cpu.mem_read(P(SAVE),SIZE))==bytes(save)

    # 801e23cc: the whole Gear entry on scripted input codes.
    real={0x801e23cc,0x801e2250,0x801d9704,0x801dfe2c,0x801e3ecc,0x801e433c,0x801e4754,0x801e4928,0x801e3c2c,0x801c8678,0x801c865c,0x801c8640,
          0x801e05d0,0x801de5cc,0x801df0d4,0x801df5d0,0x801df890,0x801dfb68,0x801e0434,0x801ddf24,0x801dc3d8,0x801dd790,0x801e35bc,0x801dc1d4,0x801e4998}
    ranges=[(0x801e2250,0x801e2be4),(0x801d9704,0x801d9808),(0x801dfe2c,0x801dff5c),(0x801e3c2c,0x801e4a40),(0x801e05d0,0x801e0f78),(0x801de5cc,0x801dfe2c),(0x801e0434,0x801e05d0),
            (0x801ddf24,0x801de29c),(0x801dc1d4,0x801dce60),(0x801dd790,0x801ddf24),(0x801e35bc,0x801e36d4)]
    gweapons=lambda item:struct.unpack_from('<I',tables[42],item*20+4)[0];gaccessories=lambda item:struct.unpack_from('<I',tables[19],item*28)[0]
    def gear_stock(save,gears):
        for start,size in ((B3I,100),(B3Q,100),(B4I,150),(B4Q,150)):save[start:start+size]=bytes(size)
        fits=lambda bit,table,count:[item for item in range(1,count) if table(item)&bit]
        bit=0
        for gear in gears:bit|=1<<gear
        # Gear weapon ids 98 and 99 (nameless, class 0) would make 801df244 write the party lock mask (save+0x22b6+id =
        # +0x2318/+0x2319); no bank can hold them in play and the native rule refuses them.
        held=generator.sample(fits(bit,gweapons,98) or [1],min(len(fits(bit,gweapons,98)),generator.randrange(0,30)))+generator.sample(range(1,98),generator.randrange(0,10))
        worn=generator.sample(fits(bit,gaccessories,150) or [1],min(len(fits(bit,gaccessories,150)),generator.randrange(0,40)))+generator.sample(range(1,150),generator.randrange(0,15))
        for item,slot in zip(dict.fromkeys(held),generator.sample(range(100),len(set(held)))):save[B3I+slot]=item;save[B3Q+slot]=generator.choice((1,1,2,5,98,99))
        for item,slot in zip(dict.fromkeys(worn),generator.sample(range(150),len(set(worn)))):save[B4I+slot]=item;save[B4Q+slot]=generator.choice((1,1,2,5,98,99))
        for item in range(50,98):save[0x22b6+item]=generator.choice((0,37,99,100,100,100))
    def run_session(save,party,variant,inputs):
        cpu=machine(overlay,tables,real,ranges);cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party));cpu.mem_write(P(PILOTS),bytes(pilots))
        cpu.mem_write(P(0x80059179),bytes((variant,)))
        # 801e86c8 (stubbed: it draws the labels) counts the Gear row of 801ea1ec into work+0x33a: four options.
        cpu.mem_write(P(WORK+0x33a),bytes((4,)));cpu.mem_write(P(WORK+0x336),bytes((2,)))
        for slot in range(3):cpu.mem_write(P(PARTY+0x60+slot),bytes((int(party[slot]!=0xff and save[RECORD(party[slot])+0xa0]!=0xff),)))
        feed=list(inputs);log=[];heard=[];calls=[0,0];heap=[0x80198000]
        def hook(emulator,address,size,_,feed=feed,log=log,heard=heard,calls=calls,heap=heap):
            if address==0x801c7bf4:
                emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)));caller=emulator.reg_read(UC_MIPS_REG_RA)
                if caller==0x801e0680:
                    log.append([20]+[emulator.reg_read(register)&0xff for register in (UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_S2,UC_MIPS_REG_S3)]+[emulator.reg_read(UC_MIPS_REG_S1),emulator.mem_read(P(emulator.reg_read(UC_MIPS_REG_SP)+0x60),1)[0]]
                               +list(struct.unpack('<6H',emulator.mem_read(P(TABLES+0xb8),12)))+list(struct.unpack('<6H',emulator.mem_read(P(word(emulator,WORK+0x360)+0x280),12))))
                elif caller==0x801ddea0:log.append([2])
                else:assert caller in (0x801e2450,0x801ddf9c,0x801dd968),hex(caller)
            elif address==0x801e25d8:
                cursor=emulator.mem_read(P(WORK+0x338),1)[0];member=emulator.reg_read(UC_MIPS_REG_S2)&0xff
                log.append([10,member,cursor,int((emulator.reg_read(UC_MIPS_REG_S3)&0xff)!=0)]+list(struct.unpack('<6H',emulator.mem_read(P(TABLES+0xb8),12))))
            elif address==0x801ddfb8:log.append([0,emulator.reg_read(UC_MIPS_REG_S2)&0xff,emulator.reg_read(UC_MIPS_REG_S1)]+list(emulator.mem_read(P(word(emulator,WORK+0x430)+0x1084),12)))
            elif address==0x801dd9a4:log.append([1,emulator.reg_read(UC_MIPS_REG_S7)&0xff])
            elif address==0x801c8574:heard.append(emulator.reg_read(UC_MIPS_REG_A0))
            elif address==0x801df0d4:calls[0]+=1
            elif address==0x801e0434:calls[1]+=1
            elif address==0x80031bdc:
                # A bump allocator: 801e2250 and 801dc1d4 take separate buffers.
                result=heap[0];heap[0]+=(emulator.reg_read(UC_MIPS_REG_A0)+0x13)&~3;assert heap[0]<0x801c0000
                emulator.reg_write(UC_MIPS_REG_V0,result);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
            elif address==0x801c72bc:
                code=emulator.reg_read(UC_MIPS_REG_A0)
                if code in (5,6):
                    # What the loader was shown above to do: the listed members' blocks, with 801e4998's fuel in option row 0.
                    for character in bytes(emulator.mem_read(P(PARTY+0x30),3)):
                        if character==0xff:continue
                        gear=emulator.mem_read(P(SAVE+RECORD(character)+0xa0),1)[0]
                        if gear==0xff:continue
                        block=bytearray(blocks[gear]);struct.pack_into('<H',block,0x5c8+0x24,repair_fuel(struct.unpack('<I',emulator.mem_read(P(SAVE+GEAR(gear)+0x64),4))[0]))
                        emulator.mem_write(P(GBLOCKS+gear*0x800),bytes(block));emulator.mem_write(P(TABLES+0x4c+gear*4),struct.pack('<I',GBLOCKS+gear*0x800))
                emulator.reg_write(UC_MIPS_REG_V0,0);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
        for address in (0x801c7bf4,0x801e25d8,0x801ddfb8,0x801dd9a4,0x801c8574,0x801df0d4,0x801e0434,0x801c72bc,0x80031bdc):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        call(cpu,0x801e23cc,0);after=bytes(cpu.mem_read(P(SAVE),SIZE));assert changed_only_typed(save,after),([hex(o) for o in range(SIZE) if save[o]!=after[o] and o not in TYPED][:8])
        heard=[sound for sound in heard if sound in (4,0x37)]
        return dict(party=party,variant=variant,inputs=inputs,before=world(save),after=world(after),log=log,sounds=heard,unread=len(feed)),calls
    sessions=[];frames=0;confirms=0;unloads=0;sounds=[]
    for trial in range(int(next((argument[9:] for argument in sys.argv if argument.startswith('--trials=')),240))):
        save=bytearray(kernel);dress(save)
        for character in range(11):save[RECORD(character)+0xa0]=0xff
        party=generator.sample(range(11),generator.choice((1,2,3,3)))
        if trial%3==0 and 4 not in party:party[generator.randrange(len(party))]=4
        if trial%5==1 and 7 not in party:party[generator.randrange(len(party))]=7
        free=list(range(17))
        for character in party:
            if character==4 and trial%2==0:gear=5 if 5 in free else free[0]
            elif character==7:gear=7 if 7 in free else free[0]
            else:gear=generator.choice(free) if generator.random()<0.85 else 0xff
            if gear!=0xff:free.remove(gear)
            save[RECORD(character)+0xa0]=gear
        if all(save[RECORD(character)+0xa0]==0xff for character in party):save[RECORD(party[0])+0xa0]=free.pop(0)
        gears=[save[RECORD(character)+0xa0] for character in party if save[RECORD(character)+0xa0]!=0xff]
        for character in range(11):
            if character not in party and generator.random()<0.3 and free:gear=generator.choice(free);free.remove(gear);save[RECORD(character)+0xa0]=gear
        gear_stock(save,gears)
        for gear in gears:
            at=GEAR(gear)
            if gear in (5,13):save[at+0xc]=generator.choice((31,32,33,34,35,37));save[at+0xf]=generator.choice((31,37,35));save[at+4]=generator.choice((0,50,57,61,67));save[at+7]=generator.choice((0,57,58,67))
            else:save[at+0xc]=generator.choice([item for item in range(50) if gweapons(item)&(1<<gear)] or [0])
            save[at+9:at+12]=bytes(generator.choice([0,0]+[item for item in range(150) if gaccessories(item)&(1<<gear)][:30]) for _ in range(3))
            maximum=generator.randrange(100,20000);struct.pack_into('<2I',save,at+0x60,generator.choice((maximum,generator.randrange(maximum))),maximum)
            full=generator.randrange(10,3000);struct.pack_into('<2H',save,at+0x38,generator.randrange(full),full)
        for character in party:
            struct.pack_into('<H',save,ABILITY(character)+0x1a,generator.choice((0xffff,0x8000,generator.randrange(65536))))
        save[MOUNTED:MOUNTED+3]=bytes(generator.choice((0,0,1)) for _ in range(3))
        struct.pack_into('<H',save,FLAGS,generator.choice((0,0x1000)))
        party+=[0xff]*(3-len(party));variant=generator.choice((0,0,1))
        inputs=[]
        while len(inputs)<generator.randrange(30,300):
            roll=generator.random()
            if roll<0.12:inputs+=[1]*generator.randrange(0,4)+[4]+[generator.choice((0,1,1,2,3,4,4,6,8,9,10)) for _ in range(generator.randrange(0,6))]+[4]+[1]*generator.randrange(0,30)+[3]*generator.randrange(0,10)+[generator.choice((4,4,5))]+[5]
            elif roll<0.22:inputs+=[3,4]+[generator.choice((0,1,2,3,4,4,4,8,9,10)) for _ in range(generator.randrange(0,12))]+[5,5,8]
            elif roll<0.3:inputs+=[3,3,4]+[generator.choice((0,1,2,3,4,4,4,4,8,9,10)) for _ in range(generator.randrange(0,12))]+[5,8,5,8]
            else:inputs.append(generator.choice((0,1,1,2,3,3,4,4,4,6,7,8,8,9,10,12)+((5,) if generator.random()<0.04 else ())))
        session,calls=run_session(save,party,variant,inputs);sessions.append(session)
        frames+=len(session['log']);confirms+=calls[0];unloads+=calls[1];sounds+=session['sounds']
    # Directed: Billy's Gear loads ammunition with counters below and at 100, and changes its gun, which unloads +4 and
    # confirms the ammunition page by itself.
    for counter,inputs in ((37,[4,0,4,4,5,5]),(100,[4,0,4,4,5,5]),(99,[4,0,1,4,4,5,5]),(100,[4,4,1,4,8,8,5,5]),(37,[4,4,4,8,4,5,5])):
        save=bytearray(kernel);dress(save)
        for character in range(11):save[RECORD(character)+0xa0]=0xff
        save[RECORD(4)+0xa0]=5;at=GEAR(5);save[at+0xc]=32;save[at+0xf]=37;save[at+4]=53;save[at+7]=57
        for start,size in ((B3I,100),(B3Q,100),(B4I,150),(B4Q,150)):save[start:start+size]=bytes(size)
        for slot,(item,quantity) in enumerate(((54,3),(55,1),(58,99),(53,2),(33,1),(34,4),(56,2))):save[B3I+slot]=item;save[B3Q+slot]=quantity
        for item in range(50,98):save[0x22b6+item]=counter
        session,calls=run_session(save,[4,0xff,0xff],0,inputs);sessions.append(session)
        frames+=len(session['log']);confirms+=calls[0];unloads+=calls[1];sounds+=session['sounds']
        assert session['before']['counters']!=session['after']['counters'] or counter==100,(counter,session['log'],session['before']['characters'][4]['Gear']['WeaponId'])
    entries=[entry for session in sessions for entry in session['log']]
    assert len(sessions)<100 or confirms>100 and unloads>2 and sounds.count(0x37)>10 and sounds.count(4)>20 and {entry[0] for entry in entries}=={0,1,2,10,20},(confirms,unloads,sounds.count(0x37),sounds.count(4),{entry[0] for entry in entries})

    fixture=dict(catalog=catalog,recalculations=recalculations,sessions=sessions)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_MENU_GEAR_EXPORTED recalculations={len(recalculations)} sessions={len(sessions)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-menu-gear-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-gear-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_MENU_GEAR_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_GEAR_PASS' in line))
    print(f'XENO_RETAIL_MENU_GEAR_PASS recalculations={len(recalculations)} fix_frame_fuel={fuel_cases} sessions={len(sessions)} frames={frames} confirms={confirms} unloads={unloads} repairs={sounds.count(0x37)} refusals={sounds.count(4)} loader=801c72bc/801e4998 recalculate=801e3ecc page=801e3c2c rows=801dfe2c loop=801e23cc equip=801e05d0 lists=801ddf24')

if __name__=='__main__':
    main()
