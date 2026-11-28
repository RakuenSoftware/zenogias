# SPDX-License-Identifier: AGPL-3.0-only
"""The world-map program (private FAT file 37) in an offline MIPS sandbox over the real map files (Sandbox) and the
addresses of its encounter, map-loop and terrain words, which the other world-map oracles build on.
"""
import argparse
import json
import struct
import sys
import tempfile
from pathlib import Path

from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from tests.validate_worldmap_package import RetailMap

BASE=0x8006faf0
STATE=0x8006d634                 # [8005a39c]
SEED=0x8005a1fc                  # 8003fa38
TIMERS,COUNT,PERIOD,COUNTDOWN,DUE=0x8009c854,0x8009bcc4,0x8009be40,0x8009d64c,0x8009d80c
ENABLED,FADING,MENU,EXIT_NAME,MESSAGE,EXIT_CODE=0x8009d554,0x8009c178,0x8009d804,0x8009bd24,0x8009ce68,0x8009d7cc
POSITION=0x8009d55c
CHUNKS,WIDTH,REGIONS=0x8009c184,0x8009d160,0x8009d73c
TERRAIN,METADATA,SCRATCH=0x80100000,0x80180000,0x801c0000
RETURN=0x801ff000


class Sandbox:
    def __init__(self,disc):
        self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000)
        executable=disc.executable();load,size=struct.unpack_from('<II',executable,24)
        self.write(load,executable[2048:2048+size]);self.program=unpack(disc.file(37));self.write(BASE,self.program)

    def write(self,address,data):self.cpu.mem_write(address&0x1fffffff,bytes(data))
    def read(self,address,size):return bytes(self.cpu.mem_read(address&0x1fffffff,size))
    def word(self,address,value=None):
        if value is None:return struct.unpack('<i',self.read(address,4))[0]
        self.write(address,struct.pack('<I',value&0xffffffff))
    def half(self,address,value=None):
        if value is None:return struct.unpack('<h',self.read(address,2))[0]
        self.write(address,struct.pack('<H',value&0xffff))

    def call(self,address,a0=0,a1=0,until=RETURN):
        self.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);self.cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        self.cpu.reg_write(UC_MIPS_REG_A0,a0&0xffffffff);self.cpu.reg_write(UC_MIPS_REG_A1,a1&0xffffffff)
        self.cpu.emu_start(address,until,count=2000000)
        if self.cpu.reg_read(UC_MIPS_REG_PC)!=until:raise AssertionError(f'Retail routine {address:#x} did not return.')
        value=self.cpu.reg_read(UC_MIPS_REG_V0)
        return value-0x100000000 if value&0x80000000 else value

    def load_map(self,retail):
        """The chunk pointer table, map width and encounter region pointers of one loaded map."""
        self.write(TERRAIN,b''.join(retail.chunks));self.write(METADATA,retail.metadata)
        self.write(CHUNKS,struct.pack('<256I',*(TERRAIN+index*2048 for index in range(256))))
        self.word(WIDTH,retail.width);self.write(REGIONS,struct.pack('<16I',*(METADATA+offset for offset in retail.regions)))

    def point(self,x,z):
        self.write(SCRATCH,struct.pack('<4i',x,0,z,0));return SCRATCH


def main():
    """--export-cases: the retail results of the encounter routines for tests/worldmap_contracts.tscn, every value read
    from the sandbox running the retail code (no reference model of the C# owner)."""
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        box=Sandbox(disc);cases=dict(timers=[],selections=[],lookups=[],checks=[],slide_lookups=[])
        state=lambda:(list(struct.unpack('<16H',box.read(TIMERS,32))),box.word(COUNT),box.word(PERIOD),box.word(COUNTDOWN),box.word(DUE))
        # Timers: 80075228 (reset) then 8007528c step by step.
        timer_steps=0
        for flags in (0,1,0x2001,0x4001,0x6001,0x4003):
            for seed in (0,1,17,0x2468ace0,0x80000000,0xffffffff):
                box.half(STATE+0x1834,flags);box.word(SEED,seed);box.write(TIMERS,struct.pack('<16H',*([0x1234]*16)));box.word(DUE,7);box.word(COUNT,9);box.word(PERIOD,5);box.word(COUNTDOWN,5)
                box.call(0x80075228);period=box.word(PERIOD);steps=period*3+50;due=[]
                for step in range(steps):
                    box.call(0x8007528c)
                    if box.word(DUE):due.append(step+1)
                timers,_,_,countdown,_=state()
                cases['timers'].append(dict(flags=flags,seed=seed,steps=steps,period=period,due=due,timers=timers[:1],countdown=countdown,final_seed=box.word(SEED)&0xffffffff));timer_steps+=steps
        for count in (2,5,16):
            for seed in (3,0xdeadbeef):
                box.half(STATE+0x1834,0);box.call(0x80075228);box.word(COUNT,count);box.word(PERIOD,17);box.word(SEED,seed)
                for step in range(60):box.call(0x8007528c)
                timers,_,_,countdown,_=state()
                cases['timers'].append(dict(flags=0,seed=seed,steps=60,period=17,count=count,timers=timers[:count],countdown=countdown,final_seed=box.word(SEED)&0xffffffff,due=None));timer_steps+=60
        # Lookups (80093f18, 80094028, encounter region 80075e94, exits 80094238) and selections (80075e7c).
        lookups=selections=none=0
        for configuration in (0,1,2,8):
            retail=RetailMap(disc,box.program,configuration);box.load_map(retail)
            for cell in range(0,65536,251):
                for offset_x,offset_z,fraction in ((5,7,0),(64,64,0x800),(120,11,0xfff),(17,119,0x123)):
                    x=((cell%256)*128+offset_x)<<12|fraction;z=((cell//256)*128+offset_z)<<12|fraction;pointer=box.point(x,z)
                    terrain=box.call(0x80093f18,pointer);region=box.call(0x80094028,pointer)
                    assert (terrain,region)==(retail.terrain_type(x,z),retail.region(x,z)),('Lookup',configuration,cell)
                    if lookups%3==0:
                        exits=[]
                        for group in range(4):
                            record,name,message=retail.exit_hit(x,z,group)
                            exits.append(-1 if record<0 else (record-retail.groups[group])//16)
                        cases['lookups'].append(dict(configuration=configuration,x=x,z=z,terrain=terrain,region=region,encounter_region=retail.encounter_region(x,z),exits=exits))
                    lookups+=1
                    for progress,seed in ((0,cell*31+offset_x),(54,cell+1),(201,cell*7),(340,cell+9),(1000,0xffffffff-cell)):
                        box.word(SEED,seed);box.write(0x80059508,b'\xee')
                        started=box.call(0x80075e7c,pointer,progress);after=box.word(SEED)&0xffffffff
                        formation=box.read(0x80059508,1)[0] if started else -1;none+=not started
                        if selections%5==0:cases['selections'].append(dict(configuration=configuration,x=x,z=z,progress=progress,seed=seed,started=bool(started),region=retail.encounter_region(x,z),formation=formation,final_seed=after))
                        selections+=1
        # 80093f18 over points off the map: the ship's sea state (8008f64c) tests the mover's output 1f800090, which after a second
        # refusal is the slide vector (small, possibly negative); 80093e8c bounds nothing and reads chunk 0.
        for configuration in (0,1,2,3,8):
            retail=RetailMap(disc,box.program,configuration);box.load_map(retail)
            for x in (-0x18000,-0x7fff,-0x801,-7,-1,0,0x7ff,0x1234,0x18000):
                for z in (-0x18000,-0x4000,-9,0,0x10,0x5678,0x18000):
                    cases['slide_lookups'].append(dict(configuration=configuration,x=x,z=z,terrain=box.call(0x80093f18,box.point(x,z))))
        # The map loop's start check 80071774..8007185c for every gate (the sandbox returns at 8007185c).
        retail=RetailMap(disc,box.program,0);box.load_map(retail);entry=retail.entry(1);checks=0
        box.write(0x8007185c,struct.pack('<2I',0x08000000|RETURN>>2&0x3ffffff,0))
        for fading in (0,1):
            for menu in (0,1):
                for exit_name in (-1,1):
                    for message in (-1,40):
                        for enabled in (0,1):
                            for due in (0,1):
                                box.word(FADING,fading);box.word(MENU,menu);box.half(EXIT_NAME,exit_name);box.half(MESSAGE,message);box.word(ENABLED,enabled);box.word(DUE,due);box.word(EXIT_CODE,0)
                                box.write(POSITION,struct.pack('<4i',entry[0],0,entry[2],0));box.half(STATE+0x1930,7);box.word(SEED,99);box.write(0x8005954c,b'\x05')
                                box.call(0x80071774);starts=box.word(EXIT_CODE)==1
                                cases['checks'].append(dict(fading=bool(fading),menu=bool(menu),in_exit=exit_name!=-1,in_message=message!=-1,enabled=bool(enabled),due=bool(due),starts=starts));checks+=1
        # Seeds for the whole-frame check: the reset and steps of the retail timer from a seed, the first due step after the
        # fade (0x800923dc 0xf8 by 4: 0x3f frames), and the formation 80075e7c draws at that step south of Lahan.
        fade=0xf8//4+1;pointer=box.point(entry[0],entry[2]+(40<<12));seeds={}
        for seed in range(1,200000):
            box.half(STATE+0x1834,0);box.word(SEED,seed);box.call(0x80075228);due=0
            for step in range(1,fade+61):
                box.call(0x8007528c)
                if box.word(DUE):due=step;break
            if not fade+8<=due<=fade+60:continue
            box.word(SEED,box.word(SEED)&0xffffffff);box.point(entry[0],entry[2]+(40<<12))
            if not box.call(0x80075e7c,pointer,0):continue
            seeds.setdefault(box.read(0x80059508,1)[0],(seed,due))
            if len(seeds)==3:break
        cases['rendered']=[dict(formation=formation,seed=seed,due_step=due) for formation,(seed,due) in sorted(seeds.items())]
        if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
        print(f'XENO_WORLDMAP_ENCOUNTER_ORACLE maps=4 timer_cases={len(cases["timers"])} timer_steps={timer_steps} lookups={lookups} exported_lookups={len(cases["lookups"])} selections={selections} exported_selections={len(cases["selections"])} slide_lookups={len(cases["slide_lookups"])} no_battle={none} start_checks={checks} rendered={len(cases["rendered"])} routines=80075228,8007528c,80075e7c,80094028,80093f18,80094238,80071774',flush=True)


if __name__=='__main__':main()
