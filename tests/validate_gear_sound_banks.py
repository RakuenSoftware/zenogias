"""Render every sound the Gear attack banks 5, 173, 194 and 198 ask for through WoL audio.

Heimdal (5), Schpariel (173), Sword Seraph (194) and Clawknight (198) reach their bank
through Gear OP04 like the banks verified earlier. The sounds are the ones their own
timed pose records (type 5, selector 2) and sound fades (OP3C, bank 2) name.
"""
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.gear_events import GearEventCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc

BANKS=(5,173,194,198)
# Mounted enemies whose action 26 selects the bank: Schpariel, Sword Seraph, Clawknight (enemy set, model).
OWNERS={173:(15,1),194:(74,0),198:(14,0)}


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc,tempfile.TemporaryDirectory(prefix='xeno-gear-audio-') as temporary:
        sounds={}
        for bank in BANKS:
            extra=RigAssetImporter.parts(RigAssetImporter.parts(disc.file(disc.dirs[42]+bank-2))[0]);found=set()
            for pose in RigAssetImporter.parts(extra[0]):
                if len(pose)<24:continue
                for record in GearEventCompiler.pose_events(pose):
                    if record['type']==5 and record['bank_selector']==2:found.update(sound for sound in (record['sound'],record['secondary_sound']) if sound)
            # The owning enemy's own actions run with the bank bound, so their inline timed streams (OP63,
            # 800ad6dc) and sound fades (OP3C, 800aca04, bank byte 2) name it too.
            programs=list(extra[1:])
            if bank in OWNERS:
                enemy_set,index=OWNERS[bank];enemies=disc.file(disc.dirs[13]+enemy_set*2+1);control=struct.unpack_from('<I',enemies,8+index*12)[0]
                programs+=RigAssetImporter.parts(RigAssetImporter.parts(enemies[control:])[-2])[1:]
            for code in programs:
                for pc in range(0,len(code)-3,2):
                    if code[pc]==0x3c and code[pc+1]==2:found.add(code[pc+2])
                    if code[pc]!=0x63:continue
                    try:records,end=GearEventCompiler.timed_events(code,pc+4,code[pc+1])
                    except ValueError:continue
                    if end!=pc+struct.unpack_from('<h',code,pc+2)[0]:continue
                    for record in records:
                        if record['type']==5 and record['bank_selector']==2:found.update(sound for sound in (record['sound'],record['secondary_sound']) if sound)
            sounds[bank]=sorted(found)
        requests=[('gear_sound',bank*256+sound,f'sound/gear.aux.{bank}.{sound}') for bank in BANKS for sound in sounds[bank]]
        assert all(sounds[bank] for bank in BANKS),sounds
        output=Path(temporary);assets=AudioAssetImporter.install(disc,output,requests)
        assert len(assets)==len(requests)
        peaks={}
        for key,record in assets.items():
            assert record['frames']>0 and record['sample_rate']==44100,key
            # Battle banks 1 and 2 (directory 2C files 6 and 5) are loaded beside the resident bank.
            assert len(record['source'].get('additional_bank_sha256',[]))>=2,key
            decoded=subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-i',str(output/record['file']),'-f','s16le','-'],capture_output=True,check=True).stdout
            samples=np.frombuffer(decoded,dtype='<i2').astype(np.int32)
            peaks[key]=(int(np.abs(samples).max()) if samples.size else 0,record['frames'],record['source']['sample_banks'])
        for key,(peak,frames,banks) in sorted(peaks.items()):print(f'  {key}: frames={frames} peak={peak} sample_banks={banks}')
        # Pose records can name a second sound (byte 6). In these banks, as in the verified Weltall and
        # Brigandier banks (2 and 6: sounds 18 and 20), some of those numbers have no sequence: the original
        # driver starts nothing and the render is a tenth of a second of silence with no sample bank.
        silent=sorted(key for key,(peak,frames,banks) in peaks.items() if peak<=16)
        assert all(not peaks[key][2] and peaks[key][1]==4410 for key in silent),silent
        assert all(peaks[key][2] for key in peaks if key not in silent)
        assert silent==[f'sound/gear.aux.5.{sound}' for sound in (18,20,22,24)],silent
    print('XENO_GEAR_SOUND_BANKS_PASS '+' '.join(f'bank{bank}={len(sounds[bank])}' for bank in BANKS)+f' sounds={len(requests)} audible={len(requests)-len(silent)} absent_second_sounds={len(silent)} original_driver=1 decoded_audio=1')


if __name__=='__main__':main()
