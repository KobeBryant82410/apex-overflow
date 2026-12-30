extends SceneTree

const CAPS = {"hero": 2048, "near": 1024, "far": 256}

func _initialize():
    run.call_deferred()

func reduce_image(image: Image, limit: int):
    while maxi(image.get_width(), image.get_height()) >= 2 * limit and image.get_width() % 2 == 0 and image.get_height() % 2 == 0:
        image.shrink_x2()
    var factor = float(limit) / maxi(image.get_width(), image.get_height())
    if factor < 1:
        image.resize(maxi(1, roundi(image.get_width()*factor)), maxi(1, roundi(image.get_height()*factor)), Image.INTERPOLATE_LANCZOS)

func build_textures(source: String, spec: Dictionary, materials: Array, variants: Dictionary) -> Error:
    if materials.size() != spec.materials.size():
        return ERR_INVALID_DATA
    for index in materials.size():
        var pbr = spec.materials[index].pbrMetallicRoughness
        if not pbr.has("baseColorTexture"):
            continue
        var texture = spec.textures[int(pbr.baseColorTexture.index)]
        var uri = spec.images[int(texture.source)].uri
        var image = Image.load_from_file(source.get_base_dir().path_join(uri))
        if image == null:
            return ERR_FILE_CORRUPT
        var material: StandardMaterial3D = materials[index]
        material.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
        material.metallic = 0.04
        material.roughness = 0.89
        material.albedo_color *= Color(0.9, 0.9, 0.9)
        for tier in variants:
            reduce_image(image, CAPS[tier])
            var compressed = image.duplicate()
            var result = compressed.generate_mipmaps()
            if result == OK:
                result = compressed.compress(Image.COMPRESS_BPTC, Image.COMPRESS_SOURCE_SRGB)
            if result != OK:
                return result
            variants[tier][index] = ImageTexture.create_from_image(compressed)
    return OK

func save_variant(node: Node, materials: Array, textures: Dictionary, path: String) -> Error:
    for index in textures:
        materials[index].albedo_texture = textures[index]
    var packed = PackedScene.new()
    var result = packed.pack(node)
    var temp = path.get_basename()+".partial.scn"
    if result == OK:
        result = ResourceSaver.save(packed, temp, ResourceSaver.FLAG_BUNDLE_RESOURCES)
    if result == OK:
        result = DirAccess.rename_absolute(temp, path)
    return result

func bake_model(source: String, output: String, hero: bool) -> Error:
    var started = Time.get_ticks_msec()
    var spec = JSON.parse_string(FileAccess.get_file_as_string(source))
    var doc = GLTFDocument.new()
    var state = GLTFState.new()
    state.handle_binary_image_mode = GLTFState.HANDLE_BINARY_DISCARD_TEXTURES
    var flags = GLTFDocument.IMPORT_FLAG_FORCE_DISABLE_MESH_COMPRESSION if hero else 0
    var result = doc.append_from_file(source, state, flags)
    if result != OK:
        return result
    var node = doc.generate_scene(state)
    if not node:
        return ERR_CANT_CREATE
    var materials = state.get_materials()
    var variants = {"hero": {}, "near": {}, "far": {}} if hero else {"near": {}, "far": {}}
    result = build_textures(source, spec, materials, variants)
    if result == OK:
        for tier in variants:
            var path = output.path_join(source.get_file().get_basename()+"."+tier+".scn")
            result = save_variant(node, materials, variants[tier], path)
            if result != OK:
                break
    node.free()
    print("[HKCache] ", source, " textures=", variants.near.size(), " ms=", Time.get_ticks_msec()-started, " status=", result)
    return result

func run():
    var args = OS.get_cmdline_user_args()
    if args.size() != 2 and args.size() != 3:
        push_error("Expected input path and cache folder")
        quit(ERR_INVALID_PARAMETER)
        return
    var source = args[0]
    var output = args[1]
    var heroes = args[2].split(",") if args.size() == 3 else PackedStringArray()
    var files = [source]
    if source.ends_with(".json"):
        files = JSON.parse_string(FileAccess.get_file_as_string(source))
    for input in files:
        var destination: String = input.get_base_dir() if output == "sibling" else output
        var result = DirAccess.make_dir_recursive_absolute(destination)
        if result == OK:
            result = bake_model(input, destination, input.get_file().get_basename() in heroes)
        if result != OK:
            push_error("Cache failed for %s (%s)" % [input, error_string(result)])
            quit(result)
            return
        await process_frame
    quit()
