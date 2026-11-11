"""Compare New Game's campaign fields the C# runtime reads from the disc (XenoNewGame, exported by
XenoDomainContracts --newgame-out) with asset_pipeline.xenogears_disc.initial_campaign_state.

    python tests/compare_new_game.py <decoded json> [disc1.bin]
"""
import json
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    decoded=json.loads(Path(sys.argv[1]).read_text())
    image=sys.argv[2] if len(sys.argv)>2 else str(Path(__file__).resolve().parents[1].parent/'xeno'/'disc1.bin')
    with XenogearsDisc(image) as disc:reference=json.loads(json.dumps(disc.initial_campaign_state()))
    if decoded!=reference:
        for key in sorted(set(decoded)|set(reference)):
            if decoded.get(key)!=reference.get(key):print('differs:',key)
        raise SystemExit(1)
    fields=sum(len(stats) for stats in reference['character_stats'].values())
    print(f'XENO_NEW_GAME_PARITY keys={len(reference)} character_fields={fields} inventory={len(reference["inventory"])} differences=0')


if __name__=='__main__':main()
