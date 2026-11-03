#!/usr/bin/env python3
"""Install a community audiovisual ZIP pack without modifying original disc content."""
import argparse
from pathlib import Path
from asset_pipeline.content_pack import install_pack
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('pack', type=Path)
parser.add_argument('--output', required=True, type=Path, help='The game user directory packs/ folder')
args = parser.parse_args()
try:
    print('Installed pack:', install_pack(args.pack, args.output))
except (ValueError, KeyError, OSError) as error:
    parser.exit(1, str(error) + '\n')
