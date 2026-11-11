"""Compare the world-map packages the C# runtime decodes from the disc files (exported by
XenoDomainContracts --worldmap-export) with the old converter's packages (asset_pipeline/worldmap_package.py), for
all nine configurations: every document field, every cell byte, the minimap rules and the landmark placements.

    python tests/compare_worldmap_packages.py <decoded folder> [disc1.bin]
"""
import json
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from asset_pipeline.worldmap_package import WorldMapPackage,WorldMapRules


def differences(left,right,path=''):
    if isinstance(left,dict) and isinstance(right,dict):
        for key in sorted(set(left)|set(right)):
            if key not in left or key not in right:yield f'{path}.{key}: only in {"reference" if key in left else "decoded"}';continue
            yield from differences(left[key],right[key],f'{path}.{key}')
    elif isinstance(left,(list,tuple)) and isinstance(right,(list,tuple)):
        if len(left)!=len(right):yield f'{path}: length {len(left)} != {len(right)}';return
        for index,(a,b) in enumerate(zip(left,right)):yield from differences(a,b,f'{path}[{index}]')
    elif left!=right or type(left) is not type(right):yield f'{path}: {left!r} != {right!r}'


def main():
    decoded=Path(sys.argv[1]);image=sys.argv[2] if len(sys.argv)>2 else str(Path(__file__).resolve().parents[1].parent/'xeno'/'disc1.bin')
    assets=json.loads((decoded/'assets.json').read_text());problems=[];fields=cells=0
    with XenogearsDisc(image) as disc:
        rules=WorldMapRules.load(disc)
        for configuration in range(9):
            package=WorldMapPackage(disc,configuration);reference=json.loads(json.dumps(package.document()))
            document=json.loads((decoded/assets[f'worldmap.{configuration}.package']['file']).read_text())
            extra={'minimap':json.loads(json.dumps(rules.minimap)),'placements':[list(placement) for placement in package.placements]}
            for key,value in extra.items():reference[key]=value
            problems+=[f'configuration {configuration}{line}' for line in differences(reference,document)]
            table=(decoded/assets[f'worldmap.{configuration}.cells']['file']).read_bytes()
            if table!=package.cells.tobytes():problems.append(f'configuration {configuration}: cell table differs')
            fields+=len(reference);cells+=len(table)//4
    for line in problems[:40]:print(line)
    if problems:raise SystemExit(f'{len(problems)} differences')
    print(f'XENO_WORLDMAP_PACKAGE_PARITY configurations=9 top_level_fields={fields} cells={cells} differences=0')


if __name__=='__main__':main()
