# SPDX-License-Identifier: AGPL-3.0-only
"""Retail level growth (Result 801e308c, directory 16 file 2 at 801de000) cases for the typed C# ApplyLevels.
Usage: retail_level_growth_typed.py disc1.bin card-file OUT.json
Each case takes a real character record from the card (a native 0x2000-byte card file), sets its level / remaining
experience, gives both tracks (physical +801e44f0, ether +801e44f4) an experience gain and runs the original level-up
under unicorn (stub: none except the divide-by-zero trap corner at 801e398c, as retail_level_growth_cases.py). The
JSON holds the input record, gains, seed and the retail output record and seed; the C# side
(XenoDomainContracts --level-growth-cases=OUT.json) runs CombatOperation.ApplyLevels on the same inputs and compares.
"""
import json,struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import *
image,cardpath,out=sys.argv[1],sys.argv[2],sys.argv[3]
card=Path(cardpath).read_bytes();data=card[0x100:0x2000];record=data[0x24:0x24+0x978]
with XenogearsDisc(image) as disc:
    result=disc.file(disc.dirs[16]+2);exe=disc.executable();cont=disc.file(disc.dirs[18])
n=struct.unpack_from('<I',cont,0)[0];offs=[struct.unpack_from('<I',cont,4+4*i)[0] for i in range(n)]
nz=[o for o in offs if o];growth=unpack(cont[offs[0]:min([o for o in nz if o>offs[0]]+[len(cont)])])
thresholds=[struct.unpack_from('<I',growth,0xbac+4*l)[0] for l in range(200)]
def retail(rec,gains,seed,standard):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',exe,24);cpu.mem_write(load&0x1fffffff,exe[2048:2048+size]);cpu.mem_write(0x1de000,result)
    cpu.mem_write(0x120000,bytes(rec));cpu.mem_write(0x130000,growth)
    cpu.mem_write(0x1e44c4,struct.pack('<I',0x80100000));cpu.mem_write(0x1e44ec,struct.pack('<I',0x80120000));cpu.mem_write(0x1e44e8,struct.pack('<I',0x80130000));cpu.mem_write(0x1e44f0,struct.pack('<2I',*gains))
    cpu.mem_write(0x1022b6,struct.pack('<H',0x8000 if standard else 0));cpu.mem_write(0x5a1fc,struct.pack('<I',seed))
    cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    def dz(m,a,s,c):
        if m.reg_read(UC_MIPS_REG_V1)==0:
            num=m.reg_read(UC_MIPS_REG_A1);m.reg_write(UC_MIPS_REG_LO,1 if num&0x80000000 else 0xffffffff);m.reg_write(UC_MIPS_REG_HI,num);m.reg_write(UC_MIPS_REG_PC,a+4)
    cpu.hook_add(UC_HOOK_CODE,dz,begin=0x801e398c,end=0x801e398c)
    try:cpu.emu_start(0x801e308c,0x801ff000,count=4000000)
    except Exception as e:raise RuntimeError(f'pc {cpu.reg_read(UC_MIPS_REG_PC):08x} v1 {cpu.reg_read(UC_MIPS_REG_V1):x} level {rec[0x62]} gains {gains}') from e
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    return bytes(cpu.mem_read(0x120000,0xa4)),struct.unpack('<I',bytes(cpu.mem_read(0x5a1fc,4)))[0]
cases=[]
for ch in range(11):
    base=bytearray(record[0x26c+ch*0xa4:0x26c+(ch+1)*0xa4])
    if base[0x62]==0:continue
    variants=[('card',None,None)]+[(f'L{s}',s,15) for s in (1,10,20,30,40,60,90)]
    for name,start,span in variants:
        for seed in (1,77,4242,0x12345678):
            rec=bytearray(base)
            if start is None:
                gp=max(1,struct.unpack_from('<i',rec,0x44)[0]+thresholds[rec[0x62]+1]+5);ge=max(1,struct.unpack_from('<i',rec,0x48)[0]+5)
            else:
                rec[0x62]=start;rec[0x63]=start;struct.pack_into('<i',rec,0x44,1);struct.pack_into('<i',rec,0x48,1)
                gp=sum(thresholds[start+1:min(start+span,99)+1]);ge=gp
            for standard in ((True,False) if start==90 else (True,)):
                a,sa=retail(rec,(gp,ge),seed,standard)
                cases.append(dict(character=ch,variant=name,seed=seed,standard=standard,physical=gp,ether=ge,record=rec.hex(),retail=a.hex(),retail_seed=sa))
Path(out).write_text(json.dumps(dict(card=cardpath,thresholds=thresholds[:100],cases=cases)))
print('LEVEL_GROWTH_RETAIL cases',len(cases))
for ch in range(11):
    p=ch*0x110;print('growth',ch,'hp',struct.unpack_from('<2H',growth,p+0xb8),'ep',growth[p+0xc8],growth[p+0xc9],'atk',growth[p+0xbc],'def',growth[p+0xbe],'c4',growth[p+0xc4],'c6',growth[p+0xc6])
