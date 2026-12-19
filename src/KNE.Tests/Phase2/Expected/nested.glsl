#version 450
layout(set=0,binding=0) uniform texture2D Image;
layout(set=0,binding=1) uniform sampler ImageSampler;
layout(set=0,binding=2) uniform KneGlobals { vec4 kneFrame; vec4 kneOrigin; };
layout(location=0) in vec2 fsUv;
layout(location=1) in vec4 fsColor;
layout(location=0) out vec4 outputColor;
vec4 kne_sample(vec2 uv){vec4 c=texture(sampler2D(Image,ImageSampler),uv);return vec4(c.a>0.00001?c.rgb/c.a:vec3(0),c.a);}
vec2 kne_rotate(vec2 p,float a){float c=cos(a),s=sin(a);return vec2(c*p.x-s*p.y,s*p.x+c*p.y);}
vec2 kne_hash(vec2 p){return fract(sin(vec2(dot(p,vec2(127.1,311.7)),dot(p,vec2(269.5,183.3))))*43758.5453);}
float kne_simplex(vec2 p){
  const float F=.366025404,G=.211324865;
  vec2 i=floor(p+(p.x+p.y)*F),a=p-i+(i.x+i.y)*G;
  vec2 o=a.x>a.y?vec2(1,0):vec2(0,1),b=a-o+G,c=a-1.0+2.0*G;
  vec3 w=max(vec3(.5)-vec3(dot(a,a),dot(b,b),dot(c,c)),0.0);w*=w;w*=w;
  return 70.0*dot(w,vec3(dot(kne_hash(i)*2.0-1.0,a),dot(kne_hash(i+o)*2.0-1.0,b),dot(kne_hash(i+1.0)*2.0-1.0,c)));
}
float kne_voronoi(vec2 p){vec2 cell=floor(p),f=fract(p);float d=2.0;for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++){vec2 o=vec2(x,y);d=min(d,length(o+kne_hash(cell+o)-f));}return clamp(d,0.0,1.0);}
// block 74657874757265
vec4 kne_n4(vec2 uv){return kne_sample((vec4(uv,0.0,1.0)).xy);}
// block 6E65676174697665
vec4 kne_n5(vec2 uv){vec4 c=kne_n4(uv);return vec4(1.0-c.rgb,c.a);}
// block 6F7574707574
vec4 kne_n6(vec2 uv){return kne_n5(uv);}
// block 696E6E6572
vec4 kne_n0(vec2 uv){return kne_n6((vec4(uv,0.0,1.0)).xy);}
// block 74657874757265
vec4 kne_n7(vec2 uv){return kne_sample((vec4(uv,0.0,1.0)).xy);}
// block 6E65676174697665
vec4 kne_n8(vec2 uv){vec4 c=kne_n7(uv);return vec4(1.0-c.rgb,c.a);}
// block 6F7574707574
vec4 kne_n9(vec2 uv){return kne_n8(uv);}
// block 616761696E
vec4 kne_n1(vec2 uv){return kne_n9((vec4(uv,0.0,1.0)).xy);}
// block 616464
vec4 kne_n2(vec2 uv){return kne_n0(uv)+kne_n1(uv);}
// block 6F7574707574
vec4 kne_n3(vec2 uv){return kne_n2(uv);}
void main(){if(any(isnan(fsUv)))discard;vec4 c=clamp(kne_n3(fsUv),0.0,1.0);outputColor=vec4(c.rgb*c.a,c.a)*fsColor;}