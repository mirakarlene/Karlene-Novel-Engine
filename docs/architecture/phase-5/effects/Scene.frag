#version 450
// SPDX-License-Identifier: GPL-3.0-or-later
#ifdef VULKAN
layout(push_constant) uniform Paint {
#else
struct Paint {
#endif
    vec4 bounds; vec4 fill; vec4 stroke; vec4 style; vec2 viewport;
#ifdef VULKAN
} p;
#else
};
uniform Paint p;
#endif
#ifdef VULKAN
layout(location=0) in vec2 uv;
layout(binding=0) uniform sampler2D source;
#else
in vec2 uv;
uniform sampler2D source;
#endif
layout(location=0) out vec4 result;

#define KNE_CONTROLS
#define kneFrame vec4(p.fill.x,p.viewport.x,p.fill.y,0.0)
vec4 kne_sample(vec2 coord) {
    // The accepted graphs are pointwise. Fetch the same source
    // pixel even when evaluating the two physical scanline rows
    // of a projected WPF diagnostic. gl_FragCoord matches the
    // attachment origin on both APIs.
    vec4 c = texelFetch(source,ivec2(gl_FragCoord.xy),0);
    return vec4(c.a>0.00001?c.rgb/c.a:vec3(0),c.a);
}
// block 74657874757265
vec4 invertScene_n0(vec2 uv){return kne_sample((vec4(uv,0.0,1.0)).xy);}
// block 6E65676174697665
vec4 invertScene_n1(vec2 uv){vec4 c=invertScene_n0(uv);return vec4(1.0-c.rgb,c.a);}
// block 6F7574707574
vec4 invertScene_n2(vec2 uv){return invertScene_n1(uv);}
vec4 invertScene(vec2 fsUv){vec4 c=clamp(invertScene_n2(fsUv),0.0,1.0);return vec4(c.rgb*c.a,c.a);}
// block 74657874757265
vec4 movingScene_n0(vec2 uv){return kne_sample((vec4(uv,0.0,1.0)).xy);}
// block 6E65676174697665
vec4 movingScene_n1(vec2 uv){vec4 c=movingScene_n0(uv);c.rgb*=1.0-0.4*(.5+.5*sin((uv.y*kneFrame.z+kneFrame.x*8.0)*3.14159265));return c;}
// block 6F7574707574
vec4 movingScene_n2(vec2 uv){return movingScene_n1(uv);}
vec4 movingScene(vec2 fsUv){vec4 c=clamp(movingScene_n2(fsUv),0.0,1.0);return vec4(c.rgb*c.a,c.a);}
void main() {
#ifdef KNE_CONTROLS
    if (p.style.z >= 3) {
        vec2 logical = (uv * p.viewport - p.stroke.xy) / p.stroke.zw;
        if (any(lessThan(logical,vec2(0))) || any(greaterThanEqual(logical,vec2(1)))) {
            result = vec4(0,0,0,1);
            return;
        }
        vec4 color;
        if (p.style.z == 3) color = invertScene(logical);
        else if (p.fill.y == p.stroke.w) color = movingScene(logical);
        else {
            // Recorded WPF renders the filter at monitor DPI before
            // projecting to 96 DPI. Interpolate the two physical rows.
            float row = logical.y * p.fill.y - 0.5;
            vec2 lower = vec2(logical.x,(floor(row)+0.5)/p.fill.y);
            color = mix(movingScene(lower),movingScene(lower+vec2(0,1.0/p.fill.y)),fract(row));
        }
        if (p.style.w > 1) {
            vec3 c = color.rgb;
            color.rgb = mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThanEqual(c, vec3(0.04045))) * p.style.w;
        }
        result = color;
        return;
    }
#endif
    if (p.style.z == 1) {
        result = texture(source, uv);
    } else if (p.style.z == 2) {
        // Composite in the same encoded SDR space on both routes. Decode
        // once after blending, then scale to the monitor's SDR reference white.
        vec3 c = texelFetch(source, ivec2(gl_FragCoord.xy), 0).rgb;
        vec3 linear = mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThanEqual(c, vec3(0.04045)));
        result = vec4(linear * p.style.w, 1);
    } else {
        vec2 halfSize = p.bounds.zw * 0.5;
        float radius = min(p.style.x, min(halfSize.x, halfSize.y));
        vec2 d = abs((uv - 0.5) * p.bounds.zw) - halfSize + radius;
        float edge = min(max(d.x,d.y), 0.0) + length(max(d,0)) - radius;
        float outer = clamp(0.5 - edge, 0, 1);
        float inner = clamp(0.5 - edge - p.style.y, 0, 1);
        result = p.stroke * (outer - inner) + p.fill * inner;
    }
}
