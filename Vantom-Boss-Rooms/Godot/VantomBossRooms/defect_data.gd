extends Node2D

# Presentation-only local RNG; numbers stay at their spawn position, as in StS1.
var _rng := RandomNumberGenerator.new()
var _numbers: Array[Dictionary] = []
var _age := 0.0
var _spawn := 0.0
var _size := Vector2(1920, 1080)
var _feet := PackedVector2Array()
var _eyes: Texture2D
var _font: FontFile
var _water: ColorRect
var _water_material: ShaderMaterial

func _ready() -> void:
    _water_material = ShaderMaterial.new()
    _water_material.shader = load("res://VantomBossRooms/defect_water.gdshader")
    _water_material.set_shader_parameter("water_detail", _texture("res://VantomBossRooms/defect_water_detail.png"))
    _water = ColorRect.new()
    _water.material = _water_material
    _water.mouse_filter = Control.MOUSE_FILTER_IGNORE
    _water.show_behind_parent = true
    _water.size = _size
    add_child(_water)
    _rng.randomize()
    _eyes = _texture("res://VantomBossRooms/defect_eyes.png")
    var font_path := "res://VantomBossRooms/defect_numbers.ttf"
    if FileAccess.file_exists(font_path):
        _font = FontFile.new()
        _font.data = FileAccess.get_file_as_bytes(font_path)
    else:
        _font = load(font_path) as FontFile
    for i in range(14):
        _new_number()
        _numbers[-1].age = _rng.randf_range(0.0, 2.0)

func configure(size: Vector2, feet: PackedVector2Array) -> void:
    _size = size
    _feet = feet
    if is_instance_valid(_water):
        _water.size = size

func _new_number() -> void:
    var bits := ""
    for i in range(36):
        bits += "0" if _rng.randf() < 0.5 else "1"
    _numbers.append({"pos": Vector2(_rng.randf_range(0.015, 0.91), _rng.randf_range(0.07, 0.57)), "age": 0.0, "life": _rng.randf_range(2.0, 4.0), "step": _rng.randf_range(0.1, 0.4), "bits": bits, "scale": _rng.randf_range(0.7, 1.3)})

func _process(delta: float) -> void:
    _age += delta
    if _water_material:
        _water_material.set_shader_parameter("flow_time", _age)
    for n in _numbers:
        n.age += delta
    for i in range(_numbers.size() - 1, -1, -1):
        if _numbers[i].age >= _numbers[i].life:
            _numbers.remove_at(i)
    _spawn -= delta
    if _numbers.size() < 14 and _spawn <= 0.0:
        _new_number()
        _spawn = 0.06
    queue_redraw()

func _draw() -> void:
    var unit := _size.y / 1080.0
    if _eyes:
        var eye_center := Vector2(_size.x * 0.5, _size.y * 0.32)
        for j in range(2):
            var pulse := 1.0 + cos(_age * (4.0 + j)) / (20.0 + j * 10.0)
            var eye_size := Vector2(1024 * pulse, 360) * unit * 1.2075
            draw_texture_rect(_eyes, Rect2(eye_center - eye_size * 0.5, eye_size), false, Color(0.20, 0.54, 0.78, 0.40))
    for foot in _feet:
        draw_set_transform(foot, 0, Vector2(1.0, 0.18))
        for i in range(12, 0, -1):
            draw_circle(Vector2.ZERO, (38.0 + i * 5.2) * unit, Color(0.0, 0.0, 0.0, 0.075))
        draw_set_transform(Vector2.ZERO)
    if _font:
        for n in _numbers:
            var a: float = minf(n.age * 3.0, 1.0) * minf(n.life - n.age, 1.0) * 0.33
            var count := mini(36, 1 + int(n.age / n.step))
            draw_string(_font, n.pos * _size, n.bits.substr(0, count), HORIZONTAL_ALIGNMENT_LEFT, -1, maxi(12, int(30.0 * n.scale * unit)), Color(0.28, 0.64, 0.79, a))

# Prefer the original bytes. In exported projects also accept imported resources.
func _texture(path: String) -> Texture2D:
    if FileAccess.file_exists(path):
        var image := Image.new()
        if image.load_png_from_buffer(FileAccess.get_file_as_bytes(path)) == OK:
            return ImageTexture.create_from_image(image)
    return load(path) as Texture2D
