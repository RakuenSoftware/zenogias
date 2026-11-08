"""Compare converted joint rotations with the owned US disc's integer decoder.

Usage: python tests/validate_retail_rig_decoder.py disc1.bin
Requires the built Godot .NET project and WoL's shared native sandbox.
All original code and generated reference data stay in a temporary directory.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack


def main():
    root = Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1]) as disc, tempfile.TemporaryDirectory(prefix='xeno-retail-rig-') as temporary:
        folder = Path(temporary)
        overlay = unpack(disc.file(38))
        assert hashlib.sha256(overlay).hexdigest() == '1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291', 'Unverified US battle overlay'
        (folder / 'overlay.bin').write_bytes(overlay)
        jobs = []
        for identifier, rig in BattleAssetImporter(disc, 2, 1).rig_importers().items():
            poses = rig.parts(rig.parts(rig.data2[-2])[0])
            count = struct.unpack_from('<H', poses[0], 12)[0]
            rotations, positions, _ = rig.pose(poses[0], np.zeros((count, 3), dtype=np.int32), np.zeros((count, 3), dtype=np.int32))
            banks = [(0, poses)] + [(bank, rig.parts(rig.parts(rig.parts(data)[0])[0])) for bank, data in rig.auxiliary_data.items()]
            for bank, entries in banks:
                for index, data in enumerate(entries):
                    if not data:
                        continue
                    duration, _, encoding = struct.unpack_from('<3H', data, 2)
                    if encoding != 0 or duration < 2:
                        continue
                    samples = rig.keyframes(data, rotations, positions, False)
                    initial_r, initial_p, payload = rig.pose(data, rotations, positions)
                    channels = struct.unpack_from('<H', data, 12)[0]
                    bones = bytearray((count + 1) * 0x7c)
                    tracks = bytearray(count * 64)
                    struct.pack_into('<H', bones, 10, count + 1)
                    for bone in range(count):
                        base = (bone + 1) * 0x7c
                        struct.pack_into('<3h', bones, base + 0x54, *initial_r[bone])
                        struct.pack_into('<3i', bones, base + 0x5c, *initial_p[bone])
                        if bone >= channels:
                            continue
                        ro, to, rm, tm = struct.unpack_from('<hh2B', data, 24 + (bone + 1) * 6)
                        for kind, offset, mode in ((0, ro, rm), (1, to, tm)):
                            if offset < 0:
                                continue
                            track = bone * 64 + kind * 32
                            pointer = 0x80140000 + payload + offset
                            struct.pack_into('<4BIIhh', tracks, track, 1, 0, mode, 0, pointer, pointer, 0, 0)
                            struct.pack_into('<hh', tracks, track + 16, 0, duration - 1)
                            struct.pack_into('<I', bones, base + 0x70 + kind * 4, 0x80110000 + track)
                    name = f'{identifier}-{bank}-{index}'
                    for suffix, content in (('bones', bones), ('tracks', tracks), ('pose', data)):
                        (folder / f'{name}-{suffix}.bin').write_bytes(content)
                    jobs.append(dict(name=name, bones=count, samples=[sample[0].tolist() for sample in samples[1:]]))
        assert jobs, 'No original animation tracks found'
        (folder / 'jobs.json').write_text(json.dumps(jobs))
        result = subprocess.run(['godot-dotnet', '--headless', '--audio-driver', 'Dummy', '--path', str(root), 'res://tests/validate_retail_rig_decoder.tscn', '--', '--reference=' + str(folder)], capture_output=True, text=True, timeout=120)
        assert result.returncode == 0 and 'XENO_RETAIL_RIG_DECODER_PASS' in result.stdout, result.stdout + result.stderr
        print(result.stdout.strip())


if __name__ == '__main__':
    main()
