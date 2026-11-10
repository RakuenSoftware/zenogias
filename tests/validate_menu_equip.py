"""Compare the native character Equip screen with the owned US menu program.

Runs the original candidate filter 801de5cc, preview write 801dfb68, confirm
801df0d4, cancel 801df890 and ammunition unload 801e0434 on random inventories
and records for every character id (snapshot taken by 801df5d0), a set of
directed exchange cases, and the whole screen loop 801e05d0 in character mode
on scripted input codes with the recalculation 801e36d4 / 801e3a80 running
inside it. Only presentation callees are stubbed and the pad read 801c7bf4 is
replaced by the script. The Gear mode of the same routines is not exercised.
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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S6
from validate_character_equipment import FIELDS,NAMES

BASE,SAVE,SIZE=0x801c5000,0x8006d634,0x2400
WORK,TABLES,PARTY,S428,S434,S35C,S360,HEAP,WEAPONS,ACCESSORIES=0x80180000,0x80182000,0x80182400,0x80183000,0x80184000,0x80186000,0x8018a000,0x80190000,0x80100000,0x80110000
STACK,RETURN=0x801fe000,0x801ff000
IDS,QUANTITIES=0x801ea730,0x801ea7f8
B1I,B1Q,B2I,B2Q=0x1d9c,0x1d38,0x1ec8,0x1e00
COUNTERS,COUNTER_COUNT=XenogearsDisc.AMMUNITION_COUNTERS
STUB=struct.pack('<2I',0x03e00008,0x00001021)
ALLOC=struct.pack('<3I',0x3c020000|(HEAP>>16),0x03e00008,0x34420000|(HEAP&0xffff))
REAL={0x801e05d0,0x801de5cc,0x801df0d4,0x801df5d0,0x801df890,0x801dfb68,0x801e0434,0x801e36d4,0x801e3a80,0x801d9704,0x801c865c}
RANGES=[(0x801e05d0,0x801e0f78),(0x801de5cc,0x801dfe34),(0x801e0434,0x801e05d0),(0x801e36d4,0x801e3c2c),(0x801d9704,0x801d9808)]
P=lambda address:address&0x1fffffff
RECORD=lambda character:0x26c+character*0xa4

def typed(record):return {name:struct.unpack_from('<'+FIELDS[key][1],record,FIELDS[key][0])[0] for name,key in NAMES.items()}
def changed_only_typed(before,after):
    """Nothing but the typed record fields, banks 1 and 2 and the ammunition counters may differ."""
    expected=bytearray(before)
    for character in range(11):
        for key in NAMES.values():
            offset,encoding=FIELDS[key];size=struct.calcsize(encoding);start=RECORD(character)+offset;expected[start:start+size]=after[start:start+size]
    for start,size in ((B1I,100),(B1Q,100),(B2I,200),(B2Q,200),(COUNTERS,COUNTER_COUNT)):expected[start:start+size]=after[start:start+size]
    return bytes(expected)==bytes(after)
def world(save):
    return dict(characters=[typed(save[RECORD(character):RECORD(character)+0xa4]) for character in range(11)],
                weapons=[list(save[B1I:B1I+100]),list(save[B1Q:B1Q+100])],accessories=[list(save[B2I:B2I+200]),list(save[B2Q:B2Q+200])],counters=list(save[COUNTERS:COUNTERS+COUNTER_COUNT]))

def machine(overlay,weapons,accessories):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    for low,high in RANGES:
        for address in range(low,high,4):
            word=struct.unpack_from('<I',overlay,address-BASE)[0]
            if word>>26!=3:continue
            target=(word&0x3ffffff)<<2|0x80000000
            if target not in REAL:cpu.mem_write(P(target),ALLOC if target==0x80031bdc else STUB)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
    for offset,pointer in ((0x330,TABLES),(0x33c,PARTY),(0x428,S428),(0x434,S434),(0x35c,S35C),(0x360,S360)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
    cpu.mem_write(P(WEAPONS),weapons);cpu.mem_write(P(ACCESSORIES),accessories);cpu.mem_write(P(TABLES),struct.pack('<2I',WEAPONS,ACCESSORIES))
    return cpu
def call(cpu,function,*arguments,stack=(),count=40000000):
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
    for index,value in enumerate(stack):cpu.mem_write(P(STACK+0x10+index*4),struct.pack('<I',value))
    cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
    cpu.emu_start(function,RETURN,count=count);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN,hex(cpu.reg_read(UC_MIPS_REG_PC))
    return cpu.reg_read(UC_MIPS_REG_V0)

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);tables=RigAssetImporter.parts(disc.file(disc.dirs[16]));weapons=unpack(tables[1]);accessories=unpack(tables[2])
        kernel=disc.file(disc.dirs[16]+1)[:SIZE].ljust(SIZE,b'\0');catalog=MainMenuImporter(disc).export_catalog()
    generator=random.Random(0x45515550)
    mask=lambda table,item:struct.unpack_from('<H',table,item*16)[0]
    group=lambda item:struct.unpack_from('<H',accessories,item*16+14)[0]
    wearable=[[item for item in range(1,150) if mask(accessories,item)&(1<<character)] for character in range(11)]
    def stock(save,character=None):
        """Random stacks; half of the accessories are ones the character can wear."""
        for start,size in ((B1I,100),(B1Q,100),(B2I,200),(B2Q,200)):save[start:start+size]=bytes(size)
        held=generator.sample(range(1,100),generator.randrange(0,60));worn=generator.sample(range(1,150),generator.randrange(0,120))
        if character is not None and generator.random()<0.5:worn=generator.sample(wearable[character],generator.randrange(0,min(40,len(wearable[character]))))
        for item,slot in zip(held,generator.sample(range(100),len(held))):save[B1I+slot]=item;save[B1Q+slot]=generator.choice((1,1,2,5,98,99))
        for item,slot in zip(worn,generator.sample(range(200),len(worn))):save[B2I+slot]=item;save[B2Q+slot]=generator.choice((1,1,2,5,98,99))
    def dress(save,character):
        """A plausible equipped set: an own weapon, Billy's guns with matching ammunition, mixed exclusive groups."""
        record=RECORD(character)
        save[record+0x6a]=generator.choice([item for item in range(50) if mask(weapons,item)&(1<<character)] or [0])
        if character==4:
            for gun in range(1,4):save[record+0x6a+gun]=generator.choice((31,32,33,34,35,37))
            save[record+0x6e]=generator.choice((0,31))
            for row in range(4):save[record+0x6f+row]=generator.choice([0]+[item for item in range(50,73) if weapons[item*16+6]==weapons[save[record+0x6a+row]*16+6]])
        for slot in range(3):save[record+0x74+slot]=generator.choice((0,0,1,3,16,20,25,35,43,53,90,92,104,118,128,140))
        for offset in (0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f):save[record+offset]=generator.choice((0,5,12,19,20,21,90,99,200,250,255))
    def counters(save):
        for item in range(50,100):save[0x2286+item]=generator.choice((0,37,99,100,100,100))

    # The leaf routines: snapshot, list, preview, then cancel or confirm (and the unload it asks for).
    cpu=machine(overlay,weapons,accessories);cases=[]
    def run(name,save,character,row,page,pick=None,cancel=False):
        cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes((character,0xff,0xff)));cpu.mem_write(P(S360),bytes(0x2ac))
        call(cpu,0x801df5d0,0,0);assert bytes(cpu.mem_read(P(S360+0x29c),15))==bytes(save[RECORD(character)+0x6a:RECORD(character)+0x79]),name
        cpu.mem_write(P(IDS),b'\xee'*200);cpu.mem_write(P(QUANTITIES),b'\xee'*200)
        limit=call(cpu,0x801de5cc,0,0,row,page,stack=(0,));ids=list(cpu.mem_read(P(IDS),200));quantities=list(cpu.mem_read(P(QUANTITIES),200))
        assert bytes(cpu.mem_read(P(SAVE),SIZE))==bytes(save),name
        # The list has no stored length: it is the entries before the zero tail (an accessory list starts with its blank row).
        count=max((index+1 for index in range(200) if ids[index]),default=0)
        if not page and row:count=max(count,1)
        assert limit==max(count-8,0) and not any(quantities[count:]),name
        index=ids.index(pick) if pick is not None else generator.randrange(count) if count and generator.random()<0.7 else generator.randrange(0,count+2);top=max(0,index-generator.randrange(8));index=min(index,199)
        call(cpu,0x801dfb68,0,row,index-top,top,stack=(page,0));previewed=bytes(cpu.mem_read(P(SAVE),SIZE))
        expected=bytearray(save);expected[RECORD(character)+(0x6f+row if page else 0x6a if row==0 else 0x73+row)]=ids[index];assert previewed==bytes(expected),name
        case=dict(name=name,character=character,row=row,page=page,before=world(save),ids=ids[:count],quantities=quantities[:count],limit=limit,index=index,cancel=cancel,unloaded=False)
        if cancel:call(cpu,0x801df890,0,0)
        else:
            case['result']=call(cpu,0x801df0d4,0,row,page,0)&0xff
            if case['result']:call(cpu,0x801e0434,0,0);case['unloaded']=True
        after=bytes(cpu.mem_read(P(SAVE),SIZE));assert changed_only_typed(save,after),name
        if cancel:assert after==bytes(save),name
        case['after']=world(after);cases.append(case);return case
    for index in range(int(next((argument[8:] for argument in sys.argv if argument.startswith('--cases=')),1650))):
        character=4 if index%3==0 else index%11;save=bytearray(kernel);stock(save,character);dress(save,character);counters(save)
        page=1 if character==4 and index%2 else 0
        run(f'random_{index}',save,character,generator.randrange(4),page,cancel=index%5==4)
    # Directed exchanges on the accessory bank and the unload.
    def blank(character=0):
        save=bytearray(kernel)
        for start,size in ((B1I,100),(B1Q,100),(B2I,200),(B2Q,200)):save[start:start+size]=bytes(size)
        return save
    save=blank();save[RECORD(0)+0x74]=143
    for slot in range(200):save[B2I+slot]=slot%140+1 if slot else 92;save[B2Q+slot]=1
    case=run('full_bank_loses_the_old_item',save,0,1,0,pick=92)
    assert case['after']['accessories'][0][0]==0 and 143 not in case['after']['accessories'][0] and case['after']['characters'][0]['Accessory0']==92
    save=blank();save[RECORD(0)+0x75]=90;save[B2I+5]=92;save[B2Q+5]=1;save[B2I+9]=90;save[B2Q+9]=99
    case=run('stack_of_99_loses_the_old_item',save,0,2,0,pick=92)
    assert case['after']['accessories'][1][9]==99 and case['after']['accessories'][0][5]==0
    save=blank();save[RECORD(0)+0x74]=92;save[B2I+5]=92;save[B2Q+5]=1
    case=run('same_id_again',save,0,1,0,pick=92);assert case['after']==case['before']
    save=blank();save[RECORD(0)+0x74]=92;save[B2I+5]=104;save[B2Q+5]=3
    case=run('blank_row_removes_an_accessory',save,0,1,0,pick=0)
    assert case['after']['characters'][0]['Accessory0']==0 and case['after']['accessories'][0][0]==92 and case['after']['accessories'][1][0]==1
    save=blank();save[RECORD(1)+0x6a]=3;save[B1I+7]=50;save[B1Q+7]=4
    case=run('blank_weapon_row_restores',save,1,0,0);assert case['after']==case['before']
    for counter,kept in ((99,False),(100,True)):
        save=blank();save[RECORD(4)+0x6a:RECORD(4)+0x73]=bytes((31,35,35,37,0,50,67,69,57));save[B1I+2]=51;save[B1Q+2]=2;save[0x2286+51]=counter
        case=run(f'ammunition_counter_{counter}',save,4,0,1,pick=51)
        assert case['after']['counters'][1]==100 and case['after']['characters'][4]['Ammunition0']==51 and (50 in case['after']['weapons'][0])==kept
    save=blank();save[RECORD(4)+0x6a:RECORD(4)+0x73]=bytes((31,35,35,37,0,0,67,69,57));save[B1I+3]=32;save[B1Q+3]=1;save[B1I+4]=50;save[B1Q+4]=2
    case=run('unload_with_an_empty_row',save,4,0,0,pick=32)
    assert case['unloaded'] and case['after']['weapons'][1].count(1)==99 and case['after']['weapons'][0][0]==31 and case['after']['weapons'][1][4]==2
    assert {case['character'] for case in cases}==set(range(11)) and sum(case['unloaded'] for case in cases)>20
    assert sum(1 for case in cases if case['page'] and not case['cancel'] and case['ids'] and case['index']<len(case['ids']))>40

    # 801e05d0(member, transition, 0): the whole screen.
    sessions=[];frames=0;confirms=0;unloads=0
    for trial in range(int(next((argument[9:] for argument in sys.argv if argument.startswith('--trials=')),160))):
        save=bytearray(kernel);party=generator.sample(range(11),generator.choice((1,2,3,3)))
        if trial%2==0 and 4 not in party:party[generator.randrange(len(party))]=4
        stock(save,generator.choice(party));counters(save)
        for character in range(11):dress(save,character)
        party+=[0xff]*(3-len(party));member=generator.randrange(3-party.count(0xff))
        # Single codes mixed with whole visits of a list: open, travel down and up past the window, then confirm or cancel.
        inputs=[]
        while len(inputs)<generator.randrange(40,400):
            if generator.random()<0.25:inputs+=[4]+[1]*generator.randrange(0,40)+[3]*generator.randrange(0,30)+[generator.choice((4,4,5,8))]
            else:inputs.append(generator.choice((0,1,1,1,2,3,3,4,4,4,4,6,7,8,8,9,10,12)+((5,) if generator.random()<0.2 else ())))
        cpu=machine(overlay,weapons,accessories);cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party))
        feed=list(inputs);log=[];calls=[0,0,0]
        def hook(emulator,address,size,_,feed=feed,log=log,calls=calls):
            if address==0x801c7bf4:
                emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)))
                # Each frame starts with the member, page, row, cursor, scroll and list flag, the displayed values (T+0xb8) and the snapshot's.
                log.append([emulator.reg_read(register)&0xff for register in (UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_S2,UC_MIPS_REG_S3)]+[emulator.reg_read(UC_MIPS_REG_S1),emulator.mem_read(P(emulator.reg_read(UC_MIPS_REG_SP)+0x60),1)[0]]
                           +list(struct.unpack('<7H',emulator.mem_read(P(TABLES+0xb8),14)))+list(struct.unpack('<7H',emulator.mem_read(P(S360+0x280),14))))
            elif address==0x801e080c:calls[2]+=1
            elif address==0x801df0d4:calls[0]+=1
            elif address==0x801e0434:calls[1]+=1
        for address in (0x801c7bf4,0x801e080c,0x801df0d4,0x801e0434):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        call(cpu,0x801e05d0,member,trial&1,0);after=bytes(cpu.mem_read(P(SAVE),SIZE));assert changed_only_typed(save,after),trial
        frames+=len(log);confirms+=calls[0];unloads+=calls[1]
        sessions.append(dict(party=party,member=member,inputs=inputs,before=world(save),after=world(after),log=log,recalculations=calls[2],unread=len(feed)))
    entries=[entry for session in sessions for entry in session['log']]
    assert confirms>100 and unloads>5 and any(entry[1] and entry[5] for entry in entries) and sum(entry[4]>0 for entry in entries)>200 and {entry[0] for entry in entries}=={0,1,2}

    fixture=dict(catalog=catalog,cases=cases,sessions=sessions)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_MENU_EQUIP_EXPORTED cases={len(cases)} sessions={len(sessions)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-menu-equip-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-equip-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_MENU_EQUIP_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_EQUIP_PASS' in line))
    print(f'XENO_RETAIL_MENU_EQUIP_PASS cases={len(cases)} characters=11 unloads={sum(case["unloaded"] for case in cases)} cancels={sum(case["cancel"] for case in cases)} sessions={len(sessions)} frames={frames} confirms={confirms} session_unloads={unloads} list=801de5cc preview=801dfb68 confirm=801df0d4 cancel=801df890 unload=801e0434 loop=801e05d0')

if __name__=='__main__':
    main()
