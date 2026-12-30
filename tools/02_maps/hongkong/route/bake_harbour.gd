# Run with Godot 4.8 --script tools/02_maps/hongkong/route/bake_harbour.gd -- <absolute hongkong asset directory>
# Produce self-contained meshes and mipmapped GPU textures for the night circuit.
extends SceneTree

func _initialize():
    bake.call_deferred()

func bake():
    var root = OS.get_cmdline_user_args()[0]
    var out = root + "/routes/night-v1"
    DirAccess.make_dir_recursive_absolute(out)
    var csv = FileAccess.open(root + "/routes/harbour.csv", FileAccess.READ)
    var count = 0
    while not csv.eof_reached():
        var id = csv.get_line().get_slice(",", 0).strip_edges()
        if id.is_empty(): continue
        var source = root + "/workshop/" + id + "/" + id + ".gltf"
        var doc = GLTFDocument.new()
        var state = GLTFState.new()
        if doc.append_from_file(source, state) != OK:
            push_error(source)
            quit(1)
            return
        var model = doc.generate_scene(state)
        var seen = {}
        for material in state.get_materials():
            if not material is BaseMaterial3D: continue
            var texture = material.albedo_texture
            if not texture: continue
            if not seen.has(texture):
                var img = texture.get_image()
                if img.is_compressed(): img.decompress()
                img.clear_mipmaps()
                while max(img.get_width(), img.get_height()) > 1536:
                    img.shrink_x2()
                img.generate_mipmaps()
                img.compress(Image.COMPRESS_S3TC)
                seen[texture] = ImageTexture.create_from_image(img)
            material.albedo_texture = seen[texture]
        var scene = PackedScene.new()
        if scene.pack(model) != OK or ResourceSaver.save(scene, out + "/" + id + ".scn", ResourceSaver.FLAG_BUNDLE_RESOURCES) != OK:
            push_error(id)
            quit(1)
            return
        model.free()
        count += 1
        if count % 10 == 0: print("baked ", count)
        await process_frame
    print("finished ", count)
    quit()
