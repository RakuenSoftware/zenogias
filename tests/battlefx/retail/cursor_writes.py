# SPDX-License-Identifier: AGPL-3.0-only
"""Static check for handlers the sandbox cannot finish: every function reachable from a handler (branches and jal
targets, to jr $ra) is searched for stores to offset 64h (the sprite task's program cursor) or 10h. A handler with no
such store anywhere in its call tree keeps the dispatcher's fixed advance. Indirect calls (jalr) are listed."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import word, BASE, OVERLAY, EXE, LOAD, SIZE
from capstone import Cs, CS_ARCH_MIPS, CS_MODE_MIPS32, CS_MODE_LITTLE_ENDIAN
md = Cs(CS_ARCH_MIPS, CS_MODE_MIPS32 | CS_MODE_LITTLE_ENDIAN)


def inside(a): return BASE <= a < BASE + len(OVERLAY) or LOAD <= a < LOAD + SIZE


def function(entry, limit=4000):
    """Instructions of the function at entry: linear blocks following branches until jr $ra."""
    seen, todo, out = set(), [entry], []
    while todo and len(seen) < limit:
        a = todo.pop()
        while inside(a) and a not in seen:
            seen.add(a)
            i = next(md.disasm(word(a).to_bytes(4, 'little'), a), None)
            if i is None: break
            out.append(i)
            m = i.mnemonic
            if m.startswith('b') and m not in ('break',):
                target = int(i.op_str.split(',')[-1].strip(), 16); todo.append(target)
                if m in ('b',): todo.append(a + 4); a = target; continue  # delay slot handled by visiting a+4
            if m == 'j':
                todo.append(a + 4); a = int(i.op_str, 16); seen_delay = a; continue
            if m == 'jr':
                d = next(md.disasm(word(a + 4).to_bytes(4, 'little'), a + 4), None); out += [d] if d else []; seen.add(a + 4); break
            a += 4
    return out


def tree(entry, offsets, depth=4, visited=None):
    visited = visited if visited is not None else set()
    found, calls, indirect = [], [], []
    if entry in visited or depth < 0: return found, indirect, visited
    visited.add(entry)
    for i in function(entry):
        if i.mnemonic in ('sw', 'sh', 'sb') and any(f', {o}(' in i.op_str for o in offsets):
            found.append(f'{i.address:08x} {i.mnemonic} {i.op_str}')
        if i.mnemonic == 'jal':
            target = int(i.op_str, 16)
            if inside(target): f, ind, _ = tree(target, offsets, depth - 1, visited); found += f; indirect += ind
            else: indirect.append(f'{i.address:08x} jal {target:08x} (outside the overlay and executable)')
        if i.mnemonic == 'jalr': indirect.append(f'{i.address:08x} jalr {i.op_str}')
    return found, indirect, visited


if __name__ == '__main__':
    offsets = sys.argv[1].split(',')
    for name in sys.argv[2:]:
        found, indirect, visited = tree(int(name, 16), offsets)
        print(name, 'functions', len(visited), 'stores', found or 'none', 'indirect', indirect or 'none')
