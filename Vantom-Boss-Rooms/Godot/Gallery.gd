extends Node2D

const ROOMS := ["burn", "silent", "stars", "data", "grimoire"]
const HEROES := ["Ironclad", "Silent", "Regent", "Defect", "Necrobinder"]
const DOMAIN := preload("res://VantomBossRooms/domain_background.gd")
var layer := Node2D.new()
var backdrop := ColorRect.new()
var field := DOMAIN.new()
var current := 0

func _ready() -> void:
    add_child(layer)
    backdrop.color = Color("#0a0e18")
    backdrop.mouse_filter = Control.MOUSE_FILTER_IGNORE
    layer.add_child(backdrop)
    layer.add_child(field)
    get_viewport().size_changed.connect(_resize)
    _resize()
    select_room(0)

func _resize() -> void:
    backdrop.size = get_viewport_rect().size

func select_room(index: int, instant := true) -> void:
    field.dispose_domain()
    current = wrapi(index, 0, ROOMS.size())
    field.open_domain(backdrop, null, ROOMS[current], instant)
    get_window().title = "Vantom    /    %d   %s      •      1–5   Select      ← →   Browse      R   Replay      Space   Exit room      F   Fullscreen" % [current+1,HEROES[current]]

func _unhandled_key_input(event: InputEvent) -> void:
    if event is InputEventKey and event.pressed and not event.echo:
        var key: int = event.keycode
        if key >= KEY_1 and key <= KEY_5:
            select_room(key - KEY_1)
        match key:
            KEY_LEFT: select_room(current-1)
            KEY_RIGHT: select_room(current+1)
            KEY_R: select_room(current, false)
            KEY_SPACE: field.close_domain()
            KEY_F:
                var win := get_window()
                win.mode = Window.MODE_WINDOWED if win.mode == Window.MODE_FULLSCREEN else Window.MODE_FULLSCREEN
            KEY_ESCAPE: get_tree().quit()
