"""Build the short Tsim Sha Tsui course from the workshop survey and an east link."""
from pathlib import Path
import numpy as np
from scipy.ndimage import gaussian_filter1d
from shapely.geometry import LinearRing

root = Path(__file__).resolve().parents[1] / 'engine/ApexOverflow/assets/models/hongkong'
route = np.loadtxt(root / 'routes/01.path', delimiter=',')
assert np.linalg.norm(route[2010] - [1582,1204]) < 3 and np.linalg.norm(route[3530] - [1235,751]) < 3
link = [[1310,784],[1410,826],[1450,846],[1535,859],[1557,884],
        [1597,984],[1612,1050],[1615,1140],[1603,1178]]
# Start on Salisbury Road with a straight run to the first braking zone.
points = np.vstack([route[2360:3531], link, route[2010:2360]])

def sample(points):
    loop = np.vstack([points, points[0]])
    s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(loop, axis=0), axis=1))]
    u = np.linspace(0, s[-1], round(s[-1]/2), endpoint=False)
    return np.column_stack([np.interp(u, s, col) for col in loop.T])

points = sample(gaussian_filter1d(sample(points), 7, axis=0, mode='wrap'))
track = LinearRing(points)
assert track.is_simple and 3400 < track.length < 3900
v = np.roll(points, -1, axis=0) - points
assert 4 / np.linalg.norm(v - np.roll(v, 1, axis=0), axis=1).max() > 30
assert abs(track.length - 3721.887) < 0.1
np.savetxt(root / 'routes/tsim-sha-tsui.path', points, fmt='%.3f', delimiter=',')
print(f'Tsim Sha Tsui: {track.length:.3f} m, {len(points)} samples')
