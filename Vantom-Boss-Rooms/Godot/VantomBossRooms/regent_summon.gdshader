shader_type canvas_item;
render_mode unshaded, blend_add;
uniform sampler2D frame : hint_screen_texture, repeat_disable, filter_linear;
uniform float strength;
uniform bool release_tint = false;
uniform float sweep;
uniform float pixel_scale = 1.0;

void fragment() {
    // Highlight the existing rendered silhouette without touching Spine's slot materials.
    vec2 d = SCREEN_PIXEL_SIZE * max(1.0, 2.45 * pixel_scale);
    vec3 c = texture(frame, SCREEN_UV).rgb;
    float rim = max(max(distance(c,texture(frame, SCREEN_UV + vec2(d.x,0)).rgb),
        distance(c,texture(frame, SCREEN_UV - vec2(d.x,0)).rgb)),
        max(distance(c,texture(frame, SCREEN_UV + vec2(0,d.y)).rgb),
        distance(c,texture(frame, SCREEN_UV - vec2(0,d.y)).rgb)));
    float band = exp(-pow(abs(UV.y-sweep)*5.0,2.0));
    float inside = smoothstep(0.0,0.13,min(min(UV.x,1.0-UV.x),min(UV.y,1.0-UV.y)));
    float vignette = 1.0 - smoothstep(0.32,0.53,length(UV-vec2(0.5)));
    float sculpt = smoothstep(0.18,0.58,rim)*vignette;
    vec3 tint = release_tint ? vec3(0.32,0.78,1.0) : vec3(1.0,0.63,0.16);
    vec3 light = tint*(sculpt*(0.68+0.72*band)+0.18*band);
    COLOR = vec4(light * inside * strength, 1.0);
}
