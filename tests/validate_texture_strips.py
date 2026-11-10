"""Compare the installed strip texture contract with the owner's original GPU copies."""
import argparse
import hashlib
from pathlib import Path
import struct
import sys
import tempfile
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--disc',required=True,type=Path);parser.add_argument('--executable',required=True,type=Path);args=parser.parse_args()
    executable=args.executable.read_bytes();assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(36));program=compile_disc_field(disc,49,party=[0,2],reachable_only=True)
    animations=program['source']['texture_animations'];assert len(animations)==1
    parameters=animations[0]['parameters'];assert parameters==[480,192,32,64,32,480,128,16]
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    actor=0x80120000;cpu.mem_write(0xb0078,struct.pack('<I',actor));cpu.mem_write(0xadb8c,bytes(4));cpu.mem_write(0xafea8,bytes(2));cursor=0x80140000;copies=[];operand_values={}
    def intercept(machine,address,*_):
        nonlocal cursor
        if address==0x80031bdc:
            result=cursor;cursor+=(machine.reg_read(UC_MIPS_REG_A0)+15)&~15
            machine.reg_write(UC_MIPS_REG_V0,result)
        elif address in (0x800acdb8,0x800acdec):machine.reg_write(UC_MIPS_REG_V0,operand_values[machine.reg_read(UC_MIPS_REG_A0)])
        elif address==0x8004495c:
            rect=struct.unpack('<4H',machine.mem_read(machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff,8))
            copies.append((rect,machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x80031bdc,0x80032498,0x800acdb8,0x800acdec,0x8004495c):cpu.hook_add(UC_HOOK_CODE,intercept,begin=address,end=address)
    for index,value in enumerate(parameters):operand_values[index*2+1]=value
    for register,value in ((UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800921e8,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    record=struct.unpack('<I',cpu.mem_read(0xafeac,4))[0];values=struct.unpack('<8h2I',cpu.mem_read(record&0x1fffffff,24))
    assert values[:8]==(480,192,32,64,2,32,480,128),values
    speeds,accumulators=values[8:];assert list(cpu.mem_read(speeds&0x1fffffff,32))==[16]*32
    assertions=cases=0;drawing_cases=[]
    for velocity in (-128,-26,-1,0,16,127):
        cpu.mem_write(accumulators&0x1fffffff,bytes(64));cpu.mem_write(speeds&0x1fffffff,bytes([16]*32))
        operand_values={1:0,3:16,5:velocity&65535}
        for register,value in ((UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80092148,0x801ff000,count=10000)
        assert cpu.mem_read((speeds&0x1fffffff)+16,1)[0]==velocity&255
        for tick in range(1,601):
            copies.clear()
            for register,value in ((UC_MIPS_REG_A0,record),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80027eac,0x801ff000,count=20000);assert len(copies)==64
            for strip in range(32):
                phase=(tick*(velocity if strip==16 else 16))&65535;phase=phase-65536 if phase>=32768 else phase;offset=((phase>>4)&65535)%32
                assert copies[strip*2:strip*2+2]==[((480,192+strip*2,offset,2),480+32-offset,128+strip*2),((480+offset,192+strip*2,32-offset,2),480,128+strip*2)],(velocity,tick,strip,copies[strip*2:strip*2+2])
                assertions+=2
            cases+=1
        drawing_cases.append(list(copies))
    print(f'XENO_RETAIL_TEXTURE_STRIPS_PASS cases={cases} gpu_copies={assertions} actual_constructor=1 actual_velocity_write=1 signed_accumulators=1 source_destination=1')
    with XenogearsDisc(args.disc) as disc,tempfile.TemporaryDirectory(prefix='xeno-native-strip-drawings-') as folder:
        importer=FieldAssetImporter(disc,49);document=importer.export(folder);originals=dict(importer.textures);base_words=importer.texture_words.copy();drawings=document['texture_strips']['0']['drawings']
        assert len(drawings)==1 and drawings[0]['spans']
        for copies in drawing_cases:
            importer.texture_words=base_words.copy();importer.textures={}
            for (sx,sy,width,height),dx,dy in copies:importer.texture_words[dy:dy+height,dx:dx+width]=base_words[sy:sy+height,sx:sx+width]
            for drawing in drawings:
                target=drawing['texture'];_,status,clut,*region=target.split('-');status=int(status,16);clut=int(clut,16)
                if region and region[0]=='atlas':key=importer.texture(status,clut,layout=importer.texture_layouts[target])
                else:key=importer.texture(status,clut,tuple(map(int,region)) if region else None)
                expected=importer.textures[key].convert('RGBA');pixels=np.asarray(originals[target].convert('RGBA')).copy();source=np.asarray(originals[drawing['source']].convert('RGBA'))
                for strip,x,y,length,sx,sy,packing,repeat in drawing['spans']:
                    offset=copies[strip*2][0][2]*packing;indices=(sx+offset+(0 if repeat else np.arange(length)))%source.shape[1]
                    pixels[y,x:x+length]=source[sy,indices]
                assert expected.tobytes()==pixels.tobytes(),'Installed texture strip spans differ from original GPU copies.'
    print(f'XENO_RETAIL_TEXTURE_DRAWINGS_PASS cases={len(drawing_cases)} actual_field=49 actual_atlas=1 original_gpu_copy_pixels=1 padding=1')
    # Field 285 scrolls a 128-word source that spans two texture pages (704-831): the retail constructor and
    # per-frame copier run with its own operands, and the installed drawings must match their GPU copies.
    with XenogearsDisc(args.disc) as disc:
        wide=compile_disc_field(disc,285,party=[0,2],reachable_only=True)['source']['texture_animations']
    assert [animation['parameters'] for animation in wide]==[[704,0,128,128,1,576,0,65504]],wide
    operand_values={index*2+1:value for index,value in enumerate(wide[0]['parameters'])}
    cpu.mem_write(0xafea8,bytes(2))
    for register,value in ((UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800921e8,0x801ff000,count=100000);record=struct.unpack('<I',cpu.mem_read(0xafeac,4))[0]
    accumulators=struct.unpack('<I',cpu.mem_read((record&0x1fffffff)+20,4))[0];cpu.mem_write(accumulators&0x1fffffff,bytes(2))
    wide_cases=[]
    for tick in range(1,40):
        copies.clear()
        for register,value in ((UC_MIPS_REG_A0,record),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80027eac,0x801ff000,count=20000);assert len(copies)==2,copies
        offset=copies[0][0][2];assert copies==[((704,0,offset,128),576+128-offset,0),((704+offset,0,128-offset,128),576,0)],copies
        wide_cases.append(list(copies))
    assert len({case[0][0][2] for case in wide_cases})>8
    with XenogearsDisc(args.disc) as disc,tempfile.TemporaryDirectory(prefix='xeno-native-wide-strip-') as folder:
        importer=FieldAssetImporter(disc,285);document=importer.export(folder);originals=dict(importer.textures);base_words=importer.texture_words.copy();drawings=document['texture_strips']['0']['drawings']
        assert drawings and all(drawing['spans'] for drawing in drawings)
        pages={(int(drawing['texture'].split('-')[1],16)&15) for drawing in drawings};assert pages<={9,10},pages
        for copies in wide_cases:
            importer.texture_words=base_words.copy();importer.textures={}
            for (sx,sy,width,height),dx,dy in copies:importer.texture_words[dy:dy+height,dx:dx+width]=base_words[sy:sy+height,sx:sx+width]
            for drawing in drawings:
                target=drawing['texture'];_,status,clut,*region=target.split('-');status=int(status,16);clut=int(clut,16)
                if region and region[0]=='atlas':key=importer.texture(status,clut,layout=importer.texture_layouts[target])
                else:key=importer.texture(status,clut,tuple(map(int,region)) if region else None)
                expected=importer.textures[key].convert('RGBA');pixels=np.asarray(originals[target].convert('RGBA')).copy();source=np.asarray(originals[drawing['source']].convert('RGBA'))
                for strip,x,y,length,sx,sy,packing,repeat in drawing['spans']:
                    offset=copies[strip*2][0][2]*packing;indices=(sx+offset+(0 if repeat else np.arange(length)))%source.shape[1]
                    pixels[y,x:x+length]=source[sy,indices]
                assert expected.tobytes()==pixels.tobytes(),'Installed page-spanning strip spans differ from original GPU copies.'
    print(f'XENO_RETAIL_WIDE_TEXTURE_STRIPS_PASS cases={len(wide_cases)} actual_field=285 source_pages=11-12 drawings={len(drawings)} original_gpu_copy_pixels=1')
    fog=[]
    def fog_register(machine,address,*_):
        fog.append((address,machine.reg_read(UC_MIPS_REG_A0)));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x8004a0a4,0x8004a0b0):cpu.hook_add(UC_HOOK_CODE,fog_register,begin=address,end=address)
    for near,far in ((1000,1200),(1000,1099),(1000,1100),(17400,-32476),(-100,120),(18000,-32600)):
        fog.clear()
        for register,value in ((UC_MIPS_REG_A0,near&0xffffffff),(UC_MIPS_REG_A1,far&0xffffffff),(UC_MIPS_REG_A2,320),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80048ab0,0x801ff000,count=1000);assert len(fog)==(2 if far-near>=100 else 0),(near,far,fog)
    print('XENO_RETAIL_FOG_SPAN_PASS cases=6 inclusive_minimum=100 short_span_retains_registers=1 signed_overflow_retains_registers=1')


if __name__=='__main__':main()
