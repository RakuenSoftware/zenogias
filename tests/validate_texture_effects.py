"""Check field screen sprites (fe d4), texture uploads (fe 77) and palette fades (fe dd).

Installs fields 305, 273 and 655 privately from the owned disc, checks the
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

FIELDS=(305,273,655)


def flow(name,commands,effects=()):
    return dict(id=name,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=list(effects),commands=[dict(type=kind,args=args,**(dict(args_from=bound) if bound else {}),**{'await':False}) for kind,args,bound in commands],end='complete')])))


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
        fixture=output/'fixture.json';fixture.write_text(json.dumps(dict(sprites=305,cases=cases)))
    print(f'XENO_TEXTURE_EFFECT_ASSETS_PASS fields={len(FIELDS)} sprites=33 cases={len(cases)}')
    if args.no_run:return
    godot=root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'
    command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',str(godot),'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/validate_texture_effects.tscn','--','--assets='+str(output/'manifest.json'),'--fixture='+str(fixture),'--capture='+str(output)]
    result=subprocess.run(command,capture_output=True,text=True,timeout=600)
    sys.stdout.write(result.stdout)
    if result.returncode or 'XENO_TEXTURE_EFFECTS_PASS' not in result.stdout:
        sys.stderr.write(result.stderr[-4000:]);raise SystemExit('The rendered texture effect check failed.')


if __name__=='__main__':main()
