"""Execute the owned retail dialogue number path: window registers filled at open, then 0F 09/0A/0C formatting."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.text import messages,format_number


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_S0,UC_MIPS_REG_S1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:
        executable=disc.executable();overlay=unpack(disc.file(36))
        table=RigAssetImporter.parts(unpack(disc.file(disc.dirs[1]+5)))[27]
    load,size=struct.unpack_from('<II',executable,24)
    assert [struct.unpack_from('<I',executable,2048+0x80018a7c-load+sub*4)[0] for sub in (9,10,12)]==[0x80034360,0x80034370,0x8003439c]
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
    def run(start,stop,registers):
        for register,value in registers+((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=stop,end=stop)
        cpu.emu_start(start,0x801ff000,count=10000);cpu.hook_del(hook)
        assert cpu.reg_read(UC_MIPS_REG_PC)==stop,hex(cpu.reg_read(UC_MIPS_REG_PC))
    # Part 1. 8007f8dc (reached from 8009c5a8 by every dialogue opcode D2/D4/F5/FC) reads script
    # variables 16, 18, 1a and 1c through 800a3018 into window words +70..+7c (windows at
    # 800c26b0, stride 498); 1c is also the halfword +80 that 0F04 reads.
    cpu.mem_write(0xadbf8,struct.pack('<I',0x80170000))
    opened=0
    for window in (0,1,3):
        for flags in (0,0b1111<<11):
            values=(0x8000,0xffff,1234,7)
            cpu.mem_write(0x170000,struct.pack('<I',flags));cpu.mem_write(0xc3a68+0x16,struct.pack('<4H',*values))
            base=0x800c26b0+window*0x498;cpu.mem_write(base&0x1fffffff,bytes(0x90))
            run(0x8007f9c4,0x8007fa40,((UC_MIPS_REG_S1,window),))
            words=struct.unpack('<4i',cpu.mem_read((base+0x70)&0x1fffffff,16))
            expected=tuple(value if flags else value-0x10000*(value>=0x8000) for value in values)
            assert words==expected,(window,flags,words,expected)
            assert struct.unpack('<H',cpu.mem_read((base+0x80)&0x1fffffff,2))[0]==values[3]
            opened+=1
    print(f'XENO_DIALOGUE_NUMBER_REGISTERS_PASS cases={opened} variables=16,18,1a,1c window_words=70..7c signed_by_variable_flag=1')
    # Part 2. The text routine formats the register through 80033cf0 and 80033abc (glyph table
    # [80059360]+6c = system member 27) and pushes the string; compare with the installed token.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x80034d7c),begin=0x80034d58,end=0x80034d58)
    cpu.mem_write(0x59360,struct.pack('<I',0x80124000));cpu.mem_write(0x124000+0x6c,struct.pack('<I',0x80126000));cpu.mem_write(0x126000,table)
    stop=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x80033dd4,end=0x80033dd4)
    glyphs={16:' ',17:'+',18:',',19:'-',20:'.',21:'/'}
    cases=0;format_cases=[]
    for sub in (9,10,12):
        for register in range(4):
            for value in (0,1,9,10,150,600,1234,32767,65535,-1,-32768,-150,0x7fffffff,-0x80000000,1000000000,4000000000):
                source=bytes((15,sub,register,0))
                token=messages(struct.pack('<IHBB',0,8,24,4)+source)[0]['tokens'][0]
                assert token['type']=='number' and token['register']==register
                state=bytearray(0x100);struct.pack_into('<H',state,0x10,6);struct.pack_into('<I',state,0x1c,0x80123000);state[0x68:0x6a]=bytes((1,1))
                struct.pack_into('<I',state,0x70+4*register,value&0xffffffff)
                cpu.mem_write(0x120000,bytes(state));cpu.mem_write(0x123000,source)
                run(0x80033df0,0x80033dd4,((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_S0,0x80120000)))
                assert cpu.reg_read(UC_MIPS_REG_A1)==0x8005a0e4
                raw=bytes(cpu.mem_read(0x5a0e4,24));raw=raw[:raw.index(0)]
                assert all(byte>=16 for byte in raw),raw
                retail=''.join(glyphs.get(byte) or (chr(byte-22+48) if 22<=byte<=31 else chr(0xe000+byte)) for byte in raw)
                assert retail==format_number(token,value),(sub,register,value,retail,format_number(token,value))
                format_cases.append(dict(value=value,digits=token['digits'],minus=token.get('minus'),plus=token.get('plus'),text=retail,raw=list(raw)))
                cases+=1
    cpu.hook_del(stop)
    print(f'XENO_DIALOGUE_NUMBER_FORMAT_PASS cases={cases} controls=09,0a,0c registers=4 glyph_table=system27')
    # Part 3. Installed S03 messages: the reference is the source message with each control replaced by
    # the bytes retail printed, decoded again; the runtime composes the same text and control offsets.
    import json
    compose=[]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:
        for field in (102,103,104,118,123,127,128):
            bundle=disc.field(field);block=unpack(bundle[struct.unpack_from('<I',bundle,0x14c)[0]:])
            count=struct.unpack_from('<I',block)[0]+1;offsets=struct.unpack_from(f'<{count}H',block,4)
            for index,message in enumerate(messages(block)):
                if not any(token['type']=='number' for token in message['tokens']):continue
                for values in ((0,0,0,0),(150,3,0,0),(600,65535,0,0),(-5,12,0,0)):
                    source=block[offsets[index]:];replaced=bytearray();cursor=0
                    while source[cursor]:
                        if source[cursor]==15 and source[cursor+1] in (9,10,12):
                            mode,signed={9:(0,0),10:(1,0),12:(1,1)}[source[cursor+1]];value=values[source[cursor+2]]&0xffffffff
                            magnitude=(-value)&0xffffffff if signed and value>=0x80000000 else value
                            text=bytes((table[2*(mode*16+(0xa if value>=0x80000000 else 0xb))+1],)) if signed else b''
                            replaced+=text+bytes(table[2*(mode*16+int(c))+1] for c in str(magnitude));cursor+=3
                        elif source[cursor]==15:step=2 if source[cursor+1]==4 else 3;replaced+=source[cursor:cursor+step];cursor+=step
                        else:replaced.append(source[cursor]);cursor+=1
                    reference=messages(struct.pack('<IHBB',0,8,1,1)+bytes(replaced)+b'\0')[0]
                    compose.append(dict(field=field,dialog=index,message=message,registers=list(values),text=reference['text'],tokens=reference['tokens']))
    if len(sys.argv)>2:Path(sys.argv[2]).write_text(json.dumps(dict(format=format_cases,compose=compose)))
    print(f'XENO_DIALOGUE_NUMBER_CASES messages={len(compose)//4} compose_cases={len(compose)} format_cases={len(format_cases)}')


if __name__=='__main__':main()
