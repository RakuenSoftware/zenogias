# SPDX-License-Identifier: AGPL-3.0-only
"""Run original party admission and both original returns; no game/card state is written.

Usage: python3 tests/validate_foot_stat_admission.py disc1.bin
Expected bytes are independently asserted by FootStatAdmissionContracts.
"""
import hashlib
import struct
import sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC
sys.path.insert(0,str(Path(__file__).resolve().parent/'battlevm'))
# An external audit copy can be run before its source-only files are installed.
if len(sys.argv)>2: sys.path.insert(0,str(Path(sys.argv[2])/'tests'/'battlevm'))
from retail_ai_cases import Sandbox
from oracle.xenogears_disc import XenogearsDisc, unpack


def main():
    image=sys.argv[1]
    with XenogearsDisc(image) as disc:
        battle=unpack(disc.file(38))
    assert hashlib.sha256(battle).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    s=Sandbox(image)
    entity,save=0x800ccce8,0x8006d634
    offsets=[0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f]
    bonuses=[0x28,0x29,0x2a,0x2b,0x2c,0x2e,0x2f]
    cases=[
        ('earned26',[26,25,10,13,16,12,22],[2,2,0,0,0,0,0],0,[28,27,10,13,16,12,22]),
        ('all7_add',list(range(10,17)),list(range(1,8)),0,[11,13,15,17,19,21,23]),
        ('wrap_before_cap',[255]*7,[2]*7,0,[1]*7),
        ('agility16',[16]*7,[0]*7,0,[16]*7),
        ('agility17',[17]*7,[0]*7,0,[17,17,16,17,17,17,17]),
        ('agility255',[255]*7,[0]*7,0,[255,255,16,255,255,255,255]),
        ('accuracy_trait100',[250,250,10,250,250,250,255],[10]*7,0x100,[4,4,16,4,4,5,11]),
        ('accuracy_trait100_overflow',[250,250,10,250,250,250,250],[0]*7,0x100,[250,250,10,250,250,56,56]),
    ]
    def call(entry):
        s.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
        s.cpu.reg_write(UC_MIPS_REG_RA,0x80001000)
        s.cpu.emu_start(entry,0x80001000,count=200000)
        assert s.cpu.reg_read(UC_MIPS_REG_PC)==0x80001000,hex(entry)
    for name,base,bonus,trait,expected in cases:
        s.w(0,s.snapshot)
        persistent=bytearray(9048)
        own=bytearray(0xa4);own[0x56]=3;own[0xa0]=4;own[0x5a]=10
        struct.pack_into('<4H',own,0x4c,170,170,25,25)
        struct.pack_into('<H',own,0x32,trait)
        for offset,value in zip(offsets,base):own[offset]=value
        for offset,value in zip(bonuses,bonus):own[offset]=value
        persistent[0x26c+3*0xa4:0x26c+4*0xa4]=own
        s.w(save,persistent);s.w(entity,bytes(0x3000))
        for slot in range(3):s.w(entity+slot*0x170,own)
        enemy=bytes((x*37+11)%256 for x in range(0xa4));s.w(entity+3*0x170,enemy)
        s.w(0x800c34b0,struct.pack('<I',entity));s.w(0x800d2d24,bytes([3,3,3]+[127]*8))
        s.w(0x800d32a1+8,b'\1')  # Middle party pilot is mounted; the seven byte folds still apply.
        call(0x80097d5c)
        for slot in range(3):
            assert [s.r(entity+slot*0x170+at,1)[0] for at in offsets]==expected,name
        assert s.r(entity+3*0x170,0xa4)==enemy,name+' enemy changed'
        assert s.r(save,len(persistent))==bytes(persistent),name+' persistent changed'
        assert s.r(entity+4,1)==b'\0',name+' invented weapon refresh'
        s.w(0x800d2d24,bytes([3]+[127]*10));call(0x8009be0c)
        assert [s.r(save+0x26c+3*0xa4+at,1)[0] for at in offsets]==base,name+' escape copied folded stats back'
    with XenogearsDisc(image) as disc: result=disc.file(disc.dirs[16]+2)
    assert hashlib.sha256(result+bytes(26624-len(result))).hexdigest()=='c0ae90d4db9f81edfe4b856ac234308614c12dd3a9dd7212be92cb4c5b9d14e8'
    # Result return uses separate pointer globals; entity bases must still not overwrite the save bases.
    s.w(0,s.snapshot);s.w(0x801de000,result)
    kernel,entities=0x80100000,0x80110000
    s.w(0x801e44c4,struct.pack('<2I',kernel,entities));s.w(0x800d2d24,bytes([3,255,255]))
    raw=bytearray(0xa4);live=bytearray(0x170);live[0x56]=3;live[0xa0]=255
    for at,b,v in zip(offsets,cases[0][1],cases[0][4]):raw[at]=b;live[at]=v
    s.w(kernel+0x26c+3*0xa4,raw);s.w(entities,live);call(0x801e2888)
    assert [s.r(kernel+0x26c+3*0xa4+at,1)[0] for at in offsets]==cases[0][1],'victory copied folded stats back'
    print(f'XENO_FOOT_STAT_ADMISSION_SOURCE_PASS cases={len(cases)} party_slots=3 enemy_unchanged=true original_returns=2 native_calls_stubbed=0')


if __name__=='__main__':main()
