"""Check field screen sprites (fe d4), texture uploads (fe 77), palette fades (fe dd)
and the full-screen picture (fe 9d / fe 9c).

Installs fields 305, 273, 655, 394 and 542 privately from the owned disc, checks the
installed documents against the retail layout, writes the images a real VRAM
would decode after each upload and palette scale, and runs the bound commands
through the shared renderer on an isolated display.
"""
from pathlib import Path
import argparse
import json
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import numpy as np
from asset_pipeline import field_events
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc

FIELDS=(305,273,655,394,542)


def flow(name,commands,effects=()):
    return dict(id=name,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=list(effects),commands=[dict(type=kind,args=args,**(dict(args_from=bound) if bound else {}),**{'await':False}) for kind,args,bound in commands],end='complete')])))


def picture_frames(fade_in, hold, fade_out):
    """Brightness of every frame US800a5924 draws for fe 9d N, a hold and fe 9c M.

    The five columns exist once per primitive buffer; a frame draws the
    current buffer and 800a5600 writes the next one. -1 marks the four frames
    800a5884 draws without updating the field.
    """
    buffers=[0x80,0x80];current=0;frames=[]
    buffers[current^1]=0;level=0
    for _ in range(fade_in):
        current^=1;frames.append((buffers[current],False));buffers[current^1]=level>>16;level+=0x800000//fade_in
    for _ in range(hold):
        current^=1;frames.append((buffers[current],False))
    buffers=[0x80,0x80]
    for _ in range(4):
        current^=1;frames.append((buffers[current],True))
    level=0x800000
    for _ in range(fade_out):
        current^=1;frames.append((buffers[current],False));buffers[current^1]=level>>16;level=max(0,level-0x800000//fade_out)
    return frames


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('disc',nargs='?',default=str(Path(__file__).resolve().parents[1]/'disc1.bin'))
    parser.add_argument('--output',required=True)
    parser.add_argument('--no-run',action='store_true')
    args=parser.parse_args()
    root=Path(__file__).resolve().parents[1];output=Path(args.output).resolve();output.mkdir(parents=True,exist_ok=True)
    # These fields lie beyond the installed route and still hold other
    # unconverted instructions; compile every script tolerantly for this check.
    field_events.VERIFIED_FIELDS=frozenset(field_events.VERIFIED_FIELDS|set(FIELDS))
    compile_field=field_events.compile_disc_field
    field_events.compile_disc_field=lambda disc,field,**options:compile_field(disc,field,**dict(options,reachable_only=False,tolerate_unsupported=True))
    with XenogearsDisc(args.disc) as disc:
        assets=FieldAssetImporter.install_fields(disc,output,FIELDS)
        (output/'manifest.json').write_text(json.dumps(assets))
        documents={field:json.loads((output/f'field-{field}.json').read_text()) for field in FIELDS}
        # fe d4, US800aac08: pointer then 32 markers, all starting at (160,112).
        sprites=next(drawing for drawing in documents[305]['screen_drawings'] if drawing['id']=='field.sprites')['drawings']
        assert len(sprites)==33 and sprites[0]==dict(texture='screen-sprite-pointer',offset=[160,112],size=[16,16])
        assert all(sprite==dict(texture='screen-sprite-marker',offset=[160,112],size=[8,8]) for sprite in sprites[1:])
        from PIL import Image
        reference=FieldAssetImporter(disc,305);reference.load_textures();words=reference.texture_words
        for name,(u,v,size) in (('pointer',(224,112,16)),('marker',(224,96,8))):
            with Image.open(output/assets[f'graphics/field.305.screen-sprite-{name}']['file']) as image:
                image=np.asarray(image.convert('RGBA'));assert image.shape==(size,size,4) and image[:,:,3].any()
                # 4-bit page (960,256), CLUT (256,247).
                x=np.arange(u,u+size);indices=(words[256+v:256+v+size,960+x//4]>>((x%4)*4))&15;colours=words[247,256+indices]
                assert np.array_equal(image[:,:,0],(colours&31)*255//31) and np.array_equal(image[:,:,3]!=0,colours!=0)
        cases=[]
        with tempfile.TemporaryDirectory(prefix='xeno-texture-effects-') as temporary:
            # fe 77 in field 273: files 64..66 are 8-bit 320x256 pictures for
            # (320,256) with their own palette row 480.
            importer=FieldAssetImporter(disc,273);document=importer.export(Path(temporary)/'273')
            assert sorted(document['texture_patches'])==['tim.64.320.256.255','tim.65.320.256.255','tim.66.320.256.255']
            assert document['palette_rows'].keys()=={'483','487','490'} and not document['palette_uploads']
            base=dict(importer.textures);layouts=importer.texture_layouts;clean=importer.texture_words.copy()
            def decode(importer,texture):
                _,status,clut,*region=texture.split('-');importer.textures={}
                key=importer.texture(int(status,16),int(clut,16),layout=layouts[texture]) if region[:1]==['atlas'] else importer.texture(int(status,16),int(clut,16),tuple(map(int,region)) if region else None)
                assert key==texture;return importer.textures[key].convert('RGBA')
            def expect(name,importer,texture):
                path=output/f'expected-{name}.png';decode(importer,texture).save(path);return str(path)
            patch='tim.65.320.256.255';importer.upload_tim(65,320,256,0xff);checks=[]
            for texture,replacement in document['texture_patches'][patch].items():
                assert Image.open(output/assets[f'graphics/field.273.{replacement}']['file']).convert('RGBA').tobytes()==decode(importer,texture).tobytes()!=base[texture].convert('RGBA').tobytes()
                checks.append(dict(texture=texture,bound=replacement))
            cases.append(dict(name='upload-273',field=273,view=list(document['texture_patches'][patch]),flows=[flow('upload',[('textures.patch',dict(patch=patch),None)])],checks=checks))
            # fe dd in field 273 captures rows 483..490 and scales rows 0, 4 and 7.
            importer.texture_words=clean.copy();checks=[]
            for index,factor in ((0,0),(4,13),(7,32)):
                importer.texture_words[483+index,:256]=FieldAssetImporter.scale_palette(importer.texture_words[483+index,:256],factor)
                for number,texture in enumerate(document['palette_rows'][str(483+index)]):checks.append(dict(texture=texture,expected=expect(f'273-{index}-{factor}-{number}',importer,texture)))
            cases.append(dict(name='fade-273',field=273,view=[texture for names in document['palette_rows'].values() for texture in names],flows=[flow('fade',[('textures.palette.capture',dict(row=483,rows=8),None),('textures.palette.fade',dict(row=0,factor=0),None),('textures.palette.fade',dict(row=4),dict(factor=['vars','1028'])),('textures.palette.fade',dict(row=7,factor=40),None)],[dict(op='set',path=['vars','1028'],value=13)])],checks=checks))
            # A second capture scales what the first left in VRAM.
            importer.texture_words[487,:256]=FieldAssetImporter.scale_palette(importer.texture_words[487,:256],20)
            texture=document['palette_rows']['487'][0]
            cases.append(dict(name='refade-273',field=273,view=[texture],flows=cases[-1]['flows']+[flow('again',[('textures.palette.release',{},None),('textures.palette.capture',dict(row=483,rows=8),None),('textures.palette.fade',dict(row=4,factor=20),None)])],checks=[dict(texture=texture,expected=expect('273-again',importer,texture))]))
            # Field 655 cross-fades two pictures whose uploads replace both the
            # pixels and palette rows 490/491 the fade scales.
            importer=FieldAssetImporter(disc,655);document=importer.export(Path(temporary)/'655');layouts=importer.texture_layouts
            assert document['palette_uploads']['tim.12.320.256.255']==[490] and document['palette_uploads']['tim.13.704.0.255']==[491]
            texture=document['palette_rows']['490'][0];replacement=document['texture_patches']['tim.12.320.256.255'][texture]
            assert replacement in document['palette_rows']['490']
            importer.upload_tim(12,320,256,0xff)
            importer.texture_words[490,:256]=FieldAssetImporter.scale_palette(importer.texture_words[490,:256],9)
            faded=[flow('upload',[('textures.patch',dict(patch='tim.12.320.256.255'),None)]),flow('fade',[('textures.palette.capture',dict(row=490,rows=2),None),('textures.palette.fade',dict(row=0,factor=9),None)])]
            cases.append(dict(name='upload-fade-655',field=655,view=[texture],flows=faded,checks=[dict(texture=replacement,expected=expect('655-faded',importer,texture))]))
            # The next upload shows its own palette again.
            importer.upload_tim(14,320,256,0xff);later=document['texture_patches']['tim.14.320.256.255'][texture]
            assert Image.open(output/assets[f'graphics/field.655.{later}']['file']).convert('RGBA').tobytes()==decode(importer,texture).tobytes()
            cases.append(dict(name='reupload-655',field=655,view=[texture],flows=faded+[flow('next',[('textures.patch',dict(patch='tim.14.320.256.255'),None)])],checks=[dict(texture=texture,bound=later)]))
            # e1 in field 542 copies (704,var[0x404],27,16) to (704,0) and
            # (731,var[0x406],27,20) to (731,0): two rectangles of one 8-bit
            # page, each holding its last copy.
            importer=FieldAssetImporter(disc,542);document=importer.export(Path(temporary)/'542');layouts=importer.texture_layouts
            program=field_events.compile_disc_field(disc,542)
            copies={edge['source']['pc']:command for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='textures.patch' and 'patches' in command['args']}
            first,second=copies[0x76e],copies[0x77c]
            assert first['args_from']==dict(sy=['vars','1028']) and second['args_from']==dict(sy=['vars','1030'])
            assert list(first['args']['patches'])==[str(row) for row in range(0,512-16+1,16)] and list(second['args']['patches'])==[str(row) for row in range(0,512-20+1,20)]
            texture,=({region['texture'] for regions in document['texture_regions'].values() for region in regions})
            def copied(steps):
                # The same copies on the VRAM words, in order.
                importer.texture_words=clean542.copy()
                for x,row,height in steps:importer.texture_words[0:height,x:x+27]=clean542[row:row+height,x:x+27]
                return importer
            clean542=importer.texture_words.copy()
            def copy(command,row,variable):
                return flow(f'copy-{variable}-{row}',[('textures.patch',command['args'],command['args_from'])],[dict(op='set',path=['vars',str(variable)],value=row)])
            steps=[copy(first,48,1028),copy(second,100,1030)]
            cases.append(dict(name='regions-542',field=542,view=[texture],flows=steps,checks=[dict(texture=texture,region=expect('542-48-100',copied([(704,48,16),(731,100,20)]),texture))]))
            # A later copy to the first rectangle leaves the second as it was.
            cases.append(dict(name='regions-next-542',field=542,view=[texture],flows=steps+[copy(first,112,1028)],checks=[dict(texture=texture,region=expect('542-112-100',copied([(704,112,16),(731,100,20)]),texture))]))
            assert Image.open(output/'expected-542-48-100.png').tobytes()!=Image.open(output/'expected-542-112-100.png').tobytes()
        # fe 77 to (704,256) in field 394: eight 16-bit 320x224 frames, each
        # installed whole; word zero is black because 800a5774 sets bit 15.
        pictures=documents[394]['screen_pictures']
        assert sorted(pictures)==[f'tim.{file}' for file in range(67,75)] and not documents[394]['texture_patches']
        for name,texture in pictures.items():
            tim=disc.file(disc.dirs[4]+0x7fb+int(name[4:])-2);words=np.frombuffer(tim,dtype='<u2',count=320*224,offset=20).reshape(224,320)
            with Image.open(output/assets[f'graphics/field.394.{texture}']['file']) as image:
                image=np.asarray(image.convert('RGB'));assert image.shape==(224,320,3)
                for channel,shift in enumerate((0,5,10)):assert np.array_equal(image[:,:,channel]>>3,(words>>shift)&31)
        # The script fades file 69 in over 32 frames and out over 32; a
        # shorter pair exercises the same loops with an odd step.
        picture=dict(field=394,picture='tim.69',texture=str(output/assets['graphics/field.394.'+pictures['tim.69']]['file']),runs=[
            dict(fade_in=fade_in,hold=hold,fade_out=fade_out,frames=[[level,int(still)] for level,still in picture_frames(fade_in,hold,fade_out)]) for fade_in,hold,fade_out in ((32,5,32),(7,2,3),(1,3,1))])
        assert [level for level,_ in picture['runs'][0]['frames'][:3]+picture['runs'][0]['frames'][31:37]]==[0,0,4,120,124,120,124,120,124]
        fixture=output/'fixture.json';fixture.write_text(json.dumps(dict(sprites=305,cases=cases,picture=picture)))
    print(f'XENO_TEXTURE_EFFECT_ASSETS_PASS fields={len(FIELDS)} sprites=33 cases={len(cases)} pictures={len(pictures)}')
    if args.no_run:return
    godot=root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'
    command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',str(godot),'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/validate_texture_effects.tscn','--','--assets='+str(output/'manifest.json'),'--fixture='+str(fixture),'--capture='+str(output)]
    result=subprocess.run(command,capture_output=True,text=True,timeout=600)
    sys.stdout.write(result.stdout)
    if result.returncode or 'XENO_TEXTURE_EFFECTS_PASS' not in result.stdout:
        sys.stderr.write(result.stderr[-4000:]);raise SystemExit('The rendered texture effect check failed.')


if __name__=='__main__':main()
