shader_type canvas_item;
render_mode unshaded;

uniform sampler2D room_texture : filter_linear;
uniform sampler2D homeland_texture : source_color, filter_linear;
uniform vec2 view_size = vec2(1920.0,1080.0);
uniform vec2 center = vec2(0.3,0.5);
uniform float progress = 0.0;
uniform float takeover = 1.0;
uniform bool receding = false;
uniform float atmosphere_time = 0.0;

float hash21(vec2 p) {
    uvec2 cell=uvec2(ivec2(p));
    uint h=cell.x*1597334677u+cell.y*3812015801u;
    h=(h^(h>>16u))*2246822519u;
    h=(h^(h>>13u))*3266489917u;
    return float(h^(h>>16u))/4294967295.0;
}

float noise2(vec2 p) {
    vec2 i=floor(p), f=fract(p);
    f=f*f*(3.0-2.0*f);
    return mix(mix(hash21(i),hash21(i+vec2(1,0)),f.x),
               mix(hash21(i+vec2(0,1)),hash21(i+vec2(1,1)),f.x),f.y);
}

float fog_noise(vec2 p) {
    return noise2(p)*0.59+noise2(p*2.07+7.3)*0.28+noise2(p*4.13)*0.13;
}
float bell(float x) { return exp(-x*x); }
float spot(vec2 p) { return exp(-dot(p,p)); }

// Coordinates below are in the original 1831 x 859 painting. Project the
// canopy gaps along the moon's direction, widening them towards the floor.
float shafts(vec2 p, float t) {
    float u = (p.x-0.73*p.y-178.0)/(1.0+p.y*0.0014);
    u += 3.0*sin(t*0.52)+1.5*sin(t*0.83+u*0.031);
    float fan = bell((u+63.0)/16.0)*0.57 + bell((u+29.0)/5.7)*0.35
              + bell((u-4.0)/25.0)+bell((u-37.0)/8.0)*0.61
              + bell((u-90.0)/24.0)*0.56+bell((u-119.0)/6.0)*0.23;
    float veil = noise2(vec2(u*0.048+t*0.12,t*0.32));
    return (0.27*bell(u/138.0)+fan)*(0.65+0.38*veil);
}

// A handful of paths beside the ribs and moss. Keep each insect within
// its own patch of shade and let the glow fade more slowly than the flight.
vec3 firefly(vec2 p, vec2 anchor, float t, float phase, float pulse_rate, float size, vec3 hue) {
    vec2 local = p-anchor;
    if (abs(local.x)>86.0 || abs(local.y)>72.0) {
        return vec3(0.0);
    }
    float a = t*(0.20+0.037*sin(phase))+phase;
    vec2 flight = vec2(28.0*sin(a)+6.0*cos(1.83*a),15.0*cos(1.32*a)+5.0*sin(2.1*a));
    vec2 d = (local-flight)/size;
    float pulse = sin(t*pulse_rate+phase);
    float glow = smoothstep(-0.69,1.0,pulse);
    return glow*(hue*(0.145*spot(d/12.0)+0.39*spot(d/4.0))
                 +(0.43*hue+0.45)*spot(d/1.51));
}

// A narrow stream of cold vapour curls over the lip and tears into wisps.
// Negative x is inside the socket. No light is emitted by the bone.
float wisp(vec2 p, float t) {
    vec2 flow = vec2(p.x-41.0*t,p.y);
    float bend = fog_noise(flow/vec2(57.0,35.0)+vec2(0,t*0.18))-0.5;
    float y = p.y-0.29*p.x-19.0*bend-7.0*sin(p.x*0.047-1.9*t);
    float curl = fog_noise(vec2(flow.x/37.0,y/14.0)+bend*1.84);
    float width = 10.5+0.064*max(p.x,0.0);
    float thread = bell((y+15.0*(curl-0.5))/width);
    return smoothstep(-50.0,6.0,p.x)*(1.0-smoothstep(27.0,188.0,p.x))
           *thread*smoothstep(0.20,0.81,curl)*(0.70+0.30*sin(t*1.42));
}

vec3 grove(vec2 p, vec3 c, float seconds) {
    // The moving canopy shadows and the moon shafts share one slow clock.
    // Let the low fog travel a little faster than the mist around the ribs.
    float moon_time = seconds*0.40;
    float t = seconds*0.58;
    float ground_time = seconds*0.63;
    float lum = dot(c,vec3(0.21,0.72,0.07));
    float bone = smoothstep(0.24,0.56,lum);
    float shade = 1.0-smoothstep(0.13,0.38,lum);
    float ray = shafts(p,moon_time);
    float cloud = fog_noise(p/vec2(216,151)+vec2(-0.11,0.045)*moon_time);
    float mottled = fog_noise(p/vec2(68,28)+vec2(0.054,0.04)*moon_time+cloud);
    float pool = spot((p-vec2(594,569))/vec2(333,66));
    float clearing = smoothstep(0.23,0.75,0.58*cloud+0.42*mottled);
    float dapples = smoothstep(0.36,0.72,mottled);

    // Cool shadows, moving light over the ridge of the skull and the clearing.
    c *= mix(vec3(0.86,0.945,1.0),vec3(1.01,1.03,1.04),bone);
    c *= 1.0+bone*(0.16*clearing+0.045*dapples-0.104);
    c += vec3(0.135,0.182,0.148)*pool*(0.25+0.51*dapples+0.59*ray);
    float sky = 1.0-smoothstep(294.0,516.0,p.y);
    c += vec3(0.044,0.10,0.12)*sky*shade*cloud;
    float beam = ray*(1.0-smoothstep(344.0,585.0,p.y))*smoothstep(0.06,0.18,lum);
    c += vec3(0.139,0.197,0.186)*beam*(0.61+0.65*cloud);

    if (p.y>186.0 && p.y<765.0) {
        // Cool distant haze behind the ribs, a low bank at their base and
        // separate near wisps moving back across the clearing.
        vec2 field = vec2((p.x-t*23.0)/151.0,p.y/70.0);
        vec2 curl = vec2(noise2(field+cloud),noise2(field*1.31-t*0.12))-0.5;
        float billow = fog_noise(field+1.60*curl+vec2(0,t*0.11));
        float fine = fog_noise(field*2.46+2.46*curl);
        float distant = bell((p.y-350.0-37.0*curl.x)/61.0)*sky*shade;
        float bank = bell((p.y-462.0-51.0*curl.y-26.0*(fine-0.5))/53.0);
        float ground = bell((p.y-562.0-46.0*curl.x-15.0*sin(p.x/131.0+ground_time*0.43))/52.0);
        float low = fog_noise(vec2((p.x+ground_time*33.0)/202.0,p.y/39.0)+1.45*curl.yx);
        float cover = smoothstep(186.0,265.0,p.y)*(1.0-smoothstep(661.0,765.0,p.y));
        float fog = distant*billow*0.42+bank*shade*(0.09+0.45*smoothstep(0.25,0.79,billow*0.78+fine*0.22))
                  + ground*(0.06+0.35*smoothstep(0.31,0.78,low))*(1.0-bone);
        float breath = 0.0;
        if (p.x>706.0 && p.x<1230.0 && p.y>291.0 && p.y<577.0) {
            breath = wisp(p-vec2(993,367),t)*0.66
                   + wisp((p-vec2(842,416))*1.53,t*0.83+11.0)*0.42;
        }
        vec3 mist = mix(vec3(0.24,0.45,0.51),vec3(0.61,0.79,0.75),0.20+0.57*fine);
        c = mix(c,mist,clamp(fog*cover+breath,0.0,0.62));
        // Only the fireflies emit pinpoints. The moon shaft stays diffuse.
        if (p.y>260.0 && p.y<665.0) {
            vec3 mint = vec3(0.31,0.93,0.65);
            vec3 lime = vec3(0.78,0.94,0.34);
            // Stagger the slow pulses independently of the flight paths.
            vec3 lights = firefly(p,vec2(238,415),seconds,0.3,0.54,0.92,lime)
                        + firefly(p,vec2(391,569),seconds,3.6,0.64,1.12,mint)
                        + firefly(p,vec2(594,313),seconds,4.3,0.52,0.80,mint)
                        + firefly(p,vec2(805,490),seconds,1.7,0.60,0.88,mint)
                        + firefly(p,vec2(1062,552),seconds,1.05,0.63,0.96,lime)
                        + firefly(p,vec2(1218,421),seconds,5.0,0.61,0.95,lime)
                        + firefly(p,vec2(1431,529),seconds,2.7,0.51,1.16,mint)
                        + firefly(p,vec2(1530,434),seconds,3.2,0.57,0.82,mint)
                        + firefly(p,vec2(1618,354),seconds,6.0,0.58,0.78,lime);
            float shadow = 1.0-smoothstep(0.07,0.29,beam);
            c += lights*shadow*(1.0-bone)*(1.0-fog);
        }
    }
    return c;
}

// Spinning leaves with a central fold, tapering tip and a pale lit edge.
vec3 leaf(vec3 c, vec2 p, float angle, float size, float opacity) {
    float co = cos(angle), si = sin(angle);
    vec2 d = vec2(co*p.x+si*p.y,co*p.y-si*p.x)/size;
    float fold = cos(angle*1.63);
    d.y += 0.23*(1.0-d.x*d.x);
    float width = (0.14+0.35*abs(fold))*(1.0-abs(d.x)*0.6-d.x*d.x*0.4);
    float shape = smoothstep(-0.06,0.065,width-abs(d.y));
    float lit = smoothstep(-0.04,0.04,d.y*fold);
    vec3 green = mix(vec3(0.055,0.165,0.144),vec3(0.34,0.49,0.235),lit);
    green += vec3(0.19,0.23,0.10)*bell((d.y-width)/0.07);
    return mix(c,green,shape*opacity);
}

vec3 canopy_leaves(vec3 c, vec2 p, float t) {
    // Only one falling leaf at a time, with a pause between falls.
    float cycle = t/29.0;
    float age = fract(cycle);
    float phase = 2.4*floor(cycle);
    float swing = 0.43*t+phase;
    vec2 pos = vec2(288.0+age*286.0+36.0*sin(swing)+56.0*cos(phase),
                    59.0+age*672.0+8.0*sin(swing*1.7));
    if (abs(p.x-pos.x)<18.0 && abs(p.y-pos.y)<18.0) {
        float fade = smoothstep(0.03,0.15,age)*(1.0-smoothstep(0.57,0.75,age));
        c = leaf(c,p-pos,0.23*t+0.63*sin(swing)+phase,12.0,fade*0.84);
    }
    return c;
}

vec3 passing_leaves(vec3 c, vec2 p, float front, float t, float alpha) {
    // Staggered streams of leaves travel along the moving bank on both sides.
    float side = sign(p.x);
    float x = abs(p.x);
    vec2 cell = vec2((x-front*0.37)/0.26,(p.y+0.035*sin(x*6.0+t*1.15))/0.19);
    vec2 id = floor(cell);
    float k = hash21(id+side*9.0);
    vec2 d = (fract(cell)-0.25-0.5*vec2(k,hash21(id+19.0)))*vec2(0.26,0.19);
    float spin = t*1.25+k*47.0;
    float fade = alpha*smoothstep(0.79,0.98,k)*smoothstep(0.02,0.18,x);
    return leaf(c,d,spin,0.008+k*0.011,clamp(fade,0.0,1.0));
}

vec4 transition(vec4 room, vec4 home, vec2 p, float t) {
    vec2 feet = vec2(center.x,min(center.y+0.13,0.85));
    float aspect = view_size.x/view_size.y;
    vec2 d = (p-feet)*vec2(aspect,1.0);
    float limit = length(max(feet,1.0-feet)*vec2(aspect*0.70,1.38));
    float front = mix(-0.34,limit+0.44,progress);
    float distance_to_feet = length(d*vec2(0.70,d.y<0.0 ? 1.38 : 0.97));
    float sweep = receding ? -1.0 : 1.0;
    vec2 flow = vec2(d.x*4.1-t*0.37,d.y*6.5+t*0.79*sweep);
    vec2 curl = vec2(fog_noise(flow+vec2(t*0.19,0)),fog_noise(flow+vec2(12.0,-t*0.31)))-0.5;
    vec2 q = flow+1.41*curl;
    float cloud = fog_noise(q+vec2(0.13*t,0));
    float detail = fog_noise(q*2.52+curl*1.48-vec2(0,t*0.25));
    float swell = 0.31*(cloud-0.5)+0.083*(detail-0.5);
    float edge = front-distance_to_feet+swell;
    float show = smoothstep(0.0,0.13,progress)*(1.0-smoothstep(0.82,1.0,progress));
    float mask = smoothstep(-0.075,0.085,edge);
    vec4 scene = mix(room,home,mask);

    // A trailing ground streamer precedes the main rolling wall of fog.
    float runner = bell((d.y-0.032-0.13*curl.y)/0.073)*bell((edge+0.19)/0.24);
    float body = bell(edge/0.215);
    float crest = bell((edge+0.073+0.094*(detail-0.5))/0.080);
    float vapor = 0.54*runner+body*(0.49+0.45*cloud)+0.20*crest;
    float light = smoothstep(0.16,0.91,0.49*cloud+0.37*detail+0.18*crest);
    vec3 veil = mix(vec3(0.102,0.211,0.245),vec3(0.565,0.738,0.715),light);
    scene.rgb = mix(scene.rgb,veil,show*clamp(vapor,0.0,0.96));
    scene.rgb = passing_leaves(scene.rgb,d,front,t,show*(body+runner*0.45));
    return scene;
}

void fragment() {
    vec2 authored = vec2(textureSize(homeland_texture,0));
    float scale = max(view_size.x/authored.x,view_size.y/authored.y);
    vec2 p = (UV-0.5)*view_size/scale+authored*0.5;
    float t = atmosphere_time;
    vec4 home = texture(homeland_texture,p/authored);
    home.rgb = canopy_leaves(grove(p,home.rgb,t),p,t);
    // A takeover stirs the existing ground layer without replaying the reveal.
    float gust = sin(clamp(takeover,0.0,1.0)*3.14159265);
    float ground = bell((p.y-537.0)/71.0);
    home.rgb = mix(home.rgb,vec3(0.46,0.65,0.63),gust*ground*0.22);
    if (progress<=0.001) {
        COLOR = texture(room_texture,UV);
    } else if (progress>=0.999) {
        COLOR = home;
    } else {
        COLOR = transition(texture(room_texture,UV),home,UV,t*0.50);
    }
}
