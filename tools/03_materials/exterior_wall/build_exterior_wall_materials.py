#!/usr/bin/env python3
r"""Author, bake and preview the shared exterior-wall PBR library in Blender 4.2.

Run with a Python interpreter that can import bpy, numpy and Pillow:

    set PYTHONPATH=D:\Horizons\.tools\bpy
    python tools/03_materials/exterior_wall/build_exterior_wall_materials.py --resolution 1024

The library was art-directed from street references of Geneva and Zurich:
- Geneva: warm honey limestone ashlar, heavily rusticated street-level stone,
  warm lime render, grey-green shutters, stone window surrounds.
- Zurich: finer painted mineral stucco in the Altstadt, warm ochre / red-brown
  clinker brick in Zurich-West, and fair-faced / board-marked concrete.

All maps are original procedural bakes created in Blender. No third-party photo
or scan textures are redistributed with the game.
"""

from __future__ import annotations

import argparse
import json
import math
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

import bpy
import bmesh
import numpy as np
from PIL import Image, ImageFilter
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "release/godot/assets/materials/exterior_wall"
ART_OUT = ROOT / "art_sources/exterior_wall"
BLEND_NAME = "exterior_wall_library.blend"
MANIFEST_NAME = "exterior_wall_manifest.json"
PREVIEW_PATH = ART_OUT / "previews/exterior_wall_library.png"
DEFAULT_RES = 1024
TWO_PI = math.tau


def linear_channel_to_srgb(value: float) -> float:
    value = max(0.0, min(1.0, float(value)))
    return value * 12.92 if value <= 0.0031308 else 1.055 * (value ** (1.0 / 2.4)) - 0.055


@dataclass(frozen=True)
class WallSpec:
    key: str
    title: str
    label: str
    tile_size: float
    description: str
    builder: Callable[["Graph", bpy.types.Material], dict]


class Graph:
    """Readable wrapper around Blender's procedural shader nodes."""

    def __init__(self, material: bpy.types.Material):
        self.material = material
        self.nodes = material.node_tree.nodes
        self.links = material.node_tree.links
        self.nodes.clear()

    def new(self, kind: str, name: str, x: float, y: float):
        node = self.nodes.new(kind)
        node.label = name
        node.name = name
        node.location = (x, y)
        return node

    def link(self, source, target):
        self.links.new(source, target)

    def math(self, operation: str, a, b=None, name: str = "Math", x: float = 0, y: float = 0,
             clamp: bool = False):
        node = self.new("ShaderNodeMath", name, x, y)
        node.operation = operation
        node.use_clamp = clamp
        self._feed(node.inputs[0], a)
        if b is not None:
            self._feed(node.inputs[1], b)
        return node.outputs[0]

    def _feed(self, socket, value):
        if isinstance(value, bpy.types.NodeSocket):
            self.link(value, socket)
        else:
            if socket.type == "RGBA":
                if isinstance(value, (int, float)):
                    value = (float(value), float(value), float(value), 1.0)
                elif len(value) == 3:
                    value = (*value, 1.0)
            socket.default_value = value

    def torus_point(self, uv, u_frequency: float, v_frequency: float, radius: float, x: float, y: float):
        u, v = uv
        angle_u = self.math("MULTIPLY", u, TWO_PI * u_frequency, name="Torus U angle", x=x, y=y)
        angle_v = self.math("MULTIPLY", v, TWO_PI * v_frequency, name="Torus V angle", x=x, y=y - 150)
        cos_u = self.math("COSINE", angle_u, name="cos U", x=x + 160, y=y)
        sin_u = self.math("SINE", angle_u, name="sin U", x=x + 160, y=y - 70)
        cos_v = self.math("COSINE", angle_v, name="cos V", x=x + 160, y=y - 140)
        sin_v = self.math("SINE", angle_v, name="sin V", x=x + 160, y=y - 210)
        xyz = self.new("ShaderNodeCombineXYZ", "Torus XYZ", x + 340, y - 40)
        self.link(self.math("MULTIPLY", cos_u, radius, x=x + 510, y=y), xyz.inputs[0])
        self.link(self.math("MULTIPLY", sin_u, radius, x=x + 510, y=y - 70), xyz.inputs[1])
        self.link(self.math("MULTIPLY", cos_v, radius, x=x + 510, y=y - 140), xyz.inputs[2])
        w = self.math("MULTIPLY", sin_v, radius, x=x + 510, y=y - 210)
        return xyz.outputs[0], w

    def torus(self, uv, scale: float, detail: float = 3.0, roughness: float = 0.58,
              distortion: float = 0.0, u_frequency: float = 1.0, v_frequency: float = 1.0,
              radius: float = 0.32, name: str = "Torus Noise", x: float = 0, y: float = 0):
        """Periodic 2D noise via a 4D torus embedding of the UV square."""
        xyz, w = self.torus_point(uv, u_frequency, v_frequency, radius, x, y)
        noise = self.new("ShaderNodeTexNoise", name, x + 740, y - 80)
        noise.noise_dimensions = "4D"
        noise.inputs["Scale"].default_value = scale
        noise.inputs["Detail"].default_value = detail
        noise.inputs["Roughness"].default_value = roughness
        noise.inputs["Lacunarity"].default_value = 2.0
        noise.inputs["Distortion"].default_value = distortion
        self.link(xyz, noise.inputs["Vector"])
        self.link(w, noise.inputs["W"])
        return noise.outputs["Fac"]

    def voronoi(self, uv, scale: float, randomness: float = 0.85, feature: str = "F1",
                u_frequency: float = 1.0, v_frequency: float = 1.0,
                name: str = "Voronoi", x: float = 0, y: float = 0):
        xyz, w = self.torus_point(uv, u_frequency, v_frequency, 0.32, x, y)
        node = self.new("ShaderNodeTexVoronoi", name, x + 740, y - 80)
        node.voronoi_dimensions = "4D"
        node.feature = feature
        node.inputs["Scale"].default_value = scale
        node.inputs["Randomness"].default_value = randomness
        self.link(xyz, node.inputs["Vector"])
        self.link(w, node.inputs["W"])
        return node

    def ramp(self, factor, stops: list[tuple[float, tuple[float, float, float]]],
             name: str = "Color Ramp", x: float = 0, y: float = 0, interpolation: str = "LINEAR"):
        node = self.new("ShaderNodeValToRGB", name, x, y)
        node.color_ramp.interpolation = interpolation
        elements = node.color_ramp.elements
        while len(elements) > 1:
            elements.remove(elements[-1])
        first_pos, first_col = stops[0]
        elements[0].position = first_pos
        # Blender's ColorRamp element.color property is sRGB-encoded in the RNA API.
        elements[0].color = (*[linear_channel_to_srgb(c) for c in first_col], 1.0)
        for pos, col in stops[1:]:
            element = elements.new(pos)
            element.color = (*[linear_channel_to_srgb(c) for c in col], 1.0)
        self._feed(node.inputs["Fac"], factor)
        return node.outputs["Color"]

    def mask(self, factor, low: float, high: float, name: str = "Mask",
             x: float = 0, y: float = 0, invert: bool = False):
        node = self.new("ShaderNodeMapRange", name, x, y)
        node.clamp = True
        node.interpolation_type = "SMOOTHSTEP"
        self._feed(node.inputs["Value"], factor)
        node.inputs["From Min"].default_value = low
        node.inputs["From Max"].default_value = high
        node.inputs["To Min"].default_value = 0.0
        node.inputs["To Max"].default_value = 1.0
        if invert:
            return self.math("SUBTRACT", 1.0, node.outputs["Result"], name=name + " inverted")
        return node.outputs["Result"]

    def mix_color(self, factor, a, b, blend: str = "MIX", name: str = "Mix", x: float = 0,
                  y: float = 0):
        node = self.new("ShaderNodeMixRGB", name, x, y)
        node.blend_type = blend
        self._feed(node.inputs[0], factor)
        self._feed(node.inputs[1], a)
        self._feed(node.inputs[2], b)
        return node.outputs[0]

    def mix_float(self, factor, a, b, name: str = "Mix Float", x: float = 0, y: float = 0):
        node = self.new("ShaderNodeMix", name, x, y)
        node.data_type = "FLOAT"
        self._feed(node.inputs[0], factor)
        self._feed(node.inputs[2], a)
        self._feed(node.inputs[3], b)
        return node.outputs[0]

    def add(self, a, b, name: str = "Add", x: float = 0, y: float = 0):
        return self.math("ADD", a, b, name=name, x=x, y=y)

    def sub(self, a, b, name: str = "Subtract", x: float = 0, y: float = 0):
        return self.math("SUBTRACT", a, b, name=name, x=x, y=y)

    def mul(self, a, b, name: str = "Multiply", x: float = 0, y: float = 0):
        return self.math("MULTIPLY", a, b, name=name, x=x, y=y)

    def brick(self, uv, cols: int, rows: int, tile_m: float, mortar_m: float, mortar_smooth: float,
              offset: float = 0.5, warp: float = 0.0018, name: str = "Masonry courses",
              x: float = -1800, y: float = 1200):
        """Meters-accurate masonry courses; random R channel is per-brick seed."""
        u, v = uv
        warp_noise = self.torus(uv, 9.0, 3.0, 0.58, 0.3, name=name + " warp", x=x - 650, y=y + 250)
        warp_u = self.add(u, self.mul(self.sub(warp_noise, 0.5), warp * 2.0), name=name + " warped U")
        warp_v = self.add(v, self.mul(self.sub(warp_noise, 0.5), warp * 1.6), name=name + " warped V")
        vec = self.new("ShaderNodeCombineXYZ", name + " UV", x - 180, y)
        self.link(warp_u, vec.inputs[0])
        self.link(warp_v, vec.inputs[1])

        brick_node = self.new("ShaderNodeTexBrick", name, x, y)
        brick_node.offset = offset
        brick_node.offset_frequency = 2
        brick_node.squash = 1.0
        brick_node.inputs["Color1"].default_value = (0.0, 0.0, 0.0, 1.0)
        brick_node.inputs["Color2"].default_value = (1.0, 1.0, 1.0, 1.0)
        brick_node.inputs["Mortar"].default_value = (0.0, 0.0, 0.0, 1.0)
        brick_node.inputs["Scale"].default_value = float(rows)
        brick_node.inputs["Brick Width"].default_value = float(rows) / float(cols)
        brick_node.inputs["Row Height"].default_value = 1.0
        brick_node.inputs["Mortar Size"].default_value = mortar_m * rows / (2.0 * tile_m)
        brick_node.inputs["Mortar Smooth"].default_value = mortar_smooth
        brick_node.inputs["Bias"].default_value = 0.0
        self.link(vec.outputs[0], brick_node.inputs["Vector"])

        separate = self.new("ShaderNodeSeparateColor", name + " block seed", x + 190, y - 80)
        self.link(brick_node.outputs["Color"], separate.inputs["Color"])
        return brick_node.outputs["Fac"], separate.outputs["Red"]

    def ties(self, uv, tile_m: float, nx: int, ny: int, radius_m: float,
             offset_u: float, offset_v: float, name: str = "Tie holes"):
        u, v = uv
        cell_u = self.math("FRACT", self.add(self.mul(u, nx), offset_u), name=name + " cell u")
        cell_v = self.math("FRACT", self.add(self.mul(v, ny), offset_v), name=name + " cell v")
        dx = self.mul(self.sub(cell_u, 0.5), tile_m / nx, name=name + " dx m")
        dy = self.mul(self.sub(cell_v, 0.5), tile_m / ny, name=name + " dy m")
        dist = self.math("SQRT", self.add(self.mul(dx, dx), self.mul(dy, dy)), name=name + " radius")
        hole = self.mask(dist, radius_m * 0.72, radius_m, name=name + " bore", invert=True)
        core = self.mask(dist, radius_m * 0.38, radius_m * 0.62, name=name + " plug", invert=True)
        sx = self.mask(self.math("ABSOLUTE", dx), 0.003, 0.010, name=name + " drip width", invert=True)
        sy_low = self.mask(dy, -0.34, -0.24, name=name + " drip tail")
        sy_high = self.mask(dy, -0.018, -0.006, name=name + " drip top", invert=True)
        drip_gate = self.mask(self.torus(uv, 6.0, 2.0, 0.5, 0.0, u_frequency=nx, v_frequency=ny,
                                       name=name + " drip gate"), 0.46, 0.62, name=name + " drip select")
        drips = self.mul(self.mul(sx, sy_low), self.mul(sy_high, drip_gate))
        return hole, core, drips


def unpack_uv(graph: Graph):
    tex = graph.new("ShaderNodeTexCoord", "UV", -3200, 200)
    separate = graph.new("ShaderNodeSeparateXYZ", "UV Split", -3020, 200)
    graph.link(tex.outputs["UV"], separate.inputs[0])
    return separate.outputs["X"], separate.outputs["Y"]


def build_plaster(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    macro = graph.torus(uv, 2.4, 4.0, 0.62, 0.35, name="Limewash clouds", x=-2700, y=1100)
    patch = graph.torus(uv, 4.8, 3.0, 0.58, 0.7, name="Repair patches", x=-2700, y=600)
    trowel = graph.torus(uv, 9.5, 4.0, 0.56, 0.85, u_frequency=2.2, v_frequency=7.0,
                         name="Plasterer arcs", x=-2700, y=100)
    mid = graph.torus(uv, 42.0, 5.0, 0.68, 0.4, name="Lime render body", x=-2700, y=-400)
    fine = graph.torus(uv, 195.0, 3.0, 0.72, 0.1, name="Sand aggregate", x=-2700, y=-900)
    wash = graph.torus(uv, 5.5, 5.0, 0.64, 1.2, u_frequency=8.0, v_frequency=1.6,
                       name="Rain and soot wash", x=-2700, y=-1400)
    wash_fine = graph.torus(uv, 22.0, 4.0, 0.6, 0.8, u_frequency=18.0, v_frequency=2.0,
                            name="Narrow drip tracks", x=-2700, y=-1900)
    crack_vor = graph.voronoi(uv, 5.2, 0.92, "DISTANCE_TO_EDGE", name="Crack network", x=-2700, y=-2400)
    crack_line = graph.mask(crack_vor.outputs["Distance"], 0.0035, 0.010, "Hairline crack width", invert=True)
    crack_zone = graph.mask(graph.torus(uv, 2.8, 3.0, 0.55, 0.6, name="Crack zones", x=-2700, y=-2900),
                            0.64, 0.74, "Sparse crack coverage")
    cracks = graph.mul(crack_line, crack_zone)
    chips = graph.mask(graph.torus(uv, 26.0, 4.0, 0.66, 1.1, name="Impact chips", x=-2700, y=-3400),
                       0.745, 0.78, "Small render chips")

    tone = graph.ramp(macro, [
        (0.16, (0.49, 0.47, 0.42)),
        (0.48, (0.67, 0.64, 0.58)),
        (0.82, (0.79, 0.76, 0.69)),
    ], "Aged limewash body", x=-700, y=900)
    patch_mix = graph.mask(patch, 0.62, 0.72, "Freshened repair patches")
    tone = graph.mix_color(graph.mul(patch_mix, 0.42), tone, (0.79, 0.76, 0.69), name="Lime repair colour")
    damp = graph.mask(wash, 0.23, 0.44, "Damp soot wash", invert=True)
    drips = graph.mask(wash_fine, 0.26, 0.44, "Runoff streaks", invert=True)
    bloom = graph.mask(wash, 0.63, 0.80, "Salt efflorescence")
    tone = graph.mix_color(graph.mul(damp, 0.42), tone, (0.31, 0.30, 0.26), name="Soot staining")
    tone = graph.mix_color(graph.mul(drips, 0.26), tone, (0.39, 0.37, 0.32), name="Rain tracks")
    tone = graph.mix_color(graph.mul(bloom, 0.40), tone, (0.86, 0.84, 0.79), name="Lime bloom")
    grain = graph.mul(graph.sub(graph.add(graph.mul(mid, 0.62), graph.mul(fine, 0.38)), 0.5), 0.20)
    color = graph.mix_color(1.0, tone, graph.add(1.0, grain), "MULTIPLY", "Sand texture")
    color = graph.mix_color(graph.mul(chips, 0.85), color, (0.48, 0.40, 0.30), name="Exposed undercoat")
    color = graph.mix_color(graph.mul(cracks, 0.72), color, (0.20, 0.19, 0.17), name="Hairline crevices")

    rough = graph.add(0.80, graph.mul(damp, 0.06))
    rough = graph.add(rough, graph.mul(bloom, 0.08))
    height = graph.add(0.52, graph.mul(macro, 0.11))
    height = graph.add(height, graph.mul(trowel, 0.20))
    height = graph.add(height, graph.mul(mid, 0.08))
    height = graph.add(height, graph.mul(fine, 0.045))
    height = graph.sub(height, graph.mul(cracks, 0.28))
    height = graph.sub(height, graph.mul(chips, 0.24))
    return {"color": color, "rough": rough, "height": height, "bump": 0.85, "distance": 0.018}


def build_stucco(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    macro = graph.torus(uv, 2.0, 4.0, 0.55, 0.25, name="Paint film tone", x=-2700, y=1100)
    float_mark = graph.torus(uv, 12.0, 4.0, 0.56, 0.6, u_frequency=3.0, v_frequency=6.0,
                             name="Float finish", x=-2700, y=600)
    grain = graph.torus(uv, 78.0, 5.0, 0.68, 0.2, name="Mineral stucco grain", x=-2700, y=100)
    fine = graph.torus(uv, 240.0, 3.0, 0.72, 0.1, name="Quartz sand", x=-2700, y=-400)
    speck_noise = graph.torus(uv, 135.0, 2.0, 0.62, 0.1, name="Dark mineral flecks", x=-2700, y=-900)
    flecks = graph.mask(speck_noise, 0.20, 0.27, "Aggregate specks", invert=True)
    wash = graph.torus(uv, 6.5, 4.0, 0.62, 1.0, u_frequency=10.0, v_frequency=1.8,
                       name="Window drip film", x=-2700, y=-1400)
    drips = graph.mask(wash, 0.28, 0.46, "Soft grey run-off", invert=True)
    chalk = graph.mask(macro, 0.56, 0.80, "Paint chalking")
    chips = graph.mask(graph.torus(uv, 38.0, 3.0, 0.68, 1.0, name="Stucco pin chips", x=-2700, y=-1900),
                       0.77, 0.81, "Small chips")

    tone = graph.ramp(macro, [
        (0.14, (0.60, 0.59, 0.56)),
        (0.50, (0.72, 0.70, 0.66)),
        (0.86, (0.80, 0.78, 0.74)),
    ], "Mineral paint body", x=-650, y=900)
    tone = graph.mix_color(graph.mul(chalk, 0.25), tone, (0.84, 0.83, 0.80), name="Chalked paint")
    tone = graph.mix_color(graph.mul(drips, 0.30), tone, (0.42, 0.41, 0.38), name="Drip film")
    sand_tint = graph.add(0.88, graph.mul(graph.add(graph.mul(grain, 0.65), graph.mul(fine, 0.35)), 0.24))
    color = graph.mix_color(1.0, tone, sand_tint, "MULTIPLY", "Stucco sand colour")
    color = graph.mix_color(graph.mul(flecks, 0.36), color, (0.34, 0.33, 0.30), name="Mineral flecks")
    color = graph.mix_color(graph.mul(chips, 0.78), color, (0.52, 0.45, 0.36), name="Stucco chips")

    rough = graph.add(0.70, graph.mul(chalk, 0.12))
    rough = graph.add(rough, graph.mul(grain, 0.10))
    rough = graph.sub(rough, graph.mul(drips, 0.06))
    height = graph.add(0.52, graph.mul(macro, 0.05))
    height = graph.add(height, graph.mul(float_mark, 0.10))
    height = graph.add(height, graph.mul(grain, 0.09))
    height = graph.add(height, graph.mul(fine, 0.04))
    height = graph.sub(height, graph.mul(flecks, 0.05))
    height = graph.sub(height, graph.mul(chips, 0.20))
    return {"color": color, "rough": rough, "height": height, "bump": 0.68, "distance": 0.012}


def build_limestone(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    mortar, seed = graph.brick(uv, cols=4, rows=8, tile_m=2.4, mortar_m=0.012, mortar_smooth=0.48,
                              offset=0.5, warp=0.0015, name="Geneva ashlar", x=-2000, y=1300)
    mortar_mask = graph.mask(mortar, 0.16, 0.78, "Ashlar lime joints")

    cloud = graph.torus(uv, 3.2, 5.0, 0.62, 0.45, name="Stone weathering clouds", x=-2700, y=650)
    chisel = graph.torus(uv, 14.0, 4.0, 0.58, 0.9, u_frequency=2.0, v_frequency=11.0,
                         name="Claw chisel marks", x=-2700, y=150)
    grain = graph.torus(uv, 48.0, 5.0, 0.66, 0.4, name="Oolitic limestone grain", x=-2700, y=-350)
    pore_noise = graph.torus(uv, 165.0, 3.0, 0.70, 0.2, name="Limestone pores", x=-2700, y=-850)
    pores = graph.mask(pore_noise, 0.20, 0.30, "Open pores", invert=True)
    rain = graph.torus(uv, 4.4, 5.0, 0.64, 1.3, u_frequency=10.0, v_frequency=1.5,
                       name="Rain carbon wash", x=-2700, y=-1350)
    soot = graph.mask(rain, 0.23, 0.43, "Carbon wash", invert=True)
    ochre = graph.mask(graph.torus(uv, 3.6, 4.0, 0.6, 0.8, name="Iron oxide field", x=-2700, y=-1850),
                       0.60, 0.76, "Warm oxidation")
    salt = graph.mask(rain, 0.64, 0.80, "Salt crust")

    body = graph.ramp(seed, [
        (0.00, (0.44, 0.42, 0.37)),
        (0.24, (0.56, 0.50, 0.39)),
        (0.52, (0.66, 0.56, 0.40)),
        (0.78, (0.72, 0.65, 0.52)),
        (1.00, (0.67, 0.64, 0.57)),
    ], "Natural limestone block tones", x=-850, y=1100)
    body = graph.mix_color(1.0, body, graph.add(0.84, graph.mul(cloud, 0.32)), "MULTIPLY", "Clouded stone")
    body = graph.mix_color(1.0, body, graph.add(0.92, graph.mul(chisel, 0.16)), "MULTIPLY", "Dressed face")
    body = graph.mix_color(graph.mul(ochre, 0.26), body, (0.60, 0.45, 0.27), name="Ochre patina")
    body = graph.mix_color(graph.mul(soot, 0.40), body, (0.24, 0.22, 0.18), name="Soot wash")
    body = graph.mix_color(graph.mul(salt, 0.28), body, (0.82, 0.80, 0.74), name="Salt bloom")
    body = graph.mix_color(graph.mul(pores, 0.62), body, (0.19, 0.17, 0.14), name="Pore cavities")
    mortar_col = graph.ramp(grain, [(0.2, (0.24, 0.22, 0.18)), (0.8, (0.39, 0.36, 0.30))],
                            "Sandy lime mortar", x=-500, y=650)
    color = graph.mix_color(graph.mul(mortar_mask, 0.94), body, mortar_col, name="Recessed mortar")

    rough = graph.add(0.79, graph.mul(grain, 0.10))
    rough = graph.add(rough, graph.mul(mortar_mask, 0.08))
    rough = graph.sub(rough, graph.mul(soot, 0.04))
    height = graph.add(0.56, graph.mul(graph.sub(seed, 0.5), 0.15))
    height = graph.add(height, graph.mul(cloud, 0.08))
    height = graph.add(height, graph.mul(chisel, 0.07))
    height = graph.add(height, graph.mul(grain, 0.06))
    height = graph.sub(height, graph.mul(pores, 0.14))
    height = graph.sub(height, graph.mul(mortar_mask, 0.62))
    return {"color": color, "rough": rough, "height": height, "bump": 0.95, "distance": 0.028}


def build_rusticated(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    mortar, seed = graph.brick(uv, cols=4, rows=8, tile_m=3.2, mortar_m=0.026, mortar_smooth=0.78,
                              offset=0.5, warp=0.0024, name="Rusticated bossage", x=-2000, y=1300)
    bevel = graph.mask(mortar, 0.02, 0.96, "V-joint bevel profile")
    deep_joint = graph.mask(mortar, 0.72, 1.0, "Deep V-joint")

    crag = graph.torus(uv, 21.0, 6.0, 0.72, 1.35, name="Rock-faced crags", x=-2700, y=600)
    mid = graph.torus(uv, 58.0, 5.0, 0.70, 0.6, name="Coarse stone face", x=-2700, y=100)
    pores = graph.mask(graph.torus(uv, 145.0, 3.0, 0.7, 0.2, name="Rustication pores", x=-2700, y=-400),
                       0.19, 0.28, "Rock pores", invert=True)
    soot = graph.mask(graph.torus(uv, 5.0, 5.0, 0.64, 1.2, u_frequency=7.0, v_frequency=1.8,
                                  name="Street soot wash", x=-2700, y=-900),
                      0.22, 0.43, "Street soot", invert=True)
    salt = graph.mask(graph.torus(uv, 4.0, 4.0, 0.6, 0.8, name="Salt field", x=-2700, y=-1400),
                      0.65, 0.80, "Lime crust")

    body = graph.ramp(seed, [
        (0.0, (0.39, 0.36, 0.31)),
        (0.35, (0.53, 0.48, 0.39)),
        (0.70, (0.63, 0.57, 0.46)),
        (1.0, (0.58, 0.55, 0.49)),
    ], "Rusticated stone tones", x=-800, y=1000)
    rock_shade = graph.add(0.76, graph.mul(crag, 0.44))
    body = graph.mix_color(1.0, body, rock_shade, "MULTIPLY", "Rock face shadowing")
    body = graph.mix_color(graph.mul(soot, 0.42), body, (0.22, 0.20, 0.17), name="Street grime")
    body = graph.mix_color(graph.mul(salt, 0.26), body, (0.78, 0.76, 0.70), name="Salt crust")
    body = graph.mix_color(graph.mul(pores, 0.58), body, (0.17, 0.15, 0.13), name="Rock pits")
    arris = graph.mul(graph.sub(graph.mul(bevel, graph.sub(1.0, bevel)), 0.0), 2.4)
    body = graph.mix_color(arris, body, (0.69, 0.64, 0.53), name="Worn stone arrises")
    joint_col = graph.ramp(mid, [(0.2, (0.16, 0.15, 0.12)), (0.8, (0.27, 0.25, 0.20))],
                           "Dirty joint mortar", x=-600, y=500)
    color = graph.mix_color(deep_joint, body, joint_col, name="Deep mortar")

    rough = graph.add(0.86, graph.mul(crag, 0.09))
    height = graph.add(0.64, graph.mul(graph.sub(seed, 0.5), 0.10))
    face_relief = graph.add(graph.mul(crag, 0.28), graph.mul(mid, 0.10))
    height = graph.add(height, face_relief)
    height = graph.sub(height, graph.mul(pores, 0.14))
    height = graph.sub(height, graph.mul(bevel, 0.78))
    height = graph.sub(height, graph.mul(deep_joint, 0.14))
    return {"color": color, "rough": rough, "height": height, "bump": 1.05, "distance": 0.042}


def build_brick(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    mortar, seed = graph.brick(uv, cols=11, rows=32, tile_m=2.4, mortar_m=0.0105, mortar_smooth=0.28,
                              offset=0.5, warp=0.0016, name="Clinker bond", x=-2000, y=1300)
    mortar_mask = graph.mask(mortar, 0.14, 0.74, "Raked lime mortar")

    kiln = graph.torus(uv, 6.5, 5.0, 0.64, 0.55, name="Kiln firing clouds", x=-2700, y=700)
    clay = graph.torus(uv, 42.0, 5.0, 0.66, 0.45, name="Fired clay grain", x=-2700, y=200)
    sand = graph.torus(uv, 210.0, 3.0, 0.72, 0.15, name="Brick sand face", x=-2700, y=-300)
    spall = graph.mask(graph.torus(uv, 26.0, 4.0, 0.68, 1.4, name="Corner spalls", x=-2700, y=-800),
                       0.76, 0.82, "Spalled faces")
    soot = graph.mask(graph.torus(uv, 4.8, 5.0, 0.64, 1.1, u_frequency=8.0, v_frequency=1.8,
                                  name="Industrial soot", x=-2700, y=-1300),
                      0.22, 0.42, "Soot wash", invert=True)
    effl = graph.mask(graph.torus(uv, 7.0, 4.0, 0.6, 1.1, name="Salt bloom field", x=-2700, y=-1800),
                      0.68, 0.82, "Lime efflorescence")

    clay_body = graph.ramp(seed, [
        (0.00, (0.155, 0.042, 0.026)),
        (0.20, (0.255, 0.074, 0.040)),
        (0.48, (0.355, 0.112, 0.058)),
        (0.76, (0.410, 0.158, 0.084)),
        (0.92, (0.340, 0.170, 0.088)),
        (1.00, (0.390, 0.245, 0.140)),
    ], "Fired clinker palette", x=-850, y=1100, interpolation="EASE")
    kiln_factor = graph.add(0.76, graph.mul(kiln, 0.46))
    clay_body = graph.mix_color(1.0, clay_body, kiln_factor, "MULTIPLY", "Kiln variation")
    clay_body = graph.mix_color(1.0, clay_body, graph.add(0.88, graph.mul(clay, 0.24)), "MULTIPLY", "Clay texture")
    clay_body = graph.mix_color(1.0, clay_body, graph.add(0.94, graph.mul(sand, 0.12)), "MULTIPLY", "Sand face")
    clay_body = graph.mix_color(graph.mul(spall, 0.72), clay_body, (0.36, 0.19, 0.11), name="Fresh spall scars")
    clay_body = graph.mix_color(graph.mul(soot, 0.46), clay_body, (0.09, 0.075, 0.062), name="Soot deposits")
    clay_body = graph.mix_color(graph.mul(effl, 0.45), clay_body, (0.70, 0.68, 0.62), name="Salt bloom")

    mortar_col = graph.ramp(clay, [(0.0, (0.20, 0.19, 0.17)), (0.6, (0.36, 0.34, 0.30))],
                            "Weathered lime mortar", x=-500, y=550)
    mortar_col = graph.mix_color(graph.mul(soot, 0.5), mortar_col, (0.15, 0.14, 0.12), name="Dirty mortar")
    color = graph.mix_color(graph.mul(mortar_mask, 0.95), clay_body, mortar_col, name="Mortar joints")

    rough = graph.add(0.82, graph.mul(sand, 0.10))
    rough = graph.add(rough, graph.mul(mortar_mask, 0.08))
    height = graph.add(0.58, graph.mul(graph.sub(seed, 0.5), 0.11))
    height = graph.add(height, graph.mul(graph.sub(kiln, 0.5), 0.10))
    height = graph.add(height, graph.mul(clay, 0.10))
    height = graph.add(height, graph.mul(sand, 0.06))
    height = graph.sub(height, graph.mul(spall, 0.20))
    height = graph.sub(height, graph.mul(mortar_mask, 0.58))
    return {"color": color, "rough": rough, "height": height, "bump": 0.92, "distance": 0.022}


def build_concrete(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    mortar, panel_seed = graph.brick(uv, cols=3, rows=4, tile_m=3.6, mortar_m=0.0035, mortar_smooth=0.22,
                                    offset=0.5, warp=0.0008, name="Formwork panels", x=-2000, y=1400)
    seam = graph.mask(mortar, 0.12, 0.85, "Formwork panel seams")

    lift = graph.torus(uv, 5.2, 5.0, 0.62, 0.55, u_frequency=2.2, v_frequency=5.0,
                       name="Concrete pour bands", x=-2700, y=750)
    cloud = graph.torus(uv, 3.6, 5.0, 0.65, 0.7, name="Curing mottle", x=-2700, y=250)
    mid = graph.torus(uv, 38.0, 5.0, 0.68, 0.35, name="Aggregate clouds", x=-2700, y=-250)
    fine = graph.torus(uv, 190.0, 3.0, 0.72, 0.15, name="Cement fines", x=-2700, y=-750)
    plywood = graph.torus(uv, 28.0, 3.0, 0.5, 0.3, u_frequency=1.4, v_frequency=22.0,
                          name="Plywood grain", x=-2700, y=-1250)
    runoff = graph.torus(uv, 4.6, 5.0, 0.64, 1.2, u_frequency=12.0, v_frequency=1.4,
                         name="Vertical runoff", x=-2700, y=-1750)
    stains = graph.mask(runoff, 0.23, 0.43, "Rain runoff stains", invert=True)
    bloom = graph.mask(runoff, 0.64, 0.80, "Lime leachate")
    patch = graph.mask(graph.torus(uv, 5.5, 3.0, 0.58, 0.5, name="Repair mortar patches", x=-2700, y=-2250),
                       0.68, 0.72, "Repair patches")

    lift_phase = graph.math("FRACT", graph.mul(v, 4.0), name="Lift phase")
    bottom_zone = graph.mask(lift_phase, 0.0, 0.24, "Lower lift zone")
    pin_noise = graph.torus(uv, 120.0, 2.0, 0.7, 0.2, name="Bug holes", x=-2700, y=-2750)
    pins = graph.mask(pin_noise, 0.16, 0.25, "Pinhole bores", invert=True)
    pins = graph.mul(pins, graph.add(0.28, graph.mul(bottom_zone, 0.72)))

    tie_hole, tie_core, tie_drips = graph.ties(uv, 3.6, 4, 5, 0.021, 0.31, 0.17, "Form-tie cones")

    body = graph.ramp(cloud, [
        (0.12, (0.31, 0.305, 0.285)),
        (0.50, (0.44, 0.43, 0.405)),
        (0.88, (0.55, 0.535, 0.50)),
    ], "Cement body", x=-800, y=900)
    body = graph.mix_color(1.0, body, graph.add(0.80, graph.mul(lift, 0.40)), "MULTIPLY", "Pour bands")
    body = graph.mix_color(1.0, body, graph.add(0.95, graph.mul(panel_seed, 0.10)), "MULTIPLY", "Panel tone")
    body = graph.mix_color(1.0, body, graph.add(0.92, graph.mul(mid, 0.16)), "MULTIPLY", "Aggregate mottling")
    body = graph.mix_color(graph.mul(patch, 0.42), body, (0.37, 0.365, 0.345), name="Smooth repair patches")
    body = graph.mix_color(graph.mul(stains, 0.38), body, (0.22, 0.215, 0.20), name="Runoff dirt")
    body = graph.mix_color(graph.mul(bloom, 0.30), body, (0.68, 0.67, 0.63), name="Lime efflorescence")
    body = graph.mix_color(graph.mul(pins, 0.72), body, (0.12, 0.118, 0.11), name="Bug hole shadows")
    body = graph.mix_color(graph.mul(tie_drips, 0.30), body, (0.28, 0.27, 0.25), name="Tie paste drips")
    body = graph.mix_color(tie_hole, body, (0.23, 0.225, 0.21), name="Tie cone fill")
    body = graph.mix_color(tie_core, body, (0.14, 0.138, 0.128), name="Tie cone plug")
    body = graph.mix_color(seam, body, (0.24, 0.235, 0.22), name="Panel seam line")

    rough = graph.add(0.72, graph.mul(cloud, 0.12))
    rough = graph.add(rough, graph.mul(pins, 0.10))
    rough = graph.sub(rough, graph.mul(stains, 0.06))

    height = graph.add(0.54, graph.mul(cloud, 0.05))
    height = graph.add(height, graph.mul(mid, 0.055))
    height = graph.add(height, graph.mul(fine, 0.025))
    height = graph.add(height, graph.mul(plywood, 0.018))
    height = graph.sub(height, graph.mul(pins, 0.16))
    height = graph.sub(height, graph.mul(tie_hole, 0.22))
    height = graph.sub(height, graph.mul(seam, 0.22))
    return {"color": body, "rough": rough, "height": height, "bump": 0.78, "distance": 0.020}


def build_board_concrete(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    boards_v = graph.mul(v, 24.0, "Board index space")
    board_id = graph.math("FLOOR", boards_v, name="Board id")
    board_f = graph.math("FRACT", boards_v, name="Board phase")
    board_rand = graph.math("FRACT", graph.math("SINE", graph.mul(board_id, 12.9898)), name="Board tone seed")
    board_rand = graph.math("FRACT", graph.mul(graph.add(board_rand, 1.0), 37.71), name="Board random")
    seam_low = graph.mask(board_f, 0.006, 0.017, "Board bottom seam", invert=True)
    seam_high = graph.mask(board_f, 0.983, 0.994, "Board top seam")
    seam = graph.math("MAXIMUM", seam_low, seam_high, name="Timber board seams")

    grain_long = graph.torus(uv, 8.0, 4.0, 0.62, 0.4, u_frequency=1.3, v_frequency=32.0,
                             name="Timber grain fibres", x=-2700, y=700)
    rings = graph.torus(uv, 3.4, 3.0, 0.58, 1.4, u_frequency=1.1, v_frequency=26.0,
                        name="Timber rings", x=-2700, y=200)
    cement = graph.torus(uv, 4.2, 5.0, 0.64, 0.5, name="Cement mottling", x=-2700, y=-300)
    fine = graph.torus(uv, 120.0, 4.0, 0.68, 0.2, name="Board concrete pores", x=-2700, y=-800)
    pores = graph.mask(fine, 0.18, 0.27, "Small pores", invert=True)
    streak = graph.torus(uv, 4.5, 4.0, 0.62, 1.2, u_frequency=11.0, v_frequency=1.6,
                         name="Weather streaks", x=-2700, y=-1300)
    dirt = graph.mask(streak, 0.24, 0.43, "Weather dirt", invert=True)
    tie_hole, tie_core, _ = graph.ties(uv, 3.6, 4, 3, 0.022, 0.19, 0.11, "Beton brut ties")

    wood_tint = graph.ramp(graph.add(graph.mul(grain_long, 0.65), graph.mul(rings, 0.35)), [
        (0.15, (0.25, 0.225, 0.195)),
        (0.50, (0.40, 0.365, 0.32)),
        (0.85, (0.49, 0.455, 0.405)),
    ], "Cement-tinted timber grain", x=-750, y=800)
    body = graph.mix_color(0.58, wood_tint, (0.41, 0.40, 0.375), name="Cement cover")
    body = graph.mix_color(1.0, body, graph.add(0.88, graph.mul(board_rand, 0.24)), "MULTIPLY", "Board to board tone")
    body = graph.mix_color(1.0, body, graph.add(0.82, graph.mul(cement, 0.36)), "MULTIPLY", "Curing variation")
    body = graph.mix_color(graph.mul(dirt, 0.36), body, (0.20, 0.19, 0.165), name="Board runoff")
    body = graph.mix_color(graph.mul(pores, 0.55), body, (0.14, 0.13, 0.115), name="Pin pores")
    body = graph.mix_color(seam, body, (0.14, 0.13, 0.115), name="Board seam shadow")
    body = graph.mix_color(tie_hole, body, (0.22, 0.21, 0.19), name="Tie cone")
    body = graph.mix_color(tie_core, body, (0.12, 0.115, 0.105), name="Tie bore")

    rough = graph.add(0.82, graph.mul(grain_long, 0.08))
    height = graph.add(0.55, graph.mul(graph.sub(board_rand, 0.5), 0.07))
    height = graph.add(height, graph.mul(grain_long, 0.10))
    height = graph.add(height, graph.mul(rings, 0.05))
    height = graph.add(height, graph.mul(cement, 0.05))
    height = graph.sub(height, graph.mul(pores, 0.10))
    height = graph.sub(height, graph.mul(seam, 0.36))
    height = graph.sub(height, graph.mul(tie_hole, 0.26))
    return {"color": body, "rough": rough, "height": height, "bump": 0.88, "distance": 0.024}


def build_rubble(graph: Graph, material: bpy.types.Material) -> dict:
    u, v = unpack_uv(graph)
    uv = (u, v)
    warp = graph.torus(uv, 7.5, 3.0, 0.55, 0.4, name="Rubble edge warp", x=-2800, y=1500)
    wu = graph.add(u, graph.mul(graph.sub(warp, 0.5), 0.022))
    wv = graph.add(v, graph.mul(graph.sub(warp, 0.5), 0.022))
    vor = graph.voronoi((wu, wv), 6.8, 0.92, "DISTANCE_TO_EDGE", name="Rubble stone cells",
                        x=-2200, y=1350)
    vor_f1 = graph.voronoi((wu, wv), 6.8, 0.92, "F1", name="Rubble stone ids", x=-2200, y=800)
    edge_dist = vor.outputs["Distance"]
    seed_sep = graph.new("ShaderNodeSeparateColor", "Stone id colour", -1400, 700)
    graph.link(vor_f1.outputs["Color"], seed_sep.inputs["Color"])
    seed = seed_sep.outputs["Red"]

    joint = graph.mask(edge_dist, 0.003, 0.010, "Mortar joint profile")
    mortar_mask = graph.mask(edge_dist, 0.007, 0.015, "Rubble mortar")

    cloud = graph.torus(uv, 12.0, 5.0, 0.66, 0.7, name="Mineral clouds", x=-2700, y=300)
    grain = graph.torus(uv, 52.0, 5.0, 0.70, 0.4, name="Broken rock grain", x=-2700, y=-200)
    fine = graph.torus(uv, 165.0, 3.0, 0.72, 0.2, name="Stone pores", x=-2700, y=-700)
    pits = graph.mask(fine, 0.18, 0.28, "Rock pores", invert=True)
    lichen = graph.mask(graph.torus(uv, 5.0, 4.0, 0.6, 0.8, name="Lichen patches", x=-2700, y=-1200),
                        0.67, 0.80, "Crustose lichen")
    soot = graph.mask(graph.torus(uv, 4.2, 5.0, 0.64, 1.0, u_frequency=7.0, v_frequency=1.6,
                                  name="Rubble damp wash", x=-2700, y=-1700),
                      0.22, 0.42, "Damp dirt", invert=True)

    body = graph.ramp(seed, [
        (0.00, (0.28, 0.27, 0.24)),
        (0.25, (0.43, 0.40, 0.34)),
        (0.50, (0.54, 0.49, 0.39)),
        (0.75, (0.58, 0.55, 0.48)),
        (1.00, (0.45, 0.45, 0.42)),
    ], "Rubble stone colours", x=-800, y=1000)
    body = graph.mix_color(1.0, body, graph.add(0.78, graph.mul(cloud, 0.42)), "MULTIPLY", "Mineral variation")
    body = graph.mix_color(1.0, body, graph.add(0.88, graph.mul(grain, 0.24)), "MULTIPLY", "Rock grain")
    body = graph.mix_color(graph.mul(soot, 0.38), body, (0.18, 0.17, 0.14), name="Damp staining")
    body = graph.mix_color(graph.mul(lichen, 0.42), body, (0.62, 0.64, 0.52), name="Pale lichen")
    body = graph.mix_color(graph.mul(pits, 0.52), body, (0.13, 0.12, 0.10), name="Stone pits")
    mortar_col = graph.ramp(grain, [(0.1, (0.11, 0.105, 0.09)), (0.9, (0.22, 0.205, 0.175))],
                            "Rubble lime mortar", x=-500, y=500)
    color = graph.mix_color(graph.mul(mortar_mask, 0.95), body, mortar_col, name="Rubble mortar joints")

    rough = graph.add(0.85, graph.mul(grain, 0.10))
    height = graph.add(0.56, graph.mul(graph.sub(seed, 0.5), 0.16))
    pillow = graph.mask(edge_dist, 0.006, 0.055, "Rounded rubble face")
    height = graph.add(height, graph.mul(pillow, 0.24))
    height = graph.add(height, graph.mul(cloud, 0.12))
    height = graph.add(height, graph.mul(grain, 0.08))
    height = graph.sub(height, graph.mul(pits, 0.14))
    height = graph.sub(height, graph.mul(joint, 0.34))
    height = graph.sub(height, graph.mul(mortar_mask, 0.32))
    return {"color": color, "rough": rough, "height": height, "bump": 1.0, "distance": 0.036}


SPECS = [
    WallSpec("plaster", "EH_01_LimePlaster", "Old lime plaster", 3.2,
             "Weathered lime render: limewash clouds, trowel arcs, rain wash, cracks and chips.",
             build_plaster),
    WallSpec("stucco", "EH_02_MineralStucco", "Mineral stucco", 2.8,
             "Fine painted mineral stucco for Zurich Altstadt: sand grain, chalking and drip film.",
             build_stucco),
    WallSpec("limestone", "EH_03_Limestone", "Limestone ashlar", 2.4,
             "Geneva honey limestone ashlar: thin lime joints, block tone/height variation and pores.",
             build_limestone),
    WallSpec("rusticated", "EH_04_Rusticated", "Rusticated stone", 3.2,
             "Rusticated ground-floor bossage: rock-faced crags, V-joints, soot and worn arrises.",
             build_rusticated),
    WallSpec("brick", "EH_05_ClinkerBrick", "Clinker brick", 2.4,
             "Zurich-West fired clinker brick: natural clay palette, raked lime joints and soot.",
             build_brick),
    WallSpec("concrete", "EH_06_FairConcrete", "Fair-faced concrete", 3.6,
             "Fair-faced concrete: thin panel seams, pour bands, bug holes, offset tie cones and runoff.",
             build_concrete),
    WallSpec("board_concrete", "EH_07_BoardConcrete", "Board-marked concrete", 3.6,
             "Beton brut board-marked concrete: timber board seams, cement grain, ties and dirt.",
             build_board_concrete),
    WallSpec("rubble", "EH_08_RubbleStone", "Rubble stone", 2.8,
             "Irregular coursed rubble masonry: polygonal stones, mortar, lichen and rock pits.",
             build_rubble),
]


def create_procedural_material(spec: WallSpec) -> tuple[bpy.types.Material, dict]:
    material = bpy.data.materials.new(spec.title)
    material.use_nodes = True
    material["wall_key"] = spec.key
    material["tile_size_m"] = spec.tile_size
    material["description"] = spec.description
    material["source"] = "Original procedural material authored and baked in Blender 4.2"
    graph = Graph(material)
    sockets = spec.builder(graph, material)

    output = graph.new("ShaderNodeOutputMaterial", "Material Output", 2400, 80)
    bsdf = graph.new("ShaderNodeBsdfPrincipled", "Principled BSDF", 2120, 80)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["IOR"].default_value = 1.46
    bsdf.inputs["Specular IOR Level"].default_value = 0.32
    graph.link(sockets["color"], bsdf.inputs["Base Color"])
    graph.link(sockets["rough"], bsdf.inputs["Roughness"])
    bump = graph.new("ShaderNodeBump", "Micro relief", 1860, -360)
    bump.inputs["Strength"].default_value = sockets["bump"]
    bump.inputs["Distance"].default_value = sockets["distance"]
    graph.link(sockets["height"], bump.inputs["Height"])
    graph.link(bump.outputs["Normal"], bsdf.inputs["Normal"])
    graph.link(bsdf.outputs["BSDF"], output.inputs["Surface"])
    stash_sockets(material, sockets)
    return material, sockets


def stash_sockets(material: bpy.types.Material, sockets: dict) -> None:
    nodes = material.node_tree.nodes
    result = {}
    for key in ("color", "rough", "height"):
        socket = sockets[key]
        owner = next((node for node in nodes if socket in node.outputs[:]), None)
        if owner is None:
            raise RuntimeError(f"Cannot locate output node for {material.name}/{key}")
        result[key] = owner.name
    material["_bake_sockets"] = json.dumps(result)


def setup_scene(resolution: int) -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.resolution_x = resolution
    scene.render.resolution_y = resolution
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.render.bake.margin = 12
    scene.render.bake.margin_type = "ADJACENT_FACES"
    scene.render.bake.use_clear = True
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0


def add_bake_planes() -> None:
    for index, spec in enumerate(SPECS):
        bpy.ops.mesh.primitive_plane_add(size=2.0, location=(index * 4.0, 0.0, 0.0))
        plane = bpy.context.active_object
        plane.name = f"Bake_{spec.key}"
        plane.hide_render = True


def create_bake_target(material: bpy.types.Material, name: str, linear: bool, resolution: int):
    image = bpy.data.images.new(name, resolution, resolution, alpha=False, float_buffer=False)
    image.colorspace_settings.name = "Non-Color" if linear else "sRGB"
    node = material.node_tree.nodes.new("ShaderNodeTexImage")
    node.name = "__BakeTarget"
    node.label = "Bake Target (temporary)"
    node.image = image
    node.location = (-600, -2100)
    material.node_tree.nodes.active = node
    return image, node


def bake_to_png(material: bpy.types.Material, plane: bpy.types.Object, bake_type: str, path: Path,
                resolution: int, wire: Callable | None = None) -> Image.Image:
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    output = next(n for n in nodes if n.type == "OUTPUT_MATERIAL")
    original_surface = output.inputs["Surface"].links[0].from_socket
    image, target_node = create_bake_target(material, path.stem, bake_type != "NORMAL", resolution)
    emission = nodes.new("ShaderNodeEmission")
    emission.name = "__BakeEmission"
    emission.inputs["Strength"].default_value = 1.0
    if wire is not None:
        wire(emission)
    try:
        if bake_type == "NORMAL":
            links.new(original_surface, output.inputs["Surface"])
        else:
            links.new(emission.outputs["Emission"], output.inputs["Surface"])
        bpy.context.view_layer.objects.active = plane
        plane.hide_render = False
        plane.select_set(True)
        for obj in bpy.context.selected_objects:
            if obj != plane:
                obj.select_set(False)
        bpy.ops.object.bake(type="NORMAL" if bake_type == "NORMAL" else "EMIT",
                            normal_space="TANGENT", margin=12, use_clear=True)
        image.file_format = "PNG"
        image.filepath_raw = str(path)
        image.save()
    finally:
        plane.hide_render = True
        links.new(original_surface, output.inputs["Surface"])
        nodes.remove(emission)
        nodes.remove(target_node)
        bpy.data.images.remove(image)
    return Image.open(path).convert("RGB")


def derive_ao(height: Image.Image, resolution: int) -> np.ndarray:
    values = np.asarray(height.convert("L"), dtype=np.float32) / 255.0
    scale = max(1.0, resolution / 1024.0)
    img = Image.fromarray(np.clip(values * 255.0, 0, 255).astype(np.uint8), "L")
    blurred = np.asarray(img.filter(ImageFilter.GaussianBlur(radius=3.2 * scale)), dtype=np.float32) / 255.0
    broad = np.asarray(img.filter(ImageFilter.GaussianBlur(radius=14.0 * scale)), dtype=np.float32) / 255.0
    cavity = np.clip(values - blurred, -0.4, 0.4)
    macro = np.clip(values - broad, -0.4, 0.4)
    ao = np.clip(0.88 + cavity * 2.4 + macro * 0.9 + (values - 0.5) * 0.10, 0.42, 1.0)
    return ao


def bake_spec(spec: WallSpec, material: bpy.types.Material, resolution: int, work: Path) -> list[float]:
    work.mkdir(parents=True, exist_ok=True)
    plane = bpy.data.objects[f"Bake_{spec.key}"]
    plane.data.materials.clear()
    plane.data.materials.append(material)
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    sockets = json.loads(material["_bake_sockets"])
    color_source = nodes[sockets["color"]].outputs[0]
    rough_source = nodes[sockets["rough"]].outputs[0]
    height_source = nodes[sockets["height"]].outputs[0]

    albedo = bake_to_png(material, plane, "EMIT", work / f"{spec.key}_albedo.png",
                         resolution, lambda emission: links.new(color_source, emission.inputs["Color"]))
    normal = bake_to_png(material, plane, "NORMAL", work / f"{spec.key}_normal.png", resolution)
    rough_img = bake_to_png(material, plane, "EMIT", work / f"{spec.key}_rough.png",
                            resolution, lambda emission: links.new(rough_source, emission.inputs["Color"]))
    height_img = bake_to_png(material, plane, "EMIT", work / f"{spec.key}_height.png",
                             resolution, lambda emission: links.new(height_source, emission.inputs["Color"]))

    ao = derive_ao(height_img, resolution)
    rough = np.asarray(rough_img.convert("L"), dtype=np.float32) / 255.0
    height = np.asarray(height_img.convert("L"), dtype=np.float32) / 255.0
    orm = np.stack([ao, rough, height], axis=-1)
    orm_img = Image.fromarray(np.clip(orm * 255.0, 0, 255).astype(np.uint8), "RGB")

    arr = np.asarray(albedo, dtype=np.float32) / 255.0
    linear = np.where(arr <= 0.04045, arr / 12.92, ((arr + 0.055) / 1.055) ** 2.4)
    mean_linear = [float(v) for v in linear.mean(axis=(0, 1))]

    OUT.mkdir(parents=True, exist_ok=True)
    albedo.save(OUT / f"{spec.key}_albedo.jpg", quality=94, subsampling=0, optimize=True)
    orm_img.save(OUT / f"{spec.key}_orm.jpg", quality=95, subsampling=0, optimize=True)
    normal.save(OUT / f"{spec.key}_normal.png", optimize=True)
    print(f"[ExteriorWall] baked {spec.key} {resolution}px "
          f"mean_linear={[round(v, 3) for v in mean_linear]} "
          f"rough={rough.mean():.2f} ao={ao.mean():.2f}", flush=True)
    return mean_linear


def write_blend(materials: list[bpy.types.Material], path: Path) -> None:
    for obj in list(bpy.data.objects):
        if obj.name.startswith("Bake_"):
            mesh = obj.data
            bpy.data.objects.remove(obj, do_unlink=True)
            if mesh is not None and mesh.users == 0:
                bpy.data.meshes.remove(mesh)
    bpy.context.preferences.filepaths.save_version = 0
    for material in materials:
        if "_bake_sockets" in material:
            del material["_bake_sockets"]
        for node in list(material.node_tree.nodes):
            if node.name.startswith("__Bake"):
                material.node_tree.nodes.remove(node)
    for material in materials:
        material["library_version"] = 3

    collection = bpy.data.collections.new("Swiss Procedural Showcase")
    bpy.context.scene.collection.children.link(collection)
    neutral = bpy.data.materials.new("HX_Display_Plinth")
    neutral.use_nodes = True
    neutral.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.045, 0.052, 0.062, 1.0)
    neutral.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.72
    label_mat = bpy.data.materials.new("HX_Display_Label")
    label_mat.use_nodes = True
    label_mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.85, 0.88, 0.92, 1.0)

    for index, (spec, material) in enumerate(zip(SPECS, materials)):
        col, row = index % 4, index // 4
        cx, cz = (col - 1.5) * 3.25, (0.5 - row) * 3.5
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        for vert in bm.verts:
            vert.co = Vector((vert.co.x * 2.45, vert.co.y * 0.42, vert.co.z * 2.05))
        uv_layer = bm.loops.layers.uv.new("UVMap")
        for face in bm.faces:
            face.normal_update()
            nx, ny, nz = abs(face.normal.x), abs(face.normal.y), abs(face.normal.z)
            for loop in face.loops:
                co = loop.vert.co
                if nx >= ny and nx >= nz:
                    uv = (co.y / spec.tile_size, co.z / spec.tile_size)
                elif ny >= nx and ny >= nz:
                    uv = (co.x / spec.tile_size, co.z / spec.tile_size)
                else:
                    uv = (co.x / spec.tile_size, co.y / spec.tile_size)
                loop[uv_layer].uv = uv
        mesh = bpy.data.meshes.new(f"Sample_{spec.key}")
        bm.to_mesh(mesh)
        bm.free()
        panel = bpy.data.objects.new(f"Sample_{spec.key}", mesh)
        panel.location = (cx, 0.0, cz)
        collection.objects.link(panel)
        panel.data.materials.append(material)
        bevel = panel.modifiers.new("Edge Bevel", "BEVEL")
        bevel.width = 0.035
        bevel.segments = 3

        bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, radius=0.38,
                                             location=(cx + 0.78, -0.36, cz - 0.62))
        sphere = bpy.context.active_object
        sphere.name = f"Sphere_{spec.key}"
        for old in list(sphere.users_collection):
            old.objects.unlink(sphere)
        collection.objects.link(sphere)
        for poly in sphere.data.polygons:
            poly.use_smooth = True
        uv_layer = sphere.data.uv_layers.active
        for poly in sphere.data.polygons:
            for li in poly.loop_indices:
                uv_layer.data[li].uv = (
                    uv_layer.data[li].uv[0] * (2.0 * math.pi * 0.38 / spec.tile_size),
                    uv_layer.data[li].uv[1] * (math.pi * 0.38 / spec.tile_size),
                )
        sphere.data.materials.append(material)

        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(cx, 0.05, cz - 1.10))
        plinth = bpy.context.active_object
        plinth.name = f"Plinth_{spec.key}"
        plinth.scale = (2.55, 0.72, 0.12)
        for old in list(plinth.users_collection):
            old.objects.unlink(plinth)
        collection.objects.link(plinth)
        plinth.data.materials.append(neutral)
        for old in list(bpy.context.scene.collection.objects):
            if old == plinth:
                bpy.context.scene.collection.objects.unlink(plinth)

        text_curve = bpy.data.curves.new(f"Label_{spec.key}", "FONT")
        text_curve.body = f"{index}: {spec.label}\nTile {spec.tile_size:.1f} m"
        text_curve.size = 0.17
        text_curve.align_x = "CENTER"
        text_obj = bpy.data.objects.new(f"Label_{spec.key}", text_curve)
        text_obj.location = (cx, -0.44, cz - 1.36)
        text_obj.rotation_euler = (math.radians(90.0), 0.0, 0.0)
        text_obj.data.materials.append(label_mat)
        collection.objects.link(text_obj)

    scene = bpy.context.scene
    world = bpy.data.worlds.new("Library Studio Sky")
    world.use_nodes = True
    sky = world.node_tree.nodes.new("ShaderNodeTexSky")
    sky.sky_type = "NISHITA"
    sky.sun_elevation = math.radians(28.0)
    sky.sun_rotation = math.radians(135.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.32
    world.node_tree.links.new(sky.outputs["Color"], world.node_tree.nodes["Background"].inputs["Color"])
    scene.world = world

    for name, location, energy, size, color in (
        ("Key Softbox", (-5.0, -7.0, 7.5), 1900.0, 5.0, (1.0, 0.90, 0.80)),
        ("Rim Softbox", (6.0, -2.0, 5.0), 1200.0, 4.0, (0.72, 0.84, 1.0)),
    ):
        light_data = bpy.data.lights.new(name, "AREA")
        light_data.energy = energy
        light_data.shape = "DISK"
        light_data.size = size
        light_data.color = color
        light = bpy.data.objects.new(name, light_data)
        light.location = location
        direction = Vector((0.0, 0.0, 0.0)) - light.location
        light.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        collection.objects.link(light)

    camera_data = bpy.data.cameras.new("Library Camera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 14.2
    camera = bpy.data.objects.new("Library Camera", camera_data)
    camera.location = (0.0, -19.0, 0.9)
    camera.rotation_euler = (Vector((0.0, 0.0, 0.0)) - camera.location).to_track_quat("-Z", "Y").to_euler()
    collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 64
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.render.resolution_x = 1920
    scene.render.resolution_y = 1080

    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(path), check_existing=False)
    print(f"[ExteriorWall] saved {path}", flush=True)


def build_baked_material(spec: WallSpec) -> bpy.types.Material:
    material = bpy.data.materials.new("Preview_" + spec.key)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Specular IOR Level"].default_value = 0.34
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    uv = nodes.new("ShaderNodeTexCoord")
    mapping = nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (3.0 / spec.tile_size, 3.0 / spec.tile_size, 1.0)
    links.new(uv.outputs["UV"], mapping.inputs["Vector"])

    albedo_tex = nodes.new("ShaderNodeTexImage")
    albedo_tex.image = bpy.data.images.load(str(OUT / f"{spec.key}_albedo.jpg"), check_existing=True)
    links.new(mapping.outputs["Vector"], albedo_tex.inputs["Vector"])
    links.new(albedo_tex.outputs["Color"], bsdf.inputs["Base Color"])

    orm_tex = nodes.new("ShaderNodeTexImage")
    orm_tex.image = bpy.data.images.load(str(OUT / f"{spec.key}_orm.jpg"), check_existing=True)
    orm_tex.image.colorspace_settings.name = "Non-Color"
    links.new(mapping.outputs["Vector"], orm_tex.inputs["Vector"])
    sep = nodes.new("ShaderNodeSeparateColor")
    links.new(orm_tex.outputs["Color"], sep.inputs["Color"])
    links.new(sep.outputs["Green"], bsdf.inputs["Roughness"])
    ao_mix = nodes.new("ShaderNodeMixRGB")
    ao_mix.name = "AO Cavity Balance"
    ao_mix.blend_type = "MULTIPLY"
    ao_mix.inputs[0].default_value = 0.55
    links.new(albedo_tex.outputs["Color"], ao_mix.inputs[1])
    links.new(sep.outputs["Red"], ao_mix.inputs[2])
    links.new(ao_mix.outputs["Color"], bsdf.inputs["Base Color"])

    normal_tex = nodes.new("ShaderNodeTexImage")
    normal_tex.image = bpy.data.images.load(str(OUT / f"{spec.key}_normal.png"), check_existing=True)
    normal_tex.image.colorspace_settings.name = "Non-Color"
    links.new(mapping.outputs["Vector"], normal_tex.inputs["Vector"])
    nm = nodes.new("ShaderNodeNormalMap")
    nm.inputs["Strength"].default_value = 0.95
    links.new(normal_tex.outputs["Color"], nm.inputs["Color"])
    links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return material


def render_preview() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1800
    scene.render.resolution_y = 1080
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("PreviewSky")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.36, 0.43, 0.52, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.55
    scene.world = world

    materials = [build_baked_material(spec) for spec in SPECS]
    for index, (spec, material) in enumerate(zip(SPECS, materials)):
        col = index % 4
        row = index // 4
        x = (col - 1.5) * 3.35
        z = (0.5 - row) * 3.75
        bpy.ops.mesh.primitive_plane_add(size=3.0, location=(x, 0.0, z),
                                         rotation=(math.radians(90.0), 0.0, 0.0))
        panel = bpy.context.active_object
        panel.name = f"WallPanel_{spec.key}"
        panel.data.materials.append(material)

        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(x, 0.22, z - 1.56))
        plinth = bpy.context.active_object
        plinth.scale = (3.04, 0.42, 0.10)
        bevel = plinth.modifiers.new("Bevel", "BEVEL")
        bevel.width = 0.02
        bevel.segments = 2
        plinth.data.materials.append(materials[2])

        bpy.ops.object.text_add(location=(x - 1.42, -0.05, z + 1.66), rotation=(math.radians(90.0), 0.0, 0.0))
        text = bpy.context.active_object
        text.data.body = f"{index}: {spec.label}"
        text.data.size = 0.17
        text.data.extrude = 0.002

    bpy.ops.mesh.primitive_plane_add(size=30.0, location=(0.0, 4.0, -3.72))
    ground = bpy.context.active_object
    ground_mat = bpy.data.materials.new("Ground")
    ground_mat.use_nodes = True
    ground_mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.22, 0.23, 0.24, 1.0)
    ground_mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    ground.data.materials.append(ground_mat)

    bpy.ops.object.light_add(type="AREA", location=(-4.5, -6.0, 6.5))
    key = bpy.context.active_object
    key.data.energy = 1500.0
    key.data.size = 5.0
    key.data.color = (1.0, 0.93, 0.82)
    key.rotation_euler = (math.radians(36.0), 0.0, math.radians(-28.0))

    bpy.ops.object.light_add(type="AREA", location=(6.0, -5.0, 2.0))
    fill = bpy.context.active_object
    fill.data.energy = 700.0
    fill.data.size = 6.0
    fill.rotation_euler = (math.radians(72.0), 0.0, math.radians(38.0))

    bpy.ops.object.light_add(type="SUN", location=(0, -4, 6))
    sun = bpy.context.active_object
    sun.data.energy = 1.6
    sun.data.angle = math.radians(4.0)
    sun.rotation_euler = (math.radians(52.0), 0.0, math.radians(-32.0))

    bpy.ops.object.camera_add(location=(0.0, -17.5, 0.25))
    camera = bpy.context.active_object
    target = bpy.data.objects.new("CamTarget", None)
    bpy.context.collection.objects.link(target)
    target.location = (0.0, 0.0, 0.05)
    constraint = camera.constraints.new(type="TRACK_TO")
    constraint.target = target
    constraint.track_axis = "TRACK_NEGATIVE_Z"
    constraint.up_axis = "UP_Y"
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 15.5
    scene.camera = camera

    PREVIEW_PATH.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(PREVIEW_PATH)
    bpy.ops.render.render(write_still=True)
    print(f"[ExteriorWall] preview rendered to {PREVIEW_PATH}", flush=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--resolution", type=int, default=DEFAULT_RES)
    parser.add_argument("--only", default="", help="Comma-separated subset by key")
    parser.add_argument("--skip-preview", action="store_true")
    args = parser.parse_args()
    resolution = max(256, min(2048, args.resolution))
    wanted = {part.strip() for part in args.only.split(",") if part.strip()}
    OUT.mkdir(parents=True, exist_ok=True)

    setup_scene(resolution)
    materials: list[bpy.types.Material] = []
    for spec in SPECS:
        material, _ = create_procedural_material(spec)
        materials.append(material)
    add_bake_planes()

    selected = [spec for spec in SPECS if not wanted or spec.key in wanted]
    work = ROOT / ".tmp-wall-materials"
    means: dict[str, list[float]] = {}
    for spec, material in zip(SPECS, materials):
        if spec in selected:
            means[spec.key] = bake_spec(spec, material, resolution, work)
        else:
            existing = Image.open(OUT / f"{spec.key}_albedo.jpg").convert("RGB")
            arr = np.asarray(existing, dtype=np.float32) / 255.0
            lin = np.where(arr <= 0.04045, arr / 12.92, ((arr + 0.055) / 1.055) ** 2.4)
            means[spec.key] = [float(v) for v in lin.mean(axis=(0, 1))]

    write_blend(materials, ART_OUT / BLEND_NAME)
    shutil.rmtree(work, ignore_errors=True)

    manifest = {
        "version": 3,
        "resolution": resolution,
        "authoring": "Blender 4.2 procedural node graphs (Cycles CPU bake)",
        "blend_file": f"art_sources/exterior_wall/{BLEND_NAME}",
        "layers": [
            {
                "layer": index,
                "key": spec.key,
                "label": spec.label,
                "tile_size": spec.tile_size,
                "tile_size_xy": [spec.tile_size, spec.tile_size],
                "mean_linear": [round(v, 5) for v in means[spec.key]],
            }
            for index, spec in enumerate(SPECS)
        ],
    }
    (OUT / MANIFEST_NAME).write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"[ExteriorWall] wrote manifest {OUT / MANIFEST_NAME}", flush=True)

    if not args.skip_preview and not wanted:
        render_preview()
    return 0


if __name__ == "__main__":
    sys.exit(main())
