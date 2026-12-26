shader_type canvas_item;
render_mode unshaded;

uniform sampler2D room_texture : filter_linear;
uniform sampler2D camp_texture : source_color, filter_linear;
uniform vec2 view_size = vec2(1920.0, 1080.0);
uniform vec2 center = vec2(0.3, 0.5);
uniform float progress : hint_range(0.0, 1.0) = 0.0;
uniform float takeover : hint_range(0.0, 1.0) = 1.0;
uniform bool receding = false;

float hash(vec2 p) {
    uvec2 c = uvec2(ivec2(p));
    uint h = c.x*1597334677u + c.y*3812015801u;
    h = (h ^ (h >> 16u))*2246822519u;
    h = (h ^ (h >> 13u))*3266489917u;
    return float(h ^ (h >> 16u))/4294967295.0;
}
float noise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f*f*(3.0-2.0*f);
    return mix(mix(hash(i), hash(i+vec2(1,0)), f.x),
               mix(hash(i+vec2(0,1)), hash(i+vec2(1,1)), f.x), f.y);
}
float fbm(vec2 p) {
    return noise(p)*0.57 + noise(p*2.03+13.7)*0.29 + noise(p*4.11)*0.14;
}
float bell(vec2 p) { return exp(-dot(p,p)); }

// A few torn cinders, in a moving lattice. Each cell owns one spark and its halo.
vec3 cinders(vec2 p, float t, vec2 cell, float scale) {
    vec2 grid = p/cell;
    vec2 id = floor(grid);
    float k = hash(id);
    vec2 delta = (fract(grid)-0.25-0.50*vec2(k,hash(id+21.0)))*cell;
    delta.x += 0.35*delta.y;
    float glow = smoothstep(0.48,0.94,k)*smoothstep(-0.6,0.8,sin(4.3*t+51.0*k));
    vec2 d = delta/(scale*(0.65+0.55*k));
    return glow*(vec3(1.0,0.58,0.13)*bell(d/vec2(1.1,2.25))
               + vec3(0.38,0.087,0.007)*bell(d/5.0));
}

// In local coordinates y is height above the logs. Large lobes rise together,
// while smaller eddies move across them and break up their sunlit edges.
vec4 plume(vec2 p, float t, float sun_side) {
    float h = p.y;
    float width = 22.0+0.174*h;
    float wind = h*(0.105+0.00034*h)+width*0.19*sin(h*0.021-t*1.07);
    // The right plume catches the wind earlier, leaving the setting sun clear.
    wind += (sun_side<0.0 ? 36.0 : 0.0)*smoothstep(33.0,188.0,h);
    float x = p.x-wind;
    vec2 flow = vec2(x,h-t*54.0);
    vec2 curl = vec2(fbm(flow/68.0+vec2(0,t*0.14)),fbm(flow/60.0+vec2(11,-t*0.18)))-0.5;
    vec2 q = flow + curl*(14.0+width*0.41);
    float billows = fbm(q/vec2(48.0,43.0)+vec2(t*0.14,0.0));
    float fine = fbm((q+curl*13.0)/16.0-vec2(t*0.29,t*0.49));
    // Evaluate just the four nearby parcels. The vertical support ends before
    // the window changes, so no parcel can pop in or out at the cell boundary.
    float band = floor(q.y/52.0);
    float density = 0.0;
    float light = 0.0;
    for (int i=-1;i<=2;i++) {
        float id = band+float(i);
        float seed = hash(vec2(id,32.0));
        float shift = 0.68*(seed-0.5)+0.14*sin(t*1.6+seed*21.0);
        vec2 d = vec2(q.x/width-shift,(q.y-52.0*id)/(47.0+0.32*width));
        float r = dot(d,d);
        float volume = max(0.0,1.0-0.55*r)
                     *(1.0-smoothstep(84.0,103.0,abs(q.y-52.0*id)));
        volume *= volume;
        density += volume;
        light += volume*clamp(0.33+0.43*sun_side*d.x-0.42*d.y,0.0,1.0);
    }
    float shade = light/max(density,0.01);
    float grain = (billows-0.5)*0.99+(fine-0.5)*0.39;
    density += grain*smoothstep(0.0,0.41,density);
    float body = smoothstep(0.045,0.84,density);
    float haze = smoothstep(0.0,0.52,density+0.32*bell(vec2(x/(1.2*width),0.0)));
    float alpha = (0.65*body+0.25*haze)*smoothstep(7.0,59.0,h)
                * (1.0-0.56*smoothstep(190.0,505.0,h));
    float rim = (1.0-smoothstep(0.05,0.59,density))*shade;
    vec3 soot = mix(vec3(0.075,0.059,0.084),vec3(0.265,0.205,0.227),
                    smoothstep(0.0,0.88,shade-grain*1.15));
    soot += vec3(0.32,0.124,0.048)*rim;
    soot += vec3(0.59,0.135,0.024)*exp(-h/65.0)*(0.5+shade);
    return vec4(soot,alpha);
}

vec3 fire_color(float heat) {
    vec3 red = mix(vec3(0.83,0.105,0.015),vec3(1.0,0.45,0.035),smoothstep(0.04,0.38,heat));
    vec3 gold = mix(vec3(1.0,0.69,0.10),vec3(1.0,0.97,0.69),smoothstep(0.66,1.0,heat));
    return mix(red,gold,smoothstep(0.37,0.54,heat));
}

vec3 hearth(vec3 color, vec2 p, float t, float side) {
    float pulse = 0.80+0.31*noise(vec2(t*3.7,9.0))+0.09*sin(t*7.1);
    if (p.y>8.0 && abs(p.x-0.30*p.y)<86.0+p.y*0.61) {
        vec4 smoke = plume(p,t,side);
        color = mix(color,smoke.rgb,smoke.a);
    }

    // Warm existing paint highlights on wood; keep the gaps between logs dark.
    float wood = smoothstep(0.05,0.41,color.r);
    float light = bell((p-vec2(0,21))/vec2(135,94));
    float ground = bell((p+vec2(0,49))/vec2(141,24));
    color += vec3(0.51,0.17,0.032)*pulse*(light*(0.19+0.67*wood)+ground*(0.08+0.37*wood));
    color += vec3(0.50,0.115,0.008)*pulse*bell((p-vec2(0,15))/vec2(52,46));

    if (abs(p.x)<96.0 && p.y > -9.0 && p.y<149.0) {
        float h = max(0.0,p.y);
        vec2 flow = vec2(p.x,h-t*96.0);
        float curl = fbm(flow/vec2(26,48)+t*0.38)-0.5;
        float x = p.x + curl*(7.0+h*0.48)-h*0.09;
        float flicker = fbm(vec2(x/12.5,flow.y/39.0));
        float fuel = 1.0-length(vec2(x/35.0,h/(65.0*pulse)))+(flicker-0.5)*1.35;
        float base = smoothstep(-6.0,1.0,p.y+3.0*flicker);
        float heat = clamp(fuel*0.93,0.0,1.0);
        color = mix(color,fire_color(heat),smoothstep(-0.12,0.13,fuel)*base);
    }
    if (p.y>18.0 && p.y<234.0 && abs(p.x)<160.0) {
        vec2 up = p-vec2(p.y*0.19+8.0*sin(p.y*0.04-t*3.0),t*104.0);
        float fade = smoothstep(18.0,50.0,p.y)*bell(vec2((p.x-0.2*p.y)/54.0,p.y/119.0));
        color += cinders(up,t,vec2(23,31),1.03)*fade*1.65;
    }
    return color;
}

vec4 camp(vec2 p, float t) {
    vec4 base = texture(camp_texture,p/vec2(2048,960));
    vec3 c = base.rgb;
    float dusk = bell((p-vec2(1382,235))/vec2(345,111));
    c += vec3(0.156,0.063,0.017)*dusk*(0.86+0.14*sin(0.71*t));
    // Both fires, sky and floor are registered to the same cover-scaled painting.
    if (p.y<640.0) {
        bool left = p.x < 1030.0;
        vec2 source = left ? vec2(662,412) : vec2(1422,425);
        vec2 local = (p-source)*vec2(1,-1);
        c = hearth(c,local,left ? t : t*0.94+33.7,left ? 1.0 : -1.0);
        vec2 drift = vec2(19,34)*t;
        c += cinders(p+vec2(-drift.x+14.0*sin(p.y*0.021+t),drift.y+11.0*sin(p.x*0.018+t)),t,vec2(121,95),1.28)
            * (1.0-smoothstep(375.0,625.0,p.y))*0.65;
    }
    vec2 vignette = (p-vec2(1024,370))/vec2(1070,700);
    c *= 1.0-0.28*smoothstep(0.49,1.57,dot(vignette,vignette));
    return vec4(c,base.a);
}

// Distances are in 1080p units. The core follows domain_sparks' screen radius.
// Positive distance points into the camp. The advancing fire streams upwards
// even where the circular front is almost vertical.
vec4 frontier(vec4 room, vec4 scene, vec2 p, float dist, float t, bool ash) {
    vec2 flow = p+vec2(-32.0,178.0)*t;
    vec2 warp = vec2(fbm(flow/vec2(93,128)),fbm(flow/121.0+9.1))-0.5;
    vec2 q = flow+warp*67.0;
    float roll = fbm(q/vec2(42,98));
    float flecks = fbm((q+warp*33.0)/vec2(14,31));
    float edge = dist+(fbm(p/95.0)-0.5)*69.0+(roll-0.5)*43.0+(flecks-0.5)*14.0;
    vec4 result = mix(room,scene,smoothstep(-2.0,2.0,edge));
    if (ash) {
        float dust = fbm(q/7.0);
        float soot = exp(-abs(edge)/23.0);
        result.rgb = mix(result.rgb,vec3(0.12,0.09,0.102)+dust*0.19,soot*0.93);
        result.rgb += vec3(1.0,0.31,0.035)*smoothstep(0.48,0.73,dust)*exp(-abs(edge)/4.0);
    } else {
        float reach = roll*0.69+flecks*0.31;
        float heat = 0.83-abs(edge+5.0)/61.0+(reach-0.5)*1.58;
        float tongue = smoothstep(-0.05,0.14,heat);
        float core = exp(-abs(edge)/7.0);
        vec3 blaze = fire_color(clamp(heat*0.79+core*0.52,0.0,1.0));
        result.rgb *= 1.0-0.51*exp(-abs(edge-39.0)/33.0);
        result.rgb += vec3(0.76,0.152,0.018)*exp(-abs(edge)/49.0)*(0.52+reach);
        result.rgb = mix(result.rgb,blaze,max(tongue,core));
        result.rgb += cinders(q,t,vec2(34,43),1.55)*exp(-abs(edge)/100.0);
    }
    return result;
}

void fragment() {
    vec2 p = UV*view_size;
    vec2 size = vec2(2048,960);
    vec2 art = (p-view_size*0.5)/max(view_size.x/size.x,view_size.y/size.y)+size*0.5;
    bool handoff = !receding && takeover<0.998 && progress>0.99;
    float front = handoff ? takeover : progress;
    vec2 origin = center*view_size;
    float extent = length(max(origin,view_size-origin));
    float radius = front*(extent+120.0)-75.0;
    float scale = 1080.0/max(view_size.y,1.0);
    float dist = (radius-length(p-origin))*scale+24.0;
    vec4 result;
    if (front>=0.999 || dist>272.0) {
        result = camp(art,TIME);
    } else if (front<=0.001 || dist< -272.0) {
        result = handoff ? camp(art,TIME) : texture(room_texture,UV);
    } else {
        vec4 scene = camp(art,TIME);
        vec4 room = handoff ? scene : texture(room_texture,UV);
        result = frontier(room,scene,p*scale,dist,TIME,receding);
        result = mix(room,result,smoothstep(0.001,0.045,front));
        result = mix(result,scene,smoothstep(0.956,0.999,front));
    }
    COLOR = result;
}
