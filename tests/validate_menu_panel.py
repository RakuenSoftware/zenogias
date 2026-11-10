"""Compare the native main-menu panel figures with the owned US menu program.

Runs the play-time digit split 801c7f34 on random counters, the nine-digit form
801c80b8 on random words, and the party panel's experience figures 801d55b4 on
random records, recording the digits it hands to the glyph draw 8002675c (the
only stubbed callee), and the button glyphs a learned deathblow row draws
(801e1544, state 1).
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
from asset_pipeline.main_menu import MainMenuImporter
from asset_pipeline.xenogears_disc import XenogearsDisc
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0

BASE,SAVE,SIZE=0x801c5000,0x8006d634,0x2400
WORK,STACK,RETURN,BUFFER=0x80180000,0x801fe000,0x801ff000,0x80190000
STUB=struct.pack('<2I',0x03e00008,0x00001021)
P=lambda address:address&0x1fffffff
RECORD=lambda character:0x26c+character*0xa4

def call(cpu,function,*arguments,count=2000000):
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
    cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
    cpu.emu_start(function,RETURN,count=count);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN,hex(cpu.reg_read(UC_MIPS_REG_PC))
    return cpu.reg_read(UC_MIPS_REG_V0)

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);kernel=disc.file(disc.dirs[16]+1)[:SIZE].ljust(SIZE,b'\0');catalog=MainMenuImporter(disc).export_catalog()
    generator=random.Random(0x50414e45)
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK));cpu.mem_write(P(0x8002675c),STUB)
    # 801c7f34(counter): seven digits at work+0x2ec.
    times=[]
    for trial in range(3000):
        ticks=generator.choice((generator.randrange(1<<32),generator.randrange(60*3600*100),generator.randrange(60*60),0,0xffffffff,21600000*generator.randrange(1,199)-1))
        call(cpu,0x801c7f34,ticks);times.append(dict(ticks=ticks,digits=list(struct.unpack('<7I',cpu.mem_read(P(WORK+0x2ec),28)))))
    assert any(case['digits'][0]>9 for case in times)
    # 801c80b8(word): nine digit bytes at work+0x31c, 0xff for a blank.
    numbers=[]
    for trial in range(3000):
        value=generator.choice((generator.randrange(1<<32),generator.randrange(10**generator.randrange(1,10)),0,generator.randrange(1,10)*10**generator.randrange(0,9),100000000+generator.randrange(10**7)))
        cpu.mem_write(P(WORK+0x31c),b'\xee'*9);call(cpu,0x801c80b8,value)
        numbers.append(dict(value=value,digits=[-1 if digit==0xff else digit for digit in cpu.mem_read(P(WORK+0x31c),9)]))
    assert any(case['digits'][0]==-1 and case['value']>=10**8 for case in numbers)
    # 801d55b4(slot, character, x, y): the figures it converts and the digits it draws.
    # A fresh machine: hooks added after a block was translated would not see it.
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK));cpu.mem_write(P(0x8002675c),STUB)
    converted=[];drawn=[]
    def hook(emulator,address,size,_):
        if address==0x801c80b8:converted.append(emulator.reg_read(UC_MIPS_REG_A0));drawn.append([])
        else:drawn[-1].append(1)
    for address in (0x801c80b8,0x8002675c):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
    panels=[]
    for trial in range(600):
        save=bytearray(kernel);character=generator.randrange(11)
        for offset in (0x44,0x48):struct.pack_into('<i',save,RECORD(character)+offset,generator.choice((generator.randrange(-1000,1<<31),generator.randrange(100000),0,generator.randrange(10**7,10**9))))
        cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(WORK+0x39c),struct.pack('<I',BUFFER)*3);del converted[:];del drawn[:]
        call(cpu,0x801d55b4,0,character,0,0)
        record=save[RECORD(character):RECORD(character)+0xa4]
        assert converted==[struct.unpack_from('<I',record,0x44)[0],struct.unpack_from('<I',record,0x48)[0]],trial
        # The draw loop (801d5624) runs over work+0x31e..0x324 and skips the blanks.
        panels.append(dict(character=character,physical=struct.unpack_from('<i',record,0x44)[0],ether=struct.unpack_from('<i',record,0x48)[0],drawn=[len(calls) for calls in drawn]))
    # 801e1544(row, 1, x, y): a learned deathblow row; the glyphs its button loop (801e15d4) hands to 8002675c.
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    for address in range(0x801e1544,0x801e1ac8,4):
        word=struct.unpack_from('<I',overlay,address-BASE)[0]
        if word>>26==3:cpu.mem_write(P((word&0x3ffffff)<<2|0x80000000),STUB)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK));cpu.mem_write(P(WORK+0x438),struct.pack('<I',BUFFER))
    glyphs=[]
    def button(emulator,address,size,_):
        if emulator.reg_read(UC_MIPS_REG_RA)==0x801e1648:glyphs.append(emulator.reg_read(UC_MIPS_REG_A1))
    cpu.hook_add(UC_HOOK_CODE,button,begin=0x8002675c,end=0x8002675c);buttons=[]
    for row in range(13):
        del glyphs[:];cpu.mem_write(P(BUFFER),bytes(0x3000));call(cpu,0x801e1544,row,1,0,0);buttons.append(list(glyphs))
    assert {glyph for row in buttons for glyph in row}=={0xf9,0xfa,0xfb}
    fixture=dict(catalog=catalog,times=times,numbers=numbers,panels=panels,buttons=buttons)
    with tempfile.TemporaryDirectory(prefix='xeno-menu-panel-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        # Without tiering the suite's allocation-free contracts that run after these cases do not see JIT promotion.
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-panel-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600,env=dict(os.environ,DOTNET_TieredCompilation='0'))
        assert result.returncode==0 and 'XENO_NATIVE_MENU_PANEL_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_MENU_PANEL_PASS' in line))
    print(f'XENO_RETAIL_MENU_PANEL_PASS play_time={len(times)} numbers={len(numbers)} panels={len(panels)} deathblow_rows={len(buttons)} time=801c7f34 digits=801c80b8 experience=801d55b4 buttons=801e1544')

if __name__=='__main__':
    main()
