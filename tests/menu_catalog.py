# SPDX-License-Identifier: AGPL-3.0-only
"""The menu catalogues as the runtime decodes them from the disc (tests/domain --dump-menu-catalog), for the menu oracles that
pick their random inputs from them (the expected values always come from the retail code they run)."""
import json, subprocess, tempfile
from pathlib import Path


def menu_catalog(image):
    root = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix='xeno-menu-catalog-') as temporary:
        path = Path(temporary) / 'catalog.json'
        result = subprocess.run(['dotnet', 'run', '--project', 'tests/domain/XenoDomainContracts.csproj', '--', '--disc-image=' + str(image), '--dump-menu-catalog=' + str(path)],
                                cwd=root, capture_output=True, text=True, timeout=600)
        assert result.returncode == 0 and path.exists(), result.stdout[-2000:] + result.stderr[-2000:]
        return json.loads(path.read_text())
