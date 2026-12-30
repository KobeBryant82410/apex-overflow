# Run with Godot 4.8 --script tools/02_maps/hongkong/route/bake_harbour.gd -- <absolute hongkong asset directory>
# Produce self-contained meshes and mipmapped GPU textures for the night circuit.
extends SceneTree

func _initialize():
    bake.call_deferred()

func bake():
    var root = OS.get_cmdline_user_args()[0]
    var args = OS.get_cmdline_user_args()
    var selected = FileAccess.get_file_as_string(args[1]).replace("\r", "").split("\n", false) if args.size() > 1 else PackedStringArray()
    var out = root + "/routes/night-v1"
    DirAccess.make_dir_recursive_absolute(out)
    var csv = FileAccess.open(root + "/routes/harbour.csv", FileAccess.READ)
    var count = 0
    while not csv.eof_reached():
        var id = csv.get_line().get_slice(",", 0).strip_edges()
        if id.is_empty(): continue
        if args.size() > 1 and not selected.has(id): continue
        var source = root + "/workshop/" + id + "/" + id + ".gltf"
        var doc = GLTFDocument.new()
        var state = GLTFState.new()
        var result: Error
        if args.size() > 1:
            var data = JSON.parse_string(FileAccess.get_file_as_string(source))
            for im in data.images:
                im.mimeType = "image/png" if im.uri.ends_with(".png") else "image/jpeg"
            result = doc.append_from_buffer(JSON.stringify(data, "", false, true).to_utf8_buffer(), source, state)
        else:
            result = doc.append_from_file(source, state)
        if result != OK:
            push_error(source)
            quit(1)
            return
        var model = doc.generate_scene(state)
        if args.size() > 1:
            # Keep source glTF byte-identical. Only change the scene coordinate frame.
            var anchor = model.get_child(0) if model.position.length() < 100000 else model
            if anchor.position.length() < 100000:
                push_error("Missing HK80 root: " + id)
                quit(1)
                return
            anchor.position += Vector3(-835000, 0, 819000)
        var seen = {}
        for material in state.get_materials():
            if not material is BaseMaterial3D: continue
            var texture = material.albedo_texture
            if not texture: continue
            if not seen.has(texture):
                var img = texture.get_image()
                if img.is_compressed(): img.decompress()
                img.clear_mipmaps()
                while args.size() == 1 and max(img.get_width(), img.get_height()) > 1536:
                    img.shrink_x2()
                if selected.size(): print("HD ", id, " ", img.get_size())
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
    if args.size() > 1 and (count == 0 or count != selected.size()):
        push_error("Incomplete landmark selection")
        quit(1)
        return
    print("finished ", count)
    quit()
