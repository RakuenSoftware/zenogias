"""Optional owned-disc integration check; creates no repository game content."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


if __name__=='__main__':
    if len(sys.argv)!=2:raise SystemExit('Usage: .venv/bin/python tests/validate_disc_audio.py /path/to/owned/disc1.bin')
    started = time.monotonic()
    with XenogearsDisc(sys.argv[1]) as disc,tempfile.TemporaryDirectory(prefix='xeno-audio-check-') as folder:
        folder = Path(folder)
        assets = AudioAssetImporter.install(disc,folder,[('sound',8),('sound',54),('music',0),('music',41)])
        for key,record in assets.items():
            probe = json.loads(subprocess.check_output(['ffprobe','-v','error','-show_streams','-show_format','-of','json',str(folder/record['file'])]))
            stream = probe['streams'][0]
            assert stream['codec_name']=='vorbis' and stream['channels']==2 and int(stream['sample_rate'])==44100,key
            assert abs(float(probe['format']['duration'])-record['frames']/44100)<0.002,key
            if key=='sound/8':assert record['loop_start'] is None
            else:assert 0<record['loop_start']<record['frames'],key
        with AudioAssetImporter(disc) as converter:converter.render('sound',8,folder/'first.wav')
        with AudioAssetImporter(disc) as converter:converter.render('sound',8,folder/'second.wav')
        assert (folder/'first.wav').read_bytes()==(folder/'second.wav').read_bytes(),'Independent DSP/driver instances must render deterministically'
    print(f'XENO_DISC_AUDIO_PASS: finite effect, looping ambience, two scores, Ogg timing and isolated deterministic conversion ({time.monotonic()-started:.2f}s)')
