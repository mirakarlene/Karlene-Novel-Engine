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
layout(location=0) out vec2 uv;
#else
out vec2 uv;
#define gl_VertexIndex gl_VertexID
#endif
void main() {
    uv = vec2(gl_VertexIndex & 1, gl_VertexIndex >> 1);
    vec2 pixel = p.bounds.xy + uv * p.bounds.zw;
    gl_Position = vec4(pixel / p.viewport * 2.0 - 1.0, 0, 1);
#ifndef VULKAN
    // GL viewport coordinates start at the bottom. Keep UVs in PNG row order.
    gl_Position.y = -gl_Position.y;
#endif
}
