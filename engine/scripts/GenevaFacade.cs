namespace ApexOverflowNative;

internal static class GenevaFacade
{
    // UV counts horizontal 3.2 m bays and surveyed storeys. UV2 contains the wall extents.
    // Shared PBR arrays sit after shader_type/render_mode and before the facade helpers.
    public static readonly string Code = """
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

""" + ExteriorWallMaterial.ShaderLibrary + """

uniform int city_kind = 0;
varying vec3 plaster;
varying vec3 opening;
varying float period;
varying float house;
varying float window_share;
varying float texture_strength;
varying float retail;
varying vec3 wall_uv;
varying vec3 world_normal;
varying float wall_hint;

float random_cell(vec2 p) {
    vec3 q = fract(p.xyx * vec3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

void vertex() {
    // The surveyed palette stores sRGB. Vertex colours in a custom shader are raw.
    plaster = eh_srgb_to_linear(COLOR.rgb);
    house = CUSTOM1.a;
    period = floor(COLOR.a * 8.0);
    opening = CUSTOM0.rgb;
    window_share = CUSTOM0.a;
    // The source measures tonal variation on a wall, rather than BRDF roughness.
    texture_strength = smoothstep(0.06, 0.29, CUSTOM1.r);
    retail = CUSTOM1.g;
    wall_hint = CUSTOM1.b;
    world_normal = normalize(mat3(MODEL_MATRIX) * NORMAL);
    // The normal map tangent (up x outward) points against the footprint traversal.
    wall_uv = vec3(-CUSTOM2.x - UV.x * 3.2, -VERTEX.y, max(CUSTOM2.y, 0.001));
}

float band(float d, float radius, float pixel) {
    // Box-filter the projected strip so a distant mullion keeps its true area.
    float a = max(d - pixel, -radius);
    float b = min(d + pixel, radius);
    return clamp((b - a) / (2.0 * pixel), 0.0, 1.0);
}

void fragment() {
    vec2 cell = floor(UV);
    vec2 p = fract(UV);
    vec2 span = max(vec2(0.0005), fwidth(UV) * 0.5);
    float px = max(span.x, span.y);
    float detail = 1.0 - smoothstep(0.015, 0.09, px);
    float distance_mix = smoothstep(0.10, 0.56, px);
    vec2 resolved = vec2(1.0) - smoothstep(vec2(0.16), vec2(0.49), span);
    float variation = mix(0.52, random_cell(cell + house * 93.0), resolved.x * resolved.y);
    bool ground = cell.y < 0.5;
    bool historic = period < 1.5 || period > 4.5;
    bool office = abs(period - 2.0) < 0.5 || abs(period - 4.0) < 0.5;
    vec3 bay = ground ? vec3(mix(0.65, 0.79, retail), 0.105, 0.83) : opening;
    float side = abs(p.x - 0.5);
    float edge = side - 0.5 * bay.x;
    float top = bay.z;
    if (ground && historic) {
        float arch = clamp(side / (bay.x * 0.5), 0.0, 1.0);
        top -= 0.22 * (1.0 - sqrt(max(0.0, 1.0 - arch * arch)));
    }
    float dy = max(bay.y - p.y, p.y - top);
    float recess = max(edge, dy);
    float complete = step(0.0, cell.x) * step(cell.x + 0.99, UV2.x) * step(cell.y + bay.z + 0.035, UV2.y);
    // Oblique street views can leave a storey legible after its individual panes have merged.
    float pane_x = mix(bay.x, band(side, bay.x * 0.5, span.x), resolved.x);
    float pane_y = mix(bay.z - bay.y, band(p.y - 0.5 * (bay.y + top), (top - bay.y) * 0.5, span.y), resolved.y);
    float pane = pane_x * pane_y * complete;

    // Material chosen on CPU from the Swiss neighbourhood/period; ground floors use
    // heavier dressed stone where lime render or ashlar sits above the plinth.
    int base_layer = eh_decode_layer(wall_hint, office ? 5 : 0);
    int surface_layer = base_layer;
    vec3 tint = plaster;
    if (ground) {
        float podium = fract(house * 5.17);
        bool brick = base_layer == 4 || base_layer == 9 || base_layer == 12;
        if (base_layer <= 1 && historic && podium < 0.13) surface_layer = 3;
        else if ((base_layer <= 1 && podium > 0.76) || (brick && podium < 0.15)) surface_layer = 2;
        if (surface_layer == 3) tint = mix(plaster, vec3(0.46, 0.42, 0.36), 0.56);
        else if (surface_layer == 2) tint = mix(plaster, vec3(0.64, 0.59, 0.50), 0.78);
        else tint *= 0.92;
    }
    // Round to whole repeats so the final corner also meets the first.
    float tile_width = eh_tile_size(surface_layer).x;
    float repeats = max(1.0, floor(wall_uv.z / tile_width + 0.5));
    vec2 metres = vec2(wall_uv.x * (repeats * tile_width / wall_uv.z), wall_uv.y);
    EhSurface ws = eh_sample_wall(surface_layer, metres, tint, house);
    vec3 wall = ws.albedo;
    vec3 trim = mix(vec3(0.79, 0.75, 0.66), plaster * 1.07, 0.38);
    if (city_kind == 2 && historic && retail > 0.65) trim = mix(plaster, vec3(0.12, 0.12, 0.12), 0.66);
    float lintel = band(recess - 0.017, 0.024, px) * complete;
    wall = mix(wall, trim, lintel * resolved.x * resolved.y);
    wall *= 1.0 - 0.18 * detail * band(p.y - bay.y + 0.07, 0.022, px)
        * (1.0 - smoothstep(0.01, 0.06, edge)) * complete;
    // Subtle street-level rain/splash dirt on the real building base, not per storey.
    wall *= ground ? 1.0 - 0.14 * (1.0 - smoothstep(0.0, 0.18, p.y)) : 1.0;

    // Painted wood banks flank the deep windows of the older apartment blocks.
    if (historic && !ground && house < (city_kind == 1 ? 0.32 : 0.45) && complete > 0.5) {
        float shutter_width = min(0.43 - 0.5 * bay.x, 0.18);
        float shutter_edge = max(max(0.035 - edge, edge - shutter_width - 0.035), dy);
        float shutter = 1.0 - smoothstep(-px, px, shutter_edge);
        vec3 paint = house < 0.22 ? vec3(0.036, 0.095, 0.068) :
            (house < 0.36 ? vec3(0.058, 0.085, 0.105) : vec3(0.08, 0.072, 0.060));
        if (city_kind == 1) paint = house < 0.16 ? vec3(0.045, 0.095, 0.075) : vec3(0.048, 0.088, 0.115);
        if (city_kind == 2) paint = house < 0.27 ? vec3(0.035, 0.115, 0.075) : vec3(0.055, 0.056, 0.058);
        float louvre = fract(UV.y * 29.0);
        float slat = (smoothstep(0.12, 0.82, louvre) - 0.5) * (1.0 - smoothstep(0.005, 0.017, px));
        paint *= 1.0 + slat * 0.78 - 0.26 * band(shutter_edge + 0.014, 0.009, px);
        float average = 2.0 * shutter_width * pane_y;
        wall = mix(wall, paint, mix(average, shutter, resolved.x * resolved.y));
    }

    // Parallax shifts the fabric behind the outer glazing when the car passes.
    float incidence = clamp(dot(normalize(NORMAL), VIEW), 0.0, 1.0);
    float shift = dot(cross(normalize(NORMAL), normalize(VIEW)), VIEW_MATRIX[1].xyz) * 0.042;
    float x = (p.x - 0.5) / bay.x + shift;
    float y = (p.y - bay.y) / (bay.z - bay.y);
    float drape = smoothstep(0.09 + 0.34 * variation, 0.125 + 0.34 * variation, abs(x));
    vec3 linen = mix(vec3(0.29, 0.26, 0.21), vec3(0.50, 0.47, 0.40), variation);
    linen *= 0.85 + 0.14 * detail * sin(x * 66.0);
    vec3 inside = mix(vec3(0.016, 0.025, 0.033), linen, drape * (historic && !ground ? 0.78 : 0.0));
    vec3 sky = mix(vec3(0.095, 0.135, 0.175), vec3(0.36, 0.50, 0.62), smoothstep(0.28, 0.93, y));
    vec3 reflected = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, normalize(NORMAL));
    float horizon = smoothstep(-0.14, 0.24, reflected.y + house * 0.08);
    vec3 reflection = mix(vec3(0.065, 0.09, 0.115), vec3(0.38, 0.52, 0.64), horizon);
    sky = mix(reflection, sky, 0.22 * resolved.y);
    float fresnel = pow(1.0 - incidence, 3.0);
    float reflectance = 0.22 + 0.30 * window_share + 0.39 * fresnel;
    vec3 glass = mix(inside, sky, reflectance);
    glass *= 0.61 + 0.55 * variation;
    // At oblique and distant angles the pane average must stay luminous enough
    // to read as glazing instead of collapsing into a black window opening.
    vec3 distant_glass = mix(vec3(0.11, 0.135, 0.155), vec3(0.31, 0.35, 0.39),
        0.34 + 0.38 * y + 0.10 * variation);
    glass = mix(glass, distant_glass, distance_mix * 0.48);
    if (ground) {
        vec3 distant_shop = mix(vec3(0.16, 0.185, 0.20), vec3(0.39, 0.425, 0.43), retail);
        glass = mix(glass, distant_shop, distance_mix * 0.34);
    }
    vec3 near_metal = historic && !ground ? trim : vec3(0.037, 0.041, 0.042);
    if (city_kind == 2 && historic) near_metal = vec3(0.071, 0.076, 0.078);
    vec3 distant_metal = mix(vec3(0.18, 0.205, 0.225), trim, 0.46);
    vec3 metal_tint = mix(near_metal, distant_metal, distance_mix * 0.62);
    float metal = max(band(side, 0.008, span.x), band(y - 0.72, 0.012, span.y / bay.z));
    if (office && !ground) {
        float panel_count = house < 0.33 ? 2.0 : (house < 0.72 ? 3.0 : 4.0);
        float panel = (p.x - 0.5) * panel_count / bay.x + panel_count * 0.5;
        float column = random_cell(vec2(cell.x * panel_count + floor(panel), house * 17.0));
        float blinds = smoothstep(0.46 + 0.53 * variation, 0.49 + 0.53 * variation, y);
        glass = mix(glass, reflection, 0.35 + 0.3 * window_share);
        glass *= 1.0 + (column - 0.5) * 0.48 * resolved.x;
        glass = mix(glass, linen, 0.37 * blinds * resolved.y);
        float divider = band(fract(panel + 0.5) - 0.5, 0.022, span.x * panel_count / bay.x);
        metal = max(divider, band(y - 0.84, 0.017, span.y / (bay.z - bay.y)));
    }
    glass = mix(glass, metal_tint, metal);
    float glazed = pane * (1.0 - metal);
    vec3 surface = mix(wall, glass, pane);
    // Continuous slab edges remain visible at distances where the trim meshes are culled.
    float cornice = band(p.y - 0.93, office ? 0.034 : 0.018, span.y);
    float shadow = band(p.y - 0.88, 0.028, span.y);
    vec3 ledge = office ? mix(wall, metal_tint, 0.45) : trim;
    surface = mix(surface, ledge, cornice * resolved.y);
    surface *= 1.0 - shadow * 0.22 * resolved.y;
    float wall_area = 1.0 - smoothstep(0.05, 0.75, pane);
    vec3 perturbed_world = eh_perturb_normal(world_normal, ws.normal_ts, mix(0.70, 1.05, texture_strength) * wall_area);
    ALBEDO = surface;
    ROUGHNESS = mix(ws.roughness, 0.13 + 0.08 * variation + 0.17 * (1.0 - detail), glazed);
    METALLIC = 0.08 * glazed;
    SPECULAR = mix(ws.specular, 0.62, glazed);
    AO = mix(ws.ao, 1.0, glazed);
    NORMAL = normalize(mat3(VIEW_MATRIX) * perturbed_world);
    EMISSION = vec3(0.18, 0.10, 0.035) * glazed * step(ground ? 0.58 : 0.94, variation) * resolved.x * resolved.y;
}
""";
}
