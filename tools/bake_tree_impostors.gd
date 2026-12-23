extends SceneTree

const VIEW_SIZE := 512
const CAMERA_PADDING := 1.06

const TREES := [
	{
		"key": "tree_small_02",
		"source": "res://assets/models/city_trees_scan/tree_small_02/tree_small_02_1k.gltf",
	},
	{
		"key": "fir_sapling_medium",
		"source": "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
	},
]

var _viewport: SubViewport
var _camera: Camera3D
var _tree_root: Node3D


func _initialize() -> void:
	call_deferred("_run")


func _run() -> void:
	DisplayServer.window_set_size(Vector2i(360, 360))
	_viewport = SubViewport.new()
	_viewport.size = Vector2i(VIEW_SIZE, VIEW_SIZE)
	_viewport.own_world_3d = true
	_viewport.transparent_bg = true
	_viewport.msaa_3d = Viewport.MSAA_8X
	_viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(_viewport)

	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color(0.0, 0.0, 0.0, 0.0)
	environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	environment.ambient_light_color = Color("#a9c7e4")
	environment.ambient_light_energy = 1.0
	environment.ambient_light_sky_contribution = 0.0
	environment.tonemap_mode = Environment.TONE_MAPPER_AGX
	environment.tonemap_exposure = 1.1
	environment.tonemap_agx_white = 4.8
	environment.tonemap_agx_contrast = 1.24
	_viewport.add_child(WorldEnvironment.new())
	(_viewport.get_child(_viewport.get_child_count() - 1) as WorldEnvironment).environment = environment

	var sun := DirectionalLight3D.new()
	sun.light_color = Color("#fff0d2")
	sun.light_energy = 1.75
	sun.rotation_degrees = Vector3(-47.0, -38.0, 0.0)
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 24.0
	_viewport.add_child(sun)

	_camera = Camera3D.new()
	_camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	_camera.near = 0.05
	_camera.far = 50.0
	_viewport.add_child(_camera)

	for item in TREES:
		await _bake_tree(item["key"], item["source"])
	print("[TreeImpostorBake] done")
	quit()


func _bake_tree(key: String, source: String) -> void:
	if _tree_root != null:
		_tree_root.queue_free()
		await process_frame

	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	var err := doc.append_from_file(source, state)
	if err != OK:
		push_error("[TreeImpostorBake] glTF load failed for %s: %s" % [source, err])
		return
	var scene := doc.generate_scene(state) as Node3D
	if scene == null:
		push_error("[TreeImpostorBake] empty glTF scene: %s" % source)
		return

	var mesh_instance := _find_first_mesh(scene)
	if mesh_instance == null or mesh_instance.mesh == null:
		push_error("[TreeImpostorBake] no mesh in %s" % source)
		scene.free()
		return

	var mesh: Mesh = mesh_instance.mesh
	var mesh_transform := mesh_instance.transform
	var bounds: AABB = mesh_transform * mesh.get_aabb()
	var center := bounds.position + bounds.size * 0.5
	var span := maxf(bounds.size.x, maxf(bounds.size.y, bounds.size.z)) * CAMERA_PADDING

	_tree_root = Node3D.new()
	_tree_root.name = key
	_viewport.add_child(_tree_root)
	var render_mesh := MeshInstance3D.new()
	var foliage_mesh := ArrayMesh.new()
	for surface in mesh.get_surface_count():
		var source_material := mesh.surface_get_material(surface) as BaseMaterial3D
		if source_material == null or not _is_foliage(source_material):
			continue
		foliage_mesh.add_surface_from_arrays(mesh.surface_get_primitive_type(surface), mesh.surface_get_arrays(surface))
		var target_surface := foliage_mesh.get_surface_count() - 1
		foliage_mesh.surface_set_material(target_surface, _tune_material(source_material))
	if foliage_mesh.get_surface_count() == 0:
		push_error("[TreeImpostorBake] no foliage surfaces in %s" % source)
		scene.free()
		_tree_root.queue_free()
		return
	render_mesh.mesh = foliage_mesh
	render_mesh.transform = mesh_transform
	_tree_root.add_child(render_mesh)
	scene.free()

	_camera.size = span
	var distance := maxf(10.0, span * 2.0)
	var edge_fill := Color8(45, 59, 29) if key.begins_with("fir") else Color8(67, 87, 43)

	_camera.look_at_from_position(center + Vector3(0.0, 0.0, distance), center, Vector3.UP)
	var front := await _capture_view(edge_fill)
	_camera.look_at_from_position(center + Vector3(distance, 0.0, 0.0), center, Vector3.UP)
	var side := await _capture_view(edge_fill)

	var atlas := Image.create(VIEW_SIZE * 2, VIEW_SIZE, false, Image.FORMAT_RGBA8)
	atlas.blit_rect(front, Rect2i(0, 0, VIEW_SIZE, VIEW_SIZE), Vector2i(0, 0))
	atlas.blit_rect(side, Rect2i(0, 0, VIEW_SIZE, VIEW_SIZE), Vector2i(VIEW_SIZE, 0))
	var out_dir := ProjectSettings.globalize_path("res://assets/models/city_trees_scan/baked/%s" % key)
	DirAccess.make_dir_recursive_absolute(out_dir)
	var out_path := out_dir.path_join("impostor.png")
	var save_err := atlas.save_png(out_path)
	var meta_path := out_dir.path_join("impostor.json")
	var meta_file := FileAccess.open(meta_path, FileAccess.WRITE)
	if meta_file != null:
		meta_file.store_string(JSON.stringify({
			"span": span,
			"cx": center.x,
			"cy": center.y,
			"cz": center.z,
		}))
		meta_file.close()
	print("[TreeImpostorBake] %s span=%.4f center=%s save=%s path=%s" % [key, span, center, save_err, out_path])


func _find_first_mesh(node: Node) -> MeshInstance3D:
	if node is MeshInstance3D and (node as MeshInstance3D).mesh != null:
		return node as MeshInstance3D
	for child in node.get_children():
		var found := _find_first_mesh(child)
		if found != null:
			return found
	return null


func _tune_material(source: BaseMaterial3D) -> BaseMaterial3D:
	var material := source.duplicate() as BaseMaterial3D
	var is_foliage := _is_foliage(material)
	material.transparency = BaseMaterial3D.TRANSPARENCY_DISABLED
	material.cull_mode = BaseMaterial3D.CULL_DISABLED
	material.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
	if is_foliage:
		material.roughness = 0.82
		material.metallic = 0.0
		material.backlight_enabled = true
		material.backlight = Color(0.12, 0.22, 0.055)
		material.albedo_color = Color(
			0.80 * material.albedo_color.r,
			0.97 * material.albedo_color.g,
			0.73 * material.albedo_color.b,
			material.albedo_color.a
		)
	else:
		material.roughness = 0.93
		material.metallic = 0.0
		material.albedo_color = Color(
			0.96 * material.albedo_color.r,
			0.95 * material.albedo_color.g,
			0.92 * material.albedo_color.b,
			material.albedo_color.a
		)
	return material


func _is_foliage(material: BaseMaterial3D) -> bool:
	var material_name := material.resource_name.to_lower()
	return (
		material_name.contains("leaves")
		or material_name.contains("leaf")
		or material_name.contains("twigs")
		or material_name.contains("needle")
	)


func _capture_view(edge_fill: Color) -> Image:
	await process_frame
	await process_frame
	await RenderingServer.frame_post_draw
	var image := _viewport.get_texture().get_image()
	image.convert(Image.FORMAT_RGBA8)
	# Transparent viewports resolve MSAA against black; undo the premultiplication
	# so alpha-scissor foliage edges keep their original leaf color.
	var data := image.get_data()
	for index in range(0, data.size(), 4):
		var alpha := data[index + 3]
		if alpha > 0 and alpha < 255:
			data[index] = int(minf(255.0, data[index] * 255.0 / alpha))
			data[index + 1] = int(minf(255.0, data[index + 1] * 255.0 / alpha))
			data[index + 2] = int(minf(255.0, data[index + 2] * 255.0 / alpha))
		elif alpha == 0:
			data[index] = int(roundf(edge_fill.r * 255.0))
			data[index + 1] = int(roundf(edge_fill.g * 255.0))
			data[index + 2] = int(roundf(edge_fill.b * 255.0))
	image.set_data(VIEW_SIZE, VIEW_SIZE, false, Image.FORMAT_RGBA8, data)
	return image
