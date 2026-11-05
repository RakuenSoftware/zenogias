"""Execute the owned retail text timeout and confirm routines without rendering."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_S0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:executable=disc.executable()
    load,size=struct.unpack_from('<II',executable,24)
    assert struct.unpack_from('<I',executable,2048+0x80018a7c-load+13*4)[0]==0x800343e0
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
    # Skip only the video upload after the original text routine returns. Both
    # decrement sites, token dispatch, confirm flags and close remain retail.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x80034d7c),begin=0x80034d58,end=0x80034d58)
    confirmations=0
    for delay in range(256):
        for confirm_after in (-1,0,max(0,(delay+2)//2-1)):
            cpu.mem_write(0x120000,bytes(0x100));cpu.mem_write(0x120010,struct.pack('<H',6));cpu.mem_write(0x12001c,struct.pack('<I',0x80123000));cpu.mem_write(0x120068,bytes((1,1)))
            cpu.mem_write(0x123000,bytes((15,13,delay,15,2,1,0)))
            for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80033df0,0x801ff000,count=1000)
            assert struct.unpack('<H',cpu.mem_read(0x120084,2))[0]==delay
            assert struct.unpack('<H',cpu.mem_read(0x120010,2))[0]==0x206 and cpu.mem_read(0x12006c,1)==bytes((1,))
            cpu.emu_start(0x80034d7c,0x80034db8,count=1000)
            frames=0
            while struct.unpack('<H',cpu.mem_read(0x120010,2))[0]&4:
                if frames==confirm_after:
                    cpu.reg_write(UC_MIPS_REG_A0,0x80120000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                    cpu.emu_start(0x800345e0,0x801ff000,count=1000)
                    assert struct.unpack('<H',cpu.mem_read(0x120084,2))[0]==0 and cpu.mem_read(0x12006c,1)==bytes((0,))
                    assert struct.unpack('<H',cpu.mem_read(0x120010,2))[0]==6
                cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.emu_start(0x80034d04,0x80034db8,count=1000);frames+=1
                assert frames<260
            assert frames==((delay+2)//2 if confirm_after<0 else confirm_after+2),(delay,confirm_after,frames)
            confirmations+=confirm_after>=0
    print(f'XENO_DIALOGUE_TIMING_SOURCE_PASS timeouts=256 confirmations={confirmations} retail_dispatch=1 original_counter=1 original_confirm=1 skip_video_upload_only=1')


if __name__=='__main__':main()
