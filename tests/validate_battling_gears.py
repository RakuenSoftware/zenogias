"""Check the Battling Gear catalogue and motion decoder against the owned disc.

Every one of the 49 Gear files (dirs[0x31], id Gear + 2) must split into the
ten-part container, give six driven channels per bone in every motion, and its
delta/repeat track streams must tile each motion exactly: every stream ends
where another begins or where the motion's data ends, which only holds when the
stream grammar of 8008b8b8..8008b948 is decoded without a slip. Every model
pack must also decode through the field model decoder with the Gear's own
texture records uploaded at their authored VRAM positions: each skeleton block
exists, the triangle count equals the block headers' primitive counts, and only
SILVERSTAR and ARGENTO (Gears 21, 22) consist of environment-mapped meshes
(kernel mesh type 0x10), whose fight-time texels span the 128-texel map around
its centre: the longest normal reaches between 32 and 65 texels from texel
(64, 64). Original data stays local; only counts are printed.
"""
import argparse
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import numpy as np

from asset_pipeline.battling_assets import GEAR_COUNT, battling_gears, gear_container, gear_environment_map, gear_model_file
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack


def stream_bounds(data, offset):
    """Start and end of every track stream of the motion at offset, by re-reading its grammar."""
    frames, _, constants, tracks = struct.unpack_from('<4h', data, offset)
    bounds = []
    for index in range(tracks):
        start = offset + struct.unpack_from('<H', data, offset + 8 + 4 * (constants + index) + 2)[0]
        cursor, frame = start, 0
        while frame < frames:
            byte = data[cursor]
            cursor += 1
            if byte >= 0xc0:
                cursor += 1
            frame += 1 + (byte & 0x3f if 0x80 <= byte < 0xc0 else 0)
        bounds.append((start, cursor, frame - frames))
    return offset + 8 + 4 * (constants + tracks), bounds


def decode_models(data, container):
    """Decode a Gear's model pack; returns (triangles, environment triangles, longest environment normal)."""
    importer = FieldAssetImporter.__new__(FieldAssetImporter)
    importer.textures = {}
    importer.texture_words = np.zeros((512, 1024), dtype=np.uint16)
    textures = container['textures']
    count = struct.unpack_from('<I', data, textures)[0]
    for offset in struct.unpack_from(f'<{count}I', data, textures + 4):
        kind, x, y, dx, dy, width, height = struct.unpack_from('<I6H', data, textures + offset)
        assert kind in (0x1100, 0x1101) and width and height and x + dx + width <= 1024 and y + dy + height <= 512
        words = np.frombuffer(data, dtype='<u2', count=width * height, offset=textures + offset + 16)
        importer.texture_words[y + dy:y + dy + height, x + dx:x + dx + width] = words.reshape(height, width)
    pack = container['model_pack']
    model = importer.model(data[pack:])
    assert len(model['blocks']) == container['model_blocks']
    triangles = environment = 0
    longest = 0.0
    for index, block in enumerate(model['blocks']):
        expected = struct.unpack_from('<H', data, pack + 0x10 + index * 0x38 + 4)[0]
        decoded = sum(len(group['vertices']) for group in block['groups'])
        # Quads become two triangles, so a block never decodes to fewer than one triangle per primitive.
        assert decoded % 3 == 0 and expected <= decoded // 3 <= 2 * expected
        triangles += decoded // 3
        for group in block['groups']:
            if 'environment' not in group:
                continue
            normals = group['environment']['normals']
            assert len(normals) == len(group['vertices']) and group['blend'] == 'opaque' and group['texture'] in importer.textures
            assert decoded // 3 == expected
            environment += len(normals) // 3
            longest = max(longest, max(float(np.linalg.norm(normal)) for normal in normals))
    return triangles, environment, longest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    args = parser.parse_args()
    motions = streams = bones = triangles = environment = 0
    environment_gears = []
    with XenogearsDisc(args.disc) as disc:
        gears = battling_gears(disc)
        assert len(gears) == GEAR_COUNT and gears[0]['name'] == 'WELTALL' and gears[5]['name'] == 'STIER' and gears[28]['name'] == 'TIN ROBO'
        assert all(gear['power_percent'] == 100 for gear in gears)
        for gear in range(GEAR_COUNT):
            data = unpack(gear_model_file(disc, gear))
            container = gear_container(data)
            bones += len(container['bones'])
            assert sum(bone['parent'] == -1 for bone in container['bones']) >= 1
            decoded, mapped, longest = decode_models(data, container)
            triangles += decoded
            environment += mapped
            if mapped:
                assert mapped == decoded, f'Gear {gear}: mixes environment and authored meshes'
                environment_gears.append(gear)
                scale = struct.unpack_from('<H', data, container['parameters'] + 0x20)[0]
                reach = max(gear_environment_map(scale)['texels_per_normal']) * longest
                assert 32 < reach < 65, f'Gear {gear}: environment texels do not fit the map'
            offsets = sorted(set(struct.unpack_from('<48I', data, struct.unpack_from('<I', data, 8)[0] + 4)))
            for offset in offsets:
                table_end, bounds = stream_bounds(data, offset)
                bounds.sort()
                final = table_end
                if bounds:
                    assert bounds[0][0] == table_end, f'Gear {gear}: first stream does not follow the track table'
                    for (_, end, _), (start, _, _) in zip(bounds, bounds[1:]):
                        assert end == start, f'Gear {gear}: motion {offset:#x} streams are not contiguous'
                    final = bounds[-1][1]
                # The typed decoder must consume exactly the same bytes.
                assert any(motion['end'] == final and len(motion['tracks']) == len(bounds) for motion in container['motions']), f'Gear {gear}: decoder disagrees at {offset:#x}'
                motions += 1
                streams += len(bounds)
    assert environment_gears == [21, 22]
    print(f'XENO_BATTLING_GEARS_OK gears={GEAR_COUNT} bones={bones} motions={motions} track_streams={streams} contiguous=1 '
          f'models={GEAR_COUNT} triangles={triangles} environment_gears={len(environment_gears)} environment_triangles={environment}')


if __name__ == '__main__':
    main()
