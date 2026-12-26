shader_type canvas_item;
render_mode unshaded, blend_add;

// Local coordinates in throne widths, y increases down the exhaust.
uniform float seconds;
uniform float throttle;
uniform float reach;
uniform float floor_limit;
uniform float height_ratio;

float bell(float x) { return exp(-x*x); }

vec3 jet(vec2 p, float lane, float seed) {
    float y = p.y;
    float v = max(y,0.0) / max(reach, 0.001);
    float wave = 29.0 * y - seconds * 35.0 + seed;
    float ripple = sin(wave) + 0.52 * sin(wave * 2.13 + seed) + 0.28 * sin(wave * 3.1);
    float x = p.x - lane * (1.0 + y * 0.19) + ripple * (0.002 + v * 0.008);
    float neck = 0.067 + 0.062 * throttle;
    float w = neck * (0.72 + 0.36 * smoothstep(0.0,0.10,y)) * (1.0 - 0.77 * min(v,1.0));
    float d = abs(x) / max(0.008,w);
    float body = smoothstep(-0.045,0.016,y) * (1.0 - smoothstep(0.48,1.07,v + ripple * 0.044));
    float core = 1.0 - smoothstep(0.15,0.69,d + v * 0.48);
    float diamond = 0.57 + 0.43*cos(33.0*y-12.0*seconds);
    vec3 blue = vec3(0.05,0.40,1.0) * (0.49 * bell(d * 0.39) + 0.8 * bell(d));
    vec3 ivory = vec3(0.91,1.0,1.0) * (core + 0.42 * diamond * bell(d * 1.4));
    float socket = bell(x / 0.115) * bell((y + 0.022)/0.062);
    return (blue + ivory) * body + vec3(1.0,0.65,0.17)*socket;
}

void fragment() {
    vec2 p = vec2((UV.x - 0.5) * 2.5, UV.y * height_ratio - 0.26);
    vec3 flame = jet(p, -0.257, 1.7) + jet(p, 0.257, 6.2);
    float ground = bell((p.y-floor_limit)/0.055) * bell(p.x/0.47) * (1.0-smoothstep(0.03,reach+0.30,floor_limit));
    flame *= 1.0-smoothstep(floor_limit-0.01,floor_limit+0.09,p.y);
    flame += vec3(0.12,0.51,1.0)*ground;
    COLOR = vec4(flame * throttle, 1.0);
}
