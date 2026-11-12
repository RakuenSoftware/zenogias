"""Compare world-map encounters with the owner's retail US routines.

The world-map program (private FAT file 37) runs in an offline MIPS sandbox over
the real map files: the step timer 80075228/8007528c, the selection 80075e7c
(which calls the region and terrain routines 80094028 and 80093f18), the map
loop's start check 80071774..8007185c and the passability lookup 80094060.
The other side is a reference of the typed owner (runtime/worldmap) reading only
the installed package. --export-cases writes the retail results for the C#
contract (tests/worldmap_contracts.tscn).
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
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_worldmap_package import InstalledMap,RetailMap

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


class Owner:
    """Reference of runtime/worldmap/WorldMapEncounters.cs over an installed package."""
    def __init__(self,installed):
        self.map=installed;self.rules=installed.document['encounters'];self.timers=[0]*16;self.count=self.period=self.countdown=self.due=0

    @staticmethod
    def random(seed):
        seed=(seed*1103515245+12345)&0xffffffff
        return seed,seed>>16&0x7fff

    def reset(self,flags):
        self.timers=[0]*16;self.countdown=1;self.period=self.rules['aboard_period'] if flags&0x4000 else self.rules['foot_period'];self.count=1;self.due=0

    def step(self,seed):
        self.countdown-=1
        if self.countdown==0:
            for timer in range(self.count):
                while True:
                    seed,value=self.random(seed);step=value%self.period+1
                    if step not in self.timers[:timer]:break
                self.timers[timer]=step
            self.countdown=self.period
        self.due=0
        for timer in range(self.count):
            self.timers[timer]=(self.timers[timer]-1)&0xffff;self.due+=self.timers[timer]==0
        return seed

    def row(self,progress):return sum(progress>=stage for stage in self.rules['stages'])

    def select(self,x,z,progress,seed):
        region=self.map.encounter_region(x,z);weights=self.rules['regions'][region]['weights'][self.row(progress)]
        if sum(weights)<=0:return seed,region,-1
        seed,value=self.random(seed);remaining=value%sum(weights)+1;formation=0
        while remaining>weights[formation]:remaining-=weights[formation];formation+=1
        return seed,region,formation


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc,tempfile.TemporaryDirectory(prefix='xeno-worldmap-') as temporary:
        from asset_pipeline.worldmap_assets import WorldMapAssetImporter
        folder=Path(temporary);assets=WorldMapAssetImporter.install_packages(disc,folder)
        box=Sandbox(disc);cases=dict(timers=[],selections=[],lookups=[],checks=[])
        # The generator: 8003fa38 against the reference.
        seed=0x12345678
        for _ in range(64):
            box.word(SEED,seed);value=box.call(0x8003fa38);seed,expected=Owner.random(seed)
            assert value==expected and box.word(SEED)&0xffffffff==seed
        # Timer: 80075228 then 8007528c step by step.
        owner=Owner(InstalledMap(folder,assets,0));timer_steps=0
        for flags in (0,1,0x2001,0x4001,0x6001,0x4003):
            for seed in (0,1,17,0x2468ace0,0x80000000,0xffffffff):
                box.half(STATE+0x1834,flags);box.word(SEED,seed);box.write(TIMERS,struct.pack('<16H',*([0x1234]*16)));box.word(DUE,7);box.word(COUNT,9);box.word(PERIOD,5);box.word(COUNTDOWN,5)
                box.call(0x80075228);owner.reset(flags)
                state=lambda:(list(struct.unpack('<16H',box.read(TIMERS,32))),box.word(COUNT),box.word(PERIOD),box.word(COUNTDOWN),box.word(DUE))
                assert state()==(owner.timers,owner.count,owner.period,owner.countdown,owner.due),('Timer reset',flags,seed)
                steps=owner.period*3+50;due=[];current=seed
                for step in range(steps):
                    box.call(0x8007528c);current=owner.step(current)
                    assert state()==(owner.timers,owner.count,owner.period,owner.countdown,owner.due) and box.word(SEED)&0xffffffff==current,('Timer step',flags,seed,step)
                    if owner.due:due.append(step+1)
                assert len(due)==3 and all((index*owner.period)<value<=(index+1)*owner.period for index,value in enumerate(due)),('One encounter per period',due)
                cases['timers'].append(dict(flags=flags,seed=seed,steps=steps,period=owner.period,due=due,timers=owner.timers[:1],countdown=owner.countdown,final_seed=current));timer_steps+=steps
        # A table with more than one timer never repeats a step number (8007532c..80075358).
        for count in (2,5,16):
            for seed in (3,0xdeadbeef):
                box.half(STATE+0x1834,0);box.call(0x80075228);box.word(COUNT,count);box.word(PERIOD,17);box.word(SEED,seed);owner.reset(0);owner.count=count;owner.period=17;current=seed
                for step in range(60):
                    box.call(0x8007528c);current=owner.step(current)
                    assert list(struct.unpack('<16H',box.read(TIMERS,32)))==owner.timers and box.word(DUE)==owner.due and box.word(SEED)&0xffffffff==current,('Timer table',count,seed,step)
                cases['timers'].append(dict(flags=0,seed=seed,steps=60,period=17,count=count,timers=owner.timers[:count],countdown=owner.countdown,final_seed=current,due=None));timer_steps+=60
        # Selection and the lookups under it, on every map.
        selections=lookups=rows_covered=0;regions_hit=set();formations_hit=set();none=0
        for configuration in range(9):
            retail=RetailMap(disc,box.program,configuration);installed=InstalledMap(folder,assets,configuration);owner=Owner(installed);box.load_map(retail)
            cells=installed.cells;special=[index//4 for index in range(0,len(cells),4) if 4 in (cells[index+1],cells[index+2])]
            splits=[index//4 for index in range(0,len(cells),4) if cells[index+1]!=cells[index+2]]
            picked=sorted(set(special[::max(1,len(special)//40)]+splits[::max(1,len(splits)//60)]+list(range(0,65536,997))+[(entry['z']>>7)*256+(entry['x']>>7) for entry in installed.document['entries']]))
            for cell in picked:
                for offset_x,offset_z,fraction in ((5,7,0),(64,64,0x800),(120,11,0xfff),(17,119,0x123)):
                    x=((cell%256)*128+offset_x)<<12|fraction;z=((cell//256)*128+offset_z)<<12|fraction;pointer=box.point(x,z)
                    terrain=box.call(0x80093f18,pointer);region=box.call(0x80094028,pointer)
                    assert (terrain,region)==(retail.terrain_type(x,z),retail.region(x,z))==(installed.terrain_type(x,z),installed.region(x,z)),('Lookup',configuration,cell,offset_x,offset_z)
                    if configuration in (0,1,2,8) and lookups%7==0:cases['lookups'].append(dict(configuration=configuration,x=x,z=z,terrain=terrain,region=region,encounter_region=retail.encounter_region(x,z),exits=[installed.exit_hit(x,z,group)[0] for group in range(4)]))
                    lookups+=1
                    for progress,seed in ((0,cell*31+offset_x),(53,cell),(54,cell+1),(200,cell+2),(201,cell*7),(339,5),(340,cell+9),(1000,0xffffffff-cell)):
                        box.word(SEED,seed);box.write(0x80059508,b'\xee');box.write(0x800658dc,b'\0'*0x200)
                        started=box.call(0x80075e7c,pointer,progress);after=box.word(SEED)&0xffffffff
                        expected_seed,expected_region,formation=owner.select(x,z,progress,seed)
                        assert started==(formation>=0) and after==expected_seed,('Selection',configuration,cell,progress,seed)
                        if started:
                            assert box.read(0x80059508,1)[0]==formation,('Formation',configuration,cell,progress,seed)
                            block=retail.metadata[retail.regions[expected_region]:retail.regions[expected_region]+0x200]
                            assert box.read(0x800658dc,0x200)==block,('Formation block',configuration,cell)
                            regions_hit.add((configuration,expected_region));formations_hit.add((configuration,expected_region,formation))
                        else:none+=1
                        if configuration in (0,1,2,8) and selections%11==0:cases['selections'].append(dict(configuration=configuration,x=x,z=z,progress=progress,seed=seed,started=bool(started),region=expected_region,formation=formation,final_seed=after))
                        selections+=1
            # Every weight row of every region, by a point known to lie in it.
            for region in range(16):
                weights=installed.document['encounters']['regions'][region]['weights']
                cell=next((index//4 for index in range(0,len(cells),4) if cells[index+3]==region and 4 not in (cells[index+1],cells[index+2])),None)
                if cell is None:continue
                x=((cell%256)*128+64)<<12;z=((cell//256)*128+64)<<12;pointer=box.point(x,z)
                for row,progress in enumerate((0,54,201,340)):
                    seen=set()
                    for seed in ((index*2654435761+row)&0xffffffff for index in range(400)):
                        box.word(SEED,seed);started=box.call(0x80075e7c,pointer,progress)
                        expected_seed,_,formation=owner.select(x,z,progress,seed)
                        assert started==(formation>=0) and (not started or box.read(0x80059508,1)[0]==formation) and box.word(SEED)&0xffffffff==expected_seed,('Row',configuration,region,row,seed)
                        seen.add(formation);selections+=1
                    usable={index for index,weight in enumerate(weights[row]) if weight}
                    assert seen<=usable and len(seen)*2>=len(usable) or seen=={-1} and not usable,('Row coverage',configuration,region,row,seen)
                    rows_covered+=seen==usable or not usable
        # 80094060 over the whole table.
        installed=InstalledMap(folder,assets,0)
        for mode in range(8):
            for terrain in range(8):assert box.call(0x80094060,mode,terrain)==installed.may_enter(mode,terrain)
        # The map loop's start check, 80071774..8007185c, for every gate.
        retail=RetailMap(disc,box.program,0);box.load_map(retail);owner=Owner(InstalledMap(folder,assets,0));entry=retail.entry(1)
        checks=0
        # The check falls through into the rest of the loop at 8007185c; the sandbox returns from there instead.
        box.write(0x8007185c,struct.pack('<2I',0x08000000|RETURN>>2&0x3ffffff,0))
        for fading in (0,1):
            for menu in (0,1):
                for exit_name in (-1,1):
                    for message in (-1,40):
                        for enabled in (0,1):
                            for due in (0,1):
                                box.word(FADING,fading);box.word(MENU,menu);box.half(EXIT_NAME,exit_name);box.half(MESSAGE,message);box.word(ENABLED,enabled);box.word(DUE,due);box.word(EXIT_CODE,0)
                                box.write(POSITION,struct.pack('<4i',entry[0],0,entry[2],0));box.half(STATE+0x1930,7);box.word(SEED,99);box.write(0x8005954c,b'\x05')
                                box.call(0x80071774)
                                starts=not fading and not menu and exit_name==-1 and message==-1 and enabled and due
                                assert (box.word(EXIT_CODE)==1)==bool(starts) and box.word(ENABLED)==(0 if starts else enabled) and (box.word(SEED)&0xffffffff!=99)==bool(starts),('Start check',fading,menu,exit_name,message,enabled,due)
                                if starts:assert box.read(0x8005954c,1)[0]==0,'A map battle uses entry mode 0.'
                                cases['checks'].append(dict(fading=bool(fading),menu=bool(menu),in_exit=exit_name!=-1,in_message=message!=-1,enabled=bool(enabled),due=bool(due),starts=bool(starts)));checks+=1
        # The battle the map requests, through the battle loader's party set-up (does a party on foot fight its formation in
        # Gears?). The start check reads the in-Gear bytes 8006f8e5..8006f8e7 only to copy them to +0x183c..+0x1840
        # (80071814..80071858) and the battle start 800711b0..800711ec copies them again; neither changes them, and the
        # selection 80075e7c reads no travel state. The battle program copies the chosen row of the formation buffer to
        # 8006f9dc (80071130..80071154: 8003f99c(8006f9dc, 800658dc + [80059508] * 0x20, 0x20)); the loader's step 0
        # (801e5888 -> 801e5384) sets 800d3294 from row flag 0x10 (8006f9dd, 801e5384..801e53d8) and step 1 (801e589c ->
        # 801e4048) gives battle slot n the body 800c3eb8 + n * 0x1c = 800d3294 ? 1 : in-Gear byte of party slot n
        # (801e40d4..801e4144). So a party on foot fights on foot unless the formation has flag 0x10 (party slot 0 and the
        # two guest Gears, all mounted).
        box.write(0x801e4000,disc.file(2615));seating=[]
        # Step 0 continues into the party packing at 801e53dc; the sandbox returns from there instead.
        box.write(0x801e53dc,struct.pack('<2I',0x08000000|RETURN>>2&0x3ffffff,0));escorts=set();copies=0
        for gear_bytes in ((0,0,0),(1,0,0),(1,1,1),(0,1,1)):
            for flags in (0x0001,0x4001):
                box.write(0x8006f8e5,bytes(gear_bytes));box.write(STATE+0x183c,b'\xee'*6)
                box.word(FADING,0);box.word(MENU,0);box.half(EXIT_NAME,-1);box.half(MESSAGE,-1);box.word(ENABLED,1);box.word(DUE,1);box.word(EXIT_CODE,0)
                box.half(STATE+0x1834,flags);box.write(POSITION,struct.pack('<4i',entry[0],0,entry[2],0));box.half(STATE+0x1930,7);box.word(SEED,99)
                box.call(0x80071774)
                assert box.word(EXIT_CODE)==1 and box.read(0x8006f8e5,3)==bytes(gear_bytes),('Battle start changed the in-Gear bytes',gear_bytes,flags)
                assert list(struct.unpack('<3H',box.read(STATE+0x183c,6)))==list(gear_bytes),('In-Gear copy',gear_bytes,flags);copies+=1
        for configuration in range(9):
            retail=RetailMap(disc,box.program,configuration)
            for region,offset in enumerate(retail.regions):
                block=retail.metadata[offset:offset+0x200];weights=retail.metadata[offset+0x200:offset+0x260]
                for formation in sorted({index for row in range(6) for index in range(16) if weights[row*16+index]}):
                    for gear_bytes in ((0,0,0),(1,1,1),(1,0,1)):
                        box.write(0x800658dc,block);box.write(0x80059508,bytes([formation]));box.write(0x8006f8e5,bytes(gear_bytes))
                        box.write(0x800d3294,b'\xee');box.write(0x800c3eb8,b'\xee'*(11*0x1c))
                        box.cpu.reg_write(UC_MIPS_REG_A2,0x20);box.call(0x8003f99c,0x8006f9dc,0x800658dc+formation*0x20)
                        assert box.read(0x8006f9dc,0x20)==block[formation*32:formation*32+32],('Formation row copy',configuration,region,formation)
                        box.call(0x801e5384);box.call(0x801e4048)
                        row_flags=block[formation*32+1];escort=bool(row_flags&0x10)
                        bodies=[box.read(0x800c3eb8+slot*0x1c,1)[0] for slot in range(3)]
                        assert box.read(0x800d3294,1)[0]==int(escort) and bodies==([1,1,1] if escort else list(gear_bytes)),('Loader bodies',configuration,region,formation,gear_bytes,bodies)
                        if escort:escorts.add((configuration,region,formation))
                        if configuration in (0,1,2,8) or escort:seating.append(dict(configuration=configuration,region=region,formation=formation,flags=row_flags,gear_bytes=list(gear_bytes),bodies=bodies))
        cases['seating']=seating
        print(f'XENO_WORLDMAP_BATTLE_SEATING_PASS start_copies={copies} seated={len(seating)} escort_formations={len(escorts)} foot_party_bodies=in_gear_bytes routines=80071774,8003f99c,801e5384,801e4048',flush=True)
        # No story progress gate: at progress 0 the opening map starts a battle from region 0 next to Lahan.
        lahan=RetailMap(disc,box.program,0);pointer=box.point(entry[0],entry[2]+(40<<12))
        assert lahan.encounter_region(entry[0],entry[2]+(40<<12))==0 and lahan.exit_hit(entry[0],entry[2]+(40<<12),0)==(-1,-1,-1)
        opening=sorted({(box.word(SEED,seed),box.call(0x80075e7c,pointer,0),box.read(0x80059508,1)[0])[1:] for seed in range(64)})
        assert opening==[(1,0),(1,1),(1,2)],opening
        # A seed for the rendered check: the first encounter falls due after the fade and picks each formation.
        owner=Owner(InstalledMap(folder,assets,0));fade=owner.rules['fade_frames'];seeds={}
        for seed in range(1,200000):
            owner.reset(0);current=owner.step(seed);due=owner.timers[0]+1
            if not fade+8<=due<=fade+60:continue
            _,_,formation=owner.select(entry[0],entry[2]+(40<<12),0,current)
            seeds.setdefault(formation,(seed,due))
            if len(seeds)==3:break
        cases['rendered']=[dict(formation=formation,seed=seed,due_step=due) for formation,(seed,due) in sorted(seeds.items())]
        if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
        print('XENO_WORLDMAP_ENCOUNTER_SEEDS '+' '.join(f'formation{case["formation"]}=seed:{case["seed"]},step:{case["due_step"]}' for case in cases['rendered']),flush=True)
        print(f'XENO_WORLDMAP_ENCOUNTER_PASS maps=9 generator_draws=64 timer_cases={len(cases["timers"])} timer_steps={timer_steps} lookups={lookups} selections={selections} no_battle={none} regions_selected={len(regions_hit)} formations_selected={len(formations_hit)} weight_rows_fully_drawn={rows_covered} start_checks={checks} opening_progress_gate=0 opening_formations=3 routines=8003fa38,80075228,8007528c,80075e7c,80094028,80093f18,80094060,80071774',flush=True)


if __name__=='__main__':main()
