shader_type canvas_item;
render_mode unshaded;
uniform sampler2D room_texture : filter_linear;
uniform sampler2D grimoire : source_color, filter_linear;
uniform vec2 view_size=vec2(1920.,1080.);
uniform float progress=0.;
uniform float takeover=1.;
uniform bool receding=false;
uniform float atmosphere_time=0.;

float bell(float x){return exp(-x*x);}
float hash(vec2 p){vec3 h=fract(p.xyx*vec3(.1031,.11369,.13787));h+=dot(h,h.yzx+19.19);return fract((h.x+h.y)*h.z);}
float cloud(vec2 p){
    vec2 i=floor(p),f=fract(p); f=f*f*(3.-2.*f);
    return mix(mix(hash(i),hash(i+vec2(1.,0.)),f.x),mix(hash(i+vec2(0.,1.)),hash(i+1.),f.x),f.y);
}
// Cubic spans trace the current, in normalized art coordinates.
vec2 arc(vec2 a,vec2 b,vec2 c,vec2 d,float t){
    float s=1.-t;
    return a*s*s*s+3.*s*t*(b*s+c*t)+d*t*t*t;
}
vec2 stream(float u){
    if(u<.35) return arc(vec2(.5,.516),vec2(.415,.449),vec2(.546,.394),vec2(.502,.321),u/.35);
    if(u<.79) return arc(vec2(.502,.321),vec2(.449,.199),vec2(.222,.223),vec2(.181,.136),(u-.35)/.44);
    return arc(vec2(.181,.136),vec2(.143,.047),vec2(.201,-.02),vec2(.28,-.07),(u-.79)/.21);
}
// Sample only the teal brushwork above the page. The gradients inside the
// paint keep the chipped edges and cavities of the original apparitions.
float ink(vec2 uv){
    vec3 b=texture(grimoire,clamp(uv,vec2(0.),vec2(1.))).rgb;
    float air=(1.-smoothstep(.469,.51,uv.y))*smoothstep(.0,.052,uv.y);
    air*=smoothstep(.076,.13,uv.x)*(1.-smoothstep(.552,.592,uv.x));
    return air*smoothstep(.014,.195,b.g-b.r);
}

vec3 plumes(vec2 p,float t,float pull){
    vec2 o=vec2(.5,.514);
    vec2 d=p-o;
    float h=max(0.,-d.y);
    float breath=.5+.5*sin(.89*t-.4);
    float curl=sin(.71*t-14.*h);
    float loose=smoothstep(.0,.18,h);
    float height=1.-.84*pull;
    vec2 q=d/height;
    float air=smoothstep(.004,.052,h)*(1.-smoothstep(.355,.427,abs(d.x)));
    air*=1.-smoothstep(.15,.23,abs(d.x))*(1.-smoothstep(.09,.21,h));
    float drift=cloud(vec2(p.x*9.+t*.28,p.y*6.+t*.53))-.5;
    // A wide, trailing current unfurls to the right, behind the main wisp.
    float swell=1.06+.11*curl+.18*drift;
    vec2 eddy=vec2(-q.x/swell-q.y*(.42+.08*sin(t*.68))+loose*.021*sin(h*24.-t),
                   q.y*.86-q.x*.22+.055*smoothstep(.135,.36,q.x));
    eddy+=loose*vec2(.026*drift,.023*sin(t*.83+q.x*13.)+.045*drift);
    float wash=ink(o+eddy);
    float wake=ink(o+eddy*vec2(.89,1.12)+loose*vec2(.016,.038*curl));
    float crest=ink(o+eddy+vec2(.013,-.015)*loose);
    float travel=.5+.5*sin(24.*(h+d.x*.32)-t*2.36+drift*4.);
    vec3 vapor=vec3(.057,.235,.282)*wake*(.56+.34*breath);
    vapor+=vec3(.063,.411,.346)*wash*(.46+.42*travel);
    vapor+=vec3(.068,.22,.162)*max(0.,wash-crest)*travel;
    vapor*=1.-smoothstep(.225,.405,q.x);
    // A shorter tongue of fire peels off the inside bend at a different rate.
    vec2 inner=vec2(q.x*1.19+q.y*.27+.044*sin(18.*h-1.13*t)*loose,
                    q.y*(1.24+.13*sin(t*1.1))+.38*q.x+.053*drift*loose);
    float lick=ink(o+inner);
    float dim=(1.-smoothstep(.16,.29,h))*(1.-smoothstep(.07,.18,abs(q.x)));
    vapor+=vec3(.085,.36,.29)*lick*dim*(.57+.33*sin(27.*h-t*2.73));
    // Out-of-focus backlight between the moving tongues, with a dark outer sky.
    vec2 haze=vec2(q.x*2.135+.05*curl,q.y+.155);
    vapor+=vec3(.046,.175,.209)*bell(length(haze)*4.3)*(.56+.34*breath+drift);
    return vapor*air*(1.-smoothstep(.47,.96,pull));
}

vec3 flow(vec2 p,vec3 base,float t,float pull){
    // Only the colored spectral paint and unoccupied air receive light.
    float live=1.-smoothstep(.423,.513,p.y);
    live *= 1.-smoothstep(.2,.34,abs(p.x-.50)) * smoothstep(.32,.40,p.y);
    float k=t*.85;
    vec2 dir=vec2(.011*sin(k*1.22+13.*p.y)+.006*cos(16.*p.x-k),.013*sin(16.*p.x+k)+.006*sin(k*1.75-11.*p.y));
    vec2 uv=p+dir*live;
    vec3 core=texture(grimoire,uv).rgb;
    float wave=sin(16.*p.x-12.*p.y+k*1.7)+.65*sin(24.*p.y+9.*p.x+k*2.3);
    float gate=sin(1.1*k-.4)*.5+.5;
    base=mix(base,core,live);
    float mask=smoothstep(.005,.105,base.g-base.r)*live;
    // As the book releases, drain the painted stream from the far tip toward the binding.
    float drain=1.-smoothstep(p.y*1.35+.02,p.y*1.35+.34,pull);
    float fade=mask*(1.-drain);
    base=mix(base,vec3(base.r*.96,base.r*.62,base.r*1.54),fade);
    float rush=.5+.5*sin(22.*(p.y+.33*p.x)+t*2.25+.6*wave);
    float rim=max(0.,ink(uv)-ink(uv+vec2(.004,.012)));
    base+=vec3(.058,.39,.31)*mask*drain*(.38+.125*wave+.25*gate+.24*rush);
    base+=vec3(.11,.27,.17)*rim*drain*rush*live;
    base+=plumes(p,atmosphere_time,pull);
    float dust=0.;
    for(int i=0;i<10;i++){
        float h=float(i);
        float u=fract(.137*h+t*(.113+.004*h));
        float lifetime=smoothstep(0.,.095,u)*(1.-smoothstep(.84,1.,u));
        u*=1.-pull;
        vec2 pos=stream(u);
        float spread=sin(h*23.54+u*7.2)*.054*smoothstep(0.,.32,u);
        pos+=vec2(spread*.67,spread);
        vec2 d=(p-pos)*vec2(2.135,1.);
        vec2 tangent=normalize((stream(u+.008)-stream(u))*vec2(2.135,1.));
        float m=dot(tangent,d);
        float w=dot(vec2(-tangent.y,tangent.x),d)+m*m*10.;
        float a=(.56+.39*sin(21.34*h+1.7))*(1.-smoothstep(.76,.98,u))*smoothstep(0.,.1,u);
        float chip=abs(w)*356.+abs(m)*82.;
        dust+=a*lifetime*(.75*(1.-smoothstep(.56,1.11,chip))+.29*bell(length(d)*80.));
    }
    // Small tapered pieces carried off the right-hand crest.
    vec2 wind=(p-vec2(.5,.49))/max(.14,1.-pull);
    vec2 field=vec2(wind.x*.88-wind.y*.43,wind.y*.8+wind.x*.6);
    vec2 cells=field*vec2(11.,10.);
    cells.x-=t*.95;
    float seed=hash(floor(cells));
    vec2 flake=fract(cells)-.5;
    flake.y+=.21*sin(t*1.9+seed*41.)+.32*flake.x;
    float mote=abs(flake.x)*6.+abs(flake.y+flake.x*flake.x*1.9)*28.;
    float sparse=smoothstep(.036,.12,field.x)*(1.-smoothstep(.33,.5,field.x))*bell(field.y*7.);
    dust+=sparse*smoothstep(.12,.7,seed)*(.21+.17*sin(seed*42.+t*2.4))*(1.-smoothstep(.48,1.08,mote)+.33*bell(length(flake)*8.));
    return base+vec3(.30,.85,.64)*dust*live;
}
void fragment(){
    vec2 tex=vec2(textureSize(grimoire,0));
    vec2 p=(UV-.5)*view_size/(tex*max(view_size.x/tex.x,view_size.y/tex.y))+.5;
    vec3 col=texture(grimoire,p).rgb;
    float q=receding?1.-progress:0.;
    float pull=smoothstep(0.,.53,q);
    float time=atmosphere_time-10.*pull;
    if(p.y<.514) col=flow(p,col,time,pull);
    float pulse=.52+.23*sin(time*1.07)+.15*sin(time*1.85);
    float flash=sin(takeover*3.141593)+bell((q-.36)*6.);
    vec2 seam=(p-vec2(.50,.518))*vec2(2.135,1.);
    col+=vec3(.14,.92,.7)*(.53*pulse+.68*flash)*bell(length(seam)*13.);
    if(receding && progress>0. && progress<1.){
        // Return to the live room from the perimeter inward. No distortion of actors.
        vec2 d=(p-vec2(.5,.518))*vec2(1.58,1.25);
        float n=cloud(p*vec2(17.,9.)+vec2(0.,q*2.))*.68+cloud(p*vec2(49.,31.)-q)*.32;
        float r=(abs(d.x)*.78+abs(d.y)*.67+length(d)*.20)+(.21*n-.10)*smoothstep(.02,.35,length(d));
        float front=1.37-1.51*smoothstep(.14,1.,q);
        float e=front-r;
        float c=smoothstep(-.061,.061,e);
        col=mix(texture(room_texture,UV).rgb,col,c);
        float glow=bell(e*17.)*.25+bell(e*142.)*.55;
        col+=mix(vec3(.46,.1,.3),vec3(.19,.87,.72),n)*glow;
        // Glints on the retreating edges split into small angular flakes.
        vec2 cell=vec2(p.x*56.,p.y*28.+q*8.);
        float seed=hash(floor(cell));
        vec2 shard=(fract(cell)-.5);
        float clip=abs(shard.x+shard.y*.64)*1.7+abs(shard.y)*.89;
        col+=vec3(.42,.9,.78)*step(.62,seed)*(1.-smoothstep(.112,.166,clip))*bell((e+.043)*12.)*.88;
    }else if(progress<1.){
        col=mix(texture(room_texture,UV).rgb,col,progress);
    }
    COLOR=vec4(col,1.);
}
