"""Prioritize individual Open3Dhk building references by distance from the race route."""
import re

import numpy as np
from scipy.spatial import cKDTree


BUILDING = re.compile(r'^BUILDING/[^/]+/B([0-9]{5})([0-9]{5})[^/]*\.gltf$', re.IGNORECASE)
CORRIDOR_RADIUS_M = 100


def candidates(names, route):
    """Rank approximate name coordinates, then let staging check the true mesh bounds."""
    entries = []
    coordinates = []
    for name in names:
        found = BUILDING.fullmatch(name)
        if found:
            entries.append(name)
            coordinates.append((int(found[1]) - 35000, 19000 - int(found[2])))
    if not entries:
        return []
    distances, _ = cKDTree(route).query(coordinates)
    selected = np.flatnonzero(distances <= CORRIDOR_RADIUS_M)
    return [entries[index] for index in sorted(selected, key=lambda index: (distances[index], entries[index]))]
