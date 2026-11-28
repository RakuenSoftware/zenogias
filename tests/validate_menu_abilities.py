# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native Abilities and deathblow lists with the owned US menu program.

Runs the original table loader 801c72bc (codes 2 and 4) over the menu table
archive to establish which members the screens read, the field heal 801e35bc
for every character and cell, the list build 801dc3d8 in mode 0, the learning
percentage 801e1418 on the requirement table that loader produced, the row
build 801e1ac8, and the two loops on scripted input codes: 801ddf24 in mode 0
(with 801dc3d8, 801dd790, 801e35bc and 801d9704 running inside it) and
801e20c8. Only presentation callees are stubbed and the pad read 801c7bf4 is
replaced by the script. The Gear modes of 801ddf24 are not exercised.
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from tests.menu_catalog import menu_catalog
from oracle.containers import parts as container_parts
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_S0,UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S7

BASE,SAVE,SIZE=0x801c5000,0x8006d634,0x2400
WORK,TABLES,PARTY,S428,S430,S438,S444,HEAP,BLOCKS,REQUIREMENTS=0x80180000,0x80182000,0x80182400,0x80183000,0x80184000,0x80188000,0x8018c000,0x80190000,0x80100000,0x80120000
STACK,RETURN=0x801fe000,0x801ff000
ABILITIES,ADVANCED=0x16c0,0x22b6
FIELDS=dict(Hp=(0x4c,'H'),MaxHp=(0x4e,'H'),Ep=(0x50,'H'),MaxEp=(0x52,'H'),Ether=(0x5b,'B'))
STUB=struct.pack('<2I',0x03e00008,0x00001021)
ALLOC=struct.pack('<3I',0x3c020000|(HEAP>>16),0x03e00008,0x34420000|(HEAP&0xffff))
P=lambda address:address&0x1fffffff
RECORD=lambda character:0x26c+character*0xa4
# A technique block is 22 attack rows and 16 ether rows of 0x28 bytes; the packed members carry a few stray bytes after them.
ROWS=0x370+16*0x28

def typed(save,character):
    state={name:struct.unpack_from('<'+encoding,save,RECORD(character)+offset)[0] for name,(offset,encoding) in FIELDS.items()}
    state.update(Abilities0=struct.unpack_from('<H',save,ABILITIES+character*0x20)[0],Abilities1=struct.unpack_from('<H',save,ABILITIES+character*0x20+2)[0],
                 Proficiency=list(struct.unpack_from('<7H',save,RECORD(character)+0x90)))
    return state
def world(save):return dict(characters=[typed(save,character) for character in range(11)],advanced=bool(struct.unpack_from('<H',save,ADVANCED)[0]&0x4000))
def only_resources(before,after):
    """Nothing but the HP and EP words of the character records may differ."""
    expected=bytearray(before)
    for character in range(11):
        for offset in (0x4c,0x50):expected[RECORD(character)+offset:RECORD(character)+offset+2]=after[RECORD(character)+offset:RECORD(character)+offset+2]
    return bytes(expected)==bytes(after)

def machine(overlay,blocks,requirements,real,ranges):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    for low,high in ranges:
        for address in range(low,high,4):
            word=struct.unpack_from('<I',overlay,address-BASE)[0]
            if word>>26!=3:continue
            target=(word&0x3ffffff)<<2|0x80000000
            if target not in real:cpu.mem_write(P(target),ALLOC if target==0x80031bdc else STUB)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
    for offset,pointer in ((0x330,TABLES),(0x33c,PARTY),(0x428,S428),(0x430,S430),(0x438,S438),(0x444,S444)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
    for character,block in enumerate(blocks):cpu.mem_write(P(BLOCKS+character*0x1000),block);cpu.mem_write(P(TABLES+0x20+character*4),struct.pack('<I',BLOCKS+character*0x1000))
    cpu.mem_write(P(REQUIREMENTS),requirements);cpu.mem_write(P(S438+0x2578),struct.pack('<I',REQUIREMENTS))
    return cpu
def call(cpu,function,*arguments,stack=(),count=40000000):
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
    for index,value in enumerate(stack):cpu.mem_write(P(STACK+0x10+index*4),struct.pack('<I',value))
    cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
    cpu.emu_start(function,RETURN,count=count);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN,hex(cpu.reg_read(UC_MIPS_REG_PC))
    return cpu.reg_read(UC_MIPS_REG_V0)

def loaded(overlay,executable,archive,code,party):
    """801c72bc(code) with the executable's own member unpacker (80032e88) and pointer fix-up (8003342c); the file read
    800295d8 delivers the menu table archive and the allocator 80031bdc is a bump allocator. Returns the machine."""
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(P(load),executable[2048:2048+size]);cpu.mem_write(P(BASE),overlay)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
    for offset,pointer in ((0x330,TABLES),(0x33c,PARTY),(0x430,S430),(0x438,S438)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
    cpu.mem_write(P(PARTY+0x30),bytes(party))
    allowed=((0x801c72bc,0x801c7b0c),(0x80032e88,0x80032f54),(0x8003342c,0x80033474));heap=[0x80100000]
    def hook(emulator,address,size,_):
        if address==RETURN or any(low<=address<high for low,high in allowed):return
        result=0
        if address==0x80031bdc:result=heap[0];heap[0]+=(emulator.reg_read(UC_MIPS_REG_A0)+0x13)&~3
        elif address==0x800295d8:emulator.mem_write(P(emulator.reg_read(UC_MIPS_REG_A1)),archive)
        elif address==0x800288ec:result=len(archive)
        emulator.reg_write(UC_MIPS_REG_V0,result);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,hook);call(cpu,0x801c72bc,code);assert heap[0]<0x80180000
    return cpu

def main():
    root=Path(__file__).resolve().parents[1]
    image=str(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin')
    with XenogearsDisc(image) as disc:
        overlay=disc.file(disc.dirs[16]+3);archive=disc.file(disc.dirs[16]);tables=container_parts(archive);executable=disc.executable()
        kernel=disc.file(disc.dirs[16]+1)[:SIZE].ljust(SIZE,b'\0');result_table=unpack(container_parts(disc.file(disc.dirs[18]))[0]);catalog=menu_catalog(image)['main_menu']
    generator=random.Random(0x4142494c)
    word=lambda cpu,address:struct.unpack('<I',cpu.mem_read(P(address),4))[0]

    # 801c72bc: code 4 (the deathblow list, 801e1014) loads the party's technique blocks and the requirement table
    # [work+0x438]+0x2578; code 2 (the Abilities list, 801dc1d4) the blocks and the ether descriptions [work+0x430]+0x1080.
    blocks=[unpack(tables[3+character]) for character in range(11)];requirements=None
    for party in ((0,1,2),(3,4,5),(6,7,8),(9,10,0xff)):
        cpu=loaded(overlay,executable,archive,4,party);got=bytes(cpu.mem_read(P(word(cpu,S438+0x2578)),len(unpack(tables[43]))))
        assert got==unpack(tables[43]) and got==result_table,'The requirement table is not table member 43.'
        requirements=got
        for character in party:
            if character!=0xff:assert bytes(cpu.mem_read(P(word(cpu,TABLES+0x20+character*4)),ROWS))==blocks[character][:ROWS],character
        cpu=loaded(overlay,executable,archive,2,party);text=unpack(tables[15])
        assert bytes(cpu.mem_read(P(word(cpu,S430+0x1080)),len(text)))==text,'The ether descriptions are not table member 15.'
        for character in party:
            if character!=0xff:assert bytes(cpu.mem_read(P(word(cpu,TABLES+0x20+character*4)),ROWS))==blocks[character][:ROWS],character

    def dress(save):
        """Random resources, ether stats, masks and proficiencies for all eleven records."""
        for character in range(11):
            maximum=generator.randrange(1,1000);hp=generator.choice((maximum,maximum,generator.randrange(maximum+1),generator.randrange(maximum+1),generator.randrange(maximum+1),generator.randrange(1000)))
            struct.pack_into('<4H',save,RECORD(character)+0x4c,hp,maximum,generator.choice((0,1,2,3,4,5,6,8,12,40)),generator.randrange(100))
            save[RECORD(character)+0x5b]=generator.choice((0,1,5,12,30,60,200,255))
            usable=catalog['EtherUsable'][character];learned=generator.randrange(65536)
            # The field-usable cells are learned more often than chance.
            for cell in range(12):
                if usable>>cell&1 and generator.random()<0.8:learned|=0x8000>>cell
            struct.pack_into('<2H',save,ABILITIES+character*0x20,generator.randrange(65536),learned)
            for index in range(7):struct.pack_into('<H',save,RECORD(character)+0x90+index*2,generator.choice((0,generator.randrange(1,60),generator.randrange(1,500),generator.randrange(65536))))
        struct.pack_into('<H',save,ADVANCED,generator.choice((0,0x4000,0xbfff,0xffff)))

    # 801e35bc(work+0x330 block, caster, target, cell, [sp+0x10]=0): every character and cell.
    heals=[];cpu=machine(overlay,blocks,requirements,set(),[(0x801e35bc,0x801e36d4)])
    for caster in range(11):
        for cell in range(12):
            power=blocks[caster][cell*0x28+0x11];assert power==catalog['Ethers'][caster][cell]['Power']
            for trial in range(12):
                save=bytearray(kernel);dress(save);target=generator.randrange(11)
                if trial%3==0:struct.pack_into('<2H',save,RECORD(target)+0x4c,generator.randrange(65536),generator.randrange(65536))
                cpu.mem_write(P(SAVE),bytes(save));call(cpu,0x801e35bc,TABLES,caster,target,cell,stack=(0,));after=bytes(cpu.mem_read(P(SAVE),SIZE))
                expected=bytearray(save);expected[RECORD(target)+0x4c:RECORD(target)+0x4e]=after[RECORD(target)+0x4c:RECORD(target)+0x4e];assert bytes(expected)==after,(caster,cell)
                heals.append(dict(caster=caster,target=target,cell=cell,before=world(save),after=world(after)))
    # The original multiplies by the attack row's byte, which differs from the ether row's own for these field ethers.
    assert [(caster,cell,blocks[caster][cell*0x28+0x11],blocks[caster][0x370+cell*0x28+0x11]) for caster in range(11) for cell in range(12) if catalog['EtherUsable'][caster]>>cell&1]==[(0,1,5,5),(2,0,5,6),(4,1,5,10),(4,2,6,10),(7,0,5,8),(9,0,5,6)]

    # 801dc3d8(slot, 0): the twelve flag bytes at [work+0x430]+0x1084.
    lists=[];cpu=machine(overlay,blocks,requirements,{0x801dc3d8,0x801c8640,0x801c865c},[(0x801dc3d8,0x801dce60)])
    for trial in range(int(next((argument[8:] for argument in sys.argv if argument.startswith('--lists=')),1100))):
        save=bytearray(kernel);dress(save);character=trial%11;slot=generator.randrange(3);party=[0xff]*3;party[slot]=character
        cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party));cpu.mem_write(P(S430+0x1084),b'\xee'*12)
        call(cpu,0x801dc3d8,slot,0);assert bytes(cpu.mem_read(P(SAVE),SIZE))==bytes(save),trial
        lists.append(dict(character=character,state=world(save),flags=list(cpu.mem_read(P(S430+0x1084),12))))
    assert {flag for case in lists for flag in case['flags']}=={0,1,0x81}

    # 801e1418(slot, row) on the loaded requirement table, and the rows 801e1ac8 hands to its draw routine 801e1544.
    progress=[];cpu=machine(overlay,blocks,requirements,set(),[(0x801e1418,0x801e1544)])
    for trial in range(int(next((argument[11:] for argument in sys.argv if argument.startswith('--progress=')),4400))):
        save=bytearray(kernel);dress(save);character=trial%11;slot=generator.randrange(3);party=[0xff]*3;party[slot]=character;row=generator.randrange(13)
        if trial%4==0:
            # Proficiencies around the requirements, where the percentage moves.
            for index,requirement in enumerate(catalog['Deathblows'][character]['Requirements'][row]):
                if requirement not in (0,0xffff):struct.pack_into('<H',save,RECORD(character)+0x90+index*2,max(0,requirement*generator.choice((30,49,50,51,75,99,100,101,160))//100+generator.randrange(-1,2)))
        cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party))
        percent=call(cpu,0x801e1418,slot,row);assert bytes(cpu.mem_read(P(SAVE),SIZE))==bytes(save),trial
        progress.append(dict(character=character,row=row,state=world(save),percent=percent))
    assert {case['percent'] for case in progress}>={0,49,50,100} and any(case['percent'] and case['row']>=7 for case in progress)
    rows=[];cpu=machine(overlay,blocks,requirements,{0x801e1ac8,0x801e1418,0x801c8640},[(0x801e1ac8,0x801e20c8)]);drawn=[];costs=[]
    def row_hook(emulator,address,size,_):
        if address==0x801e1544:drawn.append([emulator.reg_read(UC_MIPS_REG_A0),emulator.reg_read(UC_MIPS_REG_A1),emulator.reg_read(UC_MIPS_REG_A3)])
        else:costs.append(emulator.reg_read(UC_MIPS_REG_V0)&0xff)
    # 801e1c7c stores the AP glyph of a shown row: 0x0f is the blank, a cost is 0x10 + AP.
    for address in (0x801e1544,0x801e1c7c):cpu.hook_add(UC_HOOK_CODE,row_hook,begin=address,end=address)
    for trial in range(int(next((argument[7:] for argument in sys.argv if argument.startswith('--rows=')),330))):
        save=bytearray(kernel);dress(save);character=trial%11;slot=generator.randrange(3);party=[0xff]*3;party[slot]=character
        if trial%2:
            for index in range(7):struct.pack_into('<H',save,RECORD(character)+0x90+index*2,generator.randrange(20,400))
        cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party));del drawn[:];del costs[:]
        call(cpu,0x801e1ac8,slot);assert bytes(cpu.mem_read(P(SAVE),SIZE))==bytes(save) and [entry[0] for entry in drawn]==list(range(13)),trial
        shown=iter(costs);listed=[]
        for row,state,percent in drawn:
            cost=next(shown) if state else 0x0f
            listed.append([state,cost-0x10 if cost!=0x0f else -1,percent if state==2 else 0])
        assert next(shown,None) is None
        rows.append(dict(character=character,state=world(save),rows=listed))
    assert {entry[0] for case in rows for entry in case['rows']}=={0,1,2} and any(entry[0]==1 and entry[1]>=0 for case in rows for entry in case['rows'])

    # 801ddf24(slot, transition, 0): the whole Abilities screen.
    real={0x801ddf24,0x801dc3d8,0x801dd790,0x801e35bc,0x801d9704,0x801c8640,0x801c865c}
    ranges=[(0x801ddf24,0x801de29c),(0x801dc3d8,0x801dce60),(0x801dd790,0x801ddf24),(0x801e35bc,0x801e36d4),(0x801d9704,0x801d9808)]
    healers=[(character,cell) for character in range(11) for cell in range(12) if catalog['EtherUsable'][character]>>cell&1]
    sessions=[];frames=0;sounds=[]
    for trial in range(int(next((argument[9:] for argument in sys.argv if argument.startswith('--trials=')),240))):
        save=bytearray(kernel);dress(save);healer,cell=healers[trial%len(healers)]
        party=generator.sample([character for character in range(11) if character!=healer],generator.choice((0,1,2,2)));party.insert(generator.randrange(len(party)+1),healer)
        if trial%4==3:
            # Enough EP for several uses, and wounded members.
            struct.pack_into('<H',save,RECORD(healer)+0x50,generator.randrange(8,30));save[RECORD(healer)+0x5b]=generator.choice((1,5,30))
            struct.pack_into('<H',save,ABILITIES+healer*0x20+2,0xffff)
            for character in party:struct.pack_into('<2H',save,RECORD(character)+0x4c,generator.randrange(1,40),generator.randrange(40,999))
        transition=trial&1;member=0 if transition else generator.randrange(len(party));party+=[0xff]*(3-len(party))
        inputs=[]
        while len(inputs)<generator.randrange(30,260):
            roll=generator.random()
            if roll<0.2:
                # A whole visit: reach the healer's list and cell, confirm, act in the target window.
                inputs+=[2]*11+[0]*cell+[4]+[generator.choice((1,3,4,4,4,4,0,2,8,9,10)) for _ in range(generator.randrange(0,12))]+[generator.choice((5,5,4,8))]
            elif roll<0.3:inputs+=[generator.choice((9,10))]*generator.randrange(1,4)
            else:inputs.append(generator.choice((0,0,1,1,2,3,4,4,4,6,7,8,9,10,12)+((5,) if generator.random()<0.05 else ())))
        cpu=machine(overlay,blocks,requirements,real,ranges);cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(PARTY+0x30),bytes(party));cpu.mem_write(P(WORK+0x4dc),bytes((0,)))
        feed=list(inputs);log=[];heard=[]
        def hook(emulator,address,size,_,feed=feed,log=log,heard=heard):
            if address==0x801c7bf4:
                emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)));caller=emulator.reg_read(UC_MIPS_REG_RA)
                # The closing use window (801dde98) and the opening transition (801de0e4) each read the pad once more.
                if caller==0x801ddea0:log.append([2])
                elif caller==0x801de0ec:log.append([3])
                else:assert caller in (0x801ddf9c,0x801dd968),hex(caller)
            # A list frame after its rebuild: slot, cell and the twelve flags. A use frame: the target slot.
            elif address==0x801ddfb8:log.append([0,emulator.reg_read(UC_MIPS_REG_S2)&0xff,emulator.reg_read(UC_MIPS_REG_S1)]+list(emulator.mem_read(P(S430+0x1084),12)))
            elif address==0x801dd9a4:log.append([1,emulator.reg_read(UC_MIPS_REG_S7)&0xff])
            elif address==0x801c8574:heard.append(emulator.reg_read(UC_MIPS_REG_A0))
        for address in (0x801c7bf4,0x801ddfb8,0x801dd9a4,0x801c8574):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        call(cpu,0x801ddf24,member,transition,0);after=bytes(cpu.mem_read(P(SAVE),SIZE));assert only_resources(save,after),trial
        assert cpu.mem_read(P(WORK+0x4dc),1)[0]==0 and set(heard)<={4,0x37},trial
        frames+=len(log);sounds+=heard
        sessions.append(dict(party=party,member=member,inputs=inputs,before=world(save),after=world(after),log=log,sounds=heard,unread=len(feed)))
    entries=[entry for session in sessions for entry in session['log']]
    assert sounds.count(0x37)>150 and sounds.count(4)>60 and sum(entry[0]==2 for entry in entries)>150 and {entry[1] for entry in entries if entry[0]==1}=={0,1,2} and {entry[2] for entry in entries if entry[0]==0}==set(range(12))

    # A whole-party ether heals several members for one charge.
    assert any(session['sounds'].count(0x37)==1 and sum(before['Hp']!=after['Hp'] for before,after in zip(session['before']['characters'],session['after']['characters']))>1 for session in sessions)
    # 801e20c8(slot): the deathblow list's loop; its row build is compared above.
    skills=[];refusals=0
    for trial in range(int(next((argument[9:] for argument in sys.argv if argument.startswith('--skills=')),160))):
        party=generator.sample(range(11),generator.choice((1,2,3,3)))
        if trial%3==0 and not {7,8}&set(party):party[generator.randrange(len(party))]=generator.choice((7,8))
        member=generator.randrange(len(party));party+=[0xff]*(3-len(party))
        inputs=[generator.choice((0,1,2,3,4,6,7,8,9,9,9,10,10,10,12)+((5,) if generator.random()<0.1 else ())) for _ in range(generator.randrange(1,40))]
        cpu=machine(overlay,blocks,requirements,{0x801e20c8,0x801d9704},[(0x801e20c8,0x801e2250),(0x801d9704,0x801d9808)]);cpu.mem_write(P(SAVE),kernel);cpu.mem_write(P(PARTY+0x30),bytes(party))
        feed=list(inputs);log=[];heard=[];built=[]
        def hook(emulator,address,size,_,feed=feed,log=log,heard=heard,built=built):
            if address==0x801c7bf4:emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)));log.append(emulator.reg_read(UC_MIPS_REG_S0)&0xff)
            elif address==0x801e1ac8:built.append(emulator.reg_read(UC_MIPS_REG_A0)&0xff)
            elif address==0x801c8574:heard.append(emulator.reg_read(UC_MIPS_REG_A0))
        for address in (0x801c7bf4,0x801e1ac8,0x801c8574):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        assert call(cpu,0x801e20c8,member)==1 and bytes(cpu.mem_read(P(SAVE),SIZE))==kernel,trial
        refused=party[member] in (7,8);assert heard==([4] if refused else []) and (not log)==refused and all(party[slot] not in (7,8,0xff) for slot in log),trial
        # The rows are rebuilt exactly when the slot on show changes.
        assert built==[slot for index,slot in enumerate(log) if index==0 or slot!=log[index-1]],trial
        refusals+=refused;skills.append(dict(party=party,member=member,inputs=inputs,log=log,refused=refused,unread=len(feed)))
    assert refusals>5 and any(len(set(session['log']))>1 for session in skills)

    fixture=dict(heals=heals,lists=lists,progress=progress,rows=rows,sessions=sessions,skills=skills)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_MENU_ABILITIES_EXPORTED heals={len(heals)} sessions={len(sessions)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-menu-abilities-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-ability-cases='+str(path),'--disc-image='+image],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_MENU_ABILITIES_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_ABILITIES_PASS' in line))
    print(f'XENO_RETAIL_MENU_ABILITIES_PASS loader=801c72bc requirement_member=43 heals={len(heals)} lists={len(lists)} progress={len(progress)} rows={len(rows)} sessions={len(sessions)} frames={frames} uses={sounds.count(0x37)} refusals={sounds.count(4)} '
          f'skills={len(skills)} skill_refusals={refusals} heal=801e35bc list=801dc3d8 use=801dd790 loop=801ddf24 percent=801e1418 rows=801e1ac8 skills_loop=801e20c8')

if __name__=='__main__':
    main()
