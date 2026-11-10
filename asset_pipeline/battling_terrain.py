"""Read the Battling arena terrain from the user's disc.

Battling has one arena. Its terrain is file id 4 under dirs[0x30] (FAT 48 on
disc 1), LZ-packed; 800854e8 unpacks it into the 0x10010-byte buffer 800928dc
and 80081ecc prepares it. The buffer is 128 rows of 128 little-endian words,
cell = (z >> 8) * 128 + (x >> 8) (800824c0), one cell per 0x100 world units:

  bits 0-15   signed height, multiplied by 12 once at load (80082138..80082154);
              Y points down, so a negative height is above the zero plane
  bits 16-17  tile orientation: row of the corner-UV table 80091934
              (0 as stored, 1 mirrored in U, 2 mirrored in V, 3 both; 80072e6c)
  bits 18-19  tile page 0..3: the four 256x256 pages of common TIMs 17..20
              (table 80091954; 80072e78)
  bits 20-23  tile U / 16 and bits 28-31 tile V / 16 (80072e64); a tile is 16x16
  bits 24-25  surface class 0..3, read by the height query 80082488 and the
              fighters' ground routine (800828c4)

The renderer 80072d18 draws cell (x, z) for x, z in 0..126 as two triangles
over corners (x,z), (x+1,z), (x,z+1), (x+1,z+1): (0,3,1) and (0,2,3). Bits
26-27 have no reader and must be zero.
"""
import struct

from .battling_assets import DATA_DIRECTORY, battling_file
from .xenogears_disc import unpack

TERRAIN_FILE_ID = 4
CELLS = 128
HEIGHT_SCALE = 12
CELL_SIZE = 0x100
# The arena circle of the wall routine 800828f8: centre and the fighters' radius (80078d84).
ARENA_CENTRE = (0x3f80, 0x3f80)
FIGHTER_RADIUS = 0x3e80


def decode_terrain(data):
    """Return typed row-major cell lists of the unpacked terrain buffer."""
    if len(data) < CELLS * CELLS * 4:
        raise ValueError('Truncated Battling terrain.')
    words = struct.unpack_from(f'<{CELLS * CELLS}I', data, 0)
    if any(word & 0x0c000000 for word in words):
        raise ValueError('Battling terrain cell uses an unread bit.')
    return dict(
        cells=CELLS, cell_size=CELL_SIZE,
        heights=[(((word & 0xffff) ^ 0x8000) - 0x8000) * HEIGHT_SCALE for word in words],
        orientations=[word >> 16 & 3 for word in words],
        pages=[word >> 18 & 3 for word in words],
        tiles=[(word >> 20 & 15, word >> 28 & 15) for word in words],
        classes=[word >> 24 & 3 for word in words])


def battling_terrain(disc):
    return decode_terrain(unpack(battling_file(disc, DATA_DIRECTORY, TERRAIN_FILE_ID)))
