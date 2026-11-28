# SPDX-License-Identifier: AGPL-3.0-only
"""The map menu's opening 800758c0..80075958 (the world-map program, private FAT file 37) in the offline sandbox of
validate_worldmap_encounters.py over the real map files: +0x1836 = 1, +0x231c = (camera yaw 8009bd3a + 0x2000) & 0x3fff,
the in-Gear bytes +0x22b1..+0x22b3 (8006f8e5) copied to +0x183c..+0x1840 (800758fc), the body byte 80059179 kept in
8009d14c and set to 1 when the party's place 8009d55c lies on terrain 4 (80093f18). The sandbox stops at 80075958, the
first call after the test. --export-cases writes the retail results for the domain contract --map-menu-cases.
"""
import argparse, json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_PC

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_package import RetailMap
from tests.validate_worldmap_encounters import Sandbox, STATE, POSITION, RETURN

BODY, KEPT, YAW, MOUNTS, STOP = 0x80059179, 0x8009d14c, 0x8009bd3a, 0x8006f8e5, 0x80075958


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path); parser.add_argument('--export-cases', type=Path); parser.add_argument('--cases', type=int, default=3000)
    args = parser.parse_args(); rng = random.Random(0x58c0); cases = []; terrain4 = 0
    with XenogearsDisc(args.disc) as disc:
        box = Sandbox(disc)
        # 80075958 jumps to the sandbox's return (the body byte's store at 80075954 ends unicorn's block early).
        box.write(STOP, struct.pack('<2I', 0x08000000 | RETURN >> 2 & 0x3ffffff, 0))
        for configuration in (0, 1, 2, 8):
            retail = RetailMap(disc, box.program, configuration); box.load_map(retail)
            # Points on terrain 4 (a scan of 80093f18 over cell centres) for half the cases.
            fours = []
            for cell in range(0, 65536, 7):
                point = ((cell % 256) * 128 + 64) << 12, ((cell // 256) * 128 + 64) << 12
                box.write(POSITION, struct.pack('<4i', point[0], 0, point[1], 0))
                if box.call(0x80093f18, POSITION) == 4: fours.append(point)
            for index in range(args.cases // 4):
                if fours and index % 2: x, z = rng.choice(fours); x += rng.randrange(-0x20000, 0x20000); z += rng.randrange(-0x20000, 0x20000)
                else: x = rng.randrange(0, 256 * 128) << 12 | rng.randrange(0x1000); z = rng.randrange(0, 256 * 128) << 12 | rng.randrange(0x1000)
                body = rng.choice([0, 0, 1, 2, rng.randrange(256)]); mounts = [rng.choice([0, 1]) for _ in range(3)]; yaw = rng.randrange(0x10000)
                box.write(POSITION, struct.pack('<4i', x, 0, z, 0)); box.write(BODY, bytes([body])); box.write(MOUNTS, bytes(mounts)); box.half(YAW, yaw)
                box.word(KEPT, 0x7777); box.write(STATE + 0x1836, b'\x00' * 12); box.half(STATE + 0x231c, 0x5555)
                try: box.call(0x800758c0)
                except AssertionError: raise AssertionError(f"800758c0 stopped at {box.cpu.reg_read(UC_MIPS_REG_PC):#x}")
                terrain = box.call(0x80093f18, POSITION); terrain4 += terrain == 4
                cases.append(dict(configuration=configuration, x=x, z=z, body=body, mounts=mounts, yaw=yaw, terrain=terrain,
                                  after=dict(body=box.read(BODY, 1)[0], kept=box.word(KEPT), resume=box.half(STATE + 0x1836) & 0xffff,
                                             copy=[box.half(STATE + 0x183c + 2 * n) & 0xffff for n in range(3)], camera=box.half(STATE + 0x231c) & 0xffff)))
    if args.export_cases: args.export_cases.write_text(json.dumps(dict(cases=cases), separators=(',', ':')) + '\n')
    print(f'XENO_WORLDMAP_MENU_ORACLE cases={len(cases)} terrain4={terrain4} routine=800758c0..80075958', flush=True)


if __name__ == '__main__': main()
