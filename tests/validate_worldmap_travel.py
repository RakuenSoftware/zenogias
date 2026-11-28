# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world map's player-control routines of the retail US program in the offline MIPS sandbox and export their
results for the typed owners (runtime/worldmap/WorldMapMover.cs, WorldMapShip.cs), checked by
tests/domain/XenoDomainContracts.csproj --worldmap-control-cases=<file>.

Routines run over the loaded configuration-2 map (validate_worldmap_encounters.py Sandbox):
  * 80095414, the mover (800951a8 -> 80094a5c and its edge helpers 8009443c/800945c8/80094750/800948d8, 80094088),
    for movers 1, 2 and 4 at the distances the tasks use, from points beside terrain changes;
  * 8008e0f0, the Yggdrasil's disembark search (16 headings at 0x68000 for mover 2);
  * 80090e14 and 80090c68, the Yggdrasil's and the Gear's pad reads;
  * 80094238, the exit test (groups 1 and 2);
  * 8008ef80..8008f034, the ship's turn, and 800941c4 / 8008bec8 for the Gear's walk out of the parked ship;
and a drive composed of them frame by frame: arrival at entry 9 (Bart's Lair) with the configuration-2 flags 0x4001,
the sand cruiser to the desert south of Bledavik, the disembark (cross), the Gear walk-out and a Gear walk into the
Bledavik exit (group 1, 101:0).

Sandbox stand-ins, each for a part with no effect on the exported values:
  * the altitude 80093978 (geometry coprocessor) is not called from the mover and 8008bec8: it only writes heights;
  * the landmark search 80084d00 returns no candidate: it only tests placements whose instance flags have bit 0
    (80084d38), and the converter proves no story map has one (WorldMapPackage._landmarks);
  * GTE NCLIP (8004a70c) is computed by the documented formula of the coprocessor.
"""
import argparse
import base64
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_S2,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from oracle.worldmap_package import WorldMapPackage
from tests.validate_worldmap_encounters import RETURN,STATE,Sandbox
from tests.validate_worldmap_package import RetailMap

TASK=0x801c2000
DEPTH=0x8009d2b4
GROUPS=0x8009bd00
GROUP_TABLE=0x801c4000
HELD,PRESSED,CAMERA=0x8009cd4c,0x8009bd10,0x8009bd3a
SHOWN,MESSAGE,RECORD,BRIDGE,CYLINDER,BOARDING=0x8009bd24,0x8009ce68,0x8009d7d8,0x8009d804,0x8009d738,0x8009cec0
SAVED_HEADING=STATE+0x1832
SCRATCH_OUT=0x801c3000
JAL_ALTITUDE=0x0c024e5e


def s32(value):return value-0x100000000 if value&0x80000000 else value


class Retail:
    def __init__(self,disc,configuration=2):
        self.box=box=Sandbox(disc);box.cpu.mem_map(0x1f800000,0x1000)
        self.package=WorldMapPackage(disc,configuration);retail=RetailMap(disc,box.program,configuration);box.load_map(retail);box.word(DEPTH,16)
        # 8009bd00 points at the four group pointers (80094244..80094258).
        self.groups=[0x80180000+offset for offset in retail.groups];box.write(GROUP_TABLE,struct.pack('<4I',*self.groups));box.word(GROUPS,GROUP_TABLE)
        for call in (0x800954c0,0x80095538,0x8008bfac):
            if struct.unpack('<I',box.read(call,4))[0]!=JAL_ALTITUDE:raise AssertionError(f'{call:#x} no longer calls the altitude.')
            box.write(call,b'\0'*4)
        if struct.unpack('<I',box.read(0x800955f4,4))[0]!=0x0c021340:raise AssertionError('The mover no longer calls the landmark search.')
        box.write(0x80084d00,struct.pack('<2I',0x03e00008,0x00001021))    # jr ra; move v0, zero
        box.word(0x8009c840,-1)                                            # no landmark under the party (80095548)
        def nclip(cpu,address,size,data):
            def pair(value):
                x,y=value&0xffff,value>>16&0xffff
                return (x-0x10000 if x&0x8000 else x),(y-0x10000 if y&0x8000 else y)
            (x0,y0),(x1,y1),(x2,y2)=(pair(cpu.reg_read(register)) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))
            value=x0*y1+x1*y2+x2*y0-x0*y2-x1*y0-x2*y1
            cpu.reg_write(UC_MIPS_REG_V0,value&0xffffffff);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        box.cpu.hook_add(UC_HOOK_CODE,nclip,begin=0x8004a70c,end=0x8004a70c)
        self.sine=[box.call(0x8003f8b0,angle) for angle in range(4096)];self.cosine=[box.call(0x8003f8cc,angle) for angle in range(4096)]

    def run(self,address,a0=0,a1=0,a2=0,a3=0,stack=None,s2=None):
        cpu=self.box.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        for register,value in ((UC_MIPS_REG_A0,a0),(UC_MIPS_REG_A1,a1),(UC_MIPS_REG_A2,a2),(UC_MIPS_REG_A3,a3)):cpu.reg_write(register,value&0xffffffff)
        if s2 is not None:cpu.reg_write(UC_MIPS_REG_S2,s2)
        if stack is not None:self.box.word(0x801fe010,stack)
        cpu.emu_start(address,RETURN,count=2000000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=RETURN:raise AssertionError(f'Retail routine {address:#x} did not return.')
        return s32(cpu.reg_read(UC_MIPS_REG_V0))

    def move(self,mover,px,pz,vx,vz,distance):
        """80095414(position, velocity, out, distance, mover)."""
        box=self.box;box.write(TASK,struct.pack('<4i',px,0,pz,0));box.write(TASK+0x10,struct.pack('<4i',vx,0,vz,0))
        result=self.run(0x80095414,TASK,TASK+0x10,SCRATCH_OUT,distance,stack=mover)
        x,_,z=struct.unpack('<3i',box.read(SCRATCH_OUT,12))
        return result,x,z

    def search(self,x,z):
        self.box.write(TASK,struct.pack('<4i',x,0,z,0))
        return self.run(0x8008e0f0,TASK,TASK+0x10,0x68000)

    def pad(self,gear,held,pressed,camera,heading,shown,message):
        """80090e14 (ship) or 80090c68 (Gear): returns (result, heading, vx, vz, bridge request)."""
        box=self.box;record=bytearray(0x80);struct.pack_into('<h',record,0x48,heading);box.write(TASK,record)
        box.half(HELD,held);box.half(PRESSED,pressed);box.half(CAMERA,camera);box.half(SHOWN,shown);box.half(MESSAGE,message);box.word(BRIDGE,0)
        box.write(CYLINDER,b'\0')
        result=self.run(0x80090c68 if gear else 0x80090e14,TASK)
        heading=struct.unpack('<H',box.read(TASK+0x48,2))[0];vx,vz=struct.unpack('<i',box.read(TASK+0x38,4))[0],struct.unpack('<i',box.read(TASK+0x40,4))[0]
        return result,heading,vx,vz,box.word(BRIDGE)

    def exit_test(self,group,x,z):
        box=self.box;box.write(TASK+0x100,struct.pack('<3i',x,0,z));self.run(0x80094238,TASK+0x100,group)
        record=box.word(RECORD);index=-1
        if record!=-1:index=((record&0xffffffff)-self.groups[group])//16
        return box.half(SHOWN),box.half(MESSAGE),index

    def turn(self,heading,saved):
        """8008ef80..8008f034 with the mover call at 8008f038 replaced by a return."""
        box=self.box;original=box.read(0x8008f038,8)
        box.write(0x8008f038,struct.pack('<2I',0x08000000|(RETURN>>2&0x3ffffff),0))
        record=bytearray(0x80);struct.pack_into('<h',record,0x48,heading);box.write(TASK,record);box.half(SAVED_HEADING,saved)
        self.run(0x8008ef80,s2=TASK);box.write(0x8008f038,original)
        return struct.unpack('<H',box.read(TASK+0x48,2))[0]

    def aim(self,px,pz,tx,tz):
        box=self.box;box.write(TASK+0x200,struct.pack('<3i',px,0,pz));box.write(TASK+0x210,struct.pack('<3i',tx,0,tz))
        self.run(0x800941c4,TASK+0x200,TASK+0x210,TASK+0x220,TASK+0x230)
        vx,_,vz=struct.unpack('<3i',box.read(TASK+0x220,12));return struct.unpack('<H',box.read(TASK+0x230,2))[0],vx,vz

    def walk(self,x,z,vx,vz,speed,tx,tz):
        """8008bec8 on a task record; returns (result, x, z)."""
        record=bytearray(0x80);struct.pack_into('<3i',record,0x28,x,0,z);struct.pack_into('<i',record,0x38,vx);struct.pack_into('<i',record,0x40,vz)
        struct.pack_into('<h',record,0x4a,speed);struct.pack_into('<2i',record,0x50,tx,tz);self.box.write(TASK+0x400,record)
        result=self.box.call(0x8008bec8,TASK+0x400);x,_,z=struct.unpack('<3i',self.box.read(TASK+0x428,12));return result,x,z


def edge_points(package,rng,count):
    """Points inside cells whose neighbourhood mixes terrain types (where the mover's edge paths run)."""
    cells=package.cells;points=[]
    while len(points)<count:
        cx,cz=rng.randrange(1,255),rng.randrange(1,255)
        kinds={int(cells[z,x,side]) for z in (cz-1,cz,cz+1) for x in (cx-1,cx,cx+1) for side in (1,2)}
        if len(kinds)<2 and rng.random()<0.9:continue
        points.append(((cx<<19)+rng.randrange(0x80000),(cz<<19)+rng.randrange(0x80000)))
    return points


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--samples',type=int,default=1500)
    args=parser.parse_args()
    rng=random.Random(0x5eed)
    with XenogearsDisc(args.disc) as disc:
        oracle=Retail(disc);package=oracle.package;controls=package.rules.controls;sine,cosine=oracle.sine,oracle.cosine
        moves=[];searches=[];pads=[];exits=[];turns=[];outcomes={}
        for px,pz in edge_points(package,rng,args.samples):
            mover=rng.choice((1,2,4));distance=rng.choice((0xc000,0x68000,0x8000,0x20000))
            heading=rng.randrange(4096) if rng.random()<0.7 else rng.choice((0,0x400,0x800,0xc00,0x200,0x600))
            vx,vz=(sine[heading],-cosine[heading]) if rng.random()<0.9 else rng.choice(((0x1000,0),(0,-0x1000),(-2896,2896),(1832,3664)))
            result,x,z=oracle.move(mover,px,pz,vx,vz,distance);moves.append([mover,px,pz,vx,vz,distance,result,x,z])
            outcomes[(result,x==0 and z==0)]=outcomes.get((result,x==0 and z==0),0)+1
        while len(searches)<args.samples//5:
            for px,pz in edge_points(package,rng,50):
                if package.terrain_type(px,pz)==controls['ship_terrain']:searches.append([px,pz,oracle.search(px,pz)])
        for _ in range(args.samples//2):
            gear=rng.random()<0.5;held=rng.randrange(0x10000)&rng.choice((0xf000,0xf0f0,0xffff,0x1000,0x6000));pressed=rng.choice((0,0x10,0x20,0x40,0x60,0x30,0x50))
            camera=rng.choice((0,0x200,0x400,0xa00,0xe00,rng.randrange(4096)));heading=rng.randrange(4096);shown=rng.choice((-1,-1,9,11));message=rng.choice((-1,-1,40))
            result,heading_out,vx,vz,bridge=oracle.pad(gear,held,pressed,camera,heading,shown,message)
            pads.append([int(gear),held,pressed,camera,heading,shown,message,result,heading_out,vx,vz,bridge])
        for _ in range(args.samples//3):
            group=rng.choice((1,2));exit=rng.choice(package.exit_groups[group])
            x=((exit['x']+rng.randrange(-3,exit['width']+4))<<12)+rng.randrange(4096);z=((exit['z']+rng.randrange(-3,exit['depth']+4))<<12)+rng.randrange(4096)
            exits.append([group,x,z,*oracle.exit_test(group,x,z)])
        for saved in (0,0x40,0x7f0,0x800,0xff8,0x400,0xc00,0x81,0xf7f):
            for heading in (0,0x80,0x81,0x800,0x801,0xfff,0xc00,0x3ff,0x7f,saved,(saved+0x80)&0xfff,(saved-0x81)&0xfff):
                turns.append([heading,saved,oracle.turn(heading,saved)])
        # The drive. Camera heading 0: up is map -z, right +x (80090e14 offsets).
        x,z=(value<<12 for value in (package.entries[[entry['id'] for entry in package.entries].index(9)]['x'],package.entries[[entry['id'] for entry in package.entries].index(9)]['z']))
        heading=0;saved=0;frames=[];camera=0;shown=message=-1
        def segment(held,until):
            nonlocal x,z,heading,saved,shown,message
            for _ in range(2000):
                if until(x>>12,z>>12):return
                result,heading,vx,vz,bridge=oracle.pad(False,held,0,camera,heading,shown,message)
                assert result==0 and not bridge
                heading=oracle.turn(heading,saved)
                outcome,nx,nz=oracle.move(4,x,z,vx,vz,0xc000)
                if outcome!=1:
                    vx,vz=nx,nz;outcome,nx,nz=oracle.move(4,x,z,vx,vz,0xc000)
                if outcome==1:x,z=nx,nz
                shown,message,record=oracle.exit_test(2,x,z);saved=heading
                assert package.terrain_type(x,z)==controls['ship_terrain'],('The drive left the desert',x>>12,z>>12)
                frames.append([held,0,x,z,heading,3,shown,message,record])
            raise AssertionError('A drive segment did not end.',held,x>>12,z>>12)
        segment(0x1000,lambda px,pz:pz<=11250)
        segment(0x2000,lambda px,pz:px>=21700)
        segment(0x4000,lambda px,pz:pz>=14700)
        segment(0x2000,lambda px,pz:px>=21900)
        # Cross: the disembark search, then state 0x14 sinks the hull from the driving lift (8008f8d0).
        found=oracle.search(x,z);assert found>=0
        frames.append([0,0x40,x,z,heading,0x14,-1,-1,-1])
        lift=controls['driving_lift'];descent=0
        while True:
            descent+=1;lift-=controls['descent']
            if lift<=0:break
        # The Gear: walk 0x60 out along the disembark heading (8008d194..8008d27c), then drive north into the exit.
        # 8008d198: the Gear starts from the campaign cells the ship stored (8008dff4, map units << 12).
        gx,gz=x>>12<<12,z>>12<<12;tx,tz=gx+sine[found]*controls['gear_walk_out'],gz-cosine[found]*controls['gear_walk_out']
        gear_heading,gvx,gvz=oracle.aim(gx,gz,tx,tz);gear=[];walk=0
        while True:
            walk+=1;result,gx,gz=oracle.walk(gx,gz,gvx,gvz,controls['gear_speed'],tx>>12,tz>>12);gear.append([0,0,gx,gz,gear_heading,0x31,-1,-1,-1,0])
            if result==3:break
        gear.append([0,0,gx,gz,gear_heading,0x32,-1,-1,-1,0])
        gshown=gmessage=-1;steps=0
        for _ in range(200):
            if gshown!=-1:break
            result,gear_heading,vx,vz,_=oracle.pad(True,0x1000,0,camera,gear_heading,gshown,gmessage);assert result==0
            outcome,nx,nz=oracle.move(2,gx,gz,vx,vz,controls['gear_speed']<<12)
            if outcome!=1:vx,vz=nx,nz;outcome,nx,nz=oracle.move(2,gx,gz,vx,vz,controls['gear_speed']<<12)
            stepped=0
            if outcome==1:
                gx,gz=nx,nz
                if vx or vz:stepped=1;steps+=1
            gshown,gmessage,grecord=oracle.exit_test(1,gx,gz);gear.append([0x1000,0,gx,gz,gear_heading,1,gshown,gmessage,grecord,stepped])
        assert gshown!=-1 and package.exit_groups[1][grecord]['field']==101,('The Gear did not reach Bledavik',gx>>12,gz>>12)
        result,_,_,_,_=oracle.pad(True,0,0x20,camera,gear_heading,gshown,gmessage);assert result==1
        # Tasks 5 and 6 (8008d678): the same walk out of the ship one frame later (no step on the 0x30 frame, 8008dc64), then
        # the leader's trail (filled at 8008d2c4, advanced at 8008cbc0) 0xf and 0x1f records behind its cursor (8008d794).
        followers=[dict(state=0x30,x=0,z=0,spacing=spacing) for spacing in controls['follower_spacing']];trail=None;cursor=0
        for row in gear:
            if row[5]==0x32:trail=[(row[2],row[3],row[4])]*controls['trail'];cursor=0
            elif row[5]==1 and row[9]:cursor=(cursor+1)%controls['trail'];trail[cursor]=(row[2],row[3],row[4])
            for follower in followers:
                if follower['state']==0x30:
                    follower['x'],follower['z']=x>>12<<12,z>>12<<12;ftx,ftz=follower['x']+sine[found]*controls['gear_walk_out'],follower['z']-cosine[found]*controls['gear_walk_out']
                    _,follower['vx'],follower['vz']=oracle.aim(follower['x'],follower['z'],ftx,ftz);follower['target']=(ftx>>12,ftz>>12);follower['state']=0x31
                elif follower['state']==0x31:
                    result,follower['x'],follower['z']=oracle.walk(follower['x'],follower['z'],follower['vx'],follower['vz'],controls['gear_speed'],*follower['target'])
                    if result==3:follower['state']=0x32
                elif follower['state']==0x32:follower['state']=1
                elif trail is not None:follower['x'],follower['z'],_=trail[(cursor-follower['spacing'])%controls['trail']]
            row.extend(value for follower in followers for value in (follower['x'],follower['z'],follower['state']))
        drive=dict(start=[package.entries[[entry['id'] for entry in package.entries].index(9)]['x'],package.entries[[entry['id'] for entry in package.entries].index(9)]['z'],0],camera=camera,frames=frames,disembark=found,descent=descent,gear=gear,exit=dict(field=101,entry=0,record=grecord))
        print(f'XENO_WORLDMAP_TRAVEL_ORACLE moves={len(moves)} outcomes={sorted((key[0],int(key[1]),value) for key,value in outcomes.items())} searches={len(searches)} found={sum(1 for case in searches if case[2]>=0)} pads={len(pads)} exits={len(exits)} turns={len(turns)} drive_frames={len(frames)} disembark={found:#x} descent={descent} walk={walk} gear_steps={steps} end={gx>>12},{gz>>12} exit=101:0',flush=True)
        if args.export_cases:
            cells=package.cells.tobytes()
            cases=dict(package=package.document(),cells=base64.b64encode(cells).decode(),moves=moves,searches=searches,pads=pads,exits=exits,turns=turns,drive=drive)
            args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')


if __name__=='__main__':main()
