"""Compare the Gear ribbon record decoder with the owned retail timed-event handler.

This checks the emitter's operands, disabled-record size and exact fixed-point
colour increments. It does not qualify the complete medium-attack effects or
assert pixel-identical PlayStation blending.
"""
import argparse
import hashlib
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.gear_events import GearEventCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC


def compare(overlay,raw):
    records,end=GearEventCompiler.timed_events(raw,0,1)
    assert end==len(raw)
    record=records[0]
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    cpu.mem_write(0x110000,raw)
    cpu.mem_write(0x120000,bytes([0xab])*0x70*4)
    mecha=bytearray(0x120)
    struct.pack_into('<hh',mecha,0x98,record['frame'],-1)
    struct.pack_into('<hhI',mecha,0x9c,0,1,0x80110000)
    mecha[0x10c]=4;struct.pack_into('<I',mecha,0x110,0x80120000)
    cpu.mem_write(0x100000,bytes(mecha))
    for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800ae2a4,0x801ff000,count=2000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    assert struct.unpack('<I',cpu.mem_read(0x1000a0,4))[0]==0x80110000+len(raw)
    target=0x120000+record['slot']*0x70
    state=bytes(cpu.mem_read(target,0x70))
    if not record['enabled']:
        assert state==b'\xff\xff'+bytes([0xab])*0x6e
        return
    assert struct.unpack_from('<h',state)[0]==record['bone']
    # 800ae924: the mode byte is the record type minus 3 (type 3 screen samples, type 4 world samples).
    assert state[2]==record['type']-3 and state[3]==record['semitransparent']
    assert struct.unpack_from('<3h',state,0xc)==tuple(record['start'])
    assert struct.unpack_from('<3h',state,0x14)==tuple(record['end'])
    assert struct.unpack_from('<4h',state,0x5c)==(0,-1,min(record['interval'],7),record['lifetime'])
    assert struct.unpack_from('<3h',state,0x64)==tuple(value*64 for value in record['initial_color'])
    expected=tuple(int((a-b)*64/record['lifetime']) for a,b in zip(record['initial_color'],record['end_color']))
    assert struct.unpack_from('<3h',state,0x6a)==expected


def compare_fade_clock(overlay,iterations):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    pool=struct.pack('<Ihh',0x80110000,1,0);cpu.mem_write(0x100000,pool)
    segment=bytearray(0x7c)
    struct.pack_into('<h',segment,0x1e,8)
    struct.pack_into('<6h',segment,0x20,64*64,32*64,223*64,512,256,1784)
    cpu.mem_write(0x110000,bytes(segment))
    def matrix_call(machine,address,size,context):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x80049efc,0x80049f8c):cpu.hook_add(UC_HOOK_CODE,matrix_call,begin=address,end=address)
    for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,0x80120000),(UC_MIPS_REG_A2,iterations),(UC_MIPS_REG_A3,0x80130000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800a2fd8,0x801ff000,count=1000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    after=bytes(cpu.mem_read(0x110000,0x7c))
    assert struct.unpack_from('<h',after,0x16)[0]==iterations
    assert struct.unpack_from('<3h',after,0x20)==(4096-512*iterations,2048-256*iterations,14272-1784*iterations)
    assert after[0x30:0x33]==bytes((64,32,223)), 'The renderer draws the current colour before advancing its animation-clock age.'


def compare_screen_piece(overlay):
    """800a2fd8 draws a type-3 piece (+0e = 0) from its stored screen points into the ordering table's first slot."""
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    cpu.mem_write(0x100000,struct.pack('<Ihh',0x80110000,1,0))
    segment=bytearray(0x7c);points=(11,-7),(300,20),(-40,200),(150,222)
    for index,(x,y) in enumerate(points):struct.pack_into('<2h',segment,index*8,x,y)
    struct.pack_into('<h',segment,0xe,0);struct.pack_into('<h',segment,0x1e,8)
    cpu.mem_write(0x110000,bytes(segment));cpu.mem_write(0x130000,struct.pack('<4I',0x00ffffff,0x00ffffff,0x00ffffff,0x00ffffff))
    def matrix_call(machine,address,size,context):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x80049efc,0x80049f8c):cpu.hook_add(UC_HOOK_CODE,matrix_call,begin=address,end=address)
    cpu.mem_write(0x1fe010,struct.pack('<6I',0,0,0,0,0,0))
    for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,0x80120000),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_A3,0x80130000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800a2fd8,0x801ff000,count=1000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    after=bytes(cpu.mem_read(0x110000,0x7c))
    assert [struct.unpack_from('<2h',after,0x34+index*8) for index in range(4)]==list(points),'Screen pieces draw their stored projected points.'
    assert struct.unpack('<I',cpu.mem_read(0x130000,4))[0]&0xffffff==0x11002c,'Screen pieces link into the first ordering-table slot.'
    return True


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',nargs='?',type=Path,default=Path('disc1.bin'));args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14))
        assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        rig=BattleAssetImporter(disc,2,2).rig_importers()['battle-2-2-weltall']
        poses=rig.parts(rig.parts(rig.parts(rig.auxiliary_data[2])[0])[0])
        records=GearEventCompiler.pose_events(poses[2])
        owned=[bytes.fromhex(record['source']['bytes']) for record in records if record['type']==4]
        assert len(owned)==2 and [len(raw) for raw in owned]==[28,6]
        cases=list(owned)
        for kind in (3,4):
            for slot in range(4):
                for interval in (0,1,7,9):
                    for lifetime in (1,8,31):
                        cases.append(struct.pack('<h6B6B6h2B',5,kind,slot,1,15,interval,lifetime,64,32,223,11,60,255,-480,128,64,320,-192,-64,1,0))
                cases.append(struct.pack('<h4B',16,kind,slot,0,0))
        for raw in cases:compare(overlay,raw)
        for iterations in (0,1,2):compare_fade_clock(overlay,iterations)
        compare_screen_piece(overlay)
        print(f'XENO_GEAR_RIBBON_SOURCE_PASS cases={len(cases)} screen_mode_cases={sum(raw[2]==3 for raw in cases)} retail_records=2 active_bytes=28 stop_bytes=6 fixed_point_colors=1 fade_clock_cases=3 zero_iteration_draw=1 screen_piece_first_slot=1 source_overlay_sha256={hashlib.sha256(overlay).hexdigest()}')

if __name__=='__main__':main()
