extends Node2D

# Fore-edge coordinate system: u = distance across a leaf, v = length of spine,
# h = signed height from paper. Rotating about the spine exposes the cut edges.
const BOOK = preload("res://VantomBossRooms/grimoire.png")
const HOOK = preload("res://VantomBossRooms/grimoire_hook.png")
var clock := 0.0
var size := Vector2.ONE
var k := 1.0
var shut := 0.0
var a := 0.0
var co := 1.0
var si := 0.0
var pitch := 0.0
var settle := 0.0
var hit := 0.0
var pop := 0.0
var zoom := 1.0
var side := 1.0
var anchor := Vector2.ZERO
var _targets: Array[Dictionary] = []
var _done := false
var glow: GradientTexture2D
var pts := PackedVector2Array()
var coords := PackedVector2Array()
var indices := PackedInt32Array()
var tint := PackedColorArray()

func bind_scene(allies: CanvasItem, enemies: CanvasItem) -> void:
    # Fade containers only. Do not change gameplay visibility, actions or hit tests.
    for layer in [allies,enemies]:
        if not is_instance_valid(layer):
            continue
        _remember(layer,false)
        for actor in layer.get_children():
            var bar := actor.get_node_or_null("HealthBar") as CanvasItem
            if is_instance_valid(bar):
                _remember(bar,true)
    texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
    z_as_relative = false
    z_index = 80
    glow = GradientTexture2D.new()
    glow.width = 160
    glow.height = 160
    glow.fill = GradientTexture2D.FILL_RADIAL
    glow.fill_from = Vector2(0.5,0.5)
    glow.fill_to = Vector2(1.0,0.5)
    glow.gradient = Gradient.new()
    glow.gradient.offsets = PackedFloat32Array([0,.13,.4,.78,1])
    glow.gradient.colors = PackedColorArray([Color.WHITE,Color(1,1,1,.76),Color(1,1,1,.26),Color(1,1,1,.035),Color(1,1,1,0)])

func _remember(item: CanvasItem, bar: bool) -> void:
    _targets.append({"item":item,"bar":bar,"start":item.modulate.a,"last":item.modulate.a,"own":true})

func _fade(body: float, bar: float) -> void:
    for r in _targets:
        if not r.own or not is_instance_valid(r.item):
            continue
        var node := r.item as CanvasItem
        if not is_equal_approx(node.modulate.a,r.last):
            r.own = false
            continue
        r.last = r.start*(bar if r.bar else body)
        node.modulate.a = r.last

func finish() -> void:
    if _done: return
    _done = true
    _fade(1.0,1.0)
    _targets.clear()
    hide()

func _exit_tree() -> void:
    finish()

func pose(seconds:float, view:Vector2) -> void:
    if _done: return
    clock = seconds
    size = view
    _fade(1.-smoothstep(.26,.62,clock)+smoothstep(2.21,2.60,clock),
        1.-smoothstep(.08,.39,clock)+smoothstep(2.4,2.73,clock))
    queue_redraw()

func _halo(p:Vector2, r:Vector2, color:Color) -> void:
    draw_texture_rect(glow,Rect2(p-r,r*2.),false,color)

func _map(u:float,v:float) -> Vector2:
    var x := u*lerpf(378.,778.,v)
    var far := 425.+28.*exp(-u*11.)-18.*pow(u,8.)
    var near := 650.+126.*exp(-u*10.)+9.*sin(u*8.1)-35.*pow(u,9.)
    return Vector2(916.+side*x,lerpf(far,near,v))/Vector2(1832,858)

func _land(u:float,v:float,h:float) -> Vector2:
    return _map(u,v)+Vector2(h*side*.13,-h*lerpf(.42,1.08,v))*(size.y/k)/Vector2(1832.,858.)

func _p(u:float,v:float,h:float=0.) -> Vector2:
    # Splayed boards, with a flexible arched leaf block on each board.
    var camber := (.086*(1.-exp(-u*10.))+.028*u+.006*sin(u*7.2))*(1.-shut)
    var x := u*.77*(.09+.91*smoothstep(.0,.33,clock))
    var z := h+camber
    var wing := (x*co-z*si*smoothstep(0.,.11,u))*side
    var rise := (x-.3825)*si+z*co
    var length := (v-.5)*1.05
    var depth := length*cos(pitch)+rise*sin(pitch)
    var projection := zoom*2.42/(2.42-depth)
    var q := Vector2(wing, length*sin(pitch)-rise*cos(pitch))*projection
    var landing := (_land(u,v,h)-Vector2(.5,.5))*Vector2(1832.,858.)*k/size.y
    return anchor+size.y*q.lerp(landing,settle)

func _line(points:PackedVector2Array,color:Color,w:float) -> void:
    draw_polyline(points,color,maxf(.65,w*size.y),true)

func _edge(v:float,h:float) -> Vector2:
    return _p(1.+.008*sin(v*21.+h*8.),v,h)

func _stack() -> void:
    # A continuous skin, batched into one indexed mesh per cover. The bevels,
    # ink shadows and layers are independent of the perspective of the top page.
    const heights:=[-.155,-.152,-.139,-.122,-.114,-.097,-.092,-.085,-.079,-.066,-.062,-.053,-.045,-.042,-.03,-.024,-.014,-.008,.0]
    const tones:=["230d20","531331","971b3f","4b1129","ac314c","240f22","624356","413148","b58579","70475c","402942","92707a","594259","b99086","5b3a4a","be9682","78576a","46344a","d3a78d"]
    pts.clear()
    coords.clear()
    tint.clear()
    indices.clear()
    for front in [false,true]:
        if (not front and shut<.075) or (front and shut>.985): continue
        var start:=pts.size()
        for j in heights.size():
            var z:float=heights[j]
            var col:=Color(tones[j])
            if front: col=col.darkened(.26)
            elif j>5: col=col.darkened(.36) if j<16 else Color("281126")
            for i in 25:
                var f:=i/24.
                var depth:=z+(.003*sin(f*14.+z*31.)+.0014*sin(f*28.+z*59.))*(1.-smoothstep(-.015,0.,z))
                var point:=_p(f,1.,depth) if front else _edge(f,depth)
                pts.append(point)
                # Grain follows the paper stack, including the cut side seen in the bite.
                var arc:=.13+.75*f if not front else f
                var plane_uv:=_map(arc,1.)*Vector2(1832,858)
                var edge_y:=lerpf(plane_uv.y+12.,minf(854.,plane_uv.y+175.),-z/.155)
                var uv:=Vector2(plane_uv.x/1832.,edge_y/858.)
                if front: uv=uv.lerp(_land(f,1.,depth),settle)
                coords.append(uv)
                var shadow:=.76+.12*cos(f*22.+j*.43)
                if not front:
                    shadow*=.88+.12*sin(f*50.+j*.42)
                var fill:=Color(shadow,shadow,shadow,1.)
                tint.append(fill.lerp(col,.15 if front else .22).lerp(Color.WHITE,settle if front else 0.))
                if j>0 and i>0:
                    var id:=start+25*j+i
                    indices.append_array(PackedInt32Array([id-26,id-1,id,id-26,id,id-25]))
    RenderingServer.canvas_item_add_triangle_array(get_canvas_item(),indices,pts,tint,coords,PackedInt32Array(),PackedFloat32Array(),BOOK.get_rid())

func _page() -> void:
    if co<.015: return
    pts.clear()
    coords.clear()
    tint.clear()
    indices.clear()
    const NX:=21
    const NY:=10
    for j in NY+1:
        var v:=float(j)/NY
        for i in NX+1:
            var u:=float(i)/NX
            var uv:=_map(u,lerpf(v*.953+.026,v,settle))
            var light:=1.-.65*shut+.20*pop
            pts.append(_p(u,v))
            coords.append(uv)
            tint.append(Color(light,light,light,1.))
            if i<NX and j<NY:
                var n:=i+j*(NX+1)
                indices.append_array(PackedInt32Array([n,n+1,n+NX+2,n,n+NX+2,n+NX+1]))
    RenderingServer.canvas_item_add_triangle_array(get_canvas_item(),indices,pts,tint,coords,PackedInt32Array(),PackedFloat32Array(),BOOK.get_rid())

# The painted red binding extends beyond the paper. Each surviving tooth
# shares a vertex with the outside of this strip, even while it fans out.
const SOCKETS := [Vector2(453,389),Vector2(326,431),Vector2(179,497),Vector2(64,596),Vector2(27,669)]
const ROWS := [.048,.173,.285,.404,.535,.666,.79,.912,1.]

func _socket(j:int) -> Vector2:
    var p:Vector2=SOCKETS[j>>1]
    if j%2==1:
        p=p.lerp(SOCKETS[(j>>1)+1],inverse_lerp(ROWS[j-1],ROWS[j+1],ROWS[j]))
    if side>0.: p.x=1832.-p.x
    return p

func _row(j:int) -> float:
    return ROWS[j]+(.056*(1.-settle) if side>0. and j<8 else 0.)

func _root(j:int) -> Vector2:
    var v:=_row(j)
    var h:=lerpf(-.024,-.129,smoothstep(.23,.94,shut)) if j<8 else -.065
    var base:=_edge(v,h)
    if settle<=0.: return base
    var rest:=_land(1.+.008*sin(v*21.+h*8.),v,h)*Vector2(1832,858)
    return base+(_socket(j)-rest)*k*settle

func _binding() -> void:
    if settle<=0.: return
    pts.clear()
    coords.clear()
    tint.clear()
    indices.clear()
    var shade:=lerpf(.38,1.,settle)
    for j in ROWS.size():
        var v:=_row(j)
        var socket:=_socket(j)
        # Carry a small lip underneath the opaque part of the red root.
        var lip:=Vector2(side*8.,0.)
        var outer:=_root(j)+lip*k*settle
        pts.append(_p(.94,v))
        pts.append(outer)
        coords.append(_map(.94,ROWS[j]))
        coords.append((socket+lip)/Vector2(1832,858))
        tint.append(Color(shade,shade,shade))
        tint.append(Color(shade,shade,shade))
        if j>0:
            var n:=j*2
            indices.append_array(PackedInt32Array([n-2,n-1,n,n,n-1,n+1]))
    RenderingServer.canvas_item_add_triangle_array(get_canvas_item(),indices,pts,tint,coords,PackedInt32Array(),PackedFloat32Array(),BOOK.get_rid())
    # Wrap the two front corners around to the cut page block.
    var corner:=_root(8)+Vector2(side*8.,0.)*k*settle
    var heel:=_p(1.,1.,-.155)+Vector2(side*112.,8.)*k*settle
    var join:=_p(.975,1.,-.155)
    var rim:=_p(.975,1.)
    var xy:=PackedVector2Array([rim,corner,heel,join])
    var cap_uv:=(_socket(8)+Vector2(side*8.,0.))/Vector2(1832,858)
    var heel_uv:=_land(1.,1.,-.155)+Vector2(side*112.,8.)/Vector2(1832,858)
    var uv:=PackedVector2Array([_map(.975,1.),cap_uv,heel_uv,_land(.975,1.,-.155)])
    RenderingServer.canvas_item_add_triangle_array(get_canvas_item(),PackedInt32Array([0,1,2,0,2,3]),xy,PackedColorArray([Color(shade,shade,shade)]),uv,PackedInt32Array(),PackedFloat32Array(),BOOK.get_rid())

func _hooks() -> void:
    # Tangent billboard carried by the projected outer edge. When facing the
    # camera, roots interleave at half intervals along the fore-edge.
    const sizes:=[1.14,.87,1.04,.85,1.09,.92,1.04,.91]
    for j in 8:
        var v:float=ROWS[j]
        var closed:=smoothstep(.23,.94,shut)
        var base:=_root(j)
        var scale_local:float=sizes[j]*(1.+.045*sin(j*4.9+side*3.8))
        var extent:=lerpf(.22,.321,closed)*scale_local*zoom*size.y
        extent*=lerpf(1.,lerpf(.99,.68,v),settle)
        var angle:=lerpf(-.86,-.060,closed)+.079*sin(j*2.7+side)
        # Only the four tines visible in the painted scene reach the surface.
        var alpha:=1.
        if j%2==0:
            angle=lerpf(angle,-.90,settle)
            extent=lerpf(extent,[174.,130.,156.,142.][j>>1]*k,settle)
        else:
            alpha=1.-smoothstep(1.43,1.89,clock)
        if alpha<.001: continue
        var axis:=Vector2(-side*cos(angle),sin(angle))
        var axis_y:=Vector2(side*sin(angle),cos(angle))
        # Keep the two rows staggered all the way through contact.
        var ratio:=lerpf(.54,.457,closed)
        var p:=base-axis*extent*.215-axis_y*extent*ratio*.596
        var m:=Transform2D(axis,axis_y,p)
        var rect:=Rect2(0,0,extent,extent*ratio)
        draw_set_transform_matrix(m.translated(Vector2(.003,.007)*size.y))
        draw_texture_rect(HOOK,rect,false,Color(.045,.008,.08,.74*alpha))
        draw_set_transform_matrix(m)
        var c:=Color(.87,.82,.88).lerp(Color(1.,.98,.90),pop)
        c.a=alpha
        draw_texture_rect(HOOK,rect,false,c)
        draw_set_transform_matrix(Transform2D.IDENTITY)

func _embers(t:float) -> void:
    for j in 48:
        var ang:=j*2.399
        var axis:=Vector2(cos(ang),sin(ang))
        var life:=.33+.39*absf(sin(11.93*j))
        var f:=clampf(t/life,0.,1.)
        var p:=size*.5+size.y*(Vector2(0.,.34*sin(9.82*j))+axis*Vector2(.91,.48)*(f*(1.63-.7*f)))
        var v:=axis*size.y*.05*(1.-f)
        var d:=v.orthogonal()*.078
        var c:=Color("71ecdd") if j%3!=0 else Color("ee6477")
        c.a=1.-f
        if t>=0. and t<life and v.length_squared()>2.:
            draw_colored_polygon(PackedVector2Array([p-v,p+d,p+v*.36,p-d]),c)
            _halo(p,Vector2.ONE*size.y*.028,Color(c,.27*c.a))

func _draw() -> void:
    if _done or clock<.001 or size.y<1.: return
    k=maxf(size.x/1832.,size.y/858.)
    var t:=clock
    var summon:=smoothstep(.0,.38,t)
    var strike:=clampf((t-.31)/.39,0.,1.)
    var opening:=smoothstep(1.12,2.32,t)
    var impact:=maxf(0.,t-.70)
    hit=exp(-impact*13.) if t>=.70 else 0.
    pop=exp(-impact*4.8) if t>=.70 else 0.
    var quiver:=.012*sin(impact*37.)*exp(-impact*10.)
    shut=clampf(pow(strike,2.15)-opening-quiver,0.,1.)
    a=shut*PI*.5
    co=cos(a)
    si=sin(a)
    var lift:=smoothstep(.12,.55,t)*(1.-smoothstep(1.40,2.34,t))
    pitch=lerpf(.64,1.548,smoothstep(.23,.76,t))-.91*smoothstep(1.28,2.35,t)
    settle=smoothstep(1.30,2.23,t)
    zoom=(.75+.115*lift-.213*shut+.038*pop)*(.25+.75*summon)
    anchor=size*.5+size.y*Vector2(.012*pop*sin(impact*95.),.11*(1.-lift)*(1.-settle)+.013*pop*cos(impact*79.))
    var shade:=smoothstep(.00,.67,t)*(1.-smoothstep(1.86,2.32,t))
    draw_rect(Rect2(Vector2.ZERO,size),Color(.022,.011,.055,shade))
    _halo(anchor,size.y*Vector2(.76,.72),Color(.26,.055,.39,.52*shade))
    _halo(anchor,size.y*Vector2(.36,.57),Color(.16,.82,.78,.31*shade))
    if t<.50:
        var grow:=smoothstep(.0,.42,t)
        _halo(anchor,size.y*Vector2(.025+.038*grow,.78*grow),Color(.33,.92,.80,sin(PI*grow)))
    var alpha:=smoothstep(.02,.34,t)*(1.-smoothstep(1.93,2.48,t))
    self_modulate.a=alpha
    for hand in [-1.,1.]:
        side=hand
        _binding()
        _stack()
        _page()
    if shut>.983:
        var pulse:=smoothstep(.983,.999,shut)
        var seam_a:=Vector2(anchor.x,_p(1.,.008).y)
        var seam_b:=Vector2(anchor.x,_p(1.,.992).y)
        _line(PackedVector2Array([seam_a,seam_b]),Color(.018,.008,.062,.95*pulse),.026)
        if hit>.001:
            _line(PackedVector2Array([seam_a,seam_b]),Color(.37,1.,.83,.90*pulse*hit),.003)
            _halo(anchor,size.y*Vector2(.045,.56),Color(.31,1.,.8,.42*pulse*hit))
    for hand in [-1.,1.]:
        side=hand
        _hooks()
    if t>=.70 and t<1.55:
        _embers(impact)
        _halo(anchor,size.y*Vector2(.044,.81),Color(.65,1.,.83,.85*pop))
        draw_rect(Rect2(Vector2.ZERO,size),Color(.88,1.,.87,hit*.44))
    if t>1.11:
        var bloom:=sin(PI*smoothstep(1.11,2.34,t))
        _halo(_p(0.,.09),size.y*Vector2(.25,.24),Color(.33,1.,.86,bloom*.26))
