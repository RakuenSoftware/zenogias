# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native File entry with the owned US menu program.

Runs the File loop 801d9f98(0, 0) of the field main menu (mode byte 80059460 = 0)
with the option-row builder 801e86c8 inside it, for both values of the fe 99
copy 80059171, on scripted input codes. The memory-card check 801d9c84 reports
a present card, the per-frame card poll 801c93a8 is replaced by its outcome with
no card inserted or removed (one pad read, 801c93e4, and 0), the operation
dispatcher 801cd710 is replaced by a recorder, and only presentation callees are
stubbed.
"""
import json
import os
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0

BASE=0x801c5000
WORK,PARTY,S354,STACK,RETURN=0x80180000,0x80182400,0x80184000,0x801fe000,0x801ff000
STUB=struct.pack('<2I',0x03e00008,0x00001021)
P=lambda address:address&0x1fffffff
REAL={0x801d9f98,0x801e86c8,0x801d9f34}
RANGES=[(0x801d9f98,0x801da4a8),(0x801e86c8,0x801e8980),(0x801d9f34,0x801d9f98)]

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:overlay=disc.file(disc.dirs[16]+3)
    generator=random.Random(0x46494c45);sessions=[];operations=0
    for trial in range(400):
        request=generator.choice((0,0,1,1,0x80,0xff,2));inputs=[generator.choice((0,1,1,2,3,3,6,7,8,8,9,10,12)+((4,5) if generator.random()<0.15 else ())) for _ in range(generator.randrange(1,40))]
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
        for low,high in RANGES:
            for address in range(low,high,4):
                word=struct.unpack_from('<I',overlay,address-BASE)[0]
                if word>>26==3 and ((word&0x3ffffff)<<2|0x80000000) not in REAL:cpu.mem_write(P((word&0x3ffffff)<<2|0x80000000),STUB)
        cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
        for offset,pointer in ((0x33c,PARTY),(0x354,S354),(0x32c,S354+0x2000)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
        # The main menu dispatches File with its cursor on entry 1; mode 0 is the field menu.
        cpu.mem_write(P(WORK+0x336),bytes((1,)));cpu.mem_write(P(0x80059460),bytes((0,)));cpu.mem_write(P(0x80059171),bytes((request,)))
        feed=list(inputs);log=[];chosen=[]
        def hook(emulator,address,size,_):
            # The read before the loop (801da038) is overwritten by the poll's own read before anything uses it.
            if address==0x801c7bf4:emulator.mem_write(P(WORK+0x325),bytes((8,)))
            elif address==0x801da284:log.append(list(emulator.mem_read(P(WORK+0x338),3)))
            elif address==0x801c93a8:
                emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)))
                emulator.reg_write(UC_MIPS_REG_V0,0);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
            else:
                chosen.append([emulator.mem_read(P(WORK+0x338),1)[0],emulator.reg_read(UC_MIPS_REG_A0)])
                emulator.reg_write(UC_MIPS_REG_V0,1);emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
        for address in (0x801c7bf4,0x801da284,0x801cd710,0x801c93a8):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        cpu.emu_start(0x801d9f98,RETURN,count=50000000);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN
        assert cpu.reg_read(UC_MIPS_REG_V0)==1 and all(entry[2]==(3 if request else 2) for entry in log),(trial,log)
        operations+=len(chosen)
        sessions.append(dict(request=request,inputs=inputs,log=[entry[:2] for entry in log],chosen=[entry[0] for entry in chosen],unread=len(feed)))
    assert operations>40 and {cursor for session in sessions for cursor in session['chosen']}=={0,1,2} and all(len(session['chosen'])<=1 for session in sessions)
    with tempfile.TemporaryDirectory(prefix='xeno-menu-file-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(sessions=sessions)))
        # Without tiering the suite's allocation-free contracts that run after these cases do not see JIT promotion.
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-file-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600,env=dict(os.environ,DOTNET_TieredCompilation='0'))
        assert result.returncode==0 and 'XENO_NATIVE_MENU_FILE_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_FILE_PASS' in line))
    print(f'XENO_RETAIL_MENU_FILE_PASS sessions={len(sessions)} operations={operations} loop=801d9f98 rows=801e86c8 dispatch=801cd710')

if __name__=='__main__':
    main()
