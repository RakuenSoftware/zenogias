# SPDX-License-Identifier: AGPL-3.0-only
"""Check the owned field overlay's surface selector, with geometric hits supplied.

This bounded check covers layer selection, not the original GTE triangle walker
or subsequent vertical integration. Shared FieldContracts cover native geometry,
bridge traversal, masks, and coplanar priority.
"""
import hashlib
from pathlib import Path
import struct
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_S1
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:overlay=unpack(disc.file(36))
    assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
    missing=2147483647
    cases=(
        ('stay_on_terrain',[0,-16],0,0,False,0,0),
        ('jump_to_bridge',[0,-16],-32,0,True,0,1),
        ('stay_on_bridge',[0,-16],-16,1,False,0,1),
        ('bridge_end',[0,missing],-16,1,False,0,0),
        ('disabled_current',[0,-16],-16,0,False,1,1),
        ('disabled_bridge',[0,-16],-32,0,True,2,0),
        ('coplanar_airborne',[0,0],-32,1,True,0,0),
        ('coplanar_grounded',[0,0],0,1,False,0,1),
        ('highest_under_apex',[0,-16,-48],-64,0,True,0,2),
        ('above_apex_ignored',[0,-16,-48],-32,0,True,0,1),
        ('unavailable_surface',[missing,-16,-48],-32,0,True,0,1),
        ('disabled_highest',[0,-16,-48],-64,0,True,4,1),
    )
    for name,floors,foot,active,air,disabled,expected in cases:
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
        actor=0x80100000;stack=0x801ef000;visited=[]
        cpu.mem_write(0x100000,struct.pack('<I',0x1800 if air else 0));cpu.mem_write(0x100004,struct.pack('<I',disabled));cpu.mem_write(0x100010,struct.pack('<H',active));cpu.mem_write(0x100024,struct.pack('<i',foot<<16));cpu.mem_write(0xafb54,struct.pack('<h',len(floors)+1))
        cpu.reg_write(UC_MIPS_REG_S1,actor);cpu.reg_write(UC_MIPS_REG_SP,stack)
        def geometric_hit(machine,address,size,data):
            layer=machine.reg_read(UC_MIPS_REG_A1);visited.append(layer)
            altitude=machine.reg_read(UC_MIPS_REG_A2);normal=machine.reg_read(UC_MIPS_REG_A3);sp=machine.reg_read(UC_MIPS_REG_SP)
            triangle,lower=struct.unpack('<2I',machine.mem_read((sp+16)&0x1fffffff,8));value=floors[layer]
            machine.mem_write(altitude&0x1fffffff,struct.pack('<i',value));machine.mem_write(normal&0x1fffffff,struct.pack('<4i',0,4096,0,0));machine.mem_write(triangle&0x1fffffff,struct.pack('<h',40+layer));machine.mem_write(lower&0x1fffffff,struct.pack('<i',value))
            machine.reg_write(UC_MIPS_REG_V0,0);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,geometric_hit,begin=0x8007d3d4,end=0x8007d3d4)
        cpu.emu_start(0x80084b44,0x80084e44,count=10000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x80084e44,name
        assert visited==list(range(len(floors))),(name,visited)
        selected=struct.unpack('<H',cpu.mem_read(0x100010,2))[0]
        assert selected==expected,(name,selected,expected)
    print(f'XENO_RETAIL_FIELD_LAYER_PASS cases={len(cases)} supplied_geometric_hits=1 camera_excluded=1 first_sorted_layer=1 coplanar_priority=1')


if __name__=='__main__':main()
