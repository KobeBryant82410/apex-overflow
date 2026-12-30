# Third-Party Notices

> Windows 原生版 `Horizons-v1.0-win64.zip` 的运行资源位于 `release/godot/assets/`。文中 `engine/assets/` 指同一批资源在源码工程中的临时暂存位置；`engine/` 本身只跟踪代码、场景与配置。涉及 `public/`、`src/`、`.collab/` 的条目用于历史溯源。

## 香港世界地图及工坊 / Hong Kong circuit and workshop

© The Government of the Hong Kong Special Administrative Region. The Government and the relevant organisations retain their intellectual property rights in the source data and copies. Data supplied by the Lands Department, Transport Department and Civil Engineering and Development Department via [DATA.GOV.HK](https://data.gov.hk/), [Open3Dhk](https://3d.map.gov.hk/) and the [CSDI Portal](https://portal.csdi.gov.hk/). Retain these acknowledgements with copies. [DATA.GOV.HK Terms and Conditions](https://data.gov.hk/en/terms-and-conditions)

- **Map from Lands Department. Aerial Photograph from Lands Department.** The Victoria Harbour circuit uses 6,705 reference models obtained from the public Open3Dhk Download API: 6,614 are merged without photographic textures and 91 retain their source textures. The workshop uses selected landmark models from sheets `11-SW-9A` and `11-SW-4D`. The importer translates HK80 coordinates to the local game origin and updates texture format metadata. Original glTF mesh buffers and textures are retained for the textured models. For closed-course clearance and grounding, 68 models were shifted or narrowed along the facade normal, and lower-support geometry was supplemented beneath 398 elevated components. Facade shading, neon sign geometry, racing surfaces, water, railings, windows and street furniture are game adaptations; the original files are not altered. The Open3Dhk Download API conditions specify the Lands Department logo and copyright notice for Map API use in map applications. [3D Visualisation Map (Individualised models)](https://data.gov.hk/en-data/dataset/hk-landsd-openmap-3d-visualisation-map-individualised-models) · [Open3Dhk Download API and conditions](https://3d.map.gov.hk/mapviewer/app/download-api?l=en-US)
- **© OpenStreetMap contributors — workshop district, base streets and public realm**. Building outlines, streets, parks and shoreline in `workshop/district.bin` were selected, projected into local coordinates and adapted for race clearance. The circuit derives its pavement, waterfront edge, base parks and street layout from that database; new paving, benches and lighting are procedural game content. The resulting database `assets/models/hongkong/workshop/district.bin` is included under the Open Database License 1.0. [Geofabrik Hong Kong extract](https://download.geofabrik.de/asia/china/hong-kong.html) · [OpenStreetMap copyright](https://www.openstreetmap.org/copyright) · [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) · [Conversion script](tools/02_maps/hongkong/workshop/hongkong_district.py)
- **Transport Department.** The circuit and Hong Kong workshop routes adapt road centre lines from the [Road Network (2nd Generation)](https://data.gov.hk/en-data/dataset/hk-td-tis_15-road-network-v2), [CENTERLINE.kmz](https://static.data.gov.hk/td/road-network-v2/CENTERLINE.kmz). The game selects, joins and smooths road segments for closed-course racing. Route adjustments, racing surfaces, tunnel interiors and checkpoint placements are game adaptations. The data are supplied as is. The Government provides no warranty of accuracy, completeness or suitability for navigation.
- **Lands Department and Civil Engineering and Development Department — world map.** The circuit adapts the Lands Department's [5 m Digital Terrain Model](https://data.gov.hk/en-data/dataset/hk-landsd-openmap-5m-grid-dtm) and Open3Dhk terrain and infrastructure meshes, supplemented where available by the Civil Engineering and Development Department's [LiDAR Data](https://data.gov.hk/en-data/dataset/hk-cedd-csu-lidar) (2020 digital terrain model). The road profile is smoothed and tunnel depths are designed for gameplay, not survey measurements. Photogrammetry studies use the Lands Department's [3D Visualisation Map (Tile-based models)](https://data.gov.hk/en-data/dataset/hk-landsd-openmap-3d-visualisation-map-tile-based-models).

## 日内瓦湖岸环线 / Geneva

The Geneva map uses procedural building geometry together with Blender-baked and ambientCG CC0 PBR facade and roof textures (see the ambientCG section below). Supporting geographic layers were adapted from
[emmanpi/slop-geneva, revision 94f8819](https://github.com/emmanpi/slop-geneva/tree/94f8819bc6c75e99938b831f8d5fde7e1db13457).
The upstream software uses the [MIT license](https://github.com/emmanpi/slop-geneva/blob/94f8819bc6c75e99938b831f8d5fde7e1db13457/LICENSE).
No photogrammetry mesh, orthophoto, water mask or photo texture from that upstream project is redistributed. The following credits and terms apply to the geographic data.

- **© OpenStreetMap contributors**. Roads, water and building outlines are derived from OpenStreetMap. The adapted database `district.bin` is available under the [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/). The game includes the database in its assets directory. The source inputs, filtering, geometry edits and binary layout are documented in [the rebuild script](tools/02_maps/switzerland/build_geneva.py). [OpenStreetMap copyright](https://www.openstreetmap.org/copyright)
- **SITG, État de Genève, OCAN**. Inventaire cantonal des arbres isolés. We selected tree locations along the circuit, adjusted heights and instantiated game vegetation there. [Tree inventory](https://opendata.swiss/en/dataset/inventaire-cantonal-des-arbres-isoles)
- **SITG, État de Genève**. The surveyed street surfaces, islands and road markings use CAD_DOMROUTIER_OBJETS_NIV0, OTC_MARQUAGE_LIGNE and OTC_MARQUAGE_SURFACE. The game uses the upstream binary extracts for the Geneva city centre. [Street surveys](https://github.com/emmanpi/slop-geneva/blob/94f8819bc6c75e99938b831f8d5fde7e1db13457/tools/fetch-sitg-roadway.mjs)
- **OFS, Registre fédéral des bâtiments et des logements (RegBL), canton de Genève**. The upstream facade palette combines building age, type and storeys from RegBL with numeric facade archetypes derived from SITG Photomaillage 3D 2019. Only those non-image parameters are used to drive procedural geometry and shaders. [Federal register](https://www.housing-stat.ch/) · [Facade processing](https://github.com/emmanpi/slop-geneva/blob/94f8819bc6c75e99938b831f8d5fde7e1db13457/tools/build-geneva-facades.mjs)
- **© swisstopo**. Surrounding relief uses two resampled swissALTIRegio grids. Building height and roof data use swissBUILDINGS3D 3.0. The circuit uses local Swiss LV95 coordinates. Ground surfaces are procedural and no SWISSIMAGE orthophoto is bundled; facade and roof textures come from the Blender-baked and ambientCG CC0 materials listed below. [swisstopo open government data terms](https://www.swisstopo.admin.ch/en/terms-of-use-free-geodata-and-geoservices)

## ambientCG — CC0-1.0 PBR 材质

The unified material library adds 17 CC0 1.0 PBR material sets from [ambientCG](https://ambientcg.com/) (1K JPG color, OpenGL normal, roughness, ambient occlusion, displacement/height and metallic where available). CC0 1.0 is a public-domain dedication for commercial and non-commercial use without attribution; source URLs, asset IDs and SHA-256 hashes are retained in `art_sources/material_library/sources.json`. License terms: https://ambientcg.com/license

Runtime copies are redistributed in `release/godot/assets/materials/pbr_library/` (all 17 sets, packed into Godot ORM JPGs), `release/godot/assets/materials/exterior_wall/` (4 facade sets) and `release/godot/assets/materials/roof/` (3 roof sets). Full maps and Blender assets are in `art_sources/material_library/`.

| Material | Asset ID | Source page | Used in runtime |
| --- | --- | --- | --- |
| Painted White Brick | Bricks060 | https://ambientcg.com/a/Bricks060 | `pbr_library` + exterior wall layer 8 |
| Buff Yellow Brick | Bricks053 | https://ambientcg.com/a/Bricks053 | `pbr_library` + exterior wall layer 9 |
| Grey Clinker Brick | Bricks061 | https://ambientcg.com/a/Bricks061 | `pbr_library` |
| Peeling Historic Plaster | PaintedPlaster016 | https://ambientcg.com/a/PaintedPlaster016 | `pbr_library` |
| Smooth Pale Concrete | Concrete034 | https://ambientcg.com/a/Concrete034 | `pbr_library` + exterior wall layer 10 |
| Aged Square Ceramic Tile | Tiles141 | https://ambientcg.com/a/Tiles141 | `pbr_library` |
| Glossy Cream Glazed Tile | Tiles010 | https://ambientcg.com/a/Tiles010 | `pbr_library` + exterior wall layer 11 |
| Dark Corrugated Steel | CorrugatedSteel009 | https://ambientcg.com/a/CorrugatedSteel009 | `pbr_library` |
| Satin Brushed Aluminium | Metal032 | https://ambientcg.com/a/Metal032 | `pbr_library` |
| Aged Blackened Steel | Metal063 | https://ambientcg.com/a/Metal063 | `pbr_library` |
| Natural Oak Grain | Wood049 | https://ambientcg.com/a/Wood049 | `pbr_library` |
| Weathered Timber Planks | Planks037A | https://ambientcg.com/a/Planks037A | `pbr_library` |
| Dark Clay Roof Tiles | RoofingTiles013A | https://ambientcg.com/a/RoofingTiles013A | `pbr_library` + roof layer 1 |
| Terracotta Clay Roof | RoofingTiles011A | https://ambientcg.com/a/RoofingTiles011A | `pbr_library` + roof layer 0 |
| Alpine Slate Roof | RoofingTiles003 | https://ambientcg.com/a/RoofingTiles003 | `pbr_library` + roof layer 2 |
| Modern Granite Paving | PavingStones136 | https://ambientcg.com/a/PavingStones136 | `pbr_library` |
| Historic Fan Cobblestone | PavingStones151 | https://ambientcg.com/a/PavingStones151 | `pbr_library` |

## 大厅目的地背景 / Lobby destination backdrops

- `engine/assets/ui/lobby/geneva.jpg` — Geneva lakeside backdrop retained from the project's earlier lobby UI.
- `engine/assets/ui/lobby/hongkong.jpg` — Victoria Harbour panorama supplied by the project owner for the Hong Kong destination preview.
- `engine/assets/ui/lobby/zurich.jpg` — Zurich Limmat panorama from Quaibrücke (*Zürich view Quaibrücke 20200702*), downloaded from [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Z%C3%BCrich_view_Quaibr%C3%BCcke_20200702.jpg), photograph by **Daniel Kraft**, licensed under [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/). Adapted by resizing to 2560×1331 JPEG; the adapted image is shared under the same CC BY-SA 3.0 license.

## 历史网页工程依赖（不随 Godot 原生包分发）

- **three.js** r180 — MIT — https://github.com/mrdoob/three.js
  (`node_modules/three/LICENSE`; bundled into the Vite application chunks).
- **Rapier3D Compatibility** — Apache-2.0 — https://github.com/dimforge/rapier.js
  (`node_modules/@dimforge/rapier3d-compat/LICENSE`; bundled WebAssembly physics).
- **Barlow / Barlow Condensed** — SIL Open Font License 1.1 —
  https://github.com/google/fonts/tree/main/ofl/barlow and
  https://github.com/google/fonts/tree/main/ofl/barlowcondensed
  (packaged locally through `@fontsource/barlow` and `@fontsource/barlow-condensed`).
- **Draco decoder** — Apache-2.0 — https://github.com/google/draco
  (`public/draco/*`; used for `KHR_draco_mesh_compression` models).
- **Vite** — MIT — https://github.com/vitejs/vite (development/build tool only,
  not embedded in the game runtime).

## three.js example model — Ferrari 458 Italia (CC-BY-4.0)

- Asset: 历史网页 `public/models/ferrari.glb`；Godot 原生包使用
  `engine/assets/models/ferrari_decoded.glb`（**Ferrari 458 Italia**，
  实测 358,788 三角面），作为 `apex-gt` 的完整高模视觉。
- Author: **vicent091036** (as credited by the three.js project).
- Upstream file: https://github.com/mrdoob/three.js/blob/dev/examples/models/gltf/ferrari.glb
- Original source: https://sketchfab.com/3d-models/ferrari-458-italia-57bf6cc56931426e87494f554df1dab6
- License: **Creative Commons Attribution 4.0 International (CC-BY-4.0)** —
  https://creativecommons.org/licenses/by/4.0/legalcode (three.js asset-license
  tracking issue https://github.com/mrdoob/three.js/issues/23089 records the
  upstream CC-BY-4.0 external license).
- Changes in this project: orientation/normalization for the game's forward
  axis, runtime physical-paint livery materials, wheel extraction and visual
  scale matched to the `apex-gt` physics dimensions. Geometry is kept as the
  original Draco-compressed asset; when the GLB is unavailable an original
  procedural GT fallback is used.

## Poly Haven — sky HDRIs (CC0-1.0)

The four 4K Pure Sky HDRIs in `engine/assets/sky/` are redistributed under Poly Haven's
CC0-1.0 dedication (https://polyhaven.com/license):
`kloofendal_48d_partly_cloudy_puresky_1k.hdr`,
`kloofendal_overcast_puresky_1k.hdr`, `qwantani_night_puresky_1k.hdr` and
`qwantani_sunset_puresky_1k.hdr` (4K variants use the same asset IDs and `_4k.hdr`
suffix). Source pages follow the Poly Haven pattern
`https://polyhaven.com/a/<id>`; CC0 does not require attribution, but names and
URLs are retained here for provenance.

## @dgreenheck/ez-tree

- Source: https://github.com/dgreenheck/ez-tree
- Package: `@dgreenheck/ez-tree@1.1.0`
- License: MIT
- Copyright (c) 2024 Daniel Greenheck

```text
MIT License

Copyright (c) 2024 Daniel Greenheck

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The package bundles tree bark and leaf textures. Upstream lists their sources:

- Birch bark: https://www.texturecan.com/details/221/
- Pine bark: https://www.texturecan.com/details/588/
- Oak bark: https://polyhaven.com/a/bark_brown_02 (Poly Haven, CC0)
- Willow bark: https://polyhaven.com/a/bark_willow_02 (Poly Haven, CC0)
- Leaf atlases: `ash_color.png`, `aspen_color.png`, `oak_color.png`, `pine_color.png` from the upstream `@dgreenheck/ez-tree` package.

`src/world/EzTreeKit.js` adapts the upstream generator to Apex Overflow's
normalized instanced vegetation batches while preserving the upstream license.

## Poly Haven — native high-poly plants (CC0-1.0)

The following 2K glTF + PBR texture sets are redistributed unmodified as geometry
and textures from Poly Haven under the **CC0-1.0** public-domain dedication
(https://polyhaven.com/license). Attribution is not required by CC0, but sources
and authors are retained here and in each asset's `asset.json`.

- `shrub_01` — Rico Cilliers — https://polyhaven.com/a/shrub_01
- `shrub_02` — Rico Cilliers — https://polyhaven.com/a/shrub_02
- `searsia_lucida` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/searsia_lucida
- `searsia_burchellii` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/searsia_burchellii
- `didelta_spinosa` — Jenelle van Heerden — https://polyhaven.com/a/didelta_spinosa
- `othonna_cerarioides` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/othonna_cerarioides
- `leipoldtia_schultzei` — Jenelle van Heerden — https://polyhaven.com/a/leipoldtia_schultzei
- `nettle_plant` — Rob Tuytel, Rico Cilliers — https://polyhaven.com/a/nettle_plant
- `fern_02` — Rob Tuytel, Rico Cilliers — https://polyhaven.com/a/fern_02
- `wild_rooibos_bush` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/wild_rooibos_bush
- `quiver_tree_01` — James Ray Cock, Dario Barresi, Rico Cilliers — https://polyhaven.com/a/quiver_tree_01
- `quiver_tree_02` — Dario Barresi, Rico Cilliers — https://polyhaven.com/a/quiver_tree_02
- `cheiridopsis_succulent` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/cheiridopsis_succulent
- `flower_ursinia` — Jenelle van Heerden, Rico Cilliers — https://polyhaven.com/a/flower_ursinia
- `flower_gazania` — James Ray Cock, Jenelle van Heerden — https://polyhaven.com/a/flower_gazania

Current native copies live under `engine/assets/nature/plants/<id>/`.
Historical web source files lived in `public/models/nature/plants/<id>/` (`<id>_2k.gltf`,
`<id>.bin`, 2K diffuse/normal/ARM textures, and `asset.json`). `src/world/HighPolyNatureKit.js`
only normalizes scale/pivot, splits already-separated plants into instanced variants,
prunes sparse seedlings / unflowered growth-stage variants from multi-variant sets
via `keepVariants`, and upgrades the materials to `MeshStandardMaterial` with
alpha-to-coverage for masked leaves. No decimation, texture downscaling, or card
replacement is applied to the retained native meshes.

The source tree also retains three evaluated Poly Haven candidates that are not
loaded at runtime (`HighPolyNatureKit.getHighPolyNatureKinds()` excludes them):
`celandine_01` — Rob Tuytel, Rico Cilliers — https://polyhaven.com/a/celandine_01;
`grass_bermuda_01` — Rico Cilliers — https://polyhaven.com/a/grass_bermuda_01;
`shrub_04` — Rico Cilliers — https://polyhaven.com/a/shrub_04. All three are
CC0-1.0 and carry their own `asset.json` metadata in their asset folders.

## Poly Haven — native high-poly rocks and outcrops (CC0-1.0)

- **Mountainside** — 153,472 tris, 2K PBR. Authors: Dario Barresi, Rico Cilliers.
  Source: https://polyhaven.com/a/mountainside — CC0-1.0. Current native asset:
  `engine/assets/nature/rocks/mountainside/`.

The following 2K glTF + PBR texture sets are redistributed unmodified as geometry
and textures from Poly Haven under the **CC0-1.0** public-domain dedication
(https://polyhaven.com/license). Sources and authors are retained here and in each
asset's `asset.json`; the historical download helper was retired with the Web workflow
and remains in Git history.

- `namaqualand_cliff_01` — Jenelle van Heerden, Rico Cilliers — https://polyhaven.com/a/namaqualand_cliff_01
- `namaqualand_cliff_02` — Dario Barresi, Rico Cilliers — https://polyhaven.com/a/namaqualand_cliff_02
- `namaqualand_boulder_02` — Greg Zaal, Rico Cilliers — https://polyhaven.com/a/namaqualand_boulder_02
- `namaqualand_boulder_03` — Jenelle van Heerden, Dario Barresi — https://polyhaven.com/a/namaqualand_boulder_03
- `namaqualand_boulder_04` — Jenelle van Heerden — https://polyhaven.com/a/namaqualand_boulder_04
- `namaqualand_boulder_05` — Jenelle van Heerden, Dario Barresi — https://polyhaven.com/a/namaqualand_boulder_05
- `namaqualand_boulder_06` — Greg Zaal, Jenelle van Heerden — https://polyhaven.com/a/namaqualand_boulder_06
- `rock_face_01` — Dario Barresi — https://polyhaven.com/a/rock_face_01
- `rock_face_02` — Dario Barresi, Rico Cilliers — https://polyhaven.com/a/rock_face_02

Current native copies live under `engine/assets/nature/rocks/<id>/`.
Historical web source files lived in `public/models/nature/rocks/<id>/`
(`<id>_2k.gltf`, `<id>.bin`, 2K diffuse/normal/ARM textures, and `asset.json`). `src/world/HighPolyTerrainKit.js`
loads the native meshes, normalizes scale/pivot to a 1 m tall base-centered form,
upgrades materials to `MeshStandardMaterial` with the original PBR textures, and
instances them in frustum-culled spatial chunks. No decimation or texture
downscaling is applied: source triangle counts range from 20,174 (`rock_face_01`)
to 194,080 (`namaqualand_cliff_02`). `src/world/BiomeScenery.js` and
`src/world/EndlessScenery.js` reuse these scans for desert mesas/hoodoos/talus,
arch footings, and alpine/redwood outcrops.

## Sketchfab / Objaverse — native high-poly vehicles (CC-BY-4.0)

The following native high-poly GLB models are redistributed under the
**Creative Commons Attribution 4.0 International (CC-BY-4.0)** license
(https://creativecommons.org/licenses/by/4.0/legalcode). Attribution and change
notices:

- `engine/assets/models/gr_supra.glb` — **Toyota GR Supra** by **thelightning**
  - Source: https://sketchfab.com/3d-models/toyota-gr-supra-9231f2d5e71a43dd87603dc0b339d99d
  - Objaverse 1.0 mirror path: `glbs/000-033/9231f2d5e71a43dd87603dc0b339d99d.glb`
    (https://objaverse.allenai.org/)
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: rotated to the game's forward axis (`yaw = π`); body normalized with
    `bodyScale = { x: 0.929, y: 0.850, z: 1.018 }`; the four wheel nodes
    (`Wheel.Ft.L`, `Wheel.Ft.R`, `Wheel.Bk.L`, `Wheel.Bk.R`) are extracted into
    independent steer/spin pivots and rescaled to the physics wheel radius and
    width (raw axle axis X); the shared `carpaint` material is replaced with a
    clearcoat `MeshPhysicalMaterial` for runtime livery switching; glass
    depth-write is disabled. Interior, engine bay, lights, brakes, wheel rims and
    all seven embedded textures are preserved. No decimation is applied: all
    1,443,726 source triangles remain.

- `engine/assets/models/corvette_c7.glb` — **Chevrolet Corvette (C7)**
  by **Martin Trafas (TinoD2)**
  - Source: https://sketchfab.com/3d-models/chevrolet-corvette-c7-2b509d1bce104224b147c81757f6f43a
  - Objaverse 1.0 mirror path: `glbs/000-000/2b509d1bce104224b147c81757f6f43a.glb`
    (https://objaverse.allenai.org/)
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: rotated to the game's forward axis (`yaw = π`); body normalized to
    the `c7-grand-sport` physics dimensions; the original clearcoat material
    slots are retuned for the yellow road-course livery, with PBR glass, tire,
    brake-disc and lamp materials applied at runtime. Chassis, wheels, brakes,
    lamps, interior and all 1,070,389 source triangles are preserved with no
    decimation. SHA-256: `C7221F111744EFC688CBDC67B8833D4CC5D7933B790BC2239AE51B6A81561F65`.

- `engine/assets/models/camaro_ls.glb` — **Chevrolet Camaro LS-DC**
  by **SDC PERFORMANCE**
  - Source: https://sketchfab.com/3d-models/camaro-ls-dctm-e9c677d1c6a3454ebb4746a160129386
  - Objaverse 1.0 mirror path: `glbs/000-025/e9c677d1c6a3454ebb4746a160129386.glb`
    (https://objaverse.allenai.org/)
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: rotated to the game's forward axis (`yaw = π`); body normalized to
    the `camaro-ls` physics dimensions; the original carbon-fibre body finish
    and embedded maps are preserved, while tire, forged-wheel, brake, glass and
    lamp material slots receive runtime PBR tuning. Chassis, widebody kit,
    wheels, interior and all 627,042 source triangles are preserved with no
    decimation. SHA-256: `A7DB996F3C73144C8B5B9B307DC4FE361A5889AE334D8EAEF5D2F79D44A804D9`.

- `engine/assets/models/audi_a90.glb` — **Audi A90** by **Tiaan.Pretorius**
  - Source: https://sketchfab.com/3d-models/audi-a90-3c21f5beb34345bc834227d708e4d830
  - Objaverse 1.0 mirror path: `glbs/000-028/3c21f5beb34345bc834227d708e4d830.glb`
    (https://objaverse.allenai.org/)
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: the redistributed `audi_a90.glb` is the unmodified Objaverse GLB
    (57 meshes, 31 materials, 48 embedded PBR textures, 199,748 triangles). In
    the historical Web adapter it was rotated to the game's `-Z` forward axis
    (`yaw = π`) and normalized with `bodyScale = { x: 1.026, y: 1.05, z: 1.0 }`
    plus `bodyLiftY = -0.10` so the wheel arches align with the physics rig. The
    four native wheel nodes (`Wheel Fl_13`, `Wheel Fr_12`, `Wheel Rl_14`,
    `Wheel Rr_11`) are extracted into independent steer/spin pivots, rescaled
    to the 0.35 m visual tire radius and 0.34 m physics tire width along raw axle
    axis X (`wheelRestOffsetY = -0.10`). Runtime livery selection only
    multiplies the original `AUDI_90_PAINT` / `AUDI_90_PAINT_BLACK` /
    `AUDI_90_PAINT_SILVER` base colours, preserving the original PBR maps,
    racing livery and sponsor decals; `GENERIC_WINDOWS` has depth-write disabled.
    Interior, roll cage, carbon details, lights, brakes, rims and suspension
    geometry are preserved. No decimation is applied: all 199,748 triangles remain.

- `engine/assets/models/mclaren_p1.glb` — **McLaren P1** by **hartwelkisaka**
  - Source: https://sketchfab.com/3d-models/mclaren-p1-e791b5aee5c6497c83994f4e5f1db84b
  - Objaverse 1.0 mirror path: `glbs/000-037/e791b5aee5c6497c83994f4e5f1db84b.glb`
    (https://objaverse.allenai.org/)
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: the unmodified source GLB (231,449 triangles, 408 mesh nodes,
    52 materials, 794 nodes including articulated doors/wing rig) is loaded at
    runtime and rotated 180° around Y so the nose aligns with the game's
    forward axis; dimensions are normalized with `bodyScale = { x: 0.908,
    y: 1.008, z: 1.0 }` and `bodyLiftY = 0.004`; paint, carbon, glass, lamp,
    tire, forged-wheel, brake and metallic materials are retuned in
    `VehicleModel.cs` for the 900 HP Volcano Red hidden-car livery. No
    decimation is applied; all source triangles and embedded maps remain.

### Gallery 高模车辆（16 款，CC-BY-4.0）

以下 Gallery 车型同样来自 Sketchfab / Objaverse，按 **CC-BY-4.0** 分发；原始
`asset.extras` 中的标题、作者、来源与许可元数据保留在各 GLB 内。本工程只对
朝向、展示比例、车漆/玻璃/轮胎/灯组材质和展示底座做运行期适配，不删减源网格
面数，并为每款车从真实 GLB 渲染 640×360 高模缩略图。

- `porsche_911_gt3.glb` — **Porsche 911 GT3** by **ChevroletSS** (239,088 tris)
  — https://sketchfab.com/3d-models/porsche-911-gt3-78d5c47ab2554c2592b7e499179a0792
- `lamborghini_aventador_svj.glb` — **Lamborghini Aventador SVJ SDC (FREE)** by **SDC PERFORMANCE** (508,324 tris)
  — https://sketchfab.com/3d-models/lamborghini-aventador-svj-sdc-free-784e4656aca649cca55d6b18740a19b2
- `bmw_m4_cs.glb` — **BMW M4 CS G82 2021 (Sapphire Black Metallic)** by **eldaaar** (275,391 tris)
  — https://sketchfab.com/3d-models/bmw-m4-cs-g82-2021-sapphire-black-metallic-a05107b16891426c98d0ab4b271acf03
- `aston_martin_valkyrie.glb` — **Aston Martin Valkyrie** by **Jojoking0611** (255,299 tris)
  — https://sketchfab.com/3d-models/aston-martin-valkyrie-62925942d1b94097bd778c320cb0439a
- `amg_gt_black.glb` — **Mercedes-AMG GT Black Series 2021** by **GY4N** (135,522 tris)
  — https://sketchfab.com/3d-models/mercedes-amg-gt-black-series-2021-20db8f28297044ecb864c2e9e9dc19ad
- `nissan_gtr_r35.glb` — **Custom 2017 Nissan GTR** by **Socksthecat** (194,859 tris)
  — https://sketchfab.com/3d-models/custom-2017-nissan-gtr-a79151120b524854a958ce46a3b064a8
- `mclaren_720s.glb` — **Mclaren 720s** by **Andrew Deltoro** (888,289 tris)
  — https://sketchfab.com/3d-models/mclaren-720s-ac20678eb5fc451a98de7ae6b42e66c7
- `lamborghini_veneno.glb` — **Lamborghini Veneno 2013 3D Model** by **IPfuentes** (919,684 tris)
  — https://sketchfab.com/3d-models/lamborghini-veneno-2013-3d-model-13e3590d9cc440f28d03bc02512f37e4
- `koenigsegg_agera.glb` — **Koenigsegg Agera Custompaint** by **Miguelangelo Rosario** (1,106,795 tris)
  — https://sketchfab.com/3d-models/koenigsegg-agera-custompaint-0646cd41a45549aea095bd45323989fa
- `pagani_zonda_c12.glb` — **Pagani Zonda C12** by **jpo1703** (704,303 tris)
  — https://sketchfab.com/3d-models/pagani-zonda-c12-de954b33bc8e4552903f98941ae41be2
- `mercedes_slr_mclaren.glb` — **Mercedes Benz SLR Mclaren 3D model** by **IPfuentes** (850,620 tris)
  — https://sketchfab.com/3d-models/mercedes-benz-slr-mclaren-3d-model-378c7f3227a24ebe9859b4f9b936b2ef
- `corvette_c8.glb` — **2020 Chevy Corvette C8** by **David_Holiday** (466,278 tris)
  — https://sketchfab.com/3d-models/2020-chevy-corvette-c8-5f143d22b5ca43aeb90e85f19940d5e8
- `aston_martin_vulcan.glb` — **2016 Aston Martin Vulcan** by **Nishantgurjar** (428,987 tris)
  — https://sketchfab.com/3d-models/2016-aston-martin-vulcan-c5f6b96a6c1c45e7b8d9de7b61fac547
- `mazda_rx7.glb` — **Mazda RX-7** by **wallon** (361,462 tris)
  — https://sketchfab.com/3d-models/mazda-rx-7-45cb02e634ed477a9a04bb19813443f2
- `audi_r8.glb` — **Audi R8 3D model** by **IPfuentes** (364,880 tris)
  — https://sketchfab.com/3d-models/audi-r8-3d-model-d999506c52cf4313aad5220f4af2da6c
- `bmw_m3_e46.glb` — **BMW M3 E46** by **Márcio Meireles** (846,922 tris)
  — https://sketchfab.com/3d-models/bmw-m3-e46-f1b00ff37d504629b10031da32bc7497

`engine/scripts/VehicleModel.cs` is the current native adapter for
these assets; it handles orientation, wheel extraction, physics dimension matching
and runtime livery materials without altering the original source geometry.

## OpenGameArt — Hyundai i20 WRC (evaluated legacy source, not redistributed)

- Evaluated asset: **Hyundai i20 WRC** by **Francesco Coldesina**, uploaded to
  OpenGameArt by **brylie**
  - Source: https://opengameart.org/content/aston-martin (the page bundles
    `hyundai_i20.gltf_.zip` alongside the Aston Martin model; direct file:
    https://opengameart.org/sites/default/files/hyundai_i20.gltf__0.zip)
  - Original source noted on the upload page:
    https://sketchfab.com/models/1633d1972aa84b7891dc50cd6e83cd18
  - License: CC-BY-4.0 — https://creativecommons.org/licenses/by/4.0/
  - Changes: isolated the closed-body rally car from the original two-car
    scene, dropping the display platform and cutaway car; converted
    specular-glossiness materials to metallic-roughness; split the four wheels
    into `wheel_fl` / `wheel_fr` / `wheel_rl` / `wheel_rr` nodes and rescaled
    their tire width to the physics wheel width (0.34 m) with a 0.33 m visual
    tire radius; normalized the root transform to +Y up / -Z forward; replaced
    the `r5_livery_paint` material with a clearcoat `MeshPhysicalMaterial`
    whose base-colour map switches between four 2048×2048 liveries derived
    from the original diffuse texture (`r5-cobalt` is the original blue
    livery; `r5-corsica`, `r5-moss` and `r5-monsoon` are recoloured
    derivatives). No decimation is applied to the car geometry: 102,743
    triangles, 8 meshes / 14 primitives, 3 embedded 2K textures.

This source was previously evaluated for `redwood-r5`; its GLB, old livery JPEGs
and temporary evaluation workspace were removed from the current tree and are no
longer shipped or loaded (the vehicle catalog now loads `audi_a90.glb`).

## Microsoft Rocketbox / rocketbox-threejs — high-poly crowd avatars (MIT-1.0)

The following 12 rigged human variants are redistributed as converted glTF
binary files from **ch-bas/rocketbox-threejs v0.1.5**, which converts the
Microsoft Rocketbox Avatar Library for three.js. Both the avatars and animations
are Copyright (c) 2020 Microsoft and licensed under the **MIT License**
(https://github.com/microsoft/Microsoft-Rocketbox/blob/master/LICENSE).
The conversion/loader code is Copyright (c) bassem chagra and licensed under
the MIT License (https://github.com/ch-bas/rocketbox-threejs/blob/main/LICENSE).

- Source release: https://github.com/ch-bas/rocketbox-threejs/releases/tag/v0.1.5
- Source repository: https://github.com/ch-bas/rocketbox-threejs
- Upstream library: https://github.com/microsoft/Microsoft-Rocketbox
- Live reference demo: https://ch-bas.github.io/rocketbox-threejs/
- Current native licence and credits: `engine/assets/crowd/LICENSE-ROCKETBOX.md`,
  `engine/assets/crowd/CREDITS.md`
- Historical npm package: `rocketbox-threejs@0.1.5` (MIT; Web workflow removed)

Files added:

- `engine/assets/crowd/<Avatar>.mid.glb` — 12 selected variant files, 1024 px
  textures, full source triangle counts (6,434–9,208 triangles per avatar).
- `engine/assets/crowd/<Avatar>.low.glb` — the matching 12 simplified LOD
  files, 512 px textures, 50–75% of the source triangles retained.
- `engine/assets/crowd/animations/rocketbox-anims-{female,male}.glb` — the two
  shared animation sets used only to bake natural idle/gesture poses at load time.

Selected avatar IDs:
`Female_Adult_01`, `Female_Adult_03`, `Female_Adult_08`, `Female_Adult_12`,
`Female_Adult_17`, `Female_Child_01`, `Male_Adult_01`, `Male_Adult_06`,
`Male_Adult_09`, `Male_Adult_17`, `Male_Adult_20`, `Male_Child_01`.

Changes: the game loads each avatar with the upstream `rocketbox-threejs`
loader, applies a selected animation clip and samples one fixed pose, bakes the
skinned vertices into static `BufferGeometry` parts, normalizes the lowest
standing foot to y=0, and renders instances with `THREE.InstancedMesh` using the
original Rocketbox PBR materials/textures. No geometry decimation is applied to
the `mid` files (their triangle counts match the library's `high` meshes); the
`low` files are the library's own crowd LODs. The old procedural capsule/sphere
crowd and Canvas impostor atlas are removed from `src/world/Crowd.js`.

Godot migration note: `engine/assets/crowd/` contains the
12 corresponding baked-pose crowd GLBs and the two upstream Rocketbox animation
sets (`rocketbox-anims-{female,male}.glb`) under the same Microsoft Rocketbox /
rocketbox-threejs MIT terms described above. The Godot project does not play
these clips at runtime; it uses statically baked poses.

## Mapzen / AWS Open Data Terrain Tiles — Godot DEM mountains

The Godot 4.8 native migration (`engine/assets/nature/mountains/`)
ships four procedurally assembled heightfield mountains (`matterhorn`, `eiger`,
`dolomites`, `montblanc`), each a 512 × 320 quad grid (327,680 triangles) with
512 px baked albedo/height textures. They were generated from zoom-13 **Mapzen /
AWS Open Data Terrain Tiles** in Terrarium encoding:

- Registry: https://registry.opendata.aws/terrain-tiles/
- Tile URLs: https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{z}/{x}/{y}.png
- Attribution source: https://github.com/tilezen/joerd/blob/master/docs/attribution.md
- Local provenance: `engine/assets/nature/mountains/index.json`
  and each `<site>/meta.json` (source, attribution URL, 3 × 3 source tile IDs,
  center coordinates, crop pixel origin/size, valley-floor percentile, base /
  summit elevations, height encoding and grid topology).

Changes made to the source elevation data: each site was cropped around its
summit from a 3 × 3 terrain-tile mosaic at zoom 13, re-datumed at a
valley-floor elevation percentile, clipped by an irregular superellipse apron,
re-meshed to a regular 512 × 320 heightfield, and shaded into rock/strata/snow
albedo and uint16 height textures from true slope and curvature. These are
derived datasets, not the original tiles; the files are used only by the Godot
migration. The retired web runtime did not ship or load any DEM terrain, and its
temporary experiment workspace was removed during repository cleanup.

Required attribution (reproduced from the upstream Tilezen Joerd attribution
guide for the Terrain Tiles product):

```text
* Mapzen
* ArcticDEM terrain data DEM(s) were created from DigitalGlobe, Inc., imagery and
  funded under National Science Foundation awards 1043681, 1559691, and 1542736;
* Australia terrain data © Commonwealth of Australia (Geoscience Australia) 2017;
* Austria terrain data © offene Daten Österreichs – Digitales Geländemodell (DGM)
  Österreich;
* Canada terrain data contains information licensed under the Open Government
  Licence – Canada;
* Europe terrain data produced using Copernicus data and information funded by the
  European Union - EU-DEM layers;
* Global ETOPO1 terrain data U.S. National Oceanic and Atmospheric Administration
* Mexico terrain data source: INEGI, Continental relief, 2016;
* New Zealand terrain data Copyright 2011 Crown copyright (c) Land Information New
  Zealand and the New Zealand Government (All rights reserved);
* Norway terrain data © Kartverket;
* United Kingdom terrain data © Environment Agency copyright and/or database right
  2015. All rights reserved;
* United States 3DEP (formerly NED) and global GMTED2010 and SRTM terrain data
  courtesy of the U.S. Geological Survey.
```

The four selected sites are located in the European Alps, so the EU-DEM /
Copernicus and Mapzen attribution clauses apply directly; the full upstream list
is reproduced above because the Terrain Tiles product as a whole is attributed
to all of those providers.

## TCA Weather System — method reference (MIT)

- Source: https://github.com/kS222138/TCA_Weather_System
- License: MIT
- Use: `engine/scripts/WeatherSystem.cs` references only the
  upstream preset decomposition (double-layer cloud cover, cloud speed, fog
  density, rain intensity) when defining its own C# `WeatherPreset` fields. No
  GDScript, shader, scene, texture or other upstream file is bundled or
  executed. The Godot runtime weather implementation is original to this
  project:
  - `scripts/SkyAtmosphere.cs` — 4K Poly Haven Pure Sky panorama shader,
    biome grading, cloud/star masking, horizon veil and wet neon shelf.
  - `scripts/WeatherFx.cs` — original three-layer `GpuParticles3D` rain system
    and velocity-aligned billboard shader.
  - `scripts/SurfaceMaterials.cs` — original dielectric wet-film / puddle road
    shader with animated rain ripple normals.
  - `scripts/RoadMarkingMaterial.cs` / `scripts/RoadDetailMaterial.cs` —
    original worn-paint and road-history overlay shaders.

Within `WeatherPreset`, the runtime currently consumes `Name`, `Haze`,
`FogScale`, `Rain`, `SunEnergyScale`, `ExposureScale`, `SunsetWarmth` and
`LargeCloudCover`; the remaining cloud-cover fields are retained as preset
metadata for future cloud-density work.

## Godot Engine

`release/godot/Horizons.exe` and `engine/` are built with
**Godot Engine 4.8** (MIT — https://godotengine.org/license). Godot's own license
and third-party notices are bundled by its export templates.

## Freesound engine recordings — shipped engine sample banks (CC0-1.0)

The high-poly vehicle engine banks at
`engine/assets/audio/engines/*.gab.gz` are offline-sliced,
pitch-resampled and loop-crossfaded derivatives of the following **CC0-1.0**
public-domain recordings on Freesound (https://freesound.org/help/faq/#licenses).
CC0 does not require attribution; authors and source URLs are documented in
`assets/audio/engines/SOURCES.md` and `manifest.json`:

- `241083` — PritzProductions, “Ferrari 360 Spider - engine sound”
- `505321` — marcelweiss, “S63 AMG V8 Engine Revs”
- `183654` — dezoris, “DynoJet Scion FR-S”
- `379914` — Alex_hears_things, “4WD Engine & Rev”
- `496171` — editboy23, “Import car revs on Chassis Dyno with Turbo”
- `857147` — jtvdb, “Ferrari_motor_idle”
- `536281` — eklensounds, “Rally Bohemia V2 / Opel Ascona passby”

The shipped banks are built by `engine/tools/rebuild_engine_banks.py`. The
superseded first-generation generator referenced `rawcommit-dev/engine-sound-synth`
(MIT), is not used to build the shipped banks, and its obsolete scripts have been
removed from the working tree. All runtime resampling, load blending and event mixing code in
`engine/scripts/GameAudio.cs` and `engine/scripts/EngineSampleBank.cs` is original to this
project.

## Background music — Scott Buckley (CC-BY 4.0)

Three unmodified official MP3 mixes are bundled at
`engine/assets/audio/music/` for lobby and race background
music. They are licensed under **Creative Commons Attribution 4.0
International** (https://creativecommons.org/licenses/by/4.0/) and are credited
as requested by the composer:

- **“Simulacra”** by Scott Buckley — released under CC-BY 4.0.
  www.scottbuckley.com.au — https://www.scottbuckley.com.au/library/simulacra/
- **“Race The Sun”** by Scott Buckley — released under CC-BY 4.0.
  www.scottbuckley.com.au — https://www.scottbuckley.com.au/library/race-the-sun/
- **“Terminus”** by Scott Buckley — released under CC-BY 4.0.
  www.scottbuckley.com.au — https://www.scottbuckley.com.au/library/terminus/

File-level provenance, download links, sizes and SHA-256 hashes are recorded in
`engine/assets/audio/music/SOURCES.md`.

The fourth playlist entry, `huanghou_dadao_dong.mp3` (“皇后大道东”), was
extracted from a video file supplied locally by the user at their request. It
is not part of the open-source repository payload and no additional
redistribution license is asserted here.


## 苏黎世双河环线 / Zürich

Geographic extracts via [Slop Zürich](https://github.com/colorfield/slop-zurich/tree/d5957fd1ba081e0fa3835cca4b442f201e6a9506). © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) for roads, railways, parks, water and footprints. The adapted OSM database under assets/models/zurich is distributed under [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). © [swisstopo](https://www.swisstopo.admin.ch/) for swissBUILDINGS3D 3.0 and swissALTIRegio. [Stadt Zürich](https://data.stadt-zuerich.ch/dataset/geo_baumkataster) Baumkataster, open government data. Adaptations include clipping, smoothing, roof fitting, tree selection and water tessellation. Local reconstruction scripts are tools/02_maps/switzerland/build_zurich.py and tools/02_maps/switzerland/zurich_water.py.


## Lausanne circuit and natural scenery

Lausanne road, land use, water and building data © OpenStreetMap contributors (https://www.openstreetmap.org/copyright), ODbL 1.0 (https://opendatacommons.org/licenses/odbl/1-0/). Vector tiles via https://openfreemap.org/ using the OpenMapTiles schema (https://openmaptiles.org/). Adapted map data in assets/models/lausanne is available under ODbL 1.0. Circuit and scenery adapted for racing.

LausanneLeman.JPG by Freeze750, colour adjustments by Bogomolov.PL. https://commons.wikimedia.org/wiki/File:LausanneLeman.JPG • CC BY-SA 3.0 https://creativecommons.org/licenses/by-sa/3.0/ . Displayed as a cropped menu background. Same licence applies to the photograph.

Poly Haven scanned models, CC0 1.0 (https://polyhaven.com/license). Individual credits and originals at
- https://polyhaven.com/a/boulder_01
- https://polyhaven.com/a/dead_quiver_trunk
- https://polyhaven.com/a/dead_tree_trunk
- https://polyhaven.com/a/rock_boulder_dry
- https://polyhaven.com/a/tree_stump_01

GitHub Godot demo projects, https://github.com/godotengine/godot-demo-projects/tree/64e8cd6dd1495acf1dfa1461d632b9b18abeab0e/3d . Files material_testers/test_materials/rock_albedo.jpg and truck_town/town/materials/grass.webp. MIT license follows.

Copyright (c) 2014-present Godot Engine contributors. \
Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
