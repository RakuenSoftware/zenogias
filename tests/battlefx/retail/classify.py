# SPDX-License-Identifier: AGPL-3.0-only
"""Summarise probe_*_lengths.json: per opcode the set of cursor advances of runs that completed."""
import json, sys
for name in sys.argv[1:]:
    d = json.load(open(name))
    for key, entry in d.items():
        ok = [r for r in entry['runs'].values() if (r.get('head') or r.get('returned') or r.get('exit'))]
        deltas = sorted(set(r['delta'] for r in ok))
        waits = sorted(set(r.get('wait', r.get('exit')) for r in ok))
        fail = [r['error'] for r in entry['runs'].values() if r not in ok]
        tag = 'FAIL' if not ok else 'FIXED' if len(deltas) == 1 else 'VAR'
        print(key, entry['handler'], entry.get('table', ''), tag, deltas, waits, (fail[0] if fail else ''))
