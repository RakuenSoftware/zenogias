"""Check actor flag conversion against the owner's retail US field opcode."""
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
from asset_pipeline.field_events import FieldEventCompiler


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(Path(sys.argv[1]) if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable(); overlay=unpack(disc.file(36))
    base=0x8006faf0; table=0x800ae2a0
    handler=struct.unpack_from('<I',overlay,table-base+0x20*4)[0]
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<II',executable,24); cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]); cpu.mem_write(base&0x1fffffff,overlay)
    cpu.mem_write(0xb0078,struct.pack('<I',0x80150000)); cpu.mem_write(0xadc00,struct.pack('<I',0x80140000)); cpu.mem_write(0xadbf8,struct.pack('<I',0x80160000))
    header=bytearray(0xc4); struct.pack_into('<I',header,0x80,1)
    compiled={}
    for value in (*range(128),0x7fff,0x7f80):
        source=bytes(header)+bytes([0x20])+struct.pack('<H',value|0x8000)+bytes([0])
        edge=FieldEventCompiler(source,field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        assert not edge['commands'], 'Actor flags must not become guessed physics commands.'
        compiled[value]=edge['effects']
    count=0
    for before in (0,0xffffffff,0xa5a5a5a5,0x080000bc,0x13572468):
        for value in (*range(128),0x7fff,0x7f80):
            cpu.mem_write(0x150000,struct.pack('<I',before)); cpu.mem_write(0x1500cc,struct.pack('<H',0)); cpu.mem_write(0x140000,bytes([0x20])+struct.pack('<H',value|0x8000))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000); cpu.reg_write(UC_MIPS_REG_RA,0x801ff000); cpu.emu_start(handler,0x801ff000,count=100000)
            expected=before
            for effect in compiled[value]:
                assert effect['op']=='math' and effect['path']==['entities','0','flags0'] and effect['bits']==32 and not effect['signed']
                expected=(expected&effect['value']) if effect['operator']=='bit_and' else (expected|effect['value'])
                expected&=0xffffffff
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            assert struct.unpack('<I',cpu.mem_read(0x150000,4))[0]==expected,(hex(before),hex(value))
            assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==3
            count+=1
    flag_cases=0
    for opcode,mask in ((0xcd,0x800000),(0xce,0x800000)):
        entry=struct.unpack_from('<I',overlay,table-base+opcode*4)[0]
        source=bytes(header)+bytes((opcode,0));edge=FieldEventCompiler(source,field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        assert not edge['commands'], 'A source flag write must not invent an additional physics command.'
        for before in (0,0xffffffff,0xa5a5a5a5):
            cpu.mem_write(0x150000,struct.pack('<I',before));cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0x140000,bytes((opcode,0)))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(entry,0x801ff000,count=1000)
            expected=before|mask if opcode==0xcd else before&~mask
            assert struct.unpack('<I',cpu.mem_read(0x150000,4))[0]==expected
            assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==1
            effect=edge['effects'][0];assert effect['operator']==('bit_or' if opcode==0xcd else 'bit_and')
            assert (before|effect['value'] if opcode==0xcd else before&effect['value'])&0xffffffff==expected
            flag_cases+=1
    packed_cases=0
    for packed in (0x0800,0x081f,0x0983,0x0fff,0x7fff):
        address=(packed>>4)&~1;mask=1<<(packed&15)
        for before in (0,65535,0x8000):
            for opcode in (0x0a,0x0b,0xfb):
                source=(bytes((0xfb,))+struct.pack('<HH',packed,6)+bytes((0,0))) if opcode==0xfb else bytes((0xfe,opcode))+struct.pack('<H',packed)+bytes((0,))
                compiled=FieldEventCompiler(bytes(header)+source,field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
                table_address=table if opcode==0xfb else 0x800ae6a0
                entry=struct.unpack_from('<I',overlay,table_address-base+opcode*4)[0]
                cpu.mem_write(0xc3a68+address,struct.pack('<H',before));cpu.mem_write(0x1500cc,struct.pack('<H',0 if opcode==0xfb else 1));cpu.mem_write(0x140000,source)
                cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(entry,0x801ff000,count=1000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                after=struct.unpack('<H',cpu.mem_read(0xc3a68+address,2))[0]
                pc=struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]
                if opcode==0xfb:
                    assert after==before and pc==(5 if before&mask else 6)
                    assert compiled['when']==dict(path=['vars',str(address)],op='mask',value=mask)
                else:
                    assert after==((before|mask) if opcode==0x0a else (before&~mask)) and pc==4
                    effect=compiled['effects'][0]
                    assert effect==dict(op='math',path=['vars',str(address)],operator='set_bit' if opcode==0x0a else 'clear_bit',value=packed&15,bits=16,signed=False)
                packed_cases+=1
    print(f'XENO_RETAIL_PACKED_FLAGS_PASS cases={packed_cases} real_operand_reader=1 real_word_bank=1 branch_set_clear=1 odd_word_address_alias=1')
    print(f'XENO_RETAIL_SURFACE_FLAG_PASS cases={flag_cases} source_mask=1 no_guessed_physics_command=1')
    print(f'XENO_RETAIL_ACTOR_FLAGS_PASS handler={handler:08x} cases={count} actual_converter=1 no_physics_guesses=1 exact_mask=1 reserved_input_ignored=1 unrelated_flags_preserved=1')


if __name__=='__main__':main()
