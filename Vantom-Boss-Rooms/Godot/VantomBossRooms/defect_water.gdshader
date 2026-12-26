shader_type canvas_item;
render_mode unshaded;
uniform sampler2D water_detail : source_color, filter_linear;
uniform float flow_time = 0.0;
uniform float water_start = 0.60;
float hash21(vec2 p) {
    uvec2 cell=uvec2(ivec2(p));
    uint h=cell.x*1597334677u+cell.y*3812015801u;
    h=(h^(h>>16u))*2246822519u;
    h=(h^(h>>13u))*3266489917u;
    return float(h^(h>>16u))/4294967295.0;
}
float noise21(vec2 p) {
    vec2 i=floor(p), f=fract(p); f=f*f*(3.0-2.0*f);
    return mix(mix(hash21(i),hash21(i+vec2(1,0)),f.x),mix(hash21(i+vec2(0,1)),hash21(i+vec2(1,1)),f.x),f.y);
}
vec2 mirror_uv(vec2 uv) {return vec2(1.0)-abs(mod(uv,vec2(2.0))-vec2(1.0));}
// The ripple pattern is evaluated in shallow perspective. Long swells
// carry short wavelets without translating the painted floor as a sheet.
float bell(float x) { return exp(-x*x); }
vec3 surface(vec2 q, float t) {
    float depth = q.y;
    float z = depth*(1.36-0.36*depth);
    vec2 plane = vec2(q.x-0.5,z);
    vec2 swell = vec2(
        noise21(plane*vec2(8.0,8.0)+vec2(0.15,-0.25)*t),
        noise21(plane*vec2(12.0,11.0)+vec2(5.1-0.19*t,0.21*t))
    )-0.5;
    vec2 wave = plane+vec2(0.028,0.033)*swell;
    float drift = (noise21(vec2(z*10.0-t*0.18,11.0))-0.5)*0.052;
    // Two oblique crossing ripples break up the long horizontal reflections.
    float a = noise21(wave*vec2(16.0,32.0)+vec2(0.19*t,2.8*wave.x-0.64*t))-0.5;
    float b = noise21(wave*vec2(27.0,54.0)+vec2(4.3-0.29*t,0.52*t-4.1*wave.x))-0.5;
    float small = noise21(wave*vec2(42.0,94.0)+vec2(t*0.27,0.45*t))-0.5;
    float tilt = 0.59*a+0.31*b+0.14*small;
    float x = wave.x+drift+0.135*tilt;
    float axis = bell(x/(0.116+depth*0.052));
    float wash = bell(x/0.33);
    // The two soft pools echo the smaller upper and larger lower light.
    // Only broken fragments of each light reach the viewer.
    float lower = bell((depth-0.31+tilt*0.38)/0.225);
    float upper = bell((depth-0.77+tilt*0.47)/0.192);
    float light = 0.41+0.70*lower+0.46*upper;
    float core = bell(x/(0.045+depth*0.048));
    vec2 uv = q+vec2(0.025,0.024)*swell+vec2(0.014*a,0.008*b);
    // The texture is compressed vertically into the lower 40% of the
    // viewport. Prefilter thin ridges to avoid one-pixel flicker in motion.
    vec2 tap = vec2(0.0,0.78/float(textureSize(water_detail,0).y));
    vec3 detail = 0.50*texture(water_detail,mirror_uv(uv)).rgb
                + 0.25*texture(water_detail,mirror_uv(uv+tap)).rgb
                + 0.25*texture(water_detail,mirror_uv(uv-tap)).rgb;
    float facing = smoothstep(-0.14,0.27,tilt+0.24*swell.y);
    float crest = smoothstep(0.035,0.32,tilt+0.15*swell.y);
    float glint = smoothstep(0.08,0.25,detail.b);
    vec3 reflection = detail*vec3(0.82,1.27,1.04)
                    *(0.15+0.22*wash+0.81*axis*light)*(0.43+1.10*facing);
    // Narrow cool highlights break and reform over a wider, dim blue wake.
    float scatter = axis*(0.085+0.56*facing)+0.26*core;
    float shine = (0.45*axis+0.67*core)*crest*(0.48+0.52*glint);
    reflection += light*(vec3(0.008,0.078,0.164)*scatter
                       + vec3(0.082,0.305,0.444)*shine);
    reflection += vec3(0.006,0.053,0.12)*glint*(0.23+0.77*wash)*facing;
    return reflection/(1.0+0.77*reflection.b);
}

void fragment() {
    vec3 background = vec3(0.008,0.014,0.025);
    if (UV.y>water_start) {
        float mask = smoothstep(water_start,water_start+0.04,UV.y);
        vec2 q = vec2(UV.x,(UV.y-water_start)/(1.0-water_start));
        background += surface(q,flow_time)*mask;
    }
    COLOR = vec4(background,1.0);
}
