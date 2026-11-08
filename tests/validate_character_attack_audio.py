"""Render the owned mountain actors' source attack sounds through WoL audio."""
from pathlib import Path
import subprocess
import sys
import tempfile
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    requests=[('character_sound',character*256+sound,f'sound/character.{character}.{sound}')
              for character,sounds in ((0,(1,3,10,11,12,13)),(2,(11,12,13,14,15,16,17))) for sound in sounds]
    requests += [('sprite_sound',number,f'sound/battle.sprite.{number}') for number in (64,82,84)]+[('sound',19)]
    with tempfile.TemporaryDirectory(prefix='xeno-attack-audio-') as temporary:
        output=Path(temporary)
        with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
            assets=AudioAssetImporter.install(disc,output,requests)
        assert len(assets)==17
        for key,record in assets.items():
            assert record['frames']>0 and record['sample_rate']==44100,key
            assert (record['loop_start'] is not None)==(key=='sound/19'),key
            additional=record['source'].get('additional_bank_sha256',[])
            assert len(additional)==(0 if key=='sound/19' else 2),key
            assert record['source']['sample_banks'],key
            decoded=subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-i',str(output/record['file']),'-f','s16le','-'],capture_output=True,check=True).stdout
            samples=np.frombuffer(decoded,dtype='<i2').astype(np.int32)
            assert samples.size>0 and np.abs(samples).max()>16,key
        assert assets['sound/character.0.10']['source']['additional_bank_sha256']!=assets['sound/character.2.13']['source']['additional_bank_sha256']
    print('XENO_CHARACTER_ATTACK_AUDIO_PASS sounds=17 resident_and_fragment_banks=1 battle_bank_1=1 fragment_replaces_bank_2=1 original_driver=1 decoded_audio=1')


if __name__=='__main__':main()
