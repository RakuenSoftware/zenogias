# SPDX-License-Identifier: AGPL-3.0-only
"""Resource containers as the retail loaders read them."""
import struct


def parts(data):
    """A counted offset table (u32 count, then count u32 offsets) and the resources between the offsets; a null offset is an
    empty slot (battle tables keep null animation slots; a repeated offset keeps the empty slot before the next resource)."""
    count = struct.unpack_from('<I', data)[0]
    if not 0 < count < 256: raise ValueError('Invalid Gear resource container.')
    offsets = list(struct.unpack_from(f'<{count}I', data, 4))
    if any(offset and not 4 + count * 4 <= offset <= len(data) for offset in offsets): raise ValueError('Invalid Gear resource offsets.')
    nonnull = [offset for offset in offsets if offset]
    if nonnull != sorted(nonnull): raise ValueError('Invalid Gear resource offsets.')
    return [data[offset:next((end for end in offsets[index + 1:] if end), len(data))] if offset else b'' for index, offset in enumerate(offsets)]
