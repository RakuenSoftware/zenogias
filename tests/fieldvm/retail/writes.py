# SPDX-License-Identifier: AGPL-3.0-only
"""writes.py: for every opcode handler, the memory it writes under several fills (sandbox), classified:
entity-only (script entity / slot words), interpreter globals, or other (engine). -> writes.json"""
import json, sys, struct, random, collections
sys.argv = [sys.argv[0]]
exec(open('probe_lengths.py').read().split("def fills(seed):")[0])
from unicorn import UC_HOOK_MEM_WRITE
INTERP = {0x800b00c0: 'yield', 0x800affec: 'ended', 0x800afc7c: 'budget', 0x800afc74: 'initialized'}
class W(Prober):
    def run_w(self, code):
        writes = set()
        def hook(uc, access, address, size, value, data):
            a = address | 0x80000000 if address < 0x200000 else address
            if 0x801fe000 <= a < 0x80200000: return  # stack
            writes.add(a)
        h = self.cpu.hook_add(UC_HOOK_MEM_WRITE, hook)
        try: r = self.run(code, 0)
        finally: self.cpu.hook_del(h)
        return r, writes
out = {}
p = W()
for key in [f'{i:02x}' for i in range(256) if i != 0xfe] + [f'fe{i:02x}' for i in range(0xe3)]:
    prefix = bytes([0xfe, int(key[2:], 16)]) if key.startswith('fe') else bytes([int(key, 16)])
    kinds = collections.Counter(); returned = 0
    for seed in range(4):
        rng = random.Random(seed)
        fill = bytes(40) if seed == 0 else bytes([0x00, 0x80] * 20) if seed == 1 else bytes(rng.randrange(256) for _ in range(40))
        r, writes = p.run_w(prefix + fill)
        returned += r['returned']
        for a in writes:
            if ENTITIES <= a < ENTITIES + 0x200: kinds[f'entity+{a - ENTITIES:#x}'] += 1
            elif ENTITIES + 0x200 <= a < ENTITIES + 0x200 * ACTOR_COUNT: kinds['other-entity'] += 1
            elif a in INTERP: kinds[INTERP[a]] += 1
            elif 0x800c3a68 <= a < 0x800c4268: kinds['vars'] += 1
            else: kinds[f'{a:08x}'] += 1
    out[key] = dict(returned=returned, writes=dict(kinds))
json.dump(out, open('writes.json', 'w'), indent=0)
pure = [k for k, v in out.items() if v['returned'] == 4 and all(w.startswith('entity') or w in ('yield', 'ended', 'budget', 'initialized', 'vars', 'other-entity') for w in v['writes'])]
print('script-state only:', ' '.join(pure))
