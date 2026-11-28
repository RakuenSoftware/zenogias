# SPDX-License-Identifier: AGPL-3.0-only
"""Verify the original facing cone used to select field talk targets."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_S1,UC_MIPS_REG_PC


def main():
 with XenogearsDisc(sys.argv[1]) as disc:overlay=unpack(disc.file(36))
 cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.reg_write(UC_MIPS_REG_S1,0x80100000)
 def stop(machine,address,size,context):machine.emu_stop()
 for address in (0x80083d2c,0x80084090):cpu.hook_add(UC_HOOK_CODE,stop,begin=address,end=address)
 cases=0
 for flags in (0,0x40000):
  cpu.mem_write(0x100004,struct.pack('<I',flags))
  for angle in range(4096):
   cpu.reg_write(UC_MIPS_REG_A0,angle);cpu.emu_start(0x80083d0c,0x801fff00,count=30)
   expected=not flags or angle<700 or angle>3396
   assert (cpu.reg_read(UC_MIPS_REG_PC)==0x80083d2c)==expected,(flags,angle,hex(cpu.reg_read(UC_MIPS_REG_PC)))
   cases+=1
 print(f'XENO_FIELD_INTERACTION_SOURCE_PASS cases={cases} source_instructions=1 cone_units=699 rectangular_optional=1 hardware_hooks=0')


if __name__=='__main__':main()
