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

void main() {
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
