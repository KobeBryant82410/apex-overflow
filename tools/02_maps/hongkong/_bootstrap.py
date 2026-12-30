"""Expose the sibling Hong Kong tool folders when scripts run directly."""
from pathlib import Path
import sys

_HK_ROOT = Path(__file__).resolve().parent
REPO_ROOT = _HK_ROOT.parents[2]

for _folder in ("route", "workshop", "survey"):
    _path = str(_HK_ROOT / _folder)
    if _path not in sys.path:
        sys.path.insert(0, _path)
