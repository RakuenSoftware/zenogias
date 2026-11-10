"""Check pictures composed from VRAM words at run time against a VRAM simulation.

Installs fields 321 (e1 copies that read each other's rectangles), 155 (frame copies
and the mode-5 field change's old frame) and 243 (texture movie, fe 67) privately
from the owned disc, simulates the retail VRAM words for a sequence of writes, and
runs the same writes through the bound commands on the shared renderer, comparing
every composed picture (read back from its texture) with the simulation.
"""
from pathlib import Path
import argparse
import gzip
import json
import subprocess
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import numpy as np
from PIL import Image
from asset_pipeline import field_events
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc

FIELDS=(321,155,243)


def command(kind,args,awaited=False):
    return {'type':kind,'args':args,'await':awaited}


def flow(name,steps):
    """A straight flow: each step is (commands, effects); an awaited command waits for its receipt."""
    nodes={};count=len(steps)
    for index,(commands,effects) in enumerate(steps):
        last=index==count-1;awaited=any(item['await'] for item in commands)
        edge=dict(automatic=True,when={},effects=effects,commands=commands)
        if awaited:
            edge['to']=f'n{index}.waiting'
            nodes[f'n{index}.waiting']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',name]),effects=[],**({'end':'complete'} if last else {'to':f'n{index+1}'}))])
        elif last:edge['end']='complete'
        else:edge['to']=f'n{index+1}'
        nodes[f'n{index}']=dict(transitions=[edge])
    return dict(id=name,entry='n0',nodes=nodes)


class Vram:
    """The retail words of one field: MoveImage, LoadImage and the picture decode."""
    def __init__(self,folder,document):
        raw=gzip.decompress((folder/(f"field-{document['field']}-vram.gz")).read_bytes())
        self.words=np.frombuffer(raw,dtype='<u2',count=1024*512).reshape(512,1024).copy();offset=1024*512*2;self.pictures={}
        for entry in document['vram']['pictures']:
            width,height=entry['size'];source=np.frombuffer(raw,dtype='<i4',count=width*height,offset=offset).reshape(height,width);offset+=width*height*4
            self.pictures[entry['texture']]=(source,entry['depth'],tuple(entry['palette']))
        assert offset==len(raw)
    def move(self,sx,sy,width,height,dx,dy):
        self.words[dy:dy+height,dx:dx+width]=self.words[sy:sy+height,sx:sx+width].copy()
    def load(self,x,y,words):
        self.words[y:y+words.shape[0],x:x+words.shape[1]]=words
    def picture(self,texture):
        source,depth,palette=self.pictures[texture];return FieldAssetImporter.compose_picture(self.words,source,depth,palette)


def frame_words(image):
    pixels=np.asarray(image.convert('RGB')).astype(np.uint16)
    return ((pixels[...,0]>>3)|((pixels[...,1]>>3)<<5)|((pixels[...,2]>>3)<<10)).astype(np.uint16)


def synthetic_frame(seed):
    """A 320x224 frame with every channel value, black runs (transparent words) and noise."""
    rng=np.random.default_rng(seed);pixels=rng.integers(0,256,(224,320,3),dtype=np.uint8)
    pixels[:,:,0]=np.arange(320)[None,:]*255//319;pixels[100:110,:,:]=0
    return Image.fromarray(pixels,'RGB')


def copy_cases(output,document,expect):
    """321: e1 copies with variable destinations (actor 18) write the rectangles fixed copies (actor 23) read:
    2a5e copies (600,164) to (548,0), 42b2 copies (548,0) to (679,0); in the other order 42b2 reads the older words."""
    copies=document['vram']['copies'];cases=[]
    assert copies['2a5e.548.0']==[600,164,13,85,548,0] and copies['42b2']==[548,0,13,85,679,0]
    pictures=sorted(entry['texture'] for entry in document['vram']['pictures'])
    for name,order in (('chained',('2a5e.548.0','42b2')),('unchained',('42b2','2a5e.548.0')),('long',('2a5e.548.0','42b2','28d8.612.164','427e','2a5e.0.0','42cc'))):
        vram=Vram(output,document);steps=[]
        for patch in order:vram.move(*copies[patch]);steps.append(dict(copy=patch))
        clean=Vram(output,document);changed=[texture for texture in pictures if not np.array_equal(vram.picture(texture),clean.picture(texture))]
        assert changed,name
        cases.append(dict(name='321-'+name,field=321,steps=steps,checks=[expect(f'321-{name}-{index}',vram,texture) for index,texture in enumerate(changed)]))
    assert Image.open(output/'expected-321-chained-0.png').tobytes()!=Image.open(output/'expected-321-unchained-0.png').tobytes()
    return cases


def frame_cases(output,document,expect):
    """155: the mode-5 old frame lands at (320,255), the scripts' copies of the draw buffer (0,0,320,256) at (320,256)."""
    assert document['vram']['old_frame'] and document['vram']['captures']==['013b','049f']
    pictures=[entry['texture'] for entry in document['vram']['pictures']];cases=[]
    old=synthetic_frame(1);old.save(output/'frame-155-old.png');shown=synthetic_frame(2);shown.save(output/'frame-155-shown.png')
    vram=Vram(output,document);saved=vram.words[256:480,704:1024].copy()
    vram.load(704,256,frame_words(old));vram.move(704,256,320,255,320,255);vram.words[256:480,704:1024]=saved
    cases.append(dict(name='155-old-frame',field=155,steps=[dict(old_frame=str(output/'frame-155-old.png'))],checks=[expect(f'155-old-{index}',vram,texture) for index,texture in enumerate(pictures)]))
    vram.load(0,0,frame_words(shown));vram.move(0,0,320,256,320,256)
    cases.append(dict(name='155-old-then-capture',field=155,steps=[dict(old_frame=str(output/'frame-155-old.png')),dict(display=str(output/'frame-155-shown.png')),dict(copy='013b')],checks=[expect(f'155-capture-{index}',vram,texture) for index,texture in enumerate(pictures)]))
    assert any((vram.picture(texture)[...,3]==0).any() for texture in pictures),'black frame words must stay transparent'
    return cases


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('disc',nargs='?',default=str(Path(__file__).resolve().parents[1]/'disc1.bin'))
    parser.add_argument('--output',required=True)
    parser.add_argument('--no-run',action='store_true')
    parser.add_argument('--reuse',action='store_true',help='use an existing install in --output')
    parser.add_argument('--fields',default=','.join(map(str,FIELDS)),help='a subset of the checked fields')
    args=parser.parse_args()
    root=Path(__file__).resolve().parents[1];output=Path(args.output).resolve();output.mkdir(parents=True,exist_ok=True)
    fields=tuple(int(value) for value in args.fields.split(','));assert set(fields)<=set(FIELDS) and 243 in fields
    field_events.VERIFIED_FIELDS=frozenset(field_events.VERIFIED_FIELDS|set(FIELDS))
    compile_field=field_events.compile_disc_field
    field_events.compile_disc_field=lambda disc,field,**options:compile_field(disc,field,**dict(options,reachable_only=False,tolerate_unsupported=True))
    if not (args.reuse and (output/'manifest.json').exists()):
        with XenogearsDisc(args.disc) as disc:
            assets=FieldAssetImporter.install_fields(disc,output,fields)
        (output/'manifest.json').write_text(json.dumps(assets))
    documents={field:json.loads((output/f'field-{field}.json').read_text()) for field in fields}
    for field,document in documents.items():document['field']=field
    cases=[];checked=0
    def expect(name,vram,texture):
        nonlocal checked
        path=output/f'expected-{name}.png';Image.fromarray(vram.picture(texture),'RGBA').save(path);checked+=1
        return dict(texture=texture,expected=str(path))

    # 321: e1 copies with variable destinations (actor 18) write the rectangles
    # fixed copies (actor 23) read: 2a5e copies (600,164) to (548,0), 42b2
    # copies (548,0) to (679,0); in the other order 42b2 reads the older words.
    if 321 in fields:
        cases.extend(copy_cases(output,documents[321],expect))
    if 155 in fields:
        cases.extend(frame_cases(output,documents[155],expect))
    # 243: fe 67 file 17 frames 1..135 into (320,256); fe 61 then waits for
    # the stream (800adb7c), fe cc for state 0. Frame k is complete once its
    # last sector is read, five sectors a field frame.
    document=documents[243];movie=document['vram']['movies']['17.0.1-135']
    frames=np.frombuffer(gzip.decompress((output/'field-243-vram-movie-17-0-1-135.gz').read_bytes()),dtype='<u2').reshape(-1,224,320)
    assert frames.shape[0]==135==len(movie['ticks']) and movie['rectangle']==[320,256,320,224]
    pictures=[entry['texture'] for entry in document['vram']['pictures']];checks=[]
    for tick in (1,2,3,60,270,275):
        shown=[index for index,ready in enumerate(movie['ticks']) if ready<=tick]
        vram=Vram(output,document)
        if shown:vram.load(320,256,frames[shown[-1]])
        checks.append(dict(tick=tick,frame=shown[-1] if shown else -1,pictures=[expect(f'243-{tick}-{index}',vram,texture) for index,texture in enumerate(pictures)]))
    play=flow('movie',[([command('textures.movie',dict(movie='17.0.1-135',file_number=17,sector_offset=0,first_frame=1,frames=135,rectangle=[320,256,320,224])),command('textures.movie_wait',dict(until='started'),True)],[]),
                       ([command('textures.movie_wait',dict(until='stopped'),True)],[dict(op='set',path=['vars','1040'],value=1)]),
                       ([],[dict(op='set',path=['vars','1042'],value=1)])])
    # Ticks are counted from the one whose scripts request the movie (tick 0): fe 61 resumes on tick 2,
    # the last frame is written at the end of tick ticks[-1], and fe cc resumes two ticks later.
    timing=dict(started=2,stopped=movie['ticks'][-1]+2)
    request=flow('request',[([command('textures.movie',dict(movie='17.0.1-135',file_number=17,sector_offset=0,first_frame=1,frames=135,rectangle=[320,256,320,224]))],[])])
    stop=flow('stop',[([command('textures.movie_stop',{}),command('textures.movie_wait',dict(until='stopped'),True)],[]),([],[dict(op='set',path=['vars','1044'],value=1)])])
    movie_case=dict(field=243,program=dict(source=dict(variable_signed={'1040':False,'1042':False,'1044':False}),world=dict(vars={'1040':0,'1042':0,'1044':0}),catalog=[play]),checks=checks,timing=timing,stop=dict(source=dict(variable_signed={'1040':False,'1042':False,'1044':False}),world=dict(vars={'1040':0,'1042':0,'1044':0}),catalog=[request,stop]),ticks=movie['ticks'])
    fixture=output/'fixture.json';fixture.write_text(json.dumps(dict(cases=cases,movie=movie_case)))
    print(f'XENO_VRAM_PICTURE_ASSETS_PASS fields={len(FIELDS)} cases={len(cases)+1} expected_pictures={checked} movie_frames={frames.shape[0]}')
    if args.no_run:return
    godot=root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'
    run=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',str(godot),'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/validate_vram_pictures.tscn','--','--assets='+str(output/'manifest.json'),'--fixture='+str(fixture),'--capture='+str(output)]
    result=subprocess.run(run,capture_output=True,text=True,timeout=900)
    sys.stdout.write(result.stdout)
    if result.returncode or 'XENO_VRAM_PICTURES_PASS' not in result.stdout:
        sys.stderr.write(result.stderr[-4000:]);raise SystemExit('The rendered VRAM picture check failed.')


if __name__=='__main__':main()
