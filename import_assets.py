#!/usr/bin/env python3
"""Import boot assets from the user's US discs, never from online asset dumps."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile
import uuid

from asset_pipeline.xenogears_disc import XenogearsDisc
from asset_pipeline.title_menu import extract_title_menu
from asset_pipeline.field_events import compile_disc_title
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.battling_export import BattlingAssetExporter


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path, help='Raw 2352-byte US Disc1 BIN')
    parser.add_argument('--disc2', type=Path, required=True, help='Raw US Disc2 BIN containing Stars of Tears')
    parser.add_argument('--output', type=Path,
                        default=Path(__file__).resolve().parent / 'assets/local/xenogears')
    args = parser.parse_args()
    if not shutil.which('ffmpeg') or not shutil.which('ffprobe'):
        parser.error('Install FFmpeg (including ffprobe) before importing.')
    args.output.mkdir(parents=True, exist_ok=True)
    (args.output / ".gdignore").touch()  # Runtime decodes private content; the editor must not import it.
    manifest = dict(schema=4, display_aspect=[4, 3], assets={}, source_discs={})
    with XenogearsDisc(args.disc) as disc, XenogearsDisc(args.disc2) as disc2, tempfile.TemporaryDirectory(
            prefix='xeno-import-', dir=args.output.parent) as temp:
        if disc.identifier != 'DS01_XENOGEARS':
            parser.error('The boot/title milestone requires Disc1, not Disc2.')
        if disc2.identifier != 'DS02_XENOGEARS':
            parser.error('--disc2 must be the second disc.')
        for original in [disc, disc2]:
            with original.path.open('rb') as source:
                manifest['source_discs'][original.identifier] = hashlib.file_digest(source, 'sha256').hexdigest()
        stage = Path(temp)
        for name, original, number in [('boot_movie', disc, 18), ('opening_movie', disc, 15),
                                        ('stars_movie', disc2, 8)]:
            print(f'Converting {name}: original MDEC video and XA audio', flush=True)
            manifest['assets'][name] = original.install_movie(stage / (name+'.ogv'),number)
        image, provenance = disc.title_image()
        destination = stage / 'title.png'
        image.save(destination)
        manifest['assets']['title'] = dict(file=destination.name, source=provenance,
                                          sha256=hashlib.sha256(destination.read_bytes()).hexdigest())
        menu_assets, menu_source = extract_title_menu(disc)
        for name, (image, details) in menu_assets.items():
            destination = stage / ('menu_' + name + '.png')
            image.save(destination)
            manifest['assets']['menu_' + name] = dict(
                file=destination.name, source=dict(**menu_source, **details),
                sha256=hashlib.sha256(destination.read_bytes()).hexdigest())
        program = compile_disc_title(disc)
        destination = stage / 'title_events.json'
        destination.write_text(json.dumps(program, indent=2) + '\n')
        manifest['assets']['title_events'] = dict(
            file=destination.name, source=program['source'],
            sha256=hashlib.sha256(destination.read_bytes()).hexdigest())
        print('Converting intro and Lahan fields, walkmeshes and Fei locomotion', flush=True)
        manifest['assets'].update(FieldAssetImporter.install_intro(disc, stage))
        print('Converting Battling Gears, arena and interface', flush=True)
        manifest['assets'].update(BattlingAssetExporter(disc).export(stage))
        for original in [disc, disc2]:
            key = 'disc1_archive' if original is disc else 'disc2_archive'
            destination = stage / (key + '.xga')
            print(f'Installing all resources from {original.identifier}', flush=True)
            provenance = original.install_archive(destination)
            with destination.open('rb') as content:
                digest = hashlib.file_digest(content, 'sha256').hexdigest()
            manifest['assets'][key] = dict(file=destination.name, sha256=digest, source=provenance)
        # A complete generation is published before the root manifest changes.
        # Interrupted/rejected installs leave the previous installation usable.
        generation = uuid.uuid4().hex
        content_dir = args.output / 'content'
        content_dir.mkdir(exist_ok=True)
        manifest['content_dir'] = 'content/' + generation
        (stage / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
        stage.replace(content_dir / generation)
        pending = args.output / ('manifest-' + generation + '.tmp')
        pending.write_text(json.dumps(manifest, indent=2) + '\n')
        pending.replace(args.output / 'manifest.json')
    print(f'Installed original resources, compiled title events and presentation assets: {args.output}')


if __name__ == '__main__':
    main()
