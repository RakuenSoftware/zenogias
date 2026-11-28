# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the world map's arrival (where the party stands when the playable map starts) with the retail routines.

The world-map program (directory 0 file 15) runs in the MIPS sandbox of validate_worldmap_encounters.py over each
configuration's real entry table (metadata b+1, pointer 8009d3f4):
  * 80070f5c..80070ff0 of the entry routine: the travel mode 80073300, arrival bit 0x8000 -> 8009c894, the party
    heading 8009c584 = +0x231c and the position id 8009d3d4 = +0x231e;
  * 800723d4..80072434, the map loop's first pass: +0x1836 -> 80073398 (saved place by travel mode), else bit 0x8000
    -> the saved block (8007565c / 80075d4c, replaced by no-ops and reported), else 80073448 (bit 0x2000 of +0x1834 ->
    the saved Yggdrasil place, else the entry table).
Cases: every position id the disc's field instructions 56 name (tests/fieldvm worldmap-entries), every id of every
entry table, ids no table has, and the saved-place, battle-return and travel-flag states, in every configuration. A
reference of runtime/worldmap/WorldMapArrival.cs over the decoded tables is compared case by case; --export-cases
writes the retail results for the C# contract (worldmap_contracts --arrivals=).
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_S0,UC_MIPS_REG_SP,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import METADATA,RETURN,STATE,Sandbox
from tests.validate_worldmap_package import RetailMap

POSITION,HEADING,ENTRY_ID,BATTLE,MODE,TABLE=0x8009c5ac,0x8009c584,0x8009d3d4,0x8009c894,0x8009be10,0x8009d3f4
SENTINEL=0x5eadbeef


def entries(retail):
    """The table as 80073448 walks it: {x, id, z, 0} until id -1."""
    rows,cursor=[],retail.entries
    while True:
        x,ident,z,_=struct.unpack_from('<4h',retail.metadata,cursor);cursor+=8
        if ident==-1:return rows
        rows.append((ident,x,z))


def reference(case,table):
    """runtime/worldmap/WorldMapArrival.cs and WorldMapTravelState.EntryTravelMode."""
    flags=case['flags'];aboard=flags&0x4000;kind=flags&0x1fff;mounted=any(case['gears'])
    mode=(2 if mounted else 1) if not aboard else {1:4,2:5,3:7,4:7}.get(kind,0)
    heading=case['heading'];saved=case['saved'];ygg=case['yggdrasil']
    def signed(value):return value-0x10000 if value&0x8000 else value
    def yggdrasil():return dict(x=signed(ygg[0])<<12,y=signed(ygg[1])<<12,z=signed(ygg[2])<<12,heading=ygg[3],source='SavedYggdrasil')
    result=dict(resume=0,flags=flags,mode=mode)
    if case['resume']:
        place={1:None,2:None}.get(mode,0)
        if mode in (1,2):place=dict(x=saved[0]<<12,y=None,z=saved[1]<<12,heading=saved[2],source='SavedPlace')
        elif mode in (4,5,7):place=yggdrasil()
        else:place=dict(x=None,y=None,z=None,heading=heading,source='Unplaced')
    elif case['battle']:place=dict(x=None,y=None,z=None,heading=heading,source='BattleReturn')
    elif flags&0x2000:result['flags']=flags&0xdfff;place=yggdrasil()
    else:
        hit=next(((x,z) for ident,x,z in table if ident==case['position']),None)
        place=dict(x=hit[0]<<12,y=0,z=hit[1]<<12,heading=heading,source='Entry') if hit else dict(x=0,y=0,z=0,heading=heading,source='Origin')
    result.update(place);return result


def retail(box,case,table_address):
    half,word=box.half,box.word
    half(STATE+0x1836,case['resume']);half(STATE+0x1834,case['flags'])
    for index,value in enumerate(case['saved']):half(STATE+0x1820+2*index,value)
    for index,value in enumerate(case['yggdrasil']):half(STATE+0x182c+2*index,value)
    for slot,value in enumerate(case['gears']):box.write(STATE+0x22b1+slot,bytes([value]))
    half(STATE+0x231c,case['heading']);half(STATE+0x231e,case['position']);half(STATE+0x2320,case['arrival'])
    word(TABLE,table_address);word(MODE,0)   # the program's bss (0x8009bbb0..0x8009d80c) is zero at entry
    for offset in (0,4,8):word(POSITION+offset,SENTINEL)
    cpu=box.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.reg_write(UC_MIPS_REG_S0,STATE+0x2320)
    cpu.emu_start(0x80070f5c,RETURN,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN
    restored=[]
    def hook(uc,address,size,data):restored.append(address)
    from unicorn import UC_HOOK_CODE
    handle=cpu.hook_add(UC_HOOK_CODE,hook,begin=0x80072424,end=0x80072424)
    cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.emu_start(0x800723d4,RETURN,count=100000);cpu.hook_del(handle);assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN
    def value(address):
        raw=word(address);return None if raw&0xffffffff==SENTINEL else raw
    x,y,z=(value(POSITION+offset) for offset in (0,4,8))
    source=None
    if restored:source='BattleReturn'
    return dict(resume=box.half(STATE+0x1836)&0xffff,flags=box.half(STATE+0x1834)&0xffff,mode=word(MODE),x=x,y=y,z=z,heading=word(HEADING)&0xffffffff,battle_restore=bool(restored),source=source)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--entries',type=Path,required=True,help='tests/fieldvm worldmap-entries output (every 56 of the disc)')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    sites=json.loads(args.entries.read_text())
    used=sorted({site['position'] for site in sites if isinstance(site['position'],int)})
    generator=random.Random(56)
    with XenogearsDisc(args.disc) as disc:
        box=Sandbox(disc)
        # 8007565c and 80075d4c restore the battle block (map saved state); the arrival only needs to know they ran.
        for call in (0x80072424,0x8007242c):
            assert struct.unpack('<I',box.read(call,4))[0]>>26==3,hex(call)
            box.write(call,b'\0'*4)
        # The two passes end where the program goes on (80070ff4 jal 80071b9c, 80072434 jal 80028a60): return there instead.
        for end in (0x80070ff4,0x80072434):
            assert struct.unpack('<I',box.read(end,4))[0]>>26==3,hex(end)
            box.write(end,struct.pack('<2I',0x08000000|(RETURN>>2&0x3ffffff),0))
        cases,checks,tables=[],dict(cases=0,entries=0,origins=0,saved=0,yggdrasil=0,battle=0,unplaced=0),{}
        resolved={}
        for configuration in range(9):
            mapped=RetailMap(disc,box.program,configuration);box.write(METADATA,mapped.metadata);table=entries(mapped);tables[configuration]=table
            ids=sorted(set(used)|{ident for ident,_,_ in table}|{0,999,0x7fff,0xffff})
            states=[dict(resume=0,arrival=1,flags=0,gears=[0,0,0])]
            for _ in range(24):
                states.append(dict(resume=generator.choice((0,0,1,2)),arrival=generator.choice((1,3,5,0x8001,0x8003)),
                    flags=generator.choice((0,0x2000,0x4001,0x6001,0x4002,0x6002,0x4003,0x4004,0x4000,0x4005,0x1)),gears=[generator.choice((0,0,1)) for _ in range(3)]))
            for ident in ids:
                for state in (states if ident in used or ident in (0,999) else states[:4]):
                    case=dict(configuration=configuration,position=ident,heading=generator.randrange(0x1000),
                        saved=[generator.randrange(0x10000) for _ in range(6)],yggdrasil=[generator.randrange(0x10000) for _ in range(4)],
                        battle=bool(state['arrival']&0x8000),**state)
                    got=retail(box,case,METADATA+mapped.entries);expected=reference(case,table)
                    for key in ('resume','flags','mode','x','y','z','heading'):
                        assert got[key]==expected[key],(configuration,ident,state,key,got,expected)
                    assert got['battle_restore']==(expected['source']=='BattleReturn'),(case,got)
                    case['expected']=expected;cases.append(case);checks['cases']+=1
                    source=expected['source']
                    checks[{'Entry':'entries','Origin':'origins','SavedPlace':'saved','SavedYggdrasil':'yggdrasil','BattleReturn':'battle','Unplaced':'unplaced'}[source]]+=1
                    if state is states[0]:resolved[(configuration,ident)]=source
        # Every immediate position a 56 names, against the tables: which configurations hold it.
        report=[]
        for ident in used:
            holders=[configuration for configuration in range(9) if any(row[0]==ident for row in tables[configuration])]
            report.append(f'{ident}:{"/".join(map(str,holders)) or "none"}')
        # Playable arrivals (mode 1..7) whose immediate position no table holds: they land at the origin unless the travel
        # flags send them to the saved Yggdrasil place (bit 0x2000).
        unheld=sorted({f'{site["field"]}@{site["pc"]:x}:p{site["position"]}m{site["mode"]}' for site in sites
            if isinstance(site['position'],int) and isinstance(site['mode'],int) and 1<=site['mode']&0x7fff<=7
            and not any(row[0]==site['position'] for configuration in range(9) for row in tables[configuration])})
        cutscene=sorted({f'{site["field"]}:m{site["mode"]}' for site in sites if isinstance(site['mode'],int) and site['mode']&0x7fff>=8})
        print('XENO_WORLDMAP_ENTRY_UNHELD '+(' '.join(unheld) or 'none')+' cutscene_sites='+' '.join(cutscene),flush=True)
        if args.export_cases:
            args.export_cases.write_text(json.dumps(dict(cases=cases,tables={str(key):value for key,value in tables.items()},sites=sites),separators=(',',':'))+'\n')
        print('XENO_WORLDMAP_ENTRY_TABLES '+' '.join(f'c{configuration}={",".join(str(row[0]) for row in tables[configuration])}' for configuration in range(9)),flush=True)
        print('XENO_WORLDMAP_ENTRY_HOLDERS '+' '.join(report),flush=True)
        print(f'XENO_WORLDMAP_ARRIVAL_PASS configurations=9 cases={checks["cases"]} entry={checks["entries"]} origin={checks["origins"]} saved_place={checks["saved"]} saved_yggdrasil={checks["yggdrasil"]} battle_return={checks["battle"]} unplaced={checks["unplaced"]} positions_from_56={len(used)} routines=80073300,80073398,80073448,8008dff4,800723d4',flush=True)


if __name__=='__main__':main()
