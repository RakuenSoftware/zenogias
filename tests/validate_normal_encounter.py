"""Install an owned mountain encounter and exercise native combat and outcomes.

No damage, stats, playback receipts or outcome acknowledgements are supplied
by this fixture. The driver uses the original Defend/Attack or Escape menu through input.
Victory then advances the native Result sequence through keyboard input.
Use --resume-assets-root to test a real mountain field/encounter round trip.
Remaining combat commands are separate boundaries.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import struct
import sys
import tempfile
import time
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc
from asset_pipeline.field_events import FieldEventCompiler, compile_disc_field, compile_disc_title


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',nargs='?',default=str(root/'disc1.bin'))
    parser.add_argument('--battle',type=int,default=3)
    parser.add_argument('--party',default='all',help='Live membership/order, or all four Fei/Citan rosters.')
    parser.add_argument('--output',type=Path)
    parser.add_argument('--install-only',action='store_true')
    parser.add_argument('--install-family',action='store_true',help='Install all original mountain formations into one shared native library.')
    parser.add_argument('--near-level-up',action='store_true',help='Start from a legitimate campaign one EXP short of the next levels.')
    parser.add_argument('--seed', type=int, default=0, help='Initial saved campaign RNG seed; never changed during combat.')
    parser.add_argument('--require-failed-escape', action='store_true', help='Assert that the fixed-seed encounter includes a failed Escape before success.')
    parser.add_argument('--defeat', action='store_true', help='Start from a one-HP saved party, defend until defeated, and verify clean title return.')
    parser.add_argument('--escape', action='store_true', help='Use the original Escape menu and verify a reward-free retained-field return.')
    parser.add_argument('--compare-presentation',action='store_true',help='Compare identical source-clock runs headlessly and on an isolated rendered display.')
    parser.add_argument('--realtime', action='store_true', help='Pace combat updates at actual physics frames instead of fast-forwarding the logical clock.')
    parser.add_argument('--profile', action='store_true', help='Report battle adapter and event CPU/allocation counters.')
    parser.add_argument('--resume-assets-root', type=Path, help='Owned installation containing Mountain Path field assets; verify the real field return.')
    parser.add_argument('--reuse',action='store_true',help='Use the already installed package in --output.')
    args=parser.parse_args()
    if args.escape and args.defeat:parser.error('Choose either Escape or defeat for one encounter.')
    with tempfile.TemporaryDirectory(prefix='xeno-normal-encounter-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=args.output or Path(temporary);rosters=((0,),(2,),(0,2),(2,0)) if args.party=='all' else (tuple(map(int,args.party.split(','))),);party=rosters[0];start=time.monotonic()
        importer=BattleAssetImporter(disc,15,args.battle)
        active=tuple(index for index,weight in enumerate(importer.encounter_weights) if weight)
        if args.reuse:
            assert args.output and (folder/'fixture.json').is_file(),'--reuse needs an installed --output folder.'
            assets=json.loads((folder/'fixture.json').read_text())['assets']
        else:assets=importer.install(folder,encounters=active if args.install_family else None)
        for record in assets.values():
            path=folder/record['file']
            assert path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest()==record['sha256'],path
        program=json.loads((folder/assets[f'battle.15.{args.battle}.cinematic']['file']).read_text())
        for reference in program.get('catalog_assets',[]):program['catalog'].append(json.loads((folder/assets[reference]['file']).read_text()))
        if program.get('template_assets'):program['configuration']['flow_templates']={reference:json.loads((folder/assets[reference]['file']).read_text()) for reference in program['template_assets']}
        if args.install_family:
            references=[];template_references=[]
            for encounter in active:
                descriptor=json.loads((folder/assets[f'battle.15.{encounter}.cinematic']['file']).read_text())
                assert descriptor['catalog']==[] and descriptor['catalog_assets'],'Formation embeds its own combat catalog.'
                assert all(reference in assets for reference in descriptor['catalog_assets'])
                references.extend(descriptor['catalog_assets'])
                assert descriptor.get('template_assets') and 'flow_templates' not in descriptor['configuration'],'Formation embeds or omits its shared playback bodies.'
                assert all(reference in assets for reference in descriptor['template_assets'])
                template_references.extend(descriptor['template_assets'])
            assert len(set(references))<len(references),'Formation conversion did not share native definitions.'
            assert not any(f'normal-15-{encounter}' in key for key in assets for encounter in active),'Formation-local asset banks survived installation.'
            assert len(set(template_references))<len(template_references),'Playback bodies were not shared across formations.'
            print(f'XENO_SHARED_BATTLE_LIBRARY_PASS formations={len(active)} referenced_flows={len(references)} unique_flows={len(set(references))} shared_sprite_banks=1',flush=True)
            print(f'XENO_SHARED_PLAYBACK_PROGRAMS_PASS referenced_templates={len(template_references)} unique_templates={len(set(template_references))} instance_state_separate=1',flush=True)
        assert program['source']['normal_encounter'] and program['source']['character_library']==[0,2]
        assert program['world']['battle']['controls']['enabled'] and program['world']['battle']['controls']['menu_enabled']
        assert [effect['op'] for effect in program['actions']['battle.enter']['effects'][:2]]==['roster','bind_roster']
        assert program['actions']['battle.enter']['effects'][1]['records_path']==['roster','active']
        assert program['world']['party']==[] and not any(record['filled'] for record in program['world']['battle_slots'].values()),'Encounter installation bakes in participants.'
        assert not any(key.startswith('test.') for key in program['actions'])
        assert not any(capability.get('commands') for capability in program['actions'].values()), 'Action commands are not event-flow commands.'
        # Live target playback may request only installed native reactions.
        # Ordinary pose changes (including idle) stay scene commands.
        for flow in program['catalog']:
            name=program['source'].get('symbols',{}).get(flow['id'],flow['id'])
            nodes=flow['nodes'] if 'nodes' in flow else program['configuration']['flow_templates'][flow['template']]['nodes']
            groups=[flow.get('enter',[])]+[edge.get('effects',[]) for node in nodes.values() for edge in node['transitions']]
            for operations in groups:
                for operation in operations:
                    if operation['path']==['battle','attack_target_actor']:
                        assert isinstance(operation['value'],str) and operation['value'] in tuple(map(str,range(11))),'Scene actor bindings must retain string identities.'
                    selector=operation.get('index_path',[])
                    if selector[:2]!=['battle','attack_reaction_keys']:continue
                    origin=name.split('.')[2]
                    assert any(key.split('.')[1:]==[selector[2],origin] for key in program['world']['battle']['reaction_requests']),('Missing native reaction binding',name,selector)
        campaign={}
        if args.near_level_up:
            actors=disc.initial_campaign_state()['character_stats']
            for character in ('0','2'):
                for track in ('physical','ether'):
                    actors[character][track+'_exp']+=actors[character][track+'_exp_remaining']-1
                    actors[character][track+'_exp_remaining']=1
            campaign=dict(actors=actors)
        if args.defeat:
            actors=campaign.setdefault('actors',disc.initial_campaign_state()['character_stats'])
            for character in ('0','2'):actors[character]['hp']=1
        campaign['random_seed']=args.seed
        resume={}
        if args.resume_assets_root:
            header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
            # The source opcode's normal awaited handoff and following local
            # variable write verify that its original invocation resumes.
            handoff=FieldEventCompiler(bytes(header)+bytes([0x71,args.battle,0x80])+bytes.fromhex('fe7f 3500044d0040 00'),field=2).compile()
            resume=dict(resume_assets_root=str(args.resume_assets_root.resolve()),resume_handoff=handoff['flow'])
        if args.defeat:
            title=folder/'defeat-title.json';title.write_text(json.dumps(compile_disc_title(disc)));resume['title_program']=str(title.resolve())
        fixture=folder/'fixture.json';fixture.write_text(json.dumps(dict(assets=assets,battle=args.battle,party=list(party),campaign=campaign,near_level_up=args.near_level_up,escape=args.escape,defeat=args.defeat,require_failed_escape=args.require_failed_escape,**resume)))
        print(f'XENO_NORMAL_BATTLE_INSTALL_PASS assets={len(assets)} flows={len(program["catalog"])} bytes={sum((folder/record["file"]).stat().st_size for record in assets.values())} seconds={time.monotonic()-start:.3f} original_assets=1 shared_library=1',flush=True)
        if args.install_only:return
        for party in rosters:
            if resume:
                parent=folder/('resume-field-'+ '-'.join(map(str,party))+'.json')
                parent.write_text(json.dumps(compile_disc_field(disc,15,initial_progress=9,party=list(party),reachable_only=True)))
                resume['resume_program']=str(parent.resolve())
            fixture=folder/('fixture-'+ '-'.join(map(str,party))+'.json');fixture.write_text(json.dumps(dict(assets=assets,battle=args.battle,party=list(party),campaign=campaign,near_level_up=args.near_level_up,escape=args.escape,defeat=args.defeat,require_failed_escape=args.require_failed_escape,**resume)))
            command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
            if args.compare_presentation or os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
            elif os.environ.get('XENO_DISPLAY_DRIVER'):command+=['--display-driver',os.environ['XENO_DISPLAY_DRIVER']]
            command+=['res://tests/validate_normal_encounter.tscn','--','--fixture='+str(fixture.resolve())]
            if args.profile or args.compare_presentation:command.append('--profile')
            if args.realtime:command.append('--realtime')
            if os.environ.get('XENO_CAPTURE'):command.append('--capture='+str(Path(os.environ['XENO_CAPTURE']).with_stem(Path(os.environ['XENO_CAPTURE']).stem+'-'+ '-'.join(map(str,party)))))
            if args.compare_presentation:
                baseline=None;render_command=[part for part in command if part!='--headless']
                if os.environ.get('XENO_DISPLAY_DRIVER'):render_command[1:1]=['--display-driver',os.environ['XENO_DISPLAY_DRIVER']]
                for mode,invocation in (('headless',command),('rendered',['gamescope','--backend','headless','--expose-wayland','-w','960','-h','720','-W','960','-H','720','--']+render_command)):
                    result=subprocess.run(invocation,timeout=600,capture_output=True,text=True)
                    assert result.returncode==0,(party,mode,result.returncode,result.stdout[-4000:],result.stderr[-4000:])
                    for line in result.stdout.splitlines():
                        if line.startswith('XENO_NORMAL_ENCOUNTER_TIMING '):print(f'XENO_PRESENTATION_PROFILE mode={mode} {line}',flush=True)
                    trace=[line for line in result.stdout.splitlines() if line.startswith(('XENO_ENCOUNTER_PARENT_ENTRY','XENO_ENCOUNTER_TIMER_ENTRY','XENO_ENCOUNTER_PHASE','XENO_NORMAL_ENCOUNTER_PASS','XENO_NORMAL_ESCAPE_PASS','XENO_NORMAL_DEFEAT_PASS','XENO_NORMAL_ENCOUNTER_RETURN_PASS'))]
                    assert any(line.startswith('XENO_ENCOUNTER_TIMER_ENTRY') for line in trace) and any(line.startswith('XENO_ENCOUNTER_PHASE') for line in trace),(mode,'Missing source-state trace.')
                    if baseline is None:baseline=trace
                    else:assert trace==baseline,dict(party=party,headless=baseline,rendered=trace)
                print(f'XENO_PRESENTATION_PACING_PASS members={party} modes=headless,rendered display_driver={os.environ.get('XENO_DISPLAY_DRIVER','auto')} source_clock=1 initialization=1 phase_sequence=1 positions=1 rng=1',flush=True)
            else:
                result=subprocess.run(command,timeout=600)
                assert result.returncode==0,(party,result.returncode)
            print(f'XENO_LIVE_ROSTER_PASS members={party} same_package=1 reinstall=0',flush=True)
        for record in assets.values():assert hashlib.sha256((folder/record['file']).read_bytes()).hexdigest()==record['sha256'],'Roster changes rewrote installed content.'



if __name__=='__main__':main()
