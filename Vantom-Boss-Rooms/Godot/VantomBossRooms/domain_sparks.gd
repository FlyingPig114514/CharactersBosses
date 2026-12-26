extends Node2D
const LIMIT := 320
var _rng := RandomNumberGenerator.new()
var _sparks: Array[Dictionary] = []
var _budget := 0.0
var _age := 0.0
func _ready() -> void:
    _rng.randomize()
func advance(delta: float, origin: Vector2, radius: float, bounds: Vector2, emitting: bool, ash: bool = false) -> void:
    var dt := minf(delta, 0.05)
    _age += dt
    for i in range(_sparks.size()-1,-1,-1):
        var s := _sparks[i]
        s.life -= dt
        s.velocity += Vector2(sin(_age*3.0+s.phase)*22.0, -18.0 if s.ash else -95.0)*dt
        s.position += s.velocity*dt
        s.angle += s.spin*dt
        if s.life <= 0:
            _sparks.remove_at(i)
    if emitting and radius > 0:
        _budget += dt*(360.0 if ash else 170.0)
        while _budget >= 1.0:
            _budget -= 1.0
            if _sparks.size() >= LIMIT:
                continue
            var direction := Vector2.from_angle(_rng.randf_range(0,TAU))
            var pos := origin+direction*(radius+_rng.randf_range(-30,18))
            if not Rect2(Vector2.ZERO,bounds).grow(40).has_point(pos):
                continue
            var life := _rng.randf_range(0.65,1.35) if ash else _rng.randf_range(0.22,0.55)
            _sparks.append({"position":pos,"velocity":Vector2(_rng.randf_range(15,85),_rng.randf_range(-125,-45)) if ash else Vector2(_rng.randf_range(-35,35),_rng.randf_range(-180,-80)),"life":life,"total":life,"size":_rng.randf_range(1.7,4.8) if ash else _rng.randf_range(1,2.5),"ash":ash,"angle":_rng.randf_range(0,TAU),"spin":_rng.randf_range(-5,5),"phase":_rng.randf_range(0,TAU),"shade":_rng.randf_range(0.25,0.65)})
    else:
        _budget = 0.0
    queue_redraw()
func clear_sparks() -> void:
    _sparks.clear()
    _budget = 0.0
    queue_redraw()
func _draw() -> void:
    for s in _sparks:
        var fade: float = smoothstep(0.0,0.45,s.life/s.total)*minf(1.0,(s.total-s.life)*18.0)
        var point: Vector2 = s.position
        if s.ash:
            var side: Vector2 = Vector2.from_angle(s.angle)*s.size
            var thin: Vector2 = side.orthogonal()*(0.2+0.35*absf(sin(_age*5+s.phase)))
            var gray: float = s.shade
            draw_colored_polygon(PackedVector2Array([point-side,point+thin,point+side*0.7,point-thin]),Color(gray,gray*0.97,gray*0.92,fade*0.9))
        else:
            draw_circle(point,s.size*3.0,Color(0.95,0.3,0.04,fade*0.12))
            draw_circle(point,s.size,Color(1.0,0.72,0.26,fade))
