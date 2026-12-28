extends SceneTree

func _initialize():
    run.call_deferred()

func run():
    var args = OS.get_cmdline_user_args()
    var folder = args[0]
    var models = JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("models.json")))
    var stage = Node3D.new()
    root.add_child(stage)
    var loaded = 0
    for entry in models:
        var doc = GLTFDocument.new()
        var state = GLTFState.new()
        var result = doc.append_from_file(folder.path_join(entry),state)
        if result != OK:
            push_error(entry + " failed " + str(result))
            quit(1)
            return
        var node = doc.generate_scene(state)
        stage.add_child(node)
        for child in node.find_children("*", "MeshInstance3D", true, false):
            for surface in child.mesh.get_surface_count():
                var material = child.get_active_material(surface)
                if material is StandardMaterial3D:
                    material.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
                    material.metallic = 0.04
                    material.roughness = 0.89
                    material.cull_mode = BaseMaterial3D.CULL_DISABLED
        loaded += 1
    print("Open3Dhk models loaded ",loaded)
    var camera = Camera3D.new()
    root.add_child(camera)
    camera.fov = 47
    camera.far = 5000
    camera.position = Vector3(args[2].to_float(),args[3].to_float(),args[4].to_float())
    camera.look_at(Vector3(args[5].to_float(),args[6].to_float(),args[7].to_float()))
    var environment = Environment.new()
    environment.background_mode = Environment.BG_COLOR
    environment.background_color = Color("92c4db")
    environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
    environment.ambient_light_color = Color("e4efff")
    environment.ambient_light_energy = 0.64
    environment.tonemap_mode = Environment.TONE_MAPPER_FILMIC
    camera.environment = environment
    var sun = DirectionalLight3D.new()
    stage.add_child(sun)
    sun.rotation_degrees = Vector3(-52,-35,0)
    sun.light_energy = 0.8
    sun.shadow_enabled = true
    sun.directional_shadow_max_distance = 550
    for frame in 12:
        await RenderingServer.frame_post_draw
    var result = root.get_texture().get_image().save_png(args[1])
    print("Open3Dhk capture ",result)
    quit(result)
