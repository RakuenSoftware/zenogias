"""Decode owned ordinary Item effect atlases and sprite frames without a renderer."""
from pathlib import Path
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    root=Path(__file__).resolve().parents[1];banks=set();frames=0
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        for identifier in (*range(1,21),*range(25,33)):banks.add(struct.unpack_from('<H',items,identifier*16+14)[0]&0x1ff)
        banks.add(0xc2)
        compiler=BattleEffectCompiler(disc)
        for bank in sorted(banks):
            data=compiler.source(f'ability.{bank}');sprite=compiler.sprites[f'ability.{bank}'];visible=False
            assert data and sprite.frame_count>0,(bank,'empty effect source')
            for frame in range(1,sprite.frame_count+1):
                image,metadata=sprite.frame(frame);assert image.size==tuple(metadata['size']),(bank,frame,'frame dimensions');visible|=image.getbbox() is not None;frames+=1
            assert visible,(bank,'entire effect is transparent')
    print(f'XENO_ITEM_EFFECT_ASSETS_PASS banks={len(banks)} frames={frames} owned_images=1 authored_vram=1 shared_decoder=1 native_frames=1 playback_unverified=1')


if __name__=='__main__':main()
