"""Check the battle-event voice sets (event OP48, retail 800b838c) against the user's disc.

Every row of the table at 800c35dc must name a sequence in directory 0x2d followed by one sample bank per
clip, and the audio importer must build its render job from exactly those files. `--render` also renders
one clip of every set through the shared audio host and requires audible output.
"""
import argparse
import json
import struct
import subprocess
import sys
import tempfile
from pathlib import Path
from unittest.mock import patch
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--render',action='store_true');args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        rows=struct.unpack_from('<24H',unpack(disc.file(38)),0x800c35dc-0x8006faf0);assert rows[22:]==(0,0),rows
        clips=0;jobs=[]
        def capture(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text())
            for request in job['requests']:
                jobs.append(dict(sound_id=request['sound_id'],sequence=Path(request['sequence']).read_bytes(),banks=[struct.unpack_from('<H',Path(path).read_bytes(),32)[0] for path in request['additional_banks']]))
            Path(job['result']).write_text(json.dumps([dict(source={}) for _ in job['requests']]))
            return subprocess.CompletedProcess(arguments,0,'','')
        for voice_set in range(11):
            first,first_sound=rows[voice_set*2:voice_set*2+2];count=rows[voice_set*2+2]-first-1 if voice_set<10 else 1
            sequence=disc.file(disc.dirs[45]+first-2);assert sequence[:4]==b'seds',(voice_set,sequence[:4])
            for clip in range(count):
                bank=disc.file(disc.dirs[45]+first-1+clip);assert bank[:4]==b'wds ',(voice_set,clip,bank[:4])
                if voice_set==8 and clip:continue
                del jobs[:]
                with tempfile.TemporaryDirectory() as folder,patch('asset_pipeline.audio_assets.subprocess.run',capture),patch.dict('os.environ',dict(GODOT_BIN='godot')):
                    AudioAssetImporter(disc).render([('battle_voice',voice_set*256+clip,Path(folder)/'voice.wav')])
                    job=jobs[0];loaded=job['banks']
                    assert job['sound_id']==(first_sound+clip)|struct.unpack_from('<H',sequence,20)[0]<<16 and job['sequence']==sequence,(voice_set,clip,job['sound_id'])
                    assert struct.unpack_from('<H',bank,32)[0] in loaded and 1 in loaded,(voice_set,clip,loaded)
                clips+=1
            for invalid in ((voice_set,count),)+(((8,1),) if voice_set==8 else ()):
                try:AudioAssetImporter(disc).render([('battle_voice',invalid[0]*256+invalid[1],Path('unused.wav'))])
                except ValueError:pass
                else:raise AssertionError(('clip outside the set was accepted',invalid))
        rendered=0
        if args.render:
            with tempfile.TemporaryDirectory() as folder:
                installed=AudioAssetImporter.install(disc,folder,[('battle_voice',voice_set*256,f'sound/battle.voice.{voice_set}.0') for voice_set in range(11)])
                for key,asset in installed.items():
                    report=subprocess.run(['ffmpeg','-nostdin','-i',str(Path(folder)/asset['file']),'-af','volumedetect','-f','null','-'],capture_output=True,text=True).stderr
                    peak=float(report.split('max_volume:')[1].split('dB')[0]);assert peak>-20,(key,peak);rendered+=1
    print(f'XENO_BATTLE_VOICE_PASS sets=11 clips={clips} sequence_and_clip_bank=1 out_of_range_rejected=1 rendered={rendered}')

if __name__=='__main__':main()
