# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the world map's menu and minimap buttons with the retail US routines.

Runs fragments of the world-map program (private FAT file 37) in the offline MIPS sandbox of
validate_worldmap_encounters.py:
  * the party task's button read 80090b88..80090c44: triangle (pad edge 0x10) sets the menu request 8009d804 only
    while the party stands outside every exit (shown name 8009bd24 = -1) and message region (800a2e68... 8009ce68 = -1);
    circle (0x20) first tests the byte 8009d738, whose only writer in the program stores zero (8008ec40) and which
    lies in the bss cleared on entry (8009bbb0..8009d80c), so it never diverts the read;
  * the map loop 8007185c..8007197c: select (0x100) toggles the minimap word at campaign +0x1842, and a pending
    request opens the kernel menu (jal 8001c634 behind 800718e8) only with no fade (8009c178), encounters enabled
    (8009d554) and travel mode 8009be10 in 1..3; modes 4..7 leave for the Yggdrasil bridge (exit code 2, travel flag
    0x2000, 8007193c..80071970); every other case drops the request (80071974).
--export-cases writes the results for the typed owner's contract (tests/worldmap_contracts.tscn --controls=).
"""
import argparse
import json
import struct
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import RETURN,STATE,Sandbox,ENABLED,FADING,MENU,EXIT_NAME,MESSAGE,EXIT_CODE

PAD=0x8009bd10            # pad press edges read by the map (8007185c, 80090b88)
CIRCLE_GATE=0x8009d738
TRAVEL_MODE=0x8009be10
MINIMAP=STATE+0x1842
FLAGS=STATE+0x1834
BRIDGE=0x8009b6e4         # {290, 3}: the bridge exit 8007194c names
CURRENT_EXIT=0x8009d7d8


def jump(address):return struct.pack('<2I',0x08000000|(address>>2&0x3ffffff),0)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        box=Sandbox(disc);program=box.program
        code=lambda address:struct.unpack_from('<I',program,address-0x8006faf0)[0]
        # The fragments' exits: 80090c48 (jal 80090a18, the rest of the party task), 80090c54 (its epilogue),
        # 800718e8 (jal 800758c0 before the kernel menu) and 8007197c (the rest of the loop) return to the sandbox.
        assert (code(0x80090c48),code(0x800718e8),code(0x80071914),code(0x8007197c))==(0x0c024286,0x0c01d630,0x0c00718d,0x0c009411),'Unverified map menu calls.'
        assert code(0x8008ec40)==0xa020d738,'Unverified circle gate writer.'
        box.write(0x80090c48,jump(RETURN));box.write(0x80090c54,jump(RETURN));box.write(0x800718e8,jump(RETURN)[:4]+struct.pack('<I',0x24020077));box.write(0x8007197c,jump(RETURN))
        cases=dict(requests=[],dispatches=[])
        record=0x801c0100
        for pressed in (0,0x10,0x20,0x30,0x100,0x110,0x1010):
            for exit_name in (-1,2):
                for message in (-1,40):
                    if exit_name!=-1 and message!=-1:continue  # 80094238 reports one or the other
                    for kind in (0,1):
                        if exit_name==-1 and kind:continue
                        box.half(PAD,pressed);box.write(CIRCLE_GATE,b'\0');box.half(EXIT_NAME,exit_name);box.half(MESSAGE,message);box.word(MENU,0)
                        box.write(record,struct.pack('<8h',0,0,0,0,1,0,exit_name,kind));box.word(CURRENT_EXIT,record if exit_name!=-1 else -1)
                        box.call(0x80090b88)
                        requested=box.word(MENU)==1
                        expected=bool(pressed&0x10) and exit_name==-1 and message==-1
                        assert requested==expected,('Menu request',pressed,exit_name,message,kind)
                        cases['requests'].append(dict(pressed=pressed,in_exit=exit_name!=-1,in_message=message!=-1,requested=requested))
        for pressed in (0,0x100,0x110):
            for minimap in (0,1):
                for fading in (0,1):
                    for menu in (0,1):
                        for enabled in (0,1):
                            for mode in (1,2,3,4,5,7):
                                box.half(PAD,pressed);box.half(MINIMAP,minimap);box.word(FADING,fading);box.word(MENU,menu);box.word(ENABLED,enabled);box.word(TRAVEL_MODE,mode);box.half(FLAGS,0x4001 if mode>=4 else 0);box.word(EXIT_CODE,0);box.word(CURRENT_EXIT,-1)
                                value=box.call(0x8007185c)
                                opened=value==0x77
                                bridge=box.half(FLAGS)&0x2000!=0
                                kept=box.word(MENU)
                                expected_open=bool(menu and not fading and enabled and mode<=3)
                                expected_bridge=bool(menu and not fading and enabled and mode>=4)
                                assert box.half(MINIMAP)==minimap^bool(pressed&0x100),('Minimap toggle',pressed,minimap)
                                assert opened==expected_open and bridge==expected_bridge,('Menu dispatch',pressed,fading,menu,enabled,mode,opened,bridge)
                                if expected_bridge:assert box.word(ENABLED)==0 and box.word(CURRENT_EXIT)&0xffffffff==BRIDGE and struct.unpack('<2h',box.read(BRIDGE+8,4))==(290,3),('Bridge exit',mode,box.word(ENABLED),hex(box.word(CURRENT_EXIT)&0xffffffff),box.read(BRIDGE,16).hex())
                                if not menu or fading or not enabled:assert kept==0,('Dropped request',fading,menu,enabled)
                                cases['dispatches'].append(dict(pressed=pressed,minimap=minimap,fading=bool(fading),menu=bool(menu),enabled=bool(enabled),mode=mode,opened=opened,bridge=bridge,minimap_after=box.half(MINIMAP)))
        if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
        print(f'XENO_WORLDMAP_CONTROLS_PASS requests={len(cases["requests"])} dispatches={len(cases["dispatches"])} routines=80090b88,8007185c minimap_word=0x1842 bridge_modes=4..7',flush=True)


if __name__=='__main__':main()
