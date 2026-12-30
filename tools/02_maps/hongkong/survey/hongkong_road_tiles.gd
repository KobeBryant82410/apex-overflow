extends SceneTree

const REGIONS = [
    ["11-SW-4D", "T35250168000106E12", Rect2i(5240, 730, 805, 270), "tst", [
        [Vector2(130, 28), Vector2(404, 0), Vector2(431, 152), Vector2(125, 184)],
        [Vector2(452, 181), Vector2(530, 175), Vector2(537, 244), Vector2(460, 250)],
        [Vector2(550, 0), Vector2(636, 0), Vector2(649, 133), Vector2(562, 143)],
    ]],
    ["11-SW-9A", "T34500162000106E12", Rect2i(175, 5005, 440, 420), "central", [
        [Vector2(199, -7), Vector2(429, 121), Vector2(284, 378), Vector2(47, 243)],
        [Vector2(127, 357), Vector2(205, 392), Vector2(190, 420), Vector2(85, 420)],
    ]],
]

func refine_crossing(mask: Image):
    var heading := Vector2(68.0, -4.9).normalized()
    var step := Vector2(-heading.y, heading.x)
    for row in range(174 * 4, 254 * 4):
        for column in range(450 * 4, 540 * 4):
            var offset := (Vector2(column,row) + Vector2(0.5,0.5)) / 4.0 - Vector2(459,185)
            var stripe := roundf(offset.dot(step) / 10.0)
            var distance := absf(offset.dot(step) - stripe * 10.0)
            var width := 1.45
            var along := offset.dot(heading)
            if stripe < 0 or stripe > 6 or along < 0 or along > 68:
                mask.set_pixel(column, row, Color.BLACK)
                continue
            var evidence := mask.get_pixel(column, row).r
            var coverage := 1.0 - smoothstep(width - 0.18, width + 0.18, distance)
            mask.set_pixel(column, row, Color.WHITE * coverage * lerpf(0.68, 1.0, evidence))

func road_paint(crop: Image, boundaries: Array, name: String) -> Image:
    var mask := Image.create_empty(crop.get_width(), crop.get_height(), false, Image.FORMAT_L8)
    for boundary in boundaries:
        var polygon := PackedVector2Array(boundary)
        var extent := Rect2i(Rect2(polygon[0], Vector2.ZERO))
        for point in polygon:
            extent = extent.expand(Vector2i(point))
        extent = extent.intersection(Rect2i(Vector2i.ZERO, crop.get_size()))
        for row in range(extent.position.y, extent.end.y):
            for column in range(extent.position.x, extent.end.x):
                var color := crop.get_pixel(column, row)
                if color.r < 0.32 or color.r < color.g * 0.99 or color.g - color.b < 0.055:
                    continue
                if Geometry2D.is_point_in_polygon(Vector2(column, row), polygon):
                    var paint := smoothstep(0.055, 0.19, color.g - color.b)
                    var edge := mini(mini(column, row), mini(crop.get_width()-1-column, crop.get_height()-1-row))
                    mask.set_pixel(column, row, Color.WHITE * paint * smoothstep(0.0, 7.0, edge))
    mask.resize(crop.get_width() * 4, crop.get_height() * 4, Image.INTERPOLATE_CUBIC)
    if name == "tst":
        refine_crossing(mask)
    var coverage := mask.get_data()
    var ramp := PackedByteArray()
    for value in 256:
        ramp.append(roundi(255.0 * smoothstep(0.36, 0.84, value / 255.0)))
    for pixel in coverage.size():
        coverage[pixel] = ramp[coverage[pixel]]
    return Image.create_from_data(mask.get_width(), mask.get_height(), false, Image.FORMAT_L8, coverage)

func _initialize():
    var args = OS.get_cmdline_user_args()
    if args.size() != 2:
        push_error("Expected LandsD scene directory and destination hongkong/road directory")
        quit(1)
        return
    var output = args[1]
    DirAccess.make_dir_recursive_absolute(output)
    for region in REGIONS:
        var path = args[0].path_join("%s/TERRAIN(TB)/%s/%s_001.jpg" % [region[0],region[1],region[1]])
        var image = Image.load_from_file(path)
        var target = output.path_join(region[3] + ".png")
        if not image or road_paint(image.get_region(region[2]), region[4], region[3]).save_png(target) != OK:
            push_error("Cannot extract " + path)
            quit(1)
            return
        print(path, " -> ", target)
    quit()
