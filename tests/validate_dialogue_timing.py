# SPDX-License-Identifier: AGPL-3.0-only
"""Execute the owned retail text timeout and confirm routines without rendering."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_S0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:executable=disc.executable()
    load,size=struct.unpack_from('<II',executable,24)
    assert struct.unpack_from('<I',executable,2048+0x80018a7c-load+13*4)[0]==0x800343e0
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
    # Skip only the video upload after the original text routine returns. Both
    # decrement sites, token dispatch, confirm flags and close remain retail.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x80034d7c),begin=0x80034d58,end=0x80034d58)
    # 0F04 inserts the name selected by source word 1C. Unlike 0F00/02,
    # it consumes no operand: the following punctuation stays in the stream.
    cpu.mem_write(0x59360,struct.pack('<I',0x80124000))
    for offset in (0x58,0x5c,0x44,0xcc,0xc8):cpu.mem_write(0x124000+offset,struct.pack('<I',0x80125000+offset))
    stop=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x80033728,end=0x80033728)
    name_cases=0
    for bank,offset in enumerate((0x58,0x5c,0x44,0xcc,0xc8)):
        for index in (0,1,127,255):
            state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);struct.pack_into('<H',state,0x80,bank*256+index);state[0x68:0x6a]=bytes((1,1))
            cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((15,4,20,0)))
            for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80033df0,0x801ff000,count=1000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x80033728
            assert cpu.reg_read(UC_MIPS_REG_A0)==0x80125000+offset and cpu.reg_read(UC_MIPS_REG_A1)==index
            assert struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==0x80123001  # Saved at subcode; common string-return step advances once more.
            name_cases+=1
    cpu.hook_del(stop)
    print(f'XENO_DIALOGUE_ITEM_NAME_SOURCE_PASS cases={name_cases} source_word_1c=1 name_banks=5 no_operand=1 punctuation_preserved=1')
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
    # Retail control 03 waits for confirmation without requesting a page clear.
    state=bytearray(0x100);struct.pack_into('<hhH',state,0,7,2,0);struct.pack_into('<H',state,0xA,100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6a]=bytes((1,1))
    cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((3,0)))
    for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
    cpu.emu_start(0x80033df0,0x801ff000,count=1000)
    assert struct.unpack('<H',cpu.mem_read(0x120010,2))[0]==14 and cpu.mem_read(0x12006b,1)==bytes((3,))
    assert struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==0x80123001 and struct.unpack('<hh',cpu.mem_read(0x120000,4))==(7,2)
    cpu.reg_write(UC_MIPS_REG_A0,0x80120000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800345e0,0x801ff000,count=1000)
    assert struct.unpack('<H',cpu.mem_read(0x120010,2))[0]==6 and struct.unpack('<hh',cpu.mem_read(0x120000,4))==(7,2)
    for delay in range(256):
        state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6a]=bytes((1,1))
        cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((15,0,delay,15,0,0,0)))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80033df0,0x801ff000,count=1000);cpu.emu_start(0x80034d7c,0x80034db8,count=1000)
        frames=0
        while struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==0x80123003:
            cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.emu_start(0x80034d04,0x80034db8,count=1000);frames+=1
            assert frames<260
        assert frames==delay//2+1,(delay,frames)
    print('XENO_DIALOGUE_PAUSE_SOURCE_PASS delays=256 original_counter=1 next_token_frame=1')
    for delay in range(256):
        state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6a]=bytes((1,1))
        cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((15,2,delay,0)))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80033df0,0x801ff000,count=1000);cpu.emu_start(0x80034d7c,0x80034db8,count=1000)
        frames=0
        while struct.unpack('<H',cpu.mem_read(0x120010,2))[0]&4:
            cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.emu_start(0x80034d04,0x80034db8,count=1000);frames+=1
            assert frames<260
        assert frames==(delay+2)//2,(delay,frames)
    print('XENO_DIALOGUE_AUTO_CLOSE_SOURCE_PASS delays=256 original_counter=1 token_frame_included=1')
    # Execute character-delay controls without drawing glyphs: the following
    # zero pause lets us observe actual source pointer advancement safely.
    for character_delay in range(256):
        state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6b]=bytes((3,3,0))
        cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((15,14,character_delay,15,0,0,0)))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80033df0,0x801ff000,count=1000)
        assert cpu.mem_read(0x120068,3)==bytes((1,1,3))
        assert struct.unpack('<HH',cpu.mem_read(0x120086,4))==(character_delay,character_delay)
        for frame in range(character_delay):
            cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.emu_start(0x80034d04,0x80034db8,count=1000)
            assert struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==0x80123003,(character_delay,frame)
        cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.emu_start(0x80034d04,0x80034db8,count=1000)
        assert struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==0x80123006,character_delay
        assert struct.unpack('<H',cpu.mem_read(0x120086,2))[0]==character_delay
    for rate,initial,saved,expected,expected_saved in ((3,1,0,3,1),(0,3,1,1,0),(1,3,0,1,3),(255,1,0,255,1),(0,1,3,3,0)):
        state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6b]=bytes((initial,initial,saved))
        cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,bytes((15,1,rate,15,0,0,0)))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80033df0,0x801ff000,count=1000)
        assert cpu.mem_read(0x120068,3)==bytes((expected,expected,expected_saved)),rate
        # Restoring from a one-character budget consumes that update itself.
        expected_pointer=0x80123003 if rate==0 and initial==1 else 0x80123006
        assert struct.unpack('<I',cpu.mem_read(0x12001c,4))[0]==expected_pointer,rate
    print('XENO_DIALOGUE_CHARACTER_TIMING_SOURCE_PASS delays=256 rate_controls=5 saved_rate=1 original_frame_counter=1 glyph_rendering_skipped=1')
    print('XENO_DIALOGUE_CONFIRM_PAUSE_SOURCE_PASS control=3 no_page_clear=1 retail_confirm=1 retained_cursor=1')
    print(f'XENO_DIALOGUE_TIMING_SOURCE_PASS timeouts=256 confirmations={confirmations} retail_dispatch=1 original_counter=1 original_confirm=1 skip_video_upload_only=1')


if __name__=='__main__':main()
