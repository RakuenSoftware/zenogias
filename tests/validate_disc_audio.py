"""Optional owned-disc integration check; creates no repository game content."""
import json
import array
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import wave

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


if __name__=='__main__':
    if len(sys.argv)!=2:raise SystemExit('Usage: .venv/bin/python tests/validate_disc_audio.py /path/to/owned/disc1.bin')
    started = time.monotonic()
    with XenogearsDisc(sys.argv[1]) as disc,tempfile.TemporaryDirectory(prefix='xeno-audio-check-') as folder:
        folder = Path(folder)
        assets = AudioAssetImporter.install(disc,folder,[('sound',8),('sound',54),('music',0),('music',41),('music',12)])
        for key,record in assets.items():
            probe = json.loads(subprocess.check_output(['ffprobe','-v','error','-show_streams','-show_format','-of','json',str(folder/record['file'])]))
            stream = probe['streams'][0]
            assert stream['codec_name']=='vorbis' and stream['channels']==2 and int(stream['sample_rate'])==44100,key
            assert abs(float(probe['format']['duration'])-record['frames']/44100)<0.002,key
            if key in ('sound/8','music/12'):assert record['loop_start'] is None
            else:assert 0<record['loop_start']<record['frames'],key
            if key=='music/12':assert 1<record['frames']/44100<20,'Finite reverb tail must not cause an endless conversion'
        AudioAssetImporter(disc).render([('sound',8,folder/'first.wav'),('sound',8,folder/'second.wav')])
        AudioAssetImporter(disc).render([('sound',8,folder/'third.wav')])
        assert (folder/'first.wav').read_bytes()==(folder/'second.wav').read_bytes()==(folder/'third.wav').read_bytes(),'Independent DSP/driver instances must match within a batch and across hosts'
        banked=[('music',20,{38,42}),('music',35,{38,47}),('sound',24,{0,41})]
        records=AudioAssetImporter(disc).render([(kind,identifier,folder/f'banked-{kind}-{identifier}.wav') for kind,identifier,_ in banked])
        for (kind,identifier,expected),record in zip(banked,records):
            assert set(record['source']['sample_banks'])==expected,(kind,identifier,record)
            assert record['source']['additional_bank_sha256'],'Cross-bank cues must retain the original bank provenance'
        # Weltall's opening attack uses the auxiliary sequence's own ID, not
        # the field's effect table. Validate real non-silent, distinct effects.
        for number in (1,2):
            record=AudioAssetImporter(disc).render([('gear_sound',2*256+number,folder/f'gear-{number}.wav')])[0]
            assert record['loop_start'] is None and record['frames']<44100*10
            assert len(record['source']['additional_bank_sha256'])==2
            assert 1 in record['source']['sample_banks'],'Gear attack must use its own bank1 instruments'
            with wave.open(str(folder/f'gear-{number}.wav')) as audio:
                samples=array.array('h',audio.readframes(audio.getnframes()))
            assert max(map(abs,samples))>1000,'A Gear effect resolved to silence'
        assert (folder/'gear-1.wav').read_bytes()!=(folder/'gear-2.wav').read_bytes()
        for kind,number in [('gear_base_sound',1),('battle_sound',3)]:
            record=AudioAssetImporter(disc).render([(kind,number,folder/f'{kind}.wav')])[0]
            assert record['loop_start'] is None and record['frames']<44100*10
            assert len(record['source']['additional_bank_sha256'])==2
            with wave.open(str(folder/f'{kind}.wav')) as audio:
                samples=array.array('h',audio.readframes(audio.getnframes()))
            assert max(map(abs,samples))>1000,kind+' resolved to silence'
    print(f'XENO_DISC_AUDIO_PASS: finite effect, looping ambience, two scores, all battle sound families, Ogg timing and isolated deterministic shared-engine conversion ({time.monotonic()-started:.2f}s)')
