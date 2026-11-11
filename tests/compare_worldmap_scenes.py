"""Compare the drawable world maps the C# runtime decodes from the disc files (WorldMapScene, exported by
XenoDomainContracts --worldmap-export) with the old converter's field documents (asset_pipeline/worldmap_assets.py,
which builds configurations 0..2): terrain and landmark models, landmark objects, the walk surface, entry points,
on-foot exits, the minimap, and every picture pixel by pixel.

    python tests/compare_worldmap_scenes.py <decoded folder> <reference folder> [configuration ...]

The reference folder holds WorldMapAssetImporter(disc).install(folder, n, battles=False) output (worldmap-N.json,
assets-N.json with its pictures). Party sprite objects and asset names are the campaign's, not map data, and are skipped.
"""
import json
import sys
from pathlib import Path
import numpy as np
from PIL import Image


def differences(left,right,path='',rename=None):
    if isinstance(left,dict) and isinstance(right,dict):
        for key in sorted(set(left)|set(right)):
            if key not in left or key not in right:yield f'{path}.{key}: only in {"reference" if key in left else "decoded"}';continue
            yield from differences(left[key],right[key],f'{path}.{key}',rename)
    elif isinstance(left,(list,tuple)) and isinstance(right,(list,tuple)):
        if len(left)!=len(right):yield f'{path}: length {len(left)} != {len(right)}';return
        for index,(a,b) in enumerate(zip(left,right)):yield from differences(a,b,f'{path}[{index}]',rename)
    elif isinstance(left,bool) or isinstance(right,bool):
        if left is not right:yield f'{path}: {left!r} != {right!r}'
    elif isinstance(left,(int,float)) and isinstance(right,(int,float)):
        if abs(left-right)>1e-6:yield f'{path}: {left!r} != {right!r}'
    elif isinstance(left,str) and isinstance(right,str) and rename is not None:
        if rename.get(left,left)!=right:yield f'{path}: {left!r} != {right!r}'
    elif left!=right:yield f'{path}: {left!r} != {right!r}'


def main():
    decoded,reference=Path(sys.argv[1]),Path(sys.argv[2]);configurations=[int(value) for value in sys.argv[3:]] or [0,1,2]
    problems=[];totals=dict(groups=0,vertices=0,triangles=0,pictures=0,pixels=0)
    for configuration in configurations:
        old=json.loads((reference/f'worldmap-{configuration}.json').read_text());assets=json.loads((reference/f'assets-{configuration}.json').read_text())
        new=json.loads((decoded/f'worldmap-{configuration}-scene.json').read_text());pictures=json.loads((decoded/f'worldmap-{configuration}-pictures.json').read_text())
        rename={old['worldmap_minimap']['background']:new['worldmap_minimap']['background']}
        def picture(name):
            entry=pictures[name];return np.frombuffer((decoded/entry['file']).read_bytes(),dtype=np.uint8).reshape(entry['height'],entry['width'],4)
        # Pictures: every picture the reference document names, by its key.
        for name,key in old['textures'].items():
            image=np.asarray(Image.open(reference/assets[key]['file']).convert('RGBA'));mine=picture(rename.get(name,name)) if rename.get(name,name) in pictures else None
            if mine is None:problems.append(f'{configuration}: picture {name} not decoded');continue
            if mine.shape!=image.shape or not np.array_equal(mine,image):problems.append(f'{configuration}: picture {name} differs ({int(np.count_nonzero((mine!=image).any(axis=-1))) if mine.shape==image.shape else mine.shape})')
            totals['pictures']+=1;totals['pixels']+=image.shape[0]*image.shape[1]
        extra=sorted(set(pictures)-{rename.get(name,name) for name in old['textures']})
        if extra:problems.append(f'{configuration}: pictures only decoded: {extra[:5]}')
        old_objects=[item for item in old['objects'] if not item['sprite']]
        checks=dict(models=(old['models'],new['models']),objects=(old_objects,new['objects']),walkmeshes=(old['walkmeshes'],new['walkmeshes']),entries=(old['entries'],new['entries']),
            worldmap_exits=(old['worldmap_exits'],new['worldmap_exits']),worldmap_minimap=(old['worldmap_minimap'],new['worldmap_minimap']),movement_classes=(old['movement_classes'],new['movement_classes']))
        for name,(left,right) in checks.items():problems+=[f'{configuration}: {name}{line}' for line in differences(left,right,'',rename)]
        totals['groups']+=sum(len(block['groups']) for model in new['models'] for block in model['blocks'])
        totals['vertices']+=len(new['walkmeshes'][0]['vertices']);totals['triangles']+=len(new['walkmeshes'][0]['triangles'])
    for line in problems[:40]:print(line)
    if problems:raise SystemExit(f'{len(problems)} differences')
    print(f'XENO_WORLDMAP_SCENE_PARITY configurations={",".join(map(str,configurations))} groups={totals["groups"]} walk_vertices={totals["vertices"]} walk_triangles={totals["triangles"]} pictures={totals["pictures"]} pixels={totals["pixels"]} differences=0')


if __name__=='__main__':main()
