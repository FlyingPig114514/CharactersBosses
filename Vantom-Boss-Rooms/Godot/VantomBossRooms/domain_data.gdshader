shader_type canvas_item;
render_mode unshaded;
uniform sampler2D room_texture : filter_linear;
uniform sampler2D data_texture : filter_linear;
uniform vec2 view_size = vec2(1920.0,1080.0);
uniform vec2 center = vec2(0.3,0.5);
uniform float progress = 0.0;
uniform float takeover = 1.0;
uniform bool receding = false;
float tile_distance(vec2 p,vec2 half_size,float corner) {
    vec2 q=abs(p)-half_size+vec2(corner);
    return length(max(q,vec2(0.0)))+min(max(q.x,q.y),0.0)-corner;
}
void fragment() {
    // Same-distance cells share timings; the grid is centered on the character.
    vec2 size=view_size/(view_size.y/540.0);
    vec2 p=UV*size;
    vec2 origin=center*size;
    float extent=length(max(origin,size-origin));
    vec3 room=texture(room_texture,UV).rgb;
    vec3 color=room;
    float clock=acos(clamp(1.0-2.0*progress,-1.0,1.0))/PI;
    float side=38.0;
    if(progress<=0.00001) {
        color=room;
    } else if(progress>=0.99999) {
        color=texture(data_texture,UV).rgb;
    } else {
        vec2 cell=floor((p-origin)/side);
        for(int y=-1;y<=1;y++) {
            for(int x=-1;x<=1;x++) {
                vec2 id=cell+vec2(float(x),float(y));
                vec2 low=origin+id*side;
                vec2 mid=low+vec2(side*0.5);
                float distance=length(mid-origin)/max(extent,1.0);
                float elapsed;
                float scale=1.0;
                float seam=0.0;
                float corner=0.0;
                vec2 shift=vec2(0.0);
                bool alive=true;
                bool settled=false;
                if(receding) {
                    float age=(1.0-clock)*1.7;
                    float birth=0.13+1.04*(1.0-distance);
                    elapsed=(age-birth)/0.34;
                    alive=elapsed<1.0;
                    float u=clamp(elapsed,0.0,1.0);
                    scale=1.0-u*u*(3.0-2.0*u);
                    seam=elapsed<=0.0 ? smoothstep(0.0,0.18,age)*0.12 : sin(u*PI)*0.24;
                    corner=side*0.06*u;
                    settled=elapsed<=0.0;
                } else {
                    float age=clock*2.4;
                    float birth=0.025+1.90*distance;
                    elapsed=(age-birth)/0.42;
                    alive=elapsed>=0.0;
                    float u=clamp(elapsed,0.0,1.0);
                    float v=u-1.0;
                    float overshoot=1.0+2.10*v*v*v+1.10*v*v;
                    scale=0.20+0.80*overshoot;
                    shift=-normalize(mid-origin)*7.0*(1.0-u);
                    seam=sin(u*PI)*0.22;
                    corner=side*0.035*(1.0-u);
                    settled=elapsed>=1.0;
                }
                if(alive) {
                    vec2 local=(p-mid-shift)/max(scale,0.001);
                    float sd=tile_distance(local,vec2(side*0.5),corner);
                    float aa=0.55/max(scale,0.05);
                    float coverage=1.0-smoothstep(-aa,aa,sd);
                    if(settled) {
                        coverage=(p.x>=low.x && p.x<low.x+side && p.y>=low.y && p.y<low.y+side) ? 1.0 : 0.0;
                    }
                    vec3 data=texture(data_texture,clamp((mid+local)/size,vec2(0.0),vec2(1.0))).rgb;
                    float line=(1.0-smoothstep(0.2,1.2,abs(sd)))*seam;
                    data=mix(data,vec3(0.27,0.59,0.69),line);
                    // The grid conducts a brief cyan pulse only at the moving edge.
                    // Each square settles back into the unmodified data texture.
                    if(!settled) {
                        float u=clamp(elapsed,0.0,1.0);
                        float live=sin(PI*u);
                        float pulse=live*(0.40+0.60*live);
                        float rim=exp(-abs(sd)*0.36);
                        float trace=1.0-smoothstep(0.18,0.96,abs(sd));
                        vec2 st=local/side;
                        float across=dot(st,normalize(mid-origin));
                        float head=(receding ? 0.5-u : u-0.5)*1.28;
                        float streak=exp(-abs(across-head)*8.0);
                        float corners=smoothstep(0.26,0.48,min(abs(st.x),abs(st.y)));
                        float start=receding ? 1.0-u : u;
                        float energize=1.0-smoothstep(0.04,0.36,start);
                        coverage*=smoothstep(0.0,0.09,start);
                        data+=vec3(0.058,0.32,0.49)*energize*(0.20+0.79*trace+0.27*rim);
                        float flash=pulse*(receding ? 0.75 : 1.0);
                        data+=vec3(0.07,0.47,0.79)*flash*(0.25*rim+0.36*trace+0.080*streak);
                        data+=vec3(0.38,0.84,0.95)*flash*trace*(0.46*corners+0.31*streak);
                    }

                    color=mix(color,data,coverage);
                }
            }
        }
    }
    COLOR=vec4(color,1.0);
}
