"""Battle effect op f9 1d: a model task's primitives fly apart (battle module 801fc4c4).

Retail chain: effect op f9 1d (800b494c) -> 800b6a7c reads a six-byte record at the operand's relative offset and calls
801fc4c4 in the battle module that 800beb04 loads at 801fc000 (directory 0x0c, file 2 + the module number a sprite bank
names in bits 6..11 of its first halfword, 80022224 -> 800591b3). Module 3 (the module of bank 173) is decoded here; its
code is matched word for word so another module at the same address is never taken for it.

801fc4c4(object, packets, matrix, gravity, speed, speed range, spin range, lifetime) builds one fragment per primitive of
TMD object 0 (0x54 bytes each, 801fc62c..801fcdd8):
- the centre is the corner sum in 16-bit halfwords, divided by four for a quad (801fc968..801fca64, toward zero) and
  by three for a triangle (801fca68..801fcb40, multiply by 55555556h, toward zero); corners are kept relative to it;
- the position is the centre << 16; the velocity is RotMatrix(0, ratan2(z, x), ratan2(y, SquareRoot0(x*x + z*z)))
  (800c0828 from the centre to the zero vector at 801fce14, 8003f738) applied by ApplyMatrixLV (8004947c) to
  (speed + (rand() & 255) * speed range >> 8, 0, 0);
- each angle velocity is v - v / 2 (toward zero) for v = (rand() & 255) * spin range >> 8, in the order X, Y, Z;
- every fragment shares the gravity, added to its Y velocity each update.
The update 801fc0cc adds the velocity to the position, the angle velocities to the angles (RotMatrix order) and the
gravity to the Y velocity, then decrements the lifetime and frees the task (801fc074) once it is negative. The draw
801fc1a8 transforms each fragment by the object matrix copied at the call (801fc564..801fc5a0), the translation
position >> 16 and RotMatrix(angles). 800b6a7c clears the model task's geometry pointers afterwards, so the model
itself is no longer drawn.
"""
import hashlib
import struct

# 801fc4c4..801fce10: the entry, its fragment builder and the module's update / draw / free callbacks (801fc074..801fc4c0)
# whose behaviour the docstring states. A module with other code at these addresses is another effect.
MODULE_CODE_SHA256 = '3969bd1df733a423a1f8a2f597fa7b562f26e7deb40db8d5a9080855cbc79d77'
MODULE_SPAN = (0x74, 0xe14)
ROTATION_TABLE = 0x800523f0  # rcossin: 4096 (sin, cos) halfword pairs
ARCTANGENT_TABLE = 0x80057030  # ratan2 octant: 1025 halfwords
ROOT_TABLE = 0x80056a00  # SquareRoot0: 192 halfwords


class FixedMath:
    """The kernel's fixed-point trigonometry, from the executable's own tables."""

    def __init__(self, executable):
        load = struct.unpack_from('<I', executable, 24)[0]

        def table(address, count):
            offset = 2048 + address - load
            if not 2048 <= offset <= len(executable) - count * 2:
                raise ValueError('A fixed-point table lies outside the executable.')
            return list(struct.unpack_from(f'<{count}h', executable, offset))

        pairs = table(ROTATION_TABLE, 8192)
        self.sine, self.cosine = pairs[0::2], pairs[1::2]
        self.octant = table(ARCTANGENT_TABLE, 1025)
        self.roots = table(ROOT_TABLE, 192)
        if self.sine[0] != 0 or self.cosine[0] != 4096 or self.sine[1024] != 4096 or self.octant[0] != 0 or self.octant[-1] != 0x200:
            raise ValueError('Unexpected fixed-point tables.')

    def arctangent(self, y, x):
        """ratan2 (8004b32c): the angle of (x, y) in 4096ths of a turn."""
        negative_x, negative_y = x < 0, y < 0
        x, y = abs(x), abs(y)
        if x == 0 and y == 0:
            return 0
        def quotient(numerator, denominator):
            # MIPS div truncates toward zero; both operands are non-negative here.
            return numerator // (denominator >> 10) if numerator & 0x7fe00000 else (numerator << 10) // denominator
        angle = self.octant[quotient(y, x)] if y < x else 0x400 - self.octant[quotient(x, y)]
        if negative_x:
            angle = 0x800 - angle
        return -angle if negative_y else angle

    def square_root(self, value):
        """SquareRoot0 (80048c4c): GTE leading-zero count, then the 192-entry table."""
        if value < 0:
            raise ValueError('SquareRoot0 of a negative value.')
        zeros = 32 - value.bit_length()
        if zeros == 32:
            return 0
        even = zeros & ~1
        shift = (31 - even) >> 1
        mantissa = value << (even - 24) if even >= 24 else value >> (24 - even)
        return ((self.roots[mantissa - 64] << shift) & 0xffffffff) >> 12

    def launch_row(self, centre):
        """The first column of RotMatrix(0, ratan2(z, x), ratan2(y, |xz|)) (800c0828, 8003f738), 4096 = one."""
        x, y, z = centre
        horizontal = self.square_root(x * x + z * z)
        yaw, roll = self.arctangent(z, x) & 0xfff, self.arctangent(y, horizontal) & 0xfff
        sy, cy, sz, cz, sx, cx = self.sine[yaw], self.cosine[yaw], self.sine[roll], self.cosine[roll], 0, 4096
        t0 = (cz * -sy) >> 12
        return [(cz * cy) >> 12, ((sz * cx) >> 12) - ((t0 * sx) >> 12), ((t0 * cx) >> 12) + ((sz * sx) >> 12)]


def module_matches(module):
    """Whether a battle module carries the fragment code this lowering states."""
    first, last = MODULE_SPAN
    return len(module) >= last and hashlib.sha256(module[first:last]).hexdigest() == MODULE_CODE_SHA256


def signed16(value):
    value &= 0xffff
    return value - 0x10000 if value & 0x8000 else value


def fragment_centres(tmd):
    """The centre of each primitive of TMD object 0, in primitive order (801fc62c..801fcb40)."""
    magic, flags, count = struct.unpack_from('<3I', tmd)
    if magic != 0x41 or flags != 0 or count < 1:
        raise ValueError('Unsupported fragment TMD header.')
    vertices_offset, vertices_count, _, _, primitives_offset, primitives_count, _ = struct.unpack_from('<6Ii', tmd, 12)
    vertices_offset += 12
    primitives_offset += 12
    vertices = [struct.unpack_from('<3h', tmd, vertices_offset + index * 8) for index in range(vertices_count)]
    centres = []
    cursor = primitives_offset
    for _ in range(primitives_count):
        _, input_words, primitive_flags, mode = struct.unpack_from('<4B', tmd, cursor)
        # 801fc630..801fc95c select the index words by (mode & 1ch) | (~flag & 1) << 8: the unlit layouts the model
        # importer accepts (field_assets.tmd_model) are 04h, 0ch, 10h and 18h.
        key = (mode & 0x1c) | ((primitive_flags & 1) ^ 1) << 8
        offsets = {0x04: (0x14, 0x16, 0x18), 0x0c: (0x18, 0x1a, 0x1c, 0x1e), 0x10: (0x10, 0x12, 0x14), 0x18: (0x14, 0x16, 0x18, 0x1a)}.get(key)
        if offsets is None:
            raise ValueError(f'Unconverted fragment primitive layout {key:#x}.')
        corners = [vertices[struct.unpack_from('<H', tmd, cursor + offset)[0]] for offset in offsets]
        sums = [signed16(sum(corner[axis] for corner in corners)) for axis in range(3)]
        if key & 8:
            centre = [int(value / 4) for value in sums]
        else:
            centre = [((value * 0x55555556) >> 32) - (value >> 31) for value in sums]
        centres.append([signed16(value) for value in centre])
        cursor += 4 + input_words * 4
    return centres


def fragment_record(data, offset):
    """The six-byte record 800b6a7c reads (task +3a clear): gravity, speed, speed range, spin range, lifetime."""
    if not 0 <= offset <= len(data) - 6:
        raise ValueError('Model fragment record exceeds its bundle.')
    low, high, speed, speed_range, spin_range, lifetime = struct.unpack_from('<BbBBBB', data, offset)
    return dict(gravity=((high << 3) | low) << 5, speed=speed << 13, speed_range=speed_range << 13, spin_range=spin_range << 4, lifetime=lifetime << 2)


def random_tables(record):
    """What each draw of (rand() & 255) yields: the launch speed and an angle velocity (801fcc68..801fcda8)."""
    speeds = [record['speed'] + ((draw * record['speed_range']) >> 8) for draw in range(256)]
    spins = []
    for draw in range(256):
        value = (draw * record['spin_range']) >> 8
        spins.append(value - int(value / 2))
    return speeds, spins
