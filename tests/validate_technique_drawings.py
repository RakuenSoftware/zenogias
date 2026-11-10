"""Run the retail on-foot technique queue and sprite step as the oracle for installed technique drawings.

1. 8008add0 (the technique command, called with the acting slot) is run up to the store of the queued drawing
   number into the drawing record (8008b004, 800c402f + 48h*[[800c3eac]+2dah]). Every call it makes except
   80085ccc (which stores the drawing number 800d2c98) is stubbed; 800941a4, the damage resolver 80085ccc
   calls, is stubbed too: its only write to 800d2c98 is 80098d0c (c2h, for 800d2c9e bit 8000h, 0 here).
   The ability index is [[800c3eac]+2e6h] and the slot rides on foot (800d32a1+8*slot = 0).
2. 800b9978..800b99f4 (the sprite step for an action of 16 or more) is run with that drawing number: the
   resource it passes to 800bf600 and the pose it stores in the sprite's +afh are compared.
The installer's on_foot_technique_drawing must give the same effect resource and casting pose for every
character and ability, and the drawing number must equal the record index (22 + ability).
"""
import argparse
from pathlib import Path
import struct
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack

CONTROL=0x80180000;SPRITE=0x80190000;RETURN=0x801ff000


def cpu_for(overlay):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_V0,UC_MIPS_REG_A0
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
    cpu.stubs=set();cpu.calls=[]
    def hook(uc,address,size,data):
        if address in uc.stubs:
            uc.calls.append((address,uc.reg_read(UC_MIPS_REG_A0)))
            uc.reg_write(UC_MIPS_REG_V0,0);uc.reg_write(UC_MIPS_REG_PC,uc.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,hook)
    return cpu


def write(cpu,address,data):cpu.mem_write(address&0x1fffffff,data)
def read(cpu,address,size):return bytes(cpu.mem_read(address&0x1fffffff,size))


def retail_drawing_number(cpu,slot,ability,drawing_slot=2):
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_RA,UC_MIPS_REG_SP
    cpu.stubs={0x800bcd98,0x80089c08,0x8008ac88,0x80085388,0x800941a4,0x80085c88,0x800bc404,0x80080ae4,0x800b89fc}
    write(cpu,0x800c3eac,struct.pack('<I',CONTROL))
    write(cpu,CONTROL+0x2e6,bytes([ability]));write(cpu,CONTROL+0x2da,bytes([drawing_slot]))
    write(cpu,0x800d32a1+slot*8,b'\0');write(cpu,0x800d2c9e,b'\0\0')
    cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x8008add0,0x8008b008,count=20000)
    return read(cpu,0x800c402f+drawing_slot*0x48,1)[0]


def retail_resource(cpu,slot,character,action):
    from unicorn.mips_const import UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_RA,UC_MIPS_REG_SP
    cpu.stubs={0x800bf600,0x800bf730};cpu.calls=[]
    write(cpu,0x800c3eb0+slot*0x1c+6,bytes([character]))
    write(cpu,SPRITE+0xa8,struct.pack('<I',(slot&3)<<30));write(cpu,SPRITE+0xac,struct.pack('<I',slot>>2));write(cpu,SPRITE+0xaf,b'\0')
    cpu.reg_write(UC_MIPS_REG_S1,action);cpu.reg_write(UC_MIPS_REG_S2,SPRITE);cpu.reg_write(UC_MIPS_REG_S3,0x800c3eb0)
    cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x800b9978,0x800b9a04,count=2000)
    resources=[argument for address,argument in cpu.calls if address==0x800bf600]
    if len(resources)!=1:raise RuntimeError('The retail sprite step did not load one ability resource.')
    return resources[0],read(cpu,SPRITE+0xaf,1)[0]


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',nargs='?',type=Path,default=root/'disc1.bin');args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));importer=BattleAssetImporter(disc,53,0);cpu=cpu_for(overlay)
        banks=importer.parts(disc.file(disc.dirs[12]+1));records=[unpack(banks[4+character]) for character in range(11)]
        cases=0
        for character in range(11):
            for ability in range(16):
                for slot in range(3):
                    drawing=retail_drawing_number(cpu,slot,ability)
                    resource,pose=retail_resource(cpu,slot,character,drawing)
                    expected=importer.on_foot_technique(character,ability,records[character])
                    if (drawing,resource,pose)!=(expected['animation'],expected['effect'],expected['prepare']) or expected['record']!=drawing:raise ValueError(f'Character {character} ability {ability}: retail drawing {drawing} resource {resource} pose {pose}, installed {expected}.')
                    cases+=1
        fei=[importer.on_foot_technique(0,ability,records[0])['effect'] for ability in range(8)]
        print(f'XENO_TECHNIQUE_DRAWING_ORACLE_PASS cases={cases} drawing=record fei_resources={",".join(map(str,fei))}')


if __name__=='__main__':main()
