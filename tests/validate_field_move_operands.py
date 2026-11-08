"""Compare 4C/4D operand conversion with the owner's US field overlay."""
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0, UC_MIPS_REG_S3, UC_MIPS_REG_S4, UC_MIPS_REG_S5

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
from asset_pipeline.field_events import FieldEventCompiler


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(Path(sys.argv[1]) if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable(); overlay=unpack(disc.file(36))
    base=0x8006faf0; table=0x800ae2a0
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<II',executable,24); cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]); cpu.mem_write(base&0x1fffffff,overlay)
    cpu.mem_write(0xafd1c,bytes(4)); cpu.mem_write(0xafb10,struct.pack('<I',0x80120000))
    cpu.mem_write(0x120004,struct.pack('<I',0x80130000)); cpu.mem_write(0x12004c,struct.pack('<I',0x80150000))
    cpu.mem_write(0xb0078,struct.pack('<I',0x80150000)); cpu.mem_write(0xadc00,struct.pack('<I',0x80140000)); cpu.mem_write(0xadbf8,struct.pack('<I',0x80160000))
    cpu.mem_write(0x160000,bytes(0x100))
    # Length evaluation precedes operand reads. Its GTE arithmetic is outside
    # this contract; retain its scalar argument so execution reaches the decoder.
    def length(machine,address,size,data):
        machine.reg_write(UC_MIPS_REG_V0,abs(machine.reg_read(UC_MIPS_REG_A0)))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,length,begin=0x80099a8c,end=0x80099a8c)
    def decoded(machine,address,size,data):machine.emu_stop()
    cpu.hook_add(UC_HOOK_CODE,decoded,begin=0x80097d98,end=0x80097d98)
    header=bytearray(0xc4); struct.pack_into('<I',header,0x80,1); count=0
    for opcode in (0x4c,0x4d):
        handler=struct.unpack_from('<I',overlay,table-base+opcode*4)[0]
        for flags in (0,0x20,0x40,0x60,0x80,0xa0,0xc0,0xe0):
            for values in ((-32768,-1234,-1),(0,1,32767),(77,-88,99)):
                operands=[value&65535 if flags&mask else 0x400+index*2 for index,(value,mask) in enumerate(zip(values,(0x80,0x40,0x20)))]
                code=bytes((opcode,))+struct.pack('<HHBH',operands[0],operands[1],flags,operands[2])+(struct.pack('<H',0x8003) if opcode==0x4d else b'')+bytes((0,))
                cpu.mem_write(0x140000,code); cpu.mem_write(0x150000,bytes(0x160)); cpu.mem_write(0x150076,struct.pack('<H',256))
                cpu.mem_write(0xc3e68,struct.pack('<hhh',*values)); cpu.reg_write(UC_MIPS_REG_SP,0x801fe000); cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(handler,0x801ff000,count=100000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x80097d98,'The retail decoder did not reach its operand boundary.'
                actual=tuple(((cpu.reg_read(register)+2**31)%2**32)-2**31 for register in (UC_MIPS_REG_S5,UC_MIPS_REG_S4,UC_MIPS_REG_S3))
                assert actual==values,(hex(opcode),hex(flags),actual,values)
                edge=FieldEventCompiler(bytes(header)+code,field=9).compile()['flow']['nodes']['pc.0000']['transitions'][0]
                converted={}
                for effect in edge['effects']:
                    axis=effect['path'][-1]
                    if effect['op']=='set':converted[axis]=round(effect['value']*64*(-1 if axis=='y' else 1))
                    else:converted[axis]=values[(int(effect['value_path'][1])-0x400)//2]
                assert tuple(converted[axis] for axis in ('x','z','y'))==actual
                count+=1
    print(f'XENO_RETAIL_FIELD_MOVE_OPERANDS_PASS cases={count} actual_converter=1 opcodes=2 flags_offset=5 height_offset=6 original_variable_bank=2048')


if __name__=='__main__':main()
