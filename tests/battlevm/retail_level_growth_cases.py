# SPDX-License-Identifier: AGPL-3.0-only
"""Retail level growth (Result program 801e308c, directory 16 file 2 at 801de000) against the typed rule.
Usage: retail_level_growth_cases.py disc1.bin card-record.raw
The card record (an unpacked save, e.g. from FootDamageParity's export) gives the characters' real records. Each case
sets a character's level and a large experience gain, runs the original level-up (no stubs except unicorn's divide-by-zero
corner, as tests boot1 validate_battle_results.py did) and compares level, max HP/EP and the six stats with a direct
transcription of XenogearsCombatRules ApplyLevels.
"""
import struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import *
image=sys.argv[1];card=Path(sys.argv[2]).read_bytes()
with XenogearsDisc(image) as disc:
    result=disc.file(disc.dirs[16]+2);exe=disc.executable();cont=disc.file(disc.dirs[18])
n=struct.unpack_from('<I',cont,0)[0];offs=[struct.unpack_from('<I',cont,4+4*i)[0] for i in range(n)]
nz=[o for o in offs if o];growth=unpack(cont[offs[0]:min([o for o in nz if o>offs[0]]+[len(cont)])])
assert len(growth)>=0xbac+800,len(growth)
thresholds=[struct.unpack_from('<I',growth,0xbac+4*l)[0] for l in range(200)]
STATS=[('max_hp',0x4e,'H'),('attack',0x58,'B'),('defence',0x59,'B'),('hit',0x5e,'B'),('evade',0x5f,'B'),('max_ep',0x52,'H'),('ether',0x5a,'B'),('ether_defence',0x5b,'B')]
OFF={'max_hp':0xb8,'attack':0xbc,'defence':0xbe,'hit':0xc0,'evade':0xc2,'ether':0xc4,'ether_defence':0xc6,'max_ep':0xc8}
def retail(record,gain,seed,standard):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',exe,24);cpu.mem_write(load&0x1fffffff,exe[2048:2048+size]);cpu.mem_write(0x1de000,result)
    cpu.mem_write(0x120000,bytes(record));cpu.mem_write(0x130000,growth)
    cpu.mem_write(0x1e44c4,struct.pack('<I',0x80100000));cpu.mem_write(0x1e44ec,struct.pack('<I',0x80120000));cpu.mem_write(0x1e44e8,struct.pack('<I',0x80130000));cpu.mem_write(0x1e44f0,struct.pack('<2I',gain,0))
    cpu.mem_write(0x1022b6,struct.pack('<H',0x8000 if standard else 0));cpu.mem_write(0x5a1fc,struct.pack('<I',seed))
    cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    def dz(m,a,s,c):
        if m.reg_read(UC_MIPS_REG_V1)==0:
            num=m.reg_read(UC_MIPS_REG_A1);m.reg_write(UC_MIPS_REG_LO,1 if num&0x80000000 else 0xffffffff);m.reg_write(UC_MIPS_REG_HI,num);m.reg_write(UC_MIPS_REG_PC,a+4)
    cpu.hook_add(UC_HOOK_CODE,dz,begin=0x801e398c,end=0x801e398c)
    cpu.emu_start(0x801e308c,0x801ff000,count=2000000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    out=bytes(cpu.mem_read(0x120000,0xa4));return out,struct.unpack('<I',bytes(cpu.mem_read(0x5a1fc,4)))[0]
def typed(record,gain,seed,standard):
    # Transcription of XenogearsCombatRules.Execute(ApplyLevels), physical track only (ether gain 0).
    r=bytearray(record);level=r[0x62];loadout=r[0x56];prof=loadout*0x110
    def u(o,f):return struct.unpack_from('<'+f,r,o)[0]
    def w(o,f,v):struct.pack_into('<'+f,r,o,v)
    w(0x3c,'I',(u(0x3c,'I')+gain)&0xffffffff)
    remaining=u(0x44,'i')-(0 if level==99 else gain);w(0x44,'i',remaining)
    while remaining<=0:
        level=(level+1)&255
        if level>=100 and standard:level=(level-1)&255
        r[0x62]=level;remaining+=thresholds[level];w(0x44,'i',remaining)
        for stat in range(5):
            name,off,f=STATS[stat];current=u(off,f);below=level<100
            target=struct.unpack_from('<H',growth,prof+OFF[name]+(0 if below else 2))[0] if stat==0 else growth[prof+OFF[name]+(0 if below else 1)]
            den=(100 if below else (201 if stat==0 else 200))-level
            seed=(seed*1103515245+12345)&0xffffffff;roll=((seed>>16)&32767)%100
            score=target-current+(99-level if stat==0 and below else 0)
            if stat==0:
                den*=100
                sc=int(score*roll/den) if below else int(int(score/den)*roll*2)
                sc=((sc+2+0x8000)&0xffff)-0x8000
                if sc>=0:current=(current+sc)&0xffff
            else:
                sc=score*100;sc=(1 if sc<0 else -1) if den==0 else int(sc/den)
                sc=((sc-50+roll+0x8000)&0xffff)-0x8000
                if sc>=50:current=(current+1)&255
            current=min(current,999 if stat==0 else 200);w(off,f,current)
    return bytes(r),seed
fails=0;cases=0
for ch in (0,1,2,3,4,5):
    base=card[0x26c+ch*0xa4:0x26c+(ch+1)*0xa4]
    for start in (1,10,20,30):
        for seed in (1,77,4242):
            rec=bytearray(base);rec[0x62]=start;struct.pack_into('<i',rec,0x44,1)
            gain=sum(thresholds[start+1:min(start+15,99)+1])
            a,sa=retail(rec,gain,seed,True);b,sb=typed(rec,gain,seed,True);cases+=1
            fields={n:(struct.unpack_from('<'+f,a,o)[0],struct.unpack_from('<'+f,b,o)[0]) for n,o,f in STATS}
            fields['level']=(a[0x62],b[0x62]);fields['seed']=(sa,sb)
            bad={k:v for k,v in fields.items() if v[0]!=v[1]}
            if bad:fails+=1;print('MISMATCH',ch,start,seed,bad)
print('LEVEL_GROWTH cases',cases,'mismatches',fails)
