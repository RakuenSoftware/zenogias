"""Verify Gear fuel-table extraction and spending against the owner's US build.

This runs only the original numeric preparation/spend instructions offline.
It does not establish Gear AP rules, input availability or complete combat.
"""
import argparse
import hashlib
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_S0,UC_MIPS_REG_S2,UC_MIPS_REG_S4,UC_MIPS_REG_S5,UC_MIPS_REG_SP,UC_MIPS_REG_PC


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',nargs='?',default='disc1.bin');args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+0x10-2))
        assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1))
        records=unpack(banks[16])
        assert len(records)>=15*40
        actual=[struct.unpack_from('<H',records,index*40+0x24)[0] for index in range(15)]
        assert actual[:7]==[10,20,30,40,50,10,70]
        cases=spends=0
        for slot in range(3):
            for costs in (actual,[0,1,255,256,257,32767,32768,65535,1000,100,10,20,30,40,50]):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                source=bytearray(records[:15*40])
                for index,value in enumerate(costs):struct.pack_into('<H',source,index*40+0x24,value)
                cpu.mem_write(0xcef10+slot*0x690,bytes(source));cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x8009a2d4,0x8009a370,count=2000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x8009a370
                assert struct.unpack('<15H',cpu.mem_read(0xd2c0c,30))==tuple(costs)
                cases+=1
                cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000))
                for stop in (0x80083f58,0x80083e14):cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,context:machine.emu_stop(),begin=stop,end=stop)
                for button in (1,2,3):
                    cpu.mem_write(0x1002dc,bytes([button]))
                    for fuel in (0,1,10,20,30,255,256,1200,65535):
                        cpu.mem_write(0xccce8+slot*0x170+0xdc,struct.pack('<H',fuel))
                        cpu.reg_write(UC_MIPS_REG_S0,slot)
                        cpu.emu_start(0x80083f08,0x801ff000,count=100)
                        assert cpu.reg_read(UC_MIPS_REG_PC)==0x80083f58
                        result=struct.unpack('<H',cpu.mem_read(0xccce8+slot*0x170+0xdc,2))[0]
                        assert result==(fuel-costs[button-1])&65535
                        cpu.reg_write(UC_MIPS_REG_S2,button);cpu.reg_write(UC_MIPS_REG_S4,0);cpu.reg_write(UC_MIPS_REG_S5,fuel)
                        cpu.emu_start(0x80083d98,0x801ff000,count=100)
                        assert cpu.reg_read(UC_MIPS_REG_PC)==0x80083e14
                        assert cpu.reg_read(UC_MIPS_REG_S4)==int(fuel>=costs[button-1])
                        spends+=1
        print(f'XENO_GEAR_FUEL_RETAIL_PASS tables={cases} spends={spends} cost_width=16 basic_costs={actual[:7]} basic_affordability=verified ap_rules=unqualified')

if __name__=='__main__':main()
