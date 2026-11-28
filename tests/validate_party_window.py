# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native battle party window parts with the retail per-frame HUD routines.

Bounded retail routines run offline as the oracle; the game receives typed state, never these instructions:

* 800742a0  party rows for each dirty slot: 80073380 (AP stock or fuel digits), 80072f38 (HP digits and shade
            level), then 80072da8 (mounted Gear HP) or 80072a9c (on-foot HP / maximum); 80072938 shades the HP prims
* 80075168  the AP stock / fuel bar (POLY_G4 at work+740h), chosen by the slot selector byte work+853dh+slot*1e4h
* 80075938  the Time gauge of each idle slot and the command-area gauge of the acting slot (POLY_GT4 at work+5a0h)
* 80073538  the idle "Time" label and gauge frame of each filled slot (state byte work2+90h+slot = 0)
* 8007fbe0  the AP divider marks of the attack page (LINE_F2 at work+908h), table 800c3202

Glyph draws (80076a10 at scale 1000h, 80076a6c at scale 800h) are hooked and return one prim per glyph.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

BASE=0x8006faf0
ENTITY=0x800ccce8
WORK=0x80170000   # *800c3ea4
WORK2=0x80158000  # *800d2d28
STATE=0x80150000  # *800c3eac
BUFFER=0x800ccb34
KERNEL=(0x80043c24,0x80043bfc,0x80043b48)
FORBIDDEN=(0x80025fa8,0x800765c4,0x80076710)
SCOPES={0x800742a0:(0x800742a0,0x800743a4),0x80072f38:(0x80072f38,0x80073380),0x80073380:(0x80073380,0x80073538),0x80072a9c:(0x80072a9c,0x80072da8),
        0x80072da8:(0x80072da8,0x80072f38),0x8008aaa0:(0x8008aaa0,0x8008ab4c),0x80073538:(0x80073538,0x80073a58),0x80075168:(0x80075168,0x80075938),0x8007fbe0:(0x8007fbe0,0x8007fce8),0x80075938:(0x80075938,0x80076418)}
TEXTURE=dict(u=0x45,v=0x30,cluts=[0x1111,0x2222,0x3333,0x4444])  # work+a244h, +a248h, +a2ach, +a2b0h, +a2b2h, +a2aeh: loaded data, any value
HOOKED=(0x80076a10,0x80076a6c,0x80072938,0x80076c34)+KERNEL+FORBIDDEN


def verify_scope(overlay):
    """Every call made by an emulated routine is either another emulated routine or a hooked draw."""
    for start,end in SCOPES.values():
        for address in range(start,end,4):
            word=struct.unpack_from('<I',overlay,address-BASE)[0]
            if word>>26==3:
                target=((address+4)&0xf0000000)|((word&0x3ffffff)<<2)
                assert target in SCOPES or target in HOOKED,(hex(address),hex(target))


class Machine:
    def __init__(self,overlay):
        from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
        from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_SP
        self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000);self.overlay=overlay
        self.a=(UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3);self.ra,self.pc,self.v0,self.sp=UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_SP
        self.draws=[];self.shades=[];self.shadows=[]
        def back(cpu,value=0):cpu.reg_write(self.v0,value);cpu.reg_write(self.pc,cpu.reg_read(self.ra))
        def draw(cpu,address,size,data):
            glyph,prim,x,y=(cpu.reg_read(register) for register in self.a)
            self.draws.append(dict(glyph=glyph&0xffff,prim=prim,x=struct.unpack('<h',struct.pack('<H',x&0xffff))[0],y=struct.unpack('<h',struct.pack('<H',y&0xffff))[0],scale=0x1000 if address==0x80076a10 else 0x800));back(cpu,1)
        def shade(cpu,address,size,data):
            self.shades.append(tuple(cpu.reg_read(register) for register in self.a));back(cpu)
        def shadow(cpu,address,size,data):
            self.shadows.append(cpu.reg_read(self.a[0]));back(cpu)
        def kernel(cpu,address,size,data):back(cpu)
        def forbidden(cpu,address,size,data):raise AssertionError('retail left the converted path at '+hex(address))
        for address in (0x80076a10,0x80076a6c):self.cpu.hook_add(UC_HOOK_CODE,draw,begin=address,end=address)
        self.cpu.hook_add(UC_HOOK_CODE,shade,begin=0x80072938,end=0x80072938)
        self.cpu.hook_add(UC_HOOK_CODE,shadow,begin=0x80076c34,end=0x80076c34)
        for address in KERNEL:self.cpu.hook_add(UC_HOOK_CODE,kernel,begin=address,end=address)
        for address in FORBIDDEN:self.cpu.hook_add(UC_HOOK_CODE,forbidden,begin=address,end=address)

    def reset(self,layout,buffer):
        self.write(0,bytes(0x200000));self.write(BASE,self.overlay)
        self.number(0x800c3ea4,WORK);self.number(0x800d2d28,WORK2);self.number(0x800c3eac,STATE)
        self.number(0x800d3280,layout,'B');self.number(BUFFER,buffer,'B');self.draws.clear();self.shades.clear();self.shadows.clear()

    def write(self,address,data):self.cpu.mem_write(address&0x1fffffff,bytes(data))
    def number(self,address,value,encoding='I'):self.write(address,struct.pack('<'+encoding,value&{'I':0xffffffff,'H':0xffff,'B':0xff}[encoding]))
    def read(self,address,encoding):return struct.unpack('<'+encoding,self.cpu.mem_read(address&0x1fffffff,struct.calcsize(encoding)))[0]
    def call(self,address,*arguments):
        for register,value in zip(self.a,arguments):self.cpu.reg_write(register,value)
        self.cpu.reg_write(self.sp,0x801fe000);self.cpu.reg_write(self.ra,0x801ff000)
        self.cpu.emu_start(address,0x801ff000,count=400000);assert self.cpu.reg_read(self.pc)==0x801ff000,hex(self.cpu.reg_read(self.pc))


def selector_address(slot):return WORK+0x853d+slot*0x1e4


def rows(machine):
    """800742a0 for one dirty slot: AP/fuel digits (pool +6008h), HP digits (pool +3a88h) and their 80072938 shade."""
    cases=[]
    foot=((0,100),(5,100),(12,100),(13,100),(25,100),(26,100),(99,999),(100,999),(105,999),(999,999),(1000,2000),(1099,1100),(25600,30000),(25699,30000),(32767,32767),(7,0))
    gear=((1234,5000),(0,5000),(625,5000),(626,5000),(1250,5000),(1251,5000),(99999,99999),(123456,200000),(5,0))
    points=((0,0),(1,1),(9,45),(10,999),(28,1000),(99,32767),(255,1200))
    for layout in range(3):
        for slot in range(layout+1):
            for mounted in (0,1,2):
                for selector in (1,2,0):
                    for index,(hp,maximum) in enumerate(foot if mounted==0 else gear):
                        ap,fuel=points[(index+slot+selector)%len(points)]
                        for buffer in (0,1) if index<2 else (index&1,):
                            machine.reset(layout,buffer);entity=ENTITY+slot*0x170
                            machine.number(WORK2+0x7c+slot,1,'B');machine.number(0x800d32a1+slot*8,mounted,'B');machine.number(0x800d32a0+slot*8,ap,'B')
                            machine.number(selector_address(slot),selector,'B');machine.number(entity+0xdc,fuel,'H')
                            if mounted:machine.number(entity+0x104,hp);machine.number(entity+0x108,maximum)
                            else:machine.number(entity+0x4c,hp,'H');machine.number(entity+0x4e,maximum,'H')
                            machine.call(0x800742a0)
                            hp_pool=WORK+0x3a88+slot*0xc80;point_pool=WORK+0x6008+slot*0x140
                            assert len(machine.shades)<=1
                            level,start,end=(machine.shades[0][3]&0xff,machine.shades[0][1],machine.shades[0][2]) if machine.shades else (0,0,0)
                            if machine.shades:assert machine.shades[0][0]==hp_pool
                            glyphs=[];hp_index=0;point_index=0
                            for draw in machine.draws:
                                assert draw['scale']==0x1000
                                if draw['prim']==hp_pool+hp_index*80:
                                    glyphs.append([draw['glyph'],draw['x'],draw['y'],level if start<=hp_index<end else 0]);hp_index+=1
                                else:
                                    assert draw['prim']==point_pool+point_index*80,(hex(draw['prim']),slot);glyphs.append([draw['glyph'],draw['x'],draw['y'],0]);point_index+=1
                            assert machine.read(WORK2+0xe0+slot*4,'I')==hp_index and machine.read(WORK2+0xec+slot*4,'I')==point_index
                            assert machine.read(WORK2+0x93+slot,'B')==buffer and machine.read(WORK2+0x99+slot,'B')==buffer and machine.read(WORK2+0x7c+slot,'B')==0
                            cases.append(dict(layout=layout,slot=slot,mounted=mounted,selector=selector,hp=hp,max_hp=maximum,ap_stock=ap,fuel=fuel,glyphs=glyphs))
    return cases


def bars(machine):
    """80075168 builds one POLY_G4 per slot at work+740h+(2*slot+buffer)*24h from the selector byte."""
    cases=[]
    values=((0,0,1200),(1,299,1200),(14,300,1200),(28,149,1200),(27,150,1200),(5,1200,1200),(255,2400,1200),(2,1,65535),(3,65535,65535),(4,65535,1),(6,32767,7))
    for layout in range(3):
        for buffer in (0,1):
            for index,(ap,fuel,capacity) in enumerate(values):
                selectors=((1,2,0),(2,1,2),(0,0,1),(2,2,2),(1,1,1),(3,2,1))[(index+layout)%6]
                machine.reset(layout,buffer);slots=[]
                for slot in range(3):
                    entity=ENTITY+slot*0x170;machine.number(selector_address(slot),selectors[slot],'B')
                    machine.number(0x800d32a0+slot*8,(ap+slot)&0xff,'B');machine.number(entity+0xdc,fuel,'H');machine.number(entity+0xde,capacity,'H')
                machine.call(0x80075168)
                for slot in range(3):
                    prim=WORK+0x740+(2*slot+buffer)*0x24;raw=bytes(machine.cpu.mem_read(prim&0x1fffffff,0x24))
                    other=WORK+0x740+(2*slot+(1-buffer))*0x24;assert bytes(machine.cpu.mem_read(other&0x1fffffff,0x24))==bytes(0x24)
                    if raw==bytes(0x24):bar=None
                    else:
                        x0,y0=struct.unpack_from('<hh',raw,8);x1,y1=struct.unpack_from('<hh',raw,0x10);x2,y2=struct.unpack_from('<hh',raw,0x18);x3,y3=struct.unpack_from('<hh',raw,0x20)
                        assert (x2,x3,y1,y3)==(x0,x1,y0,y2) and raw[0x14:0x17]==bytes(3) and raw[0x1c:0x1f]==bytes(3) and raw[0:4]==bytes(4) and raw[7]==0 and raw[0xf]==0
                        bar=[x0,y0,x1,y2,raw[4]<<16|raw[5]<<8|raw[6],raw[0xc]<<16|raw[0xd]<<8|raw[0xe]]
                    cases.append(dict(layout=layout,slot=slot,selector=selectors[slot],ap_stock=(ap+slot)&0xff,fuel=fuel,capacity=capacity,bar=bar))
    return cases


def markers(machine):
    """80073538 with every slot idle (state 0) or past the animation states (4): glyphs into pool +2e08h+slot*320h."""
    cases=[]
    for layout in range(3):
        for mask in range(8):
            for state in (0,4):
                machine.reset(layout,mask&1)
                for slot in range(3):
                    machine.number(0x800c3eb6+slot*0x1c,0 if mask>>slot&1 else 0x7f,'B');machine.number(WORK2+0x90+slot,state if slot!=1 else 0,'B');machine.number(WORK2+0x74+slot,9,'B')
                machine.call(0x80073538)
                shadows=set(machine.shadows)
                for slot in range(3):
                    pool=WORK+0x2e08+slot*0x320;sprites=[]
                    for draw in machine.draws:
                        if pool<=draw['prim']<pool+0x320:
                            index=(draw['prim']-pool)//80;assert draw['prim']==pool+index*80
                            shadow=pool+index*80+(mask&1)*40 in shadows;assert pool+index*80+(1-(mask&1))*40 not in shadows
                            sprites.append([draw['glyph'],draw['x'],draw['y'],draw['scale'],int(shadow)])
                    filled=bool(mask>>slot&1);slot_state=state if slot!=1 else 0
                    assert machine.read(WORK2+0x74+slot,'B')==(len(sprites) if filled and slot_state==0 else 9)
                    if filled and slot_state==0:assert machine.read(WORK2+0x84+slot,'B')==(mask&1) and machine.read(WORK2+0xcc+slot,'B')==1
                    cases.append(dict(layout=layout,slot=slot,filled=filled,state=slot_state,sprites=sprites))
                assert len(shadows)==sum(1 for case in cases[-3:] for sprite in case['sprites'] if sprite[4])
    return cases


def gauges(machine):
    """80075938: the Time gauge (POLY_GT4 at work+5a0h+(2*slot+buffer)*34h) of an idle slot, or the command-area gauge
    (prim 6+buffer) of a slot whose state byte work2+90h+slot is not 0; one filled slot per case."""
    cases=[]
    readiness=((100,100),(0,100),(50,100),(37,80),(120,100),(-5,100),(1,3),(30000,1),(-30000,7),(0,-100))
    points=((500,1200),(0,1200),(1200,1200),(2400,1200),(1,65535),(65535,65535))
    for layout in range(3):
        for slot in range(3):
            for state in (0,3):
                for mounted,character in ((0,0),(1,0),(2,3),(2,7)):
                    for index,(current,saved) in enumerate(readiness):
                        fuel,capacity=points[index%len(points)]
                        status=((0,0,0),(0x1000,0,0),(0,0x8000,0),(0x1000,0,0x8000),(0xefff,0x7fff,0x7fff))[index%5]
                        buffer=index&1;machine.reset(layout,buffer);entity=ENTITY+slot*0x170
                        machine.number(WORK+0xa244,TEXTURE['u'],'B');machine.number(WORK+0xa248,TEXTURE['v'],'B')
                        for offset,value in zip((0xa2ac,0xa2b0,0xa2b2,0xa2ae),TEXTURE['cluts']):machine.number(WORK+offset,value,'H')
                        for other in range(3):machine.number(0x800c3eb6+other*0x1c,0 if other==slot else 0x7f,'B');machine.number(0x800d2d24+other,character if other==slot else 0x7f,'B')
                        machine.number(WORK2+0x90+slot,state,'B');machine.number(WORK2+0xcb,index%3==0,'B');machine.number(WORK2+0x7f+slot,1,'B')
                        machine.number(0x800d2e06+slot*2,current,'H');machine.number(0x800d2df0+slot*2,saved,'H');machine.number(0x800d32a1+slot*8,mounted,'B')
                        machine.number(entity+0xdc,fuel,'H');machine.number(entity+0xde,capacity,'H');machine.number(entity+0x7c,status[0],'H');machine.number(entity+0x84,status[1],'H');machine.number(entity+0x86,status[2],'H')
                        machine.call(0x80075938)
                        def quad(index):
                            raw=bytes(machine.cpu.mem_read((WORK+0x5a0+index*0x34)&0x1fffffff,0x34))
                            if raw==bytes(0x34):return None
                            return dict(xy=[value for offset in (8,0x14,0x20,0x2c) for value in struct.unpack_from('<hh',raw,offset)],uv=[raw[offset+part] for offset in (0xc,0x18,0x24,0x30) for part in (0,1)],clut=struct.unpack_from('<H',raw,0xe)[0])
                        quads=[quad(index) for index in range(8)]
                        horizontal=quads[2*slot+buffer];vertical=quads[6+buffer]
                        assert all(quads[index] is None for index in range(8) if index not in (2*slot+buffer,6+buffer)),(slot,buffer)
                        cases.append(dict(layout=layout,slot=slot,state=state,mounted=mounted,character=character,readiness=current,saved=saved,fuel=fuel,capacity=capacity,
                                          status7c=status[0],status84=status[1],status86=status[2],ready_flag=machine.read(WORK2+0xcb,'B'),horizontal=horizontal,vertical=vertical,
                                          shown=machine.read(WORK2+0x7f+slot,'B'),command_shown=machine.read(WORK2+0x82,'B')))
    return cases


def marks(machine):
    """8007fbe0(total, remaining): count -> work2+97h, buffer -> +98h, LINE_F2 rows at work+908h+(2i+buffer)*10h."""
    cases=[]
    for total in range(1,8):
        for remaining in range(total+1):
            for buffer in (0,1):
                machine.reset(0,buffer);machine.call(0x8007fbe0,total,remaining)
                count=machine.read(WORK2+0x97,'B');assert machine.read(WORK2+0x98,'B')==buffer
                built=[]
                for index in range(8):
                    raw=bytes(machine.cpu.mem_read((WORK+0x908+(2*index+buffer)*16)&0x1fffffff,16))
                    if raw!=bytes(16):built.append(list(struct.unpack_from('<hhhh',raw,8)))
                    assert bytes(machine.cpu.mem_read((WORK+0x908+(2*index+1-buffer)*16)&0x1fffffff,16))==bytes(16)
                assert len(built)==max(0,total-1) and count<=len(built)
                cases.append(dict(total=total,remaining=remaining,count=count,lines=built[:count]))
    return cases


def main():
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    with XenogearsDisc(disc_path) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    verify_scope(overlay)
    machine=Machine(overlay)
    fixture=dict(columns=list(struct.unpack_from('<72h',overlay,0x800c3068-BASE)),offsets=list(struct.unpack_from('<9h',overlay,0x800c3254-BASE)),
                 mark_rows=list(overlay[0x800c3202-BASE:0x800c3202-BASE+48]),texture=TEXTURE,gauges=gauges(machine),rows=rows(machine),bars=bars(machine),markers=markers(machine),marks=marks(machine))
    total=len(fixture['rows'])+len(fixture['gauges'])+len(fixture['bars'])+len(fixture['markers'])+len(fixture['marks'])
    glyphs=sum(len(case['glyphs']) for case in fixture['rows'])+sum(len(case['sprites']) for case in fixture['markers'])
    dump=next((argument[7:] for argument in sys.argv if argument.startswith('--dump=')),None)
    if dump:
        Path(dump).write_text(json.dumps(fixture));print(f'XENO_PARTY_WINDOW_DUMPED cases={total} glyphs={glyphs}');return
    with tempfile.TemporaryDirectory(prefix='xeno-party-window-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--party-window-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_PARTY_WINDOW_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_PARTY_WINDOW_PASS')),end='')
    print(f'XENO_RETAIL_PARTY_WINDOW_PASS cases={total} glyphs={glyphs} source=800742a0,80075168,80075938,80073538,8007fbe0')


if __name__=='__main__':main()
