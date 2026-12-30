"""Plot the race alignment, checked portals, and checkpoints against Road Network v2."""
import argparse
import json
from pathlib import Path

import matplotlib.pyplot as plt
import numpy as np
from matplotlib.collections import LineCollection
from matplotlib.font_manager import FontProperties


BACKGROUND = '#091826'
WHITE = '#edf5ef'
MUTED = '#9caebb'
GOLD = '#f8b955'
BLUE = '#82c5e4'
MINT = '#55dfc0'
CORAL = '#ef977b'
PURPLE = '#b3a3f5'


def plot(folder):
    metadata = json.loads((folder / 'harbour.json').read_text(encoding='utf8'))
    network = json.loads((folder / 'network.json').read_text(encoding='utf8'))
    roads = [np.asarray(points) - [830000, 810000] for name, level, points in network]
    coords = np.loadtxt(folder / 'harbour.path', delimiter=',') * [1, -1] + [5000, 9000]
    coords = np.vstack([coords, coords[0]])
    distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(coords, axis=0), axis=1))]
    length_km = distance[-1] / 1000
    font = FontProperties(fname='C:/Windows/Fonts/msyh.ttc')
    strong = FontProperties(fname='C:/Windows/Fonts/msyhbd.ttc')
    figure = plt.figure(figsize=(14, 10), facecolor=BACKGROUND)
    sections = {'GASCOIGNE ROAD': CORAL, 'LAI CHI KOK ROAD': PURPLE}
    exits = {'CROSS HARBOUR TUNNEL': MINT, 'WESTERN HARBOUR CROSSING': GOLD}
    colours = [(0, GOLD)]
    for road in metadata['roads']:
        if road['level'] < 0:
            colour = exits.get(road['name'], colours[-1][1])
            colours.extend([(road['start_m'], BLUE), (road['end_m'], colour)])
        elif road['name'] in sections:
            colours.append((road['start_m'], sections[road['name']]))
    colours.append((distance[-1], WHITE))

    def label(left, top, text, size, color=WHITE, bold=False):
        figure.text(left, top, text, fontsize=size, color=color, fontproperties=strong if bold else font, va='top')

    def panel(rect, bounds, scale):
        axis = figure.add_axes(rect, facecolor='#0e2233')
        axis.add_collection(LineCollection(roads, colors='#2a4456', linewidths=scale * .46))
        left, right, bottom, top = bounds
        aspect = rect[2] * 14 / (rect[3] * 10)
        width = max(right - left, (top - bottom) * aspect)
        height = width / aspect
        axis.set_xlim((left + right - width) / 2, (left + right + width) / 2)
        axis.set_ylim((bottom + top - height) / 2, (bottom + top + height) / 2)
        axis.set_xticks([])
        axis.set_yticks([])
        for spine in axis.spines.values():
            spine.set_color('#274456')
        axis.plot(*coords.T, color=BACKGROUND, lw=5.8)
        for (start, colour), (end, _) in zip(colours, colours[1:]):
            first, last = np.searchsorted(distance, (start, end))
            axis.plot(*coords[first:last + 1].T, color=colour, lw=2.7, ls='--' if colour == BLUE else '-')
        for station in (800, 3030, 5170, 7380, 9360, 12400, 14000, 16950, 19000, 22200, 25550):
            position = np.searchsorted(distance, station)
            delta = coords[position + 6] - coords[position - 6]
            angle = np.degrees(np.arctan2(delta[1], delta[0]))
            axis.scatter(*coords[position], marker=(3, 0, angle - 90), s=90, color=WHITE, edgecolors=BACKGROUND, zorder=9)
        for index, checkpoint in enumerate(metadata['checkpoints'], 1):
            point = coords[np.searchsorted(distance, checkpoint['station_m'])]
            axis.scatter(*point, s=162, color=WHITE, edgecolors=BACKGROUND, zorder=10)
            axis.text(*point, str(index), fontsize=8, fontweight='bold', color=BACKGROUND, va='center', ha='center', zorder=11, clip_on=True)
        axis.scatter(*coords[0], s=96, color=BACKGROUND, edgecolors=WHITE, linewidths=2.5, zorder=11)
        return axis

    label(.045, .964, '香港   /   维港双隧环线', 25, bold=True)
    label(.047, .907, 'HONG KONG     •     VICTORIA HARBOUR      /      赛道设计稿', 11, MUTED)
    label(.69, .96, f'{length_km:.2f} km     /     1 圈', 21, GOLD, True)
    label(.69, .91, '编号为检查点    ·    虚线为隧道及下穿路段', 11, MUTED)
    main = panel([.045, .123, .504, .735], (1950, 7360, 5350, 12800), 1)
    labels = [(5620, 12630, '九龙塘'), (3370, 12210, '长沙湾'), (3770, 10110, '西九龙'), (6730, 9300, '何文田'),
              (5860, 6940, '尖沙咀'), (4360, 5550, '中环'), (6300, 5500, '湾仔'), (5040, 6790, '维 多 利 亚 港')]
    for east, north, text in labels:
        main.text(east, north, text, color=WHITE, fontproperties=strong, fontsize=10, ha='center',
                  bbox=dict(facecolor='#0e2233', alpha=.87, edgecolor='none', pad=2))
    label(.585, .856, '中环码头 → 龙和道 → 湾仔', 15, GOLD, True)
    panel([.585, .625, .37, .175], (3630, 6740, 5690, 6680), 1.7)
    label(.585, .604, f'25.1–{length_km:.1f} km 绕码头回到起点，向东至 2.19 km 入红隧', 11)
    label(.585, .548, '红磡 → 梳士巴利道 → 广东道', 15, MINT, True)
    panel([.585, .318, .37, .175], (5260, 6830, 7040, 7800), 1.7)
    label(.585, .298, '4.03 km 出红隧，沿尖沙咀海旁向西，6.01 km 转入广东道', 11)
    label(.585, .235, '九龙城区与西九龙回程', 15, CORAL, True)
    label(.585, .19, '8.3–15.5 km     卫理道、窝打老道与歌和老街', 11)
    label(.585, .154, '15.5–21.4 km   长沙湾折向西九龙，经西隧返港岛', 11, PURPLE)
    label(.045, .085, '香港特别行政区政府运输署  ·  DATA.GOV.HK  /  Road Network v2     |     封闭赛事平面设计，过海隧道与下穿路段按道路层级标示。', 10, MUTED)
    figure.savefig(folder / 'harbour.png', dpi=145)
    plt.close(figure)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    plot(parser.parse_args().folder)
