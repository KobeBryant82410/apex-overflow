"""Curated CC0 PBR scans from ambientCG for the Horizons material library.

Physical tile dimensions are in metres. Where ambientCG reports dimensionX/Y in
centimetres we convert them; zero-sized API entries use a calibrated override.
"""

from __future__ import annotations


ASSETS = [
    {
        "key": "painted_white_brick", "asset_id": "Bricks060", "title": "Painted White Brick",
        "category": "Masonry", "size": (1.05, 1.05), "normal": 0.85, "coat": 0.0, "height_m": 0.012,
        "use": "Painted courtyard and urban infill masonry",
    },
    {
        "key": "buff_yellow_brick", "asset_id": "Bricks053", "title": "Buff Yellow Brick",
        "category": "Masonry", "size": (1.30, 1.30), "normal": 0.95, "coat": 0.0, "height_m": 0.014,
        "use": "Zurich residential and perimeter block brickwork",
    },
    {
        "key": "grey_clinker_brick", "asset_id": "Bricks061", "title": "Grey Clinker Brick",
        "category": "Masonry", "size": (1.05, 1.05), "normal": 0.95, "coat": 0.0, "height_m": 0.014,
        "use": "Cool grey clinker and industrial facade masonry",
    },
    {
        "key": "peeling_limewash", "asset_id": "PaintedPlaster016", "title": "Peeling Historic Plaster",
        "category": "Plaster & Concrete", "size": (2.40, 2.40), "normal": 1.05, "coat": 0.0, "height_m": 0.016,
        "use": "Weathered lime render with exposed undercoat",
    },
    {
        "key": "smooth_pale_concrete", "asset_id": "Concrete034", "title": "Smooth Pale Concrete",
        "category": "Plaster & Concrete", "size": (1.10, 0.55), "normal": 0.65, "coat": 0.0, "height_m": 0.007,
        "use": "Precast pale concrete wall panels",
    },
    {
        "key": "aged_square_ceramic", "asset_id": "Tiles141", "title": "Aged Square Ceramic Tile",
        "category": "Ceramic", "size": (2.00, 2.00), "normal": 0.72, "coat": 0.18, "height_m": 0.006,
        "use": "Satin glazed large-format tile cladding",
    },
    {
        "key": "glossy_cream_tile", "asset_id": "Tiles010", "title": "Glossy Cream Glazed Tile",
        "category": "Ceramic", "size": (1.50, 1.50), "normal": 0.78, "coat": 0.38, "height_m": 0.007,
        "use": "Glazed shopfront and arcade tilework",
    },
    {
        "key": "dark_corrugated_steel", "asset_id": "CorrugatedSteel009", "title": "Dark Corrugated Steel",
        "category": "Metal", "size": (2.00, 1.00), "normal": 0.90, "coat": 0.0, "height_m": 0.012,
        "use": "Industrial corrugated steel cladding and shutters",
    },
    {
        "key": "satin_brushed_metal", "asset_id": "Metal032", "title": "Satin Brushed Aluminium",
        "category": "Metal", "size": (1.00, 1.00), "normal": 0.45, "coat": 0.0, "height_m": 0.002,
        "use": "Brushed aluminium trim, equipment and panels",
    },
    {
        "key": "aged_blackened_metal", "asset_id": "Metal063", "title": "Aged Blackened Steel",
        "category": "Metal", "size": (1.00, 1.00), "normal": 0.55, "coat": 0.08, "height_m": 0.003,
        "use": "Darkened steel frames, railings and machinery",
    },
    {
        "key": "natural_oak_grain", "asset_id": "Wood049", "title": "Natural Oak Grain",
        "category": "Wood", "size": (0.80, 0.80), "normal": 0.65, "coat": 0.12, "height_m": 0.003,
        "use": "Joinery, furniture and interior timber",
    },
    {
        "key": "weathered_wood_planks", "asset_id": "Planks037A", "title": "Weathered Timber Planks",
        "category": "Wood", "size": (1.80, 1.80), "normal": 1.0, "coat": 0.0, "height_m": 0.012,
        "use": "Weathered exterior boarding and timber decks",
    },
    {
        "key": "dark_clay_roof_tiles", "asset_id": "RoofingTiles013A", "title": "Dark Clay Roof Tiles",
        "category": "Roofing", "size": (2.90, 2.90), "normal": 1.05, "coat": 0.04, "height_m": 0.028,
        "use": "Curved clay beaver-tail roof covering",
    },
    {
        "key": "terracotta_clay_roof", "asset_id": "RoofingTiles011A", "title": "Terracotta Clay Roof",
        "category": "Roofing", "size": (2.90, 2.90), "normal": 1.05, "coat": 0.05, "height_m": 0.028,
        "use": "Warm terracotta beaver-tail roof tiles",
    },
    {
        "key": "alpine_slate_roof", "asset_id": "RoofingTiles003", "title": "Alpine Slate Roof",
        "category": "Roofing", "size": (2.20, 2.20), "normal": 1.0, "coat": 0.0, "height_m": 0.020,
        "use": "Grey slate roof courses for Swiss pitched roofs",
    },
    {
        "key": "modern_granite_paving", "asset_id": "PavingStones136", "title": "Modern Granite Paving",
        "category": "Paving", "size": (2.40, 2.40), "normal": 0.90, "coat": 0.0, "height_m": 0.012,
        "use": "Large-format urban footway and plaza slabs",
    },
    {
        "key": "historic_fan_cobble", "asset_id": "PavingStones151", "title": "Historic Fan Cobblestone",
        "category": "Paving", "size": (5.40, 5.40), "normal": 1.10, "coat": 0.0, "height_m": 0.026,
        "use": "European fan-pattern cobblestone squares",
    },
]


RUNTIME_FACADES = [
    # (catalog key, shader key, source physical tile size override)
    ("painted_white_brick", "white_brick", None),
    ("buff_yellow_brick", "buff_brick", None),
    ("smooth_pale_concrete", "pale_concrete", None),
    ("glossy_cream_tile", "cream_tile", None),
]

RUNTIME_ROOFS = ["terracotta_clay_roof", "dark_clay_roof_tiles", "alpine_slate_roof"]
