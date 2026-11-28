# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the Yggdrasil's scripted departure (arrival mode 3, field 290 -> Bart's Lair) with the retail routines.

The sandbox of validate_worldmap_encounters.py runs, over the loaded configuration-2 map:
  * 800941c4, the aim at a waypoint (ratan2 8004b32c, rsin 8003f8b0, rcos 8003f8cc of the owned executable);
  * 8008bec8, the per-axis move toward it (with the wrap 80093354 and altitude 80093978 it calls);
  * 8008fda0..8008fe20, the drawn heading's turn toward the aim.
A reference built only from the installed package (yggdrasil section) and the executable's ratan2 octant is checked
step by step against those routines over many points, then plays the whole mode-3 departure from the earned saved
position; --export-cases writes that trajectory for the typed owner's contract (worldmap_contracts --yggdrasil=).
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_S2,UC_MIPS_REG_SP

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from oracle.worldmap_package import WorldMapPackage
from tests.validate_worldmap_encounters import RETURN,STATE,Sandbox
from tests.validate_worldmap_package import RetailMap

TASK=0x801c2000
DEPTH=0x8009d2b4         # chunk rows read by 80093354
SAVED_HEADING=STATE+0x1832


class Reference:
    """The typed owner's rules (runtime/worldmap/WorldMapYggdrasil.cs) over installed data."""
    def __init__(self,ygg,octant,sine,cosine,departure,x,z,heading,kind):
        self.octant,self.sine,self.cosine=octant,sine,cosine;self.arrive,self.turn=ygg['arrive'],ygg['turn']
        self.speed=ygg['speeds'][kind];self.departure=departure
        self.x,self.z=x<<12,z<<12;self.saved=heading&0xffff;self.heading=heading;self.state=0x28;self.index=0;self.timer=0;self.aim=0;self.done=False
        self.dx=self.dz=0;self.tx=self.tz=0

    def atan2(self,a,b):
        mirrored,negative=b<0,a<0
        if mirrored:b=-b
        if negative:a=-a
        if a==0 and b==0:return 0
        angle=self.octant[(a//(b>>10)) if a&0x7fe00000 else (a<<10)//b] if a<b else 0x400-self.octant[(b//(a>>10)) if b&0x7fe00000 else (b<<10)//a]
        if mirrored:angle=0x800-angle
        return -angle if negative else angle

    def aim_at(self,tx,tz):
        heading=(self.atan2((tz<<12)-self.z,(tx<<12)-self.x)+0x400)&0xfff
        return heading,self.sine[heading],-self.cosine[heading]

    def move(self):
        half=int(self.speed/2);result=0
        if abs(self.tx-(self.x>>12))<self.arrive:result|=1
        else:self.x+=self.dx*half
        if abs(self.tz-(self.z>>12))<self.arrive:result|=2
        else:self.z+=self.dz*half
        self.x%=1<<27;self.z%=1<<27
        return result

    def turned(self):
        difference=self.aim-self.saved
        if abs(difference)>0x800:difference+=0x1000 if difference<0 else -0x1000
        if abs(difference)>self.turn:return (self.saved+(self.turn if difference>=0 else -self.turn))&0xfff
        return self.heading&0xfff

    def frame(self):
        moving=self.state in (0x28,0x29)
        if self.state==0x28:
            self.state=0x29;self.tx,self.tz=self.departure['waypoints'][self.index]
            self.heading,self.dx,self.dz=self.aim_at(self.tx,self.tz);self.aim=self.heading;self.index+=1
            if self.index==len(self.departure['waypoints']):self.state=0x2a;self.timer=self.departure['wait']
        elif self.state==0x2a:
            self.timer-=1
            if self.timer<0:self.done=True
        if moving and self.move()==3:self.state-=1
        self.heading=self.turned();self.saved=self.heading


def departure_reach(ygg):return ygg['arrive']+ygg['speeds'][1]//2


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--start',default='22016,12800,0',help='saved Yggdrasil x,z,heading (the earned 43dockhatch save)')
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        box=Sandbox(disc);box.cpu.mem_map(0x1f800000,0x1000);package=WorldMapPackage(disc,2);ygg=package.rules.yggdrasil
        executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
        octant=struct.unpack_from('<1025h',executable,2048+0x80057030-load)
        retail=RetailMap(disc,box.program,2);box.load_map(retail);box.word(DEPTH,16)
        sine=[box.call(0x8003f8b0,angle) for angle in range(4096)];cosine=[box.call(0x8003f8cc,angle) for angle in range(4096)]
        departure=ygg['departures']['3'];checks=dict(aims=0,moves=0,turns=0)
        reference=Reference(ygg,octant,sine,cosine,departure,0,0,0,1)
        # 800941c4 over a grid of offsets, against the reference aim.
        for px,pz in ((22016,12800),(19968,11392),(100,30000),(17920,11636)):
            for tx,tz in ((19968,11392),(18944,10944),(17920,11264),(17920,11636),(px+3,pz),(px,pz-7),(px-2000,pz+1),(px+1,pz+2000)):
                box.write(TASK,struct.pack('<3i',px<<12,0,pz<<12));box.write(TASK+0x100,struct.pack('<3i',tx<<12,0,tz<<12))
                cpu=box.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.reg_write(UC_MIPS_REG_A0,TASK);cpu.reg_write(UC_MIPS_REG_A1,TASK+0x100);cpu.reg_write(UC_MIPS_REG_A2,TASK+0x200);cpu.reg_write(UC_MIPS_REG_A3,TASK+0x210)
                cpu.emu_start(0x800941c4,RETURN,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN
                dx,_,dz=struct.unpack('<3i',box.read(TASK+0x200,12));heading=struct.unpack('<h',box.read(TASK+0x210,2))[0]&0xffff
                reference.x,reference.z=px<<12,pz<<12
                assert reference.aim_at(tx,tz)==(heading,dx,dz),('Aim',px,pz,tx,tz,reference.aim_at(tx,tz),(heading,dx,dz))
                checks['aims']+=1
        # 8008bec8 from many positions and speeds. Its altitude call (jal 80093978 at 8008bfac) uses the geometry
        # coprocessor, which the sandbox lacks; it only writes +2c (height), which the typed owner takes from the
        # installed terrain, so the call is skipped.
        assert struct.unpack('<I',box.read(0x8008bfac,4))[0]==0x0c024e5e;box.write(0x8008bfac,b'\0'*4)
        for speed in (0xc,0x20,-0xc,0x7):
            for px,pz,tx,tz in ((22016,12800,19968,11392),(19968,11392,18944,10944),(18944,10944,17920,11264),(17920,11264,17920,11636),(17920,11630,17920,11636),(17923,11264,17920,11636)):
                reference.x,reference.z=px<<12,pz<<12;heading,dx,dz=reference.aim_at(tx,tz)
                record=bytearray(0x80);struct.pack_into('<3i',record,0x28,px<<12,0,pz<<12);struct.pack_into('<i',record,0x38,dx);struct.pack_into('<i',record,0x40,dz)
                struct.pack_into('<h',record,0x4a,speed);struct.pack_into('<2i',record,0x50,tx,tz);box.write(TASK,record)
                reference.speed,reference.tx,reference.tz,reference.dx,reference.dz=speed,tx,tz,dx,dz
                for step in range(40):
                    value=box.call(0x8008bec8,TASK);expected=reference.move()
                    x,_,z=struct.unpack('<3i',box.read(TASK+0x28,12))
                    assert (value,x,z)==(expected,reference.x,reference.z),('Move',speed,px,pz,step,value,expected)
                    checks['moves']+=1
        # The turn 8008fda0..8008fe20 and its mask 8008fe34 (patched to return at 8008fe44).
        box.write(0x8008fe44,struct.pack('<2I',0x08000000|(RETURN>>2&0x3ffffff),0))
        for saved in (0,0x10,0x7f0,0x800,0xff8,0x400,0xc00):
            for aim in (0,8,0x11,0x10,0x800,0x801,0xfff,0xc00,0x3ff):
                for current in (0x123,aim):
                    record=bytearray(0x80);struct.pack_into('<h',record,0x48,current);struct.pack_into('<i',record,0x78,aim);box.write(TASK,record);box.half(SAVED_HEADING,saved)
                    box.cpu.reg_write(UC_MIPS_REG_S2,TASK);box.call(0x8008fda0)
                    reference.saved,reference.aim,reference.heading=saved,aim,current
                    assert struct.unpack('<H',box.read(TASK+0x48,2))[0]==reference.turned(),('Turn',saved,aim,current)
                    checks['turns']+=1
        # The whole departure.
        x,z,heading=(int(value) for value in args.start.split(','))
        flight=Reference(ygg,octant,sine,cosine,departure,x,z,heading,1);frames=[]
        while not flight.done and len(frames)<20000:
            flight.frame();frames.append([flight.x>>12,flight.z>>12,flight.heading,flight.state])
        assert flight.done and len(frames)<20000,'The departure did not finish.'
        # The fourth waypoint only sets the aim: index 4 enters the wait (8008fd44) after one more step, so the ship stops
        # at the third and turns toward the fourth, beside the Bart's Lair dock, before the field change.
        end=frames[-1];third=departure['waypoints'][2]
        assert abs(end[0]-third[0])<=departure_reach(ygg) and abs(end[1]-third[1])<=departure_reach(ygg) and abs(end[2]-flight.aim)<=ygg['turn'],('The departure ends away from its third waypoint',end)
        cases=dict(start=[x,z,heading],kind=1,frames=frames,field=departure['field'],entry=departure['entry'],octant=list(octant))
        if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
        print(f'XENO_WORLDMAP_YGGDRASIL_PASS aims={checks["aims"]} moves={checks["moves"]} turns={checks["turns"]} departure_frames={len(frames)} end={end[0]},{end[1]} heading={end[2]} exit={departure["field"]}:{departure["entry"]} routines=800941c4,8008bec8,8008fda0',flush=True)


if __name__=='__main__':main()
