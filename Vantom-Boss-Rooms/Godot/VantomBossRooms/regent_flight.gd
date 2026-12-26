extends Node2D

# Only lives during a transition. Coordinates are viewport pixels, independent of
# room zoom and the scale of the Spine skeleton.
const GOLD := Color(1.0, 0.68, 0.22)
const CREAM := Color(1.0, 0.94, 0.74)
const ICE := Color(0.32, 0.81, 1.0)
const HOME := "res://VantomBossRooms/"
var _body: Node2D
var _box: Control
var _state_display: CanvasItem
var _alpha_before := 1.0
var _last_alpha := 1.0
var _fading := false
var _hold := 0.0
var _marker: Node2D
var _marker_scale := Vector2.ONE
var _anchor := Vector2.ZERO
var _moved := false
var _last_write := Vector2.ZERO
var _jets: ColorRect
var _overlay: BackBufferCopy
var _marks: Array[Dictionary] = []
var _origin: Vector2
var _clock: float
var _unit := 1.0
var _height := 0.0
var _returning := false
var _burn := 0.0
var _spark: Texture2D
var _finished := false

func _panel(shader: Shader) -> ColorRect:
    var rect := ColorRect.new()
    rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
    var mat := ShaderMaterial.new()
    mat.shader = shader
    rect.material = mat
    rect.visible = false
    return rect

func bind_scene(caster: CanvasItem, enemies: Node) -> void:
    var glow := GradientTexture2D.new()
    glow.width = 96
    glow.height = 96
    glow.fill = GradientTexture2D.FILL_RADIAL
    glow.fill_from = Vector2(0.5,0.5)
    glow.fill_to = Vector2(1.0,0.5)
    glow.gradient = Gradient.new()
    glow.gradient.offsets = PackedFloat32Array([0.0,0.22,0.5,1.0])
    glow.gradient.colors = PackedColorArray([Color.WHITE,Color(1,1,1,0.62),Color(1,1,1,0.20),Color(1,1,1,0)])
    _spark = glow
    if is_instance_valid(caster):
        _body = caster.get("Body") as Node2D
        _box = caster.get("Hitbox") as Control
        _state_display = caster.get_node_or_null("HealthBar") as CanvasItem
    _jets = _panel(load(HOME + "regent_thruster.gdshader"))
    add_child(_jets)
    if not is_instance_valid(enemies):
        return
    # Capture once after ALL creatures. A screen read on the first enemy alone
    # would sample scenery where subsequent enemies have not yet been drawn.
    _overlay = BackBufferCopy.new()
    _overlay.copy_mode = BackBufferCopy.COPY_MODE_VIEWPORT
    _overlay.hide()
    enemies.get_parent().add_child(_overlay)
    var shader: Shader = load(HOME + "regent_summon.gdshader")
    for enemy in enemies.get_children():
        var box := enemy.get_node_or_null("Hitbox") as Control
        if not is_instance_valid(box) or not enemy.is_visible_in_tree():
            continue
        var rim := _panel(shader)
        _overlay.add_child(rim)
        _marks.append({"box":box, "rim":rim, "point":Vector2.ZERO, "size":0.0, "pulse":0.0, "start":-1.0})

func _metric(p: Vector2) -> float:
    return (p * Vector2(1.0,2.65)).length()

func _summon(progress: float, view: Vector2) -> void:
    if not is_instance_valid(_overlay):
        return
    var any_lit := false
    var to_overlay := _overlay.get_global_transform_with_canvas().affine_inverse()
    var extent := maxf(maxf(_metric(-_origin),_metric(view-_origin)),
        maxf(_metric(Vector2(view.x,0)-_origin),_metric(Vector2(0,view.y)-_origin)))
    var radius := progress * (extent + 160.0 * view.y / 1080.0) - 80.0 * view.y / 1080.0
    for mark in _marks:
        mark.pulse = 0.0
        if not is_instance_valid(mark.rim):
            continue
        var rim: ColorRect = mark.rim
        rim.hide()
        if not is_instance_valid(mark.box):
            continue
        var box: Control = mark.box
        if not box.is_visible_in_tree():
            continue
        var xf := box.get_global_transform_with_canvas()
        var point := xf * (box.size * Vector2(0.5,1.0))
        var width := (xf.x * box.size.x).length()
        var delta := radius - _metric(point-_origin)
        if mark.start < 0.0 and ((delta >= -width*0.48 and not _returning) or (delta <= width*0.48 and _returning)):
            mark.start = _clock
        if mark.start < 0.0:
            continue
        var phase := (_clock - float(mark.start)) / (0.45 if _returning else 0.57)
        var pulse := smoothstep(0.0,0.19,phase)*(1.0-smoothstep(0.32,1.0,phase))
        if pulse < 0.001:
            continue
        mark.pulse = pulse * (0.66 if _returning else 1.0)
        mark.point = point
        mark.size = clampf(width*0.55,56.0*_unit,183.0*_unit)
        var footprint := (to_overlay * xf) * Rect2(-box.size * 0.11,box.size * 1.22)
        rim.position = footprint.position
        rim.size = footprint.size
        rim.material.set_shader_parameter("release_tint",_returning)
        rim.material.set_shader_parameter("strength",pulse * (0.52 if _returning else 1.0))
        rim.material.set_shader_parameter("sweep",phase if _returning else 1.0-phase)
        rim.material.set_shader_parameter("pixel_scale",_unit)
        rim.show()
        any_lit = true
    _overlay.visible = any_lit

func _motion_time() -> float:
    # Only pause the flight clock after the trailing plume clears the frame.
    return _clock - clampf(_clock - 2.12, 0.0, _hold)

func _lift(t: float, distance_px: float) -> float:
    # Hold the throne down until the native card flash clears. Match velocity
    # across the transition from hovering to full thrust.
    var squat := -8.0*_unit
    var hover := minf(111.0*_unit, distance_px*0.18)
    if t < 0.69:
        return squat*smoothstep(0.19,0.66,t)
    if t < 1.60:
        var u := (t-0.69)/0.91
        return lerpf(squat,hover,u*u*(1.55-0.55*u))
    if t < 2.01:
        var u := (t-1.60)/0.41
        var speed := (hover-squat)*1.45/0.91
        var drift := speed*(t-1.60)
        return hover+drift+(distance_px-hover-speed*0.41)*u*u*u
    if t < 2.86:
        return distance_px
    if t < 4.38:
        var u := (t-2.86)/1.52
        # Enter already moving, then let the jets arrest the descent.
        return distance_px*(1.0-u)*(1.0-u)*(1.0+0.62*u)
    return 0.0

func _move_body(amount: float) -> void:
    if not is_instance_valid(_body) or not _body.is_inside_tree():
        return
    var parent := _body.get_parent() as CanvasItem
    if not is_instance_valid(parent):
        return
    var inverse := parent.get_global_transform_with_canvas().affine_inverse()
    if not _moved or not _body.position.is_equal_approx(_last_write):
        _anchor = _body.position
    _moved = true
    _last_write = _anchor + inverse.basis_xform(Vector2(0,-amount))
    _body.position = _last_write

# NCreatureStateDisplay parents both HP and powers. Relinquish the alpha
# channel if the game starts its own animation (death, hiding UI, etc.).
func _fade_status(factor: float) -> void:
    if not is_instance_valid(_state_display):
        return
    if _fading and not is_equal_approx(_state_display.modulate.a, _last_alpha):
        _fading = false
        _state_display = null
        return
    if not _fading:
        if factor >= 1.0:
            return
        _alpha_before = _state_display.modulate.a
        _fading = true
    _state_display.modulate.a = _alpha_before * factor
    _last_alpha = _state_display.modulate.a
    if factor >= 1.0:
        _fading = false

func pose(seconds: float, progress: float, returning: bool, origin: Vector2, view: Vector2, hold: float = 0.0) -> void:
    _clock = seconds
    _hold = hold
    var t := _motion_time()
    _origin = origin
    _returning = returning
    _unit = view.y/1080.0
    if is_instance_valid(_box):
        var xf := _box.get_global_transform_with_canvas()
        _unit = clampf(xf.x.length()*_box.size.x/230.0,0.44*_unit,1.65*_unit)
    _summon(progress,view)
    if not returning and is_instance_valid(_body):
        # The Vantom marker follows the stationary hitbox. Reveal it on landing.
        # Only bind the local caster's glyph, never another player's marker.
        if not is_instance_valid(_marker) and t > 0.0 and t < 0.30 and is_instance_valid(_box):
            var vfx := _box.get_node_or_null("../../../../CombatVfxContainer")
            if is_instance_valid(vfx):
                var head := _box.get_global_transform_with_canvas() * (_box.size * Vector2(0.5,0))
                for child in vfx.get_children():
                    if not (child is Node2D and child.has_node("RearOrbit") and child.has_node("FrontOrbit")):
                        continue
                    var diff: Vector2 = child.get_global_transform_with_canvas().origin - head
                    if absf(diff.x) < 20.0*_unit and diff.y < 0 and diff.y > -180.0*_unit:
                        _marker = child
                        _marker_scale = _marker.scale
                        break
        if is_instance_valid(_marker):
            _marker.scale = _marker_scale * maxf(0.001,smoothstep(4.06,4.57,t))
        _height = _lift(t,origin.y+236.0*_unit)
        _move_body(_height)
        var fade := smoothstep(1.05,1.60,t) * (1.0-smoothstep(3.91,4.38,t))
        _fade_status(1.0-fade)
        var pilot := smoothstep(0.16,0.39,t)*(0.41+0.11*sin(17.0*t))*(1.0-smoothstep(0.52,0.78,t))
        var hover := smoothstep(0.44,0.91,t)*(1.0-smoothstep(1.92,2.12,t))
        var surge := smoothstep(1.40,1.77,t)*(1.0-smoothstep(1.95,2.12,t))
        var approach := smoothstep(2.84,3.17,t)*(1.0-smoothstep(4.17,4.57,t))
        var brake := smoothstep(3.43,3.91,t)*(1.0-smoothstep(4.03,4.40,t))
        _burn = clampf(pilot+hover*0.59+surge*0.41+approach*0.42+brake*0.53,0.0,1.0)
        _jets.visible = _burn > 0.008
        var w := 230.0*_unit
        var reach := 0.14+0.66*hover+0.72*surge+0.28*approach+0.57*brake
        _jets.size = Vector2(w*2.5,w*(reach+0.46))
        _jets.position = origin - Vector2(w*1.25,_height+w*(0.26+0.162))
        _jets.material.set_shader_parameter("seconds",t)
        _jets.material.set_shader_parameter("throttle",_burn)
        _jets.material.set_shader_parameter("reach",reach)
        _jets.material.set_shader_parameter("floor_limit",_height/w+0.184)
        _jets.material.set_shader_parameter("height_ratio",reach+0.46)
    queue_redraw()

func _glow(p: Vector2, span: Vector2, tint: Color, alpha: float) -> void:
    draw_texture_rect(_spark,Rect2(p-span*0.5,span),false,Color(tint,alpha))

func _star(p: Vector2, r: float, tint: Color, alpha: float, aspect: float = 1.0) -> void:
    if r < 0.85 or alpha <= 0.001:
        return
    var pts := PackedVector2Array()
    for i in 8:
        var ray := Vector2.from_angle(i*PI/4.0) * Vector2(1.0,aspect)
        pts.append(ray*r*(0.21 if i%2 else 1.0))
    draw_set_transform(p)
    draw_colored_polygon(pts, Color(tint,alpha))
    draw_set_transform(Vector2.ZERO)

func _seal(p: Vector2, r: float, a: float) -> void:
    if a < 0.001:
        return
    var rim := ICE if _returning else GOLD
    var highlight := Color(0.77,0.94,1.0) if _returning else CREAM
    _glow(p,Vector2(2.8,0.47)*r,rim,a*0.54)
    draw_set_transform(p,0.0,Vector2(1,0.24))
    draw_arc(Vector2.ZERO,r,0,TAU,64,Color(rim,a),3.5*_unit,true)
    for i in 4:
        var u := i*PI*0.5 + _clock*2.6
        draw_arc(Vector2.ZERO,0.82*r,u,u+1.24,22,Color(highlight,a),2.4*_unit,true)
    _star(p,r*0.77,highlight,a*0.92,0.24)
    for side in [-1,1]:
        _star(p+Vector2(side*r,0),9.0*_unit,rim,a,1.64)

func _dust(age: float, strength: float, duration: float) -> void:
    var time := age/duration
    if time <= 0.0 or time >= 1.0:
        return
    for i in 36:
        var u := (time - (i%9)*0.033)/(0.56+0.16*absf(cos(i*4.3)))
        if u <= 0.0 or u >= 1.0:
            continue
        var side := 1.0 if i%2 == 0 else -1.0
        var x := 51.0+(1.0-pow(1.0-u,2.0))*(94.0+122.0*absf(sin(i*3.91)))
        var y := u*(19.0+65.0*absf(cos(i*1.73))) + 6.0*sin(i)
        var pos := _origin + Vector2(side*x,-y)*_unit*strength
        var alpha := smoothstep(0.0,0.16,u)*(1.0-smoothstep(0.23,1.0,u))
        var r := (16.0+u*41.0+11.0*sin(i*0.79))*_unit*strength
        var tint := Color(0.68,0.84,0.98).lerp(Color(0.53,0.48,0.47),u)
        _glow(pos,Vector2(3.4,2.2)*r,tint,0.41*alpha)
        _glow(pos+Vector2(side*r*0.28,-r*0.29),Vector2(1.95,1.36)*r,tint,0.34*alpha)
        if i%3 == 0:
            _star(pos+Vector2(side*20,-24)*_unit,4*_unit,GOLD,alpha,1.8)

# Two tilted tracks cross around the same star. The horizon itself stays level.
func _orbits(p: Vector2, radius: float, alpha: float) -> void:
    if alpha < 0.005 or radius < 1.0:
        return
    for lane in [-1.0,1.0]:
        var tint := GOLD if lane > 0 else ICE
        var tilt: float = lane*0.36
        var theta: float = _clock*lane*4.1 + (1.6 if lane < 0 else 0.0)
        var radii := Vector2(radius,radius*0.29)
        var pts := PackedVector2Array()
        var colors := PackedColorArray()
        for i in 81:
            var angle := TAU*i/80.0
            pts.append(p + (Vector2.from_angle(angle)*radii).rotated(tilt))
            var luminosity := 0.48+0.22*sin(angle)+0.29*pow(maxf(0.0,cos(angle-theta)),6.0)
            colors.append(Color(tint,alpha*luminosity))
        draw_polyline_colors(pts,colors,2.1*_unit,true)
        var bead := p+(Vector2.from_angle(theta)*radii).rotated(tilt)
        var size := (10.0+3.5*sin(theta))*_unit
        _glow(bead,Vector2.ONE*size*5.8,tint,alpha)
        _star(bead,size,CREAM,alpha,1.34)

func _burst(p: Vector2, progress: float) -> void:
    if progress <= 0.0 or progress >= 1.0:
        return
    var a := sin(progress*PI)
    for i in 22:
        var ray := Vector2.from_angle(i*2.39996)*Vector2(1.0,0.43)
        var dist := (56.0+progress*(152.0+116.0*absf(sin(i*1.4))))*_unit
        var pos := p+ray*dist
        var tint := ICE if i%3==1 else GOLD
        draw_line(pos,pos-ray*(42.0*a*_unit),Color(tint,0.67*a),1.65*_unit,true)
        _star(pos,(4.0+i%4)*_unit,tint,a,1.31)

func _draw() -> void:
    if _finished:
        return
    for mark in _marks:
        _seal(mark.point,mark.size,mark.pulse)
    var t := _clock
    if _returning:
        var a := smoothstep(0.57,1.10,t)*(1.0-smoothstep(1.40,1.68,t))
        var p := _origin - Vector2(0,14)*_unit
        var capture := smoothstep(0.81,1.43,t)
        _burst(p,1.0-smoothstep(0.78,1.39,t))
        _orbits(p,(189.0-165.0*capture)*_unit,a*(1.0-smoothstep(1.29,1.46,t)))
        _glow(p,Vector2(245,139)*_unit,ICE,a)
        _star(p,66.0*_unit*a,ICE,a,0.9)
        _star(p,40.0*_unit*a,Color.WHITE,a,1.37)
        return
    _dust(t-0.38,0.78,1.18)
    _dust(t-0.84,0.97,1.26)
    _dust(t-1.46,1.13,1.01)
    var landing := _motion_time()
    _dust(landing-3.69,0.87,0.91)
    var reveal := t - _hold
    var star := smoothstep(1.11,1.85,t)*(1.0-smoothstep(2.03,2.48,reveal))
    var crown := 0.72*smoothstep(3.48,4.02,landing)*(1.0-smoothstep(4.11,4.58,landing))
    _seal(_origin,(65.0+56.0*crown)*_unit,crown)
    var core := _origin-Vector2(0,24)*_unit
    # Tighten and brighten the nucleus while both orbital lights keep moving.
    var charge := smoothstep(1.85,1.85+_hold,t)*(1.0-smoothstep(1.85,1.97,reveal))
    var flash := smoothstep(1.85,1.95,reveal)*(1.0-smoothstep(1.95,2.18,reveal))
    var size := (1.0-0.46*charge+0.33*flash)*star*_unit
    var expand := smoothstep(1.86,2.31,reveal)
    _orbits(core,(117.0+213.0*expand)*_unit,star*(1.0-expand))
    _burst(core,smoothstep(1.86,2.49,reveal))
    _glow(core,Vector2(295,151)*_unit,GOLD,star*0.92)
    _glow(core,Vector2(132,113)*_unit,CREAM,0.86*charge)
    _glow(core,Vector2(405,92)*_unit,CREAM,0.75*flash)
    _star(core,64.0*size,GOLD.lerp(CREAM,charge),star,1.42)
    _star(core,38.0*size,CREAM.lerp(Color.WHITE,charge),star,1.48)
    if _burn > 0.005:
        for side in [-1,1]:
            var socket := _origin+Vector2(59.0*side,-37.0)*_unit-Vector2(0,_height)
            _glow(socket,Vector2(175,155)*_unit,ICE,_burn*0.83)
            for i in 9:
                var f := fposmod(i*0.618+landing*1.82,1.0)
                var pos := socket+Vector2(side*(10.0+f*58.0)*sin(i*31.1),f*293.0)*_unit
                if pos.y < _origin.y:
                    _star(pos,(2.0+4.0*(1.0-f))*_unit,ICE,_burn*(1.0-f),3.2)

# A new domain frees the flight immediately. Bind the fade to the HUD itself
# and keep only the original alpha and the last value we actually wrote.
static func _resume_status(display: CanvasItem, target: float, duration: float) -> void:
    var state := {"last":display.modulate.a, "released":false}
    var fade := display.create_tween()
    var restore := func(value: float) -> void:
        if state.released or not is_instance_valid(display):
            return
        if not is_equal_approx(display.modulate.a,state.last):
            state.released = true
            return
        display.modulate.a = value
        state.last = display.modulate.a
    fade.tween_method(restore,display.modulate.a,target,duration).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

func finish(fade_seconds: float = 0.0) -> void:
    if _finished:
        return
    _finished = true
    if fade_seconds > 0.0 and _fading and is_instance_valid(_state_display) and is_equal_approx(_last_alpha,_state_display.modulate.a):
        _resume_status(_state_display,_alpha_before,fade_seconds)
        _fading = false
    else:
        _fade_status(1.0)
    if _moved and is_instance_valid(_body) and _body.position.is_equal_approx(_last_write):
        _body.position = _anchor
    if is_instance_valid(_marker):
        _marker.scale = _marker_scale
    if is_instance_valid(_overlay):
        _overlay.hide()
        _overlay.queue_free()
    _marks.clear()
    hide()

func _exit_tree() -> void:
    finish()
