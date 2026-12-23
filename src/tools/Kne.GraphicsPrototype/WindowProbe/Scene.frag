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

// KNE_EFFECTS
void main() {
#ifdef KNE_CONTROLS
    if (p.style.z == 3 || p.style.z == 4) {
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
        // Source pixels are already premultiplied. Fade RGB and alpha once.
        result = texture(source, uv) * p.style.w;
    } else if (p.style.z >= 5) {
        // Evaluate the repeating pattern in logical units. No per-frame
        // raster upload or offscreen texture is needed to move the pattern.
        vec2 point = uv * vec2(1280.0,720.0);
        float edge;
        if (p.style.z == 5) {
            float phase = (uv.x * 2.0 + p.style.x) * 6.28318530718;
            float row = floor(point.y * 7.0 / 720.0 + 1.0);
            edge = 1000.0;
            for (int j=-1; j<=1; ++j) {
                float i = clamp(row + float(j), 0.0, 8.0);
                float y = (i - 0.5) * 720.0 / 7.0 + p.style.y * sin(phase + i * 0.5);
                edge = min(edge, abs(point.y - y) - 0.75);
            }
        } else {
            vec2 d = abs(mod(point - p.style.x * 60.0 + 30.0, 60.0) - 30.0);
            edge = p.style.z == 6 ? length(d) - 2.5 : min(d.x, d.y) - 0.75;
        }
        result = p.fill * clamp(0.5 - edge * p.bounds.w / 720.0, 0.0, 1.0);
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
