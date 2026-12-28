"""Victoria Harbour race alignment in HK80 metres. The offshore links are designed for the game."""
from pathlib import Path
import numpy as np
from scipy.ndimage import gaussian_filter1d
from shapely.geometry import LinearRing
root = Path(__file__).resolve().parents[1] / 'engine/ApexOverflow/assets/models/hongkong'
route = np.loadtxt(root / 'routes/01.path', delimiter=',')
west = [[365,1060],[302,1040],[160,1032],[-200,1070],[-490,1110],[-620,1180],[-710,1280],[-925,1290],[-1040,1180],[-1050,865],[-960,760],[-800,760],[-740,710],[-486,330],[-485,90],[-419,5],[-268,-55],[-110,-42],[-65,60],[-65,368],[-80,735],[-43,812],[116,787],[330,771]]
east = [[1310,784],[1410,826],[1450,846],[1535,859],[1557,884],[1597,984],[1612,1050],[1615,1120],[1700,1181],[1850,1155],[1990,1090],[2190,905],[2250,894],[2330,954],[2390,1120],[2370,1260],[2150,1400],[1940,1405],[1730,1320],[1620,1310],[1540,1320]]
points = np.vstack([route[2360:2940],west,route[3100:3531],east,route[2090:2360]])

def sample(points):
    loop = np.vstack([points, points[0]])
    s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(loop, axis=0), axis=1))]
    u = np.linspace(0, s[-1], round(s[-1]/2), endpoint=False)
    return np.column_stack([np.interp(u, s, col) for col in loop.T])

# Adjust only the designed Hung Hom bend. Keep surveyed sections in HK80 coordinates.
from scipy.optimize import brentq

def alignment(extension):
    control = points.copy()
    bend = control[:,0] > 2180
    control[bend,0] += extension
    return sample(gaussian_filter1d(sample(control), 12, axis=0, mode='wrap'))

extension = brentq(lambda x: LinearRing(alignment(x)).length - 10000, 0, 160)
points = alignment(extension)
track = LinearRing(points)
v = np.roll(points, -1, axis=0) - points
assert track.is_simple and abs(track.length - 10000) < 0.05
assert 4 / np.linalg.norm(v - np.roll(v, 1, axis=0), axis=1).max() > 29
# Start on the southwest-facing straight off Hung Hom, 1,500 m before Salisbury Road.
points = np.roll(points, -4250, axis=0)
np.savetxt(root / 'routes/victoria-harbour.path', points, fmt='%.3f', delimiter=',')
print(f'Victoria Harbour: {track.length:.3f} m, {len(points)} samples')
