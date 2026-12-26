shader_type canvas_item;
render_mode unshaded;

uniform sampler2D room_texture : filter_linear;
uniform sampler2D starfield_texture : source_color, filter_linear, repeat_disable;
uniform sampler2D preon_texture : source_color, filter_linear, repeat_disable;
uniform sampler2D sky_mask_texture : filter_linear, repeat_disable;
uniform sampler2D preon_light_curve : filter_linear, repeat_disable;
uniform vec2 view_size = vec2(1920.0, 1080.0);
uniform vec2 center = vec2(0.3, 0.5);
uniform float launch_dim = 0.0;
uniform float progress = 0.0;
uniform float takeover = 1.0;
uniform bool receding = false;
uniform float atmosphere_time = 0.0;

const vec2 SUN_UV = vec2(0.367, 0.281);
const float SUN_RADIUS = 0.014;

vec2 rotate_point(vec2 p, float angle) {
    return mat2(vec2(cos(angle), sin(angle)), vec2(-sin(angle), cos(angle))) * p;
}

vec2 orbital_metric(vec2 p) {
    return p * vec2(1.0, 2.65);
}

float gaussian(float x) { return exp(-x * x); }

vec2 preon_offset_px(float time) {
    float t = clamp(time, 0.0, 170.0);
    return vec2(-8.0, -3.2) * t + vec2(-0.045, -0.027) * t * t;
}

float preon_light_amount(float time, float aspect) {
    // Projected visible area through the terrace silhouette and viewport crop,
    // sampled at half-second intervals and at 0.05 increments of view aspect.
    vec2 pixel = vec2(clamp(time * 2.0, 0.0, 340.0), clamp((aspect - 0.9) * 20.0, 0.0, 52.0));
    return texture(preon_light_curve, (pixel + vec2(0.5)) / vec2(341.0, 53.0)).r;
}

vec3 apply_planet_light(vec3 rgb, float amount) {
    float value = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
    float bounce = smoothstep(0.035, 0.31, value) * (1.0 - smoothstep(0.57, 0.94, value));
    vec3 empty = rgb * vec3(1.061, 1.021, 0.954) + vec3(0.009, 0.004, 0.0) * bounce;
    vec3 occupied = rgb * vec3(0.987, 1.058, 1.131) + vec3(0.009, 0.022, 0.040) * bounce;
    return mix(empty, occupied, amount);
}

vec3 orbital_planet(vec2 point, float t, vec2 radii, float tilt, float period,
        float phase, float size, vec3 tint, float guide_opacity) {
    const float PERSPECTIVE = 0.12;
    vec2 p = rotate_point(point, tilt);
    vec2 circle = p / radii / max(0.2, 1.0 + PERSPECTIVE * p.y / radii.y);
    float track_distance = length(circle) - 1.0;
    float nearest = gaussian(track_distance * radii.y / 0.0010);
    float near_side = smoothstep(-0.30, 0.28, circle.y);
    vec3 ink = mix(vec3(0.090, 0.067, 0.049), vec3(0.23, 0.154, 0.097), near_side);
    vec3 result = ink * nearest * guide_opacity;

    float angle = phase + t * TAU / period;
    float z = sin(angle);
    vec2 body = radii * vec2(cos(angle), z) / (1.0 - PERSPECTIVE * z);
    float radius = size * mix(0.78, 1.24, z * 0.5 + 0.5);
    vec2 local = (p - body) / radius;
    float r2 = dot(local, local);
    if (r2 < 24.0) {
        // Let the crescent face the Sun. The same depth also controls size and light.
        vec3 normal = vec3(local, sqrt(max(0.0, 1.0 - r2)));
        vec3 light_direction = normalize(vec3(-body / radii, -0.42 * z));
        float sunlit = smoothstep(-0.24, 0.32, dot(normal, light_direction));
        float disk = 1.0 - smoothstep(0.69, 1.28, r2);
        float aura = exp(-r2 * 0.47) * 0.13;
        float depth_value = mix(0.65, 1.0, 0.5 + 0.5 * z);
        float occultation = mix(1.0, smoothstep(SUN_RADIUS * 0.88, SUN_RADIUS * 1.07, length(point)),
            smoothstep(0.0, 0.25, -z));
        result += (tint * (0.34 + 0.52 * sunlit) * disk + tint * aura) * depth_value * occultation;
    }
    return result;
}

vec3 distant_system(vec2 p, float t) {
    vec3 light = orbital_planet(p, t, vec2(0.089, 0.031), 0.22, 29.0, 2.32, 0.0038,
        vec3(0.94, 0.67, 0.39), 0.62)
        + orbital_planet(p, t, vec2(0.158, 0.049), 0.30, 46.0, 0.79, 0.0052,
            vec3(0.58, 0.83, 0.77), 0.81)
        + orbital_planet(p, t, vec2(0.234, 0.071), 0.05, 67.0, 4.16, 0.0061,
            vec3(0.78, 0.55, 0.50), 0.72);
    float d = length(p);
    float disk = 1.0 - smoothstep(SUN_RADIUS * 0.86, SUN_RADIUS * 1.05, d);
    float corona = gaussian(d / 0.032) * 0.33 + gaussian(d / 0.070) * 0.10;
    float glow = 0.97 + 0.03 * sin(t * 0.31);
    float core = max(0.0, 1.0 - distance(p, vec2(-0.002, -0.004)) / SUN_RADIUS);
    light *= 1.0 - disk * 0.97;
    return light + glow * (vec3(1.0, 0.53, 0.20) * corona
        + mix(vec3(0.96, 0.62, 0.29), vec3(1.0, 0.88, 0.58), core * 0.87) * disk);
}

varying float layer_alpha;
void vertex() {
    layer_alpha = COLOR.a;
}

void fragment() {
    vec2 authored = vec2(textureSize(starfield_texture, 0));
    float cover = max(view_size.x / authored.x, view_size.y / authored.y);
    vec2 coord = ((UV * view_size - view_size * 0.5) / cover + authored * 0.5) / authored;
    vec4 home = texture(starfield_texture, coord);
    float sky = texture(sky_mask_texture, coord).r;
    float planet_cover = 0.0;
    if (sky > 0.0) {
        vec2 p = (coord - SUN_UV) * vec2(authored.x / authored.y, 1.0);
        if (abs(p.x) < 0.34 && abs(p.y) < 0.18) {
            home.rgb += sky * distant_system(p, atmosphere_time);
        }
        vec2 planet_size = vec2(textureSize(preon_texture, 0));
        vec2 sprite = (coord * authored - preon_offset_px(atmosphere_time)) / planet_size;
        if (all(greaterThanEqual(sprite, vec2(0.0))) && all(lessThan(sprite, vec2(1.0)))) {
            vec4 planet = texture(preon_texture, sprite);
            planet_cover = planet.a * sky;
            home.rgb = mix(home.rgb, planet.rgb, planet_cover);
        }
    }
    home.rgb = apply_planet_light(home.rgb, preon_light_amount(atmosphere_time, view_size.x / view_size.y));
    // Compress the bright limb and the terrace independently of the combat actors.
    float luma = dot(home.rgb, vec3(0.2126, 0.7152, 0.0722));
    float shoulder = smoothstep(0.27, 0.95, luma);
    float edge_shade = smoothstep(0.31, 0.74, length(UV - vec2(0.5, 0.48)));
    vec3 dusk = mix(home.rgb, vec3(luma), 0.09);
    dusk *= vec3(0.718, 0.745, 0.806) * (1.0 - 0.19 * shoulder - 0.16 * edge_shade);
    // Keep the small sun as the focal point until hidden by the planet.
    float sun = gaussian(length((coord - SUN_UV) * vec2(authored.x / authored.y, 1.0)) / 0.026);
    home.rgb = mix(dusk, home.rgb, sun * sky * (1.0 - planet_cover) * 0.80);
    // The crest and the enemy sigils share a distance measured from the throne.
    if (progress >= 1.0) {
        COLOR = home;
    } else {
        vec4 previous = texture(room_texture, UV);
        previous.rgb *= mix(vec3(1.0), vec3(0.61, 0.65, 0.77), launch_dim);
        vec2 origin = center * view_size;
        vec2 point = orbital_metric(UV * view_size - origin);
        float extent = max(max(length(orbital_metric(-origin)), length(orbital_metric(view_size - origin))),
            max(length(orbital_metric(vec2(view_size.x, 0.0) - origin)),
                length(orbital_metric(vec2(0.0, view_size.y) - origin))));
        float unit = view_size.y / 1080.0;
        float radius = progress * (extent + 160.0 * unit) - 80.0 * unit;
        // Screen-space stroke width on a horizontal orbital plane.
        vec2 direction = point / max(length(point), 0.01);
        float normal_scale = max(length(orbital_metric(direction)), 1.0);
        float edge = (radius - length(point)) / (unit * normal_scale);
        float near_side = smoothstep(-0.85, 0.85, direction.y);
        float a = atan(point.y, point.x + 0.0001);
        float phase = a + progress * 1.26;
        float envelope = smoothstep(0.0, 0.06, progress) * (1.0 - smoothstep(0.91, 1.0, progress));
        float trail = receding ? -edge : edge;
        // A narrow far arc and a luminous near rim, with paired satellites.
        float streak = 0.5 + 0.5*cos(phase*7.0 + 0.014*trail);
        float thickness = mix(1.8, 4.1, near_side);
        float hairline = gaussian((trail - 15.0 - 12.0*near_side) / 1.35) * smoothstep(0.12,0.52,streak);
        float dust = pow(max(cos(phase*53.0),0.0),10.0) * gaussian((trail-14.0)/4.2);
        float arc = pow(max(cos(phase * 6.0),0.0),28.0);
        float flare = pow(max(cos(phase * 6.0),0.0),260.0) * gaussian(edge / 14.0);
        vec3 amber = vec3(1.0, 0.50, 0.12);
        vec3 white = vec3(1.0, 0.90, 0.68);
        vec3 blue = vec3(0.19, 0.58, 1.0);
        vec3 accent = receding ? blue : amber;
        float body = gaussian(edge / thickness);
        float haze = gaussian((trail-6.0)/32.0) * (0.11 + 0.14*streak);
        float rim = mix(0.68,1.10,near_side);
        COLOR = mix(previous,home,smoothstep(-10.0,19.0,edge));
        COLOR.rgb += envelope * rim * (white*(body + flare) + amber*hairline*0.86
            + accent*(haze + 0.40*dust + (0.41+arc)*gaussian(edge/9.0)));
    }
    COLOR.a *= layer_alpha;
}
