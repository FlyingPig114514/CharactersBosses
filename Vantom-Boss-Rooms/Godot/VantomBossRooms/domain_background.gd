extends Node2D

# The existing room is rendered independently, preserving its materials/animations.
# Only the background enters this viewport; creatures, cards and UI stay in place.
var _original: Control
var _original_parent: CanvasItem
var _original_index := 0
var _original_position := Vector2.ZERO
var _original_scale := Vector2.ONE
var _original_rotation := 0.0
var _viewport: SubViewport
var _holder: Node2D
var _display: ColorRect
var _material: ShaderMaterial
var _creature: CanvasItem
var _transition: Tween
var _opening := false
var _disposed := false
var _progress := 0.0
var _sparks: Node2D
var _takeover := 1.0
var _effect := "burn"
const ORBIT_HOLD := 0.30
const LAUNCH_SECONDS := 4.60 + ORBIT_HOLD
const DISMISS_SECONDS := 1.68
const HANDOFF_SECONDS := 0.47
var _old_sky: ColorRect
var _flight: Node2D
var _codex: Node2D
const BOOK_OPEN := 2.86
const BOOK_EXIT := 1.82
var _return_from := 0.0
var _atmosphere_time := 0.0
var _data_view: SubViewport
var _data_canvas: Node2D
var _ground_points := PackedVector2Array()

func set_ground_points(points: PackedVector2Array) -> void:
    _ground_points = points

var _center := Vector2(0.3, 0.5)

func open_domain(background: Control, creature: CanvasItem, effect: String = "burn", instant: bool = false) -> void:
    if effect not in ["burn", "silent", "stars", "data", "grimoire"]:
        push_error("Unknown room " + effect)
        return
    _end_book()
    _clear_sky_fade()
    if is_instance_valid(_display) and (_effect == "stars" or (_effect == "grimoire" and effect != _effect) or (effect == "grimoire" and _effect != "data" and _effect != effect)):
        _fade_sky()
    _end_flight(true)
    _disposed = false
    var effect_changed := _effect != effect
    _effect = effect
    _creature = creature
    var already_open := is_instance_valid(_viewport)
    if not already_open:
        _original = background
        _original_parent = background.get_parent()
        _original_index = background.get_index()
        _original_position = background.position
        _original_scale = background.scale
        _original_rotation = background.rotation
        _viewport = SubViewport.new()
        _viewport.disable_3d = true
        _viewport.transparent_bg = true
        _viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
        add_child(_viewport)
        _holder = Node2D.new()
        _viewport.add_child(_holder)
        background.reparent(_holder, false)
        _restore_transform()
        _material = ShaderMaterial.new()
        _material.set_shader_parameter("room_texture", _viewport.get_texture())
        _display = ColorRect.new()
        _display.name = "DomainDisplay"
        _display.mouse_filter = Control.MOUSE_FILTER_IGNORE
        # v0.2.1629：客人端实测「换完背景，双方模型和血条全不见了」⇒ 满屏遮罩的 z 改成
        # **绝对**（不跟战斗房的层级链走）并压到画布最底层，保证永远画在生物后面。
        _display.z_as_relative = false
        _display.z_index = -4096
        _display.material = _material
        add_child(_display)
        _sparks = Node2D.new()
        _sparks.set_script(load("res://VantomBossRooms/domain_sparks.gd"))
        _display.add_child(_sparks)
    # Select on every activation, including another character taking over a domain.
    if not already_open or effect_changed:
        var shader_name := "domain_burn"
        match _effect:
            "silent": shader_name = "domain_silent"
            "data": shader_name = "domain_data"
            "burn": shader_name = "domain_burn"
            "grimoire": shader_name = "domain_grimoire"
            "stars": shader_name = "domain_stars"
        _material.shader = load("res://VantomBossRooms/" + shader_name + ".gdshader")
        _material.set_shader_parameter("room_texture", _viewport.get_texture())
        if _effect == "grimoire":
            _material.set_shader_parameter("grimoire", load("res://VantomBossRooms/grimoire.png"))
        if _effect == "silent":
            _material.set_shader_parameter("homeland_texture", load("res://VantomBossRooms/silent_moonlit_bones.png"))
        if _effect == "burn":
            _material.set_shader_parameter("camp_texture", load("res://VantomBossRooms/ironclad_burning_camp.png"))
        if _effect == "stars":
            _atmosphere_time = 0.0
            _material.set_shader_parameter("starfield_texture", load("res://VantomBossRooms/regent_starfield.png"))
            _material.set_shader_parameter("preon_texture", load("res://VantomBossRooms/preon_planet.png"))
            _material.set_shader_parameter("sky_mask_texture", load("res://VantomBossRooms/preon_sky_mask.png"))
            _material.set_shader_parameter("preon_light_curve", load("res://VantomBossRooms/preon_light_curve.png"))
            _material.set_shader_parameter("atmosphere_time", _atmosphere_time)
        if _effect == "data":
            if not is_instance_valid(_data_view):
                _data_view = SubViewport.new()
                _data_view.disable_3d = true
                _data_view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
                add_child(_data_view)
                _data_canvas = Node2D.new()
                _data_canvas.set_script(load("res://VantomBossRooms/defect_data.gd"))
                _data_view.add_child(_data_canvas)
            _material.set_shader_parameter("data_texture", _data_view.get_texture())
        elif is_instance_valid(_data_view):
            _data_view.queue_free()
            _data_view = null
            _data_canvas = null
        _set_progress(_progress)
    if is_instance_valid(_transition):
        _transition.kill()
    _opening = true
    _update_layout()
    _material.set_shader_parameter("receding", false)
    if instant:
        _atmosphere_time = 0.0
        _set_takeover(1.0)
        _set_progress(1.0)
        return
    if _effect == "stars":
        _set_takeover(1.0)
        _atmosphere_time = 0.0
        _material.set_shader_parameter("atmosphere_time", 0.0)
        _start_flight()
        _launch(0.0)
        _transition = create_tween()
        _transition.tween_method(_launch, 0.0, LAUNCH_SECONDS, LAUNCH_SECONDS)
        _transition.tween_callback(_end_flight)
        return
    if _effect == "grimoire":
        _atmosphere_time = 0.0
        _material.set_shader_parameter("atmosphere_time", 0.0)
        _set_takeover(1.0)
        _transition = create_tween()
        if already_open and not effect_changed and _progress > 0.99:
            _set_progress(1.0)
            _transition.tween_method(_set_takeover, 0.0, 1.0, 1.2)
        else:
            _codex = Node2D.new()
            _codex.set_script(load("res://VantomBossRooms/grimoire_fold.gd"))
            add_child(_codex)
            _codex.call("bind_scene",get_node_or_null("../../AllyContainer"),get_node_or_null("../../EnemyContainer"))
            _book_pose(0.0)
            _transition.tween_method(_book_pose,0.0,BOOK_OPEN,BOOK_OPEN)
            _transition.tween_callback(_end_book)
        return
    if already_open and _progress > 0.99:
        _set_takeover(0.0)
        _transition = create_tween()
        _transition.tween_method(_set_takeover, 0.0, 1.0, 1.8)
    else:
        _set_takeover(1.0)
        _transition = create_tween()
        if _effect == "burn":
            _transition.tween_method(_set_progress, _progress, 1.0, 2.4).set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_OUT)
        else:
            _transition.tween_method(_set_progress, _progress, 1.0, 2.4).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

func _book_pose(seconds: float) -> void:
    _set_progress(smoothstep(0.79,0.98,seconds))
    if is_instance_valid(_codex):
        _codex.call("pose",seconds,_display.size)

func _end_book() -> void:
    if is_instance_valid(_codex):
        _codex.call("finish")
        _codex.queue_free()
    _codex = null

func _book_return(seconds: float) -> void:
    _set_progress(_return_from * (1.0 - seconds / BOOK_EXIT))

func _start_flight() -> void:
    _flight = Node2D.new()
    _flight.set_script(load("res://VantomBossRooms/regent_flight.gd"))
    _display.add_child(_flight)
    _flight.call("bind_scene", _creature if is_instance_valid(_creature) else null, get_node_or_null("../../EnemyContainer"))

# Keep the previous sky over the next background just long enough to blend
# the takeover. It uses the live room texture and never captures creatures or UI.
func _fade_sky() -> void:
    _old_sky = ColorRect.new()
    _old_sky.mouse_filter = Control.MOUSE_FILTER_IGNORE
    _old_sky.material = _material.duplicate() as ShaderMaterial
    _display.add_child(_old_sky)
    _old_sky.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
    var fade := _old_sky.create_tween()
    fade.tween_property(_old_sky, "modulate:a", 0.0, HANDOFF_SECONDS).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
    fade.tween_callback(_old_sky.queue_free)

func _clear_sky_fade() -> void:
    if is_instance_valid(_old_sky):
        _old_sky.hide()
        _old_sky.queue_free()
    _old_sky = null

func _end_flight(interrupted: bool = false) -> void:
    if is_instance_valid(_flight):
        _flight.call("finish", HANDOFF_SECONDS if interrupted else 0.0)
        _flight.queue_free()
    _flight = null
    if _effect == "stars" and is_instance_valid(_material):
        _material.set_shader_parameter("launch_dim", 0.0)

func _launch(seconds: float) -> void:
    # Give the core a beat alone. Preserve the original ascent and landing curves.
    var reveal_time := seconds - ORBIT_HOLD
    _set_progress(smoothstep(1.87, 3.13, reveal_time))
    _material.set_shader_parameter("launch_dim", smoothstep(0.20, 1.26, seconds) * (1.0 - smoothstep(2.12, 3.08, reveal_time)))
    _flight.call("pose", seconds, _progress, false, _center * _display.size, _display.size, ORBIT_HOLD)

func _dismiss(seconds: float) -> void:
    _set_progress(_return_from * (1.0 - smoothstep(0.05, 1.32, seconds)))
    _flight.call("pose", seconds, _progress, true, _center * _display.size, _display.size)

func _set_takeover(value: float) -> void:
    _takeover = value
    if is_instance_valid(_material):
        _material.set_shader_parameter("takeover", value)

func _set_progress(value: float) -> void:
    _progress = value
    if is_instance_valid(_material):
        _material.set_shader_parameter("progress", value)

func _process(delta: float) -> void:
    if is_instance_valid(_viewport):
        _update_layout()
        if _effect in ["silent","stars","grimoire"]:
            _atmosphere_time += delta
            _material.set_shader_parameter("atmosphere_time", _atmosphere_time)
        var size := get_viewport().get_visible_rect().size
        var origin := _center * size
        var extent := origin.max(size - origin).length()
        var front := _takeover if _takeover < 0.998 else _progress
        var radius := front * (extent + 120.0) - 75.0
        _sparks.call("advance", delta, origin, radius, size, _effect == "burn" and front > 0.002 and front < 0.998, not _opening)

func _update_layout() -> void:
    if not is_instance_valid(_original_parent):
        return
    var view_size := get_viewport().get_visible_rect().size
    if view_size.x < 1.0 or view_size.y < 1.0:
        return
    transform = (get_parent() as CanvasItem).get_global_transform_with_canvas().affine_inverse()
    _viewport.size = Vector2i(view_size)
    _holder.transform = _original_parent.get_global_transform_with_canvas()
    if is_instance_valid(_data_view):
        _data_view.size = Vector2i(view_size)
        _data_canvas.call("configure", view_size, _ground_points)
    _display.size = view_size
    _material.set_shader_parameter("view_size", view_size)
    if is_instance_valid(_creature):
        var hitbox: Control = _creature.get("Hitbox")
        if is_instance_valid(hitbox):
            var core := hitbox.get_global_transform_with_canvas() * (hitbox.size * Vector2(0.5, 0.52))
            if _effect == "stars":
                core = hitbox.get_global_transform_with_canvas() * (hitbox.size * Vector2(0.5, 1.0))
            _center = core / view_size
    _material.set_shader_parameter("center", _center)

func close_domain() -> void:
    if not is_instance_valid(_viewport) or not _opening:
        return
    _opening = false
    if is_instance_valid(_sparks):
        _sparks.call("clear_sparks")
    if is_instance_valid(_transition):
        _transition.kill()
    _end_flight(true)
    _material.set_shader_parameter("receding", true)
    if _effect == "grimoire":
        _end_book()
        if _progress < 0.001:
            dispose_domain()
            return
        _return_from = _progress
        _transition = create_tween()
        _transition.tween_method(_book_return,0.0,BOOK_EXIT,BOOK_EXIT)
        _transition.tween_callback(dispose_domain)
        return
    if _effect == "stars":
        if _progress <= 0.001:
            dispose_domain()
            return
        _return_from = _progress
        _start_flight()
        _dismiss(0.0)
        _transition = create_tween()
        _transition.tween_method(_dismiss, 0.0, DISMISS_SECONDS, DISMISS_SECONDS)
        _transition.tween_callback(dispose_domain)
        return
    _transition = create_tween()
    if _effect == "burn":
        _transition.tween_method(_set_progress, _progress, 0.0, 1.7).set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_IN)
    else:
        _transition.tween_method(_set_progress, _progress, 0.0, 1.7).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
    if _effect == "burn":
        # Let the last flakes drift out over the restored room before disposal.
        _transition.tween_interval(0.85)
    _transition.tween_callback(dispose_domain)

func dispose_domain(restore_background: bool = true) -> void:
    if _disposed:
        return
    _clear_sky_fade()
    _end_flight()
    _end_book()
    _disposed = true
    _opening = false
    if is_instance_valid(_sparks):
        _sparks.call("clear_sparks")
    if is_instance_valid(_transition):
        _transition.kill()
    if restore_background and is_instance_valid(_original) and is_instance_valid(_original_parent) and not _original_parent.is_queued_for_deletion():
        _original.reparent(_original_parent, false)
        _original_parent.move_child(_original, mini(_original_index, _original_parent.get_child_count() - 1))
        _restore_transform()
    if is_instance_valid(_display):
        _display.queue_free()
    if is_instance_valid(_viewport):
        _viewport.queue_free()
    if is_instance_valid(_data_view):
        _data_view.queue_free()
    _data_view = null
    _data_canvas = null
    _display = null
    _viewport = null
    _original = null
    _material = null
    _progress = 0.0

func _exit_tree() -> void:
    dispose_domain(false)

func _restore_transform() -> void:
    _original.position = _original_position
    _original.scale = _original_scale
    _original.rotation = _original_rotation
