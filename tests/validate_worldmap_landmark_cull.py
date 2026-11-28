# SPDX-License-Identifier: AGPL-3.0-only
"""Retail landmark draw 800848f4 over the cutscene modes' frames: which instances reach the model draw 8002c700 (80084cb0).

For each cutscene mode (8..18) the 'look' pad script runs in validate_worldmap_cutscenes.run; every STEP-th frame the
frame's view 8009c808, target 8009be28, GTE offset y 8009be0c and landmark instances (rotation +0x20, place +8..+0x10, +0x50
parent, +0 hidden) are put into a fresh sandbox of the record, and 800848f4 runs as retail code with every COP2
instruction on tests/psx_gte.Gte (H 0x100 = the program's projection, offset (0xa0, 8009be0c)). The model draw 8002c700 is
hooked: its instances are the drawn ones. --export-cases writes the rows for the domain contract
(--worldmap-landmark-cull=): WorldMapLandmarkCull must draw exactly those (instances whose +0 is set are skipped before).
"""
import argparse,json,struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]));sys.path.insert(0,str(Path(__file__).resolve().parent))
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_S2,UC_MIPS_REG_PC,UC_MIPS_REG_RA
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import Sandbox
from tests.validate_worldmap_package import RetailMap
from tests.validate_worldmap_cutscenes import Cutscene,LANDMARKS,INSTANCES,run
from tests.validate_worldmap_sea_objects import Objects
from tests.psx_gte import Gte
import psx_gte_full
H=0x100


class FlagGte(psx_gte_full.Gte):
    """The model with the FLAG register (control 31) of the perspective transforms, which 80084c38 reads after its RTPS: every
    command clears it; RTPS / RTPT set MAC1..3 overflow (bits 30..25: beyond +-2^43), IR1 / IR2 saturated (24, 23) and IR3
    (22, not in the summary), SZ3 clamped (18), the division overflow (17: H >= SZ3 * 2), SX2 / SY2 clamped (14, 13), and
    bit 31 as the summary of bits 30..23 and 18..13 (psx-spx, GTE Flag register)."""
    def command(self, word):
        self.c[31] = 0; super().command(word)

    def rtp(self, n, sf, last):
        r = self.matrix(0); t = [psx_gte_full.s32(self.c[5]), psx_gte_full.s32(self.c[6]), psx_gte_full.s32(self.c[7])]; v = self.vector(n)
        macs = [t[i] * 0x1000 + r[i][0] * v[0] + r[i][1] * v[1] + r[i][2] * v[2] for i in range(3)]
        flag = self.c[31]
        for i, m in enumerate(macs):
            if m >= 1 << 43: flag |= 1 << (30 - i)
            elif m < -(1 << 43): flag |= 1 << (27 - i)
        ir = [m >> 12 for m in macs]
        for i, bit in enumerate((24, 23, 22)):
            if not -0x8000 <= ir[i] <= 0x7fff: flag |= 1 << bit
        z = macs[2] >> 12
        if not 0 <= z <= 0xffff: flag |= 1 << 18
        h = self.c[26] & 0xffff
        if h >= max(0, min(0xffff, z)) * 2: flag |= 1 << 17
        super().rtp(n, sf, last)
        sxy = self.d[14]
        x, y = (macs[0] >> 12), (macs[1] >> 12)
        q = psx_gte_full.divide(h, self.d[19]); ir1, ir2 = max(-0x8000, min(0x7fff, ir[0])), max(-0x8000, min(0x7fff, ir[1]))
        sx = (ir1 * q + psx_gte_full.s32(self.c[24])) >> 16; sy = (ir2 * q + psx_gte_full.s32(self.c[25])) >> 16
        if not -0x400 <= sx <= 0x3ff: flag |= 1 << 14
        if not -0x400 <= sy <= 0x3ff: flag |= 1 << 13
        if flag & 0x7f87e000: flag |= 0x80000000
        self.c[31] = flag

    def read_control(self, r):
        return self.c[31] & 0xffffffff if r == 31 else super().read_control(r)

def draw(disc,record,words):
    box=Sandbox(disc);cpu=box.cpu;cpu.mem_map(0x1f800000,0x1000);cpu.mem_map(0x200000,0x400000)
    retail=RetailMap(disc,box.program,record);box.load_map(retail)
    cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=cpu;cut.program=box.program;cut.saved={};cut.log=[];cut.disc=disc
    box.word(0x8009c620,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,record)
    n=len(words['instances'])
    box.word(0x8009be24,0x801d0000);box.write(0x801d0000,bytes(0x2000));box.word(0x8009c610,record)
    Objects(box,cut,record)
    # the frame's instances as the oracle's snapshot holds them, after the object set-up (which places its own)
    for i,inst in enumerate(words['instances']):
        rec=bytearray(box.read(LANDMARKS+i*0x54,0x54));struct.pack_into('<9h',rec,0x20,*inst[:9]);struct.pack_into('<3i',rec,8,*inst[9:12])
        struct.pack_into('<I',rec,0x50,LANDMARKS+inst[12]*0x54 if inst[12]>=0 else 0);struct.pack_into('<h',rec,0,inst[13]);box.write(LANDMARKS+i*0x54,rec)
    # 80071b9c selects the record as the cutscene's entry does: its chunk counts 8009d160 / 8009d2b4, which the short way round
    # (80093534) reads; the object set-up above leaves them otherwise.
    box.call(0x80071b9c,record-1,0);depth=(box.word(0x8009d160),box.word(0x8009d2b4))
    box.half(0x8009d7e0,n);box.word(0x8009d7f0,0)
    v=words['view'];box.write(0x8009c808,struct.pack('<9h2x3i',*v[:9],*v[9:]));box.write(0x8009be28,struct.pack('<4i',*words['target'],0))
    box.word(0x801d7000+0x70,0x801d8000);box.write(0x801d8000,bytes(0x10000));box.word(0x8009be3c,0x801d7000)
    g=Gte();g.model=FlagGte();g.patch(cpu,0x80010000,0x80059800);g.patch(cpu,0x8006faf0,0x8006faf0+len(box.program))
    m=g.model;m.write_control(26,H);m.write_control(24,0xa0<<16);m.write_control(25,(words['centre']&0xffff)<<16);m.write_control(29,0x155);m.write_control(30,0x100)
    drawn=[]
    def code(c,address,size,data):
        if address==0x80084cb0:
            drawn.append(c.reg_read(UC_MIPS_REG_S2)//0x54)
            c.reg_write(UC_MIPS_REG_PC,0x80084cb8);return   # the model draw itself is not needed: skip 8002c700
        g.step(c,address)
    cpu.hook_add(UC_HOOK_CODE,code,begin=0x80010000,end=0x8009bbb0)
    assert depth==(box.word(0x8009d160),box.word(0x8009d2b4)) and depth[1],depth
    box.call(0x800848f4)
    return drawn

def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--modes',default='8,10,12,13,14,15,16,17,18')
    parser.add_argument('--step',type=int,default=40)
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args();rows=[];culled=0
    with XenogearsDisc(args.disc) as disc:
        for mode in (int(x) for x in args.modes.split(',')):
            case=run(disc,mode,'look',0)
            for index in range(0,len(case['frames']),args.step):
                words=case['frames'][index]['words']
                if not words['instances']:continue
                d=draw(disc,mode+1,words);shown=[i for i,inst in enumerate(words['instances']) if inst[13]==0]
                culled+=len(shown)-len(d)
                rows.append(dict(mode=mode,record=mode+1,frame=index,view=words['view'],target=words['target'],centre=words['centre'],h=H,instances=words['instances'],drawn=d))
            print(f'XENO_WORLDMAP_LANDMARK_CULL mode={mode} frames={len(case["frames"])} rows={sum(1 for r in rows if r["mode"]==mode)} drawn={sum(len(r["drawn"]) for r in rows if r["mode"]==mode)}',flush=True)
    if args.export_cases:args.export_cases.write_text(json.dumps(rows,separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_LANDMARK_CULL_ORACLE rows={len(rows)} culled={culled}',flush=True)

if __name__=='__main__':main()
