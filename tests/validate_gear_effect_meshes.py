"""Check one owned Gear TMD against the retail object/primitive allocator.

This is a geometry-format check. Battle material overrides, model-unit scale,
controller animation and complete attack playback are not qualified here.
"""
import argparse
import hashlib
import json
import numpy as np
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0


class Textures:
    def __init__(self):self.references=[]
    def texture(self,page,palette,region):
        self.references.append((page,palette,region));return f'{page:x}.{palette:x}.{region}'


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',nargs='?',type=Path,default=Path('disc1.bin'));parser.add_argument('--export',type=Path);args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        assert hashlib.sha256(disc.file(disc.dirs[42])).hexdigest()=='f186fcbf5f24e050e4286f33f3685ebc72ea0eb5b08dc0d09ff629ff750cf7de'
        overlay=unpack(disc.file(disc.dirs[1]+14))
        assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        effects=BattleEffectCompiler(disc);source=effects.source(2)
        # Verified medium-attack child: F3's signed operand is relative to its
        # first operand byte, not the beginning of the instruction or bundle.
        opcode=0x38a;assert source[opcode]==0xf3
        pointer=opcode+1+int.from_bytes(source[opcode+1:opcode+4],'little',signed=True)
        assert pointer==0x530
        data=source[pointer:];textures=Textures();geometry=FieldAssetImporter.tmd_model(textures,data,vertex_scale=1/64)
        assert len(geometry['blocks'])==1
        vertices=sum(len(group['vertices']) for block in geometry['blocks'] for group in block['groups'])
        assert vertices==12 and len(textures.references)==4
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,data)
        for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b168c,0x801ff000,count=100)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        header=cpu.reg_read(UC_MIPS_REG_V0);assert header==0x8010000c
        cpu.reg_write(UC_MIPS_REG_A0,header);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x800b16a4,0x801ff000,count=1000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        packet_bytes=cpu.reg_read(UC_MIPS_REG_V0)
        assert packet_bytes==128 and packet_bytes==vertices//3*32
        coloured=effects.source('ability.78')[0x438:];colour_textures=Textures();colour_geometry=FieldAssetImporter.tmd_model(colour_textures,coloured,vertex_scale=1/64)
        assert colour_textures.references==[]
        assert sum(len(group['vertices']) for block in colour_geometry['blocks'] for group in block['groups'])==180
        cpu.mem_write(0x110000,coloured)
        for register,value in ((UC_MIPS_REG_A0,0x80110000),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b168c,0x801ff000,count=100);cpu.reg_write(UC_MIPS_REG_A0,cpu.reg_read(UC_MIPS_REG_V0));cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800b16a4,0x801ff000,count=1000)
        assert cpu.reg_read(UC_MIPS_REG_V0)==1200
        print('XENO_GOURAUD_TMD_SOURCE_PASS triangles=60 textured=0 quad_packets=24 triangle_packets=12 retail_packet_bytes=1200 original_allocator=1')
        if args.export is not None:
            context=FieldAssetImporter.__new__(FieldAssetImporter)
            context.texture_words=np.asarray(effects.sprites[2].vram,dtype=np.uint16).reshape(512,1024);context.textures={}
            geometry=context.tmd_model(data,vertex_scale=1/64)
            args.export.mkdir(parents=True,exist_ok=True);textures={}
            for name,image in context.textures.items():
                assert image.convert('RGBA').getchannel('A').getextrema()[1]>0, 'A blank atlas cannot qualify original effect rendering.'
                filename=name+'.png';image.save(args.export/filename);textures[name]=filename
            document=dict(schema=1,presentation_hz=60,models=[geometry],objects=[dict(id=0,model=0,position=[0,0,0])],textures=textures,walkmeshes=[],source=dict(kind='owned_tmd_geometry_fixture',controller='unqualified',auxiliary_sha256=hashlib.sha256(disc.file(disc.dirs[42])).hexdigest(),model_offset=pointer))
            (args.export/'model.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        print(f'XENO_GEAR_TMD_SOURCE_PASS objects=1 triangles={vertices//3} retail_packet_bytes={packet_bytes} object_relative_pointers=1 textured_triangles=1 runtime_integration=unqualified')

if __name__=='__main__':main()
