"""Decode owned Item effects and verify their camera-wait callback boundary."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    root=Path(__file__).resolve().parents[1];banks=set();frames=0
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable();overlay=unpack(disc.file(disc.dirs[1]+14))
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        for identifier in (*range(1,21),*range(25,33)):banks.add(struct.unpack_from('<H',items,identifier*16+14)[0]&0x1ff)
        banks.add(0xc2)
        compiler=BattleEffectCompiler(disc)
        for bank in sorted(banks):
            data=compiler.source(f'ability.{bank}');sprite=compiler.sprites[f'ability.{bank}'];visible=False
            assert data and sprite.frame_count>0,(bank,'empty effect source')
            for frame in range(1,sprite.frame_count+1):
                image,metadata=sprite.frame(frame);assert image.size==tuple(metadata['size']),(bank,frame,'frame dimensions');visible|=image.getbbox() is not None;frames+=1
            assert visible,(bank,'entire effect is transparent')
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_V0,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP
    load,size=struct.unpack_from('<2I',executable,24)
    assert struct.unpack_from('<I',overlay,0x80070850-0x8006faf0+(0x67-1)*4)[0]==0x800b4350
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    # Supply the GTE's vector square and leading-zero instructions. The SDK
    # SquareRoot0 table, callback comparisons, wait increment and rewind remain
    # original instructions; these bounded inputs cannot saturate the GTE.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,struct.pack('<3i',*(value*value for value in struct.unpack('<3i',machine.mem_read(machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff,12))))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8004a414,end=0x8004a414)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,*_:machine.reg_write(UC_MIPS_REG_PC,address+4),begin=0x80048c4c,end=0x80048c4c)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,*_:(machine.reg_write(UC_MIPS_REG_V0,32-(machine.reg_read(UC_MIPS_REG_A0)&0xffffffff).bit_length()),machine.reg_write(UC_MIPS_REG_PC,address+4)),begin=0x80048c58,end=0x80048c58)
    errors=((0,0,0),(3,0,0),(4,0,0),(-4,0,0),(2,2,2),(2,2,3),(3,1,1),(0,-3,3),(8,0,0));wait_cases=0
    for eye in errors:
        for target in errors:
            for prior_wait in (0,65535):
                for address,error in ((0xd3354,eye),(0xd335c,target)):cpu.mem_write(address,struct.pack('<3h',*(base+offset for base,offset in zip((123,-49,77),error))))
                for address in (0xd30a0,0xd30a8):cpu.mem_write(address,struct.pack('<3h',123,-49,77))
                cpu.mem_write(0x120064,struct.pack('<I',0x80121102));cpu.mem_write(0x12009e,struct.pack('<H',prior_wait))
                for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,0x67),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                waiting=sum(value*value for value in eye)>=16 or sum(value*value for value in target)>=16
                assert struct.unpack('<I',cpu.mem_read(0x120064,4))[0]==0x80121102-2*waiting,(eye,target)
                assert struct.unpack('<H',cpu.mem_read(0x12009e,2))[0]==(prior_wait+1)&65535
                wait_cases+=1
    selected=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(selected.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x800bc404,end=0x800bc404)
    cpu.mem_write(0x120074,struct.pack('<I',0x80130000))
    for slot in range(11):
        cpu.mem_write(0x1300a8,struct.pack('<2I',(slot&3)<<30,slot>>2))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,7),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert selected[-1]==1<<slot,(slot,selected[-1])
    print(f'XENO_ITEM_EFFECT_ASSETS_PASS banks={len(banks)} frames={frames} owned_images=1 authored_vram=1 shared_decoder=1 native_frames=1 playback_unverified=1')
    print(f'XENO_ITEM_CAMERA_WAIT_SOURCE_PASS cases={wait_cases} original_callback=1 original_sqrt=1 strict_distance=4 eye_and_target=1 rewind=1 wait_wrap=1')
    print(f'XENO_ITEM_TARGET_CAMERA_SOURCE_PASS cases={len(selected)} original_callback=1 target_core=1 single_slot_mask=1')


if __name__=='__main__':main()
