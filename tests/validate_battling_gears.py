"""Check the Battling Gear catalogue and motion decoder against the owned disc.

Every one of the 49 Gear files (dirs[0x31], id Gear + 2) must split into the
ten-part container, give six driven channels per bone in every motion, and its
delta/repeat track streams must tile each motion exactly: every stream ends
where another begins or where the motion's data ends, which only holds when the
stream grammar of 8008b8b8..8008b948 is decoded without a slip. Original data
stays local; only counts are printed.
"""
import argparse
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battling_assets import GEAR_COUNT, battling_gears, gear_container, gear_model_file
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    args = parser.parse_args()
    motions = streams = bones = 0
    with XenogearsDisc(args.disc) as disc:
        gears = battling_gears(disc)
        assert len(gears) == GEAR_COUNT and gears[0]['name'] == 'WELTALL' and gears[5]['name'] == 'STIER' and gears[28]['name'] == 'TIN ROBO'
        assert all(gear['power_percent'] == 100 for gear in gears)
        for gear in range(GEAR_COUNT):
            data = unpack(gear_model_file(disc, gear))
            container = gear_container(data)
            bones += len(container['bones'])
            assert sum(bone['parent'] == -1 for bone in container['bones']) >= 1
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
    print(f'XENO_BATTLING_GEARS_OK gears={GEAR_COUNT} bones={bones} motions={motions} track_streams={streams} contiguous=1')


if __name__ == '__main__':
    main()
