# SPDX-License-Identifier: AGPL-3.0-only
"""Build a retail window oracle scenario (tests/fieldvm/retail_window_draw.py) from a run's window trace (XENO_WINDOW_TRACE=1:
WINDOW open / choice / close / pad / shown lines, the windows' frame count of XenoFieldHost.DialogueFrames). Frames are made
relative to FIRST (a frame on which no window was open); the oracle dumps the listed frames' texels.

usage: window_scenario.py LOG NAME FIRST LAST DUMP[,DUMP...] [OUT.json (appended)]
"""
import json, re, sys
from pathlib import Path


def main():
    log, name, first, last, dumps = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4]), [int(d) for d in sys.argv[5].split(',')]
    out = Path(sys.argv[6]) if len(sys.argv) > 6 else None
    opens, choices, closes, pad, field = [], [], [], [], None
    for line in open(log, errors='replace'):
        m = re.search(r'WINDOW (\w+) (.*)', line)
        if not m: continue
        kind, fields = m.group(1), dict(kv.split('=', 1) for kv in m.group(2).split())
        frame = int(fields['frame'])
        if not first <= frame <= last: continue
        at = frame - first
        if kind == 'open':
            if field is None: field = int(fields['field'])
            elif field != int(fields['field']): raise SystemExit('the range spans two fields')
            opens.append(dict(frame=at, window=int(fields['window']), x=int(fields['x']), y=int(fields['y']), message=int(fields['message']),
                              width=int(fields['width']), height=int(fields['height']), owner=int(fields['owner']), anchor=int(fields['anchor']),
                              mode=int(fields['mode']), facing=int(fields['facing']), flags=int(fields['flags']), point=[int(v) for v in fields['point'].split(',')],
                              portrait=int(fields['portrait']), flags12c=int(fields['flags12c']), numbers=[int(v) for v in fields['numbers'].split(',')],
                              transition=int(fields['transition']), **({'record': int(fields['record'])} if 'record' in fields else {})))
        elif kind == 'choice': choices.append(dict(frame=at, window=int(fields['window']), lines=int(fields['lines'])))
        elif kind == 'close': closes.append(dict(frame=at, window=int(fields['window'])))
        elif kind == 'pad': pad.append([at, int(fields['pressed']), int(fields['repeat'])])
    if not opens: raise SystemExit('no window opens in the range')
    scenario = dict(name=name, field=field, frames=last - first + 1, dump=[d - first for d in dumps], opens=opens, choices=choices, closes=closes, pad=pad)
    if out:
        cases = json.loads(out.read_text()) if out.exists() else []
        cases = [c for c in cases if c['name'] != name] + [scenario]
        out.write_text(json.dumps(cases, indent=1))
    else: print(json.dumps(scenario))


if __name__ == '__main__':
    main()
