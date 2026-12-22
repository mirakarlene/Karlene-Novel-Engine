#version 450
// SPDX-License-Identifier: GPL-3.0-or-later
layout(push_constant) uniform Paint {
    vec4 bounds; vec4 fill; vec4 stroke; vec4 style; vec2 viewport;
} p;
layout(location=0) out vec2 uv;
void main() {
    uv = vec2(gl_VertexIndex & 1, gl_VertexIndex >> 1);
    vec2 pixel = p.bounds.xy + uv * p.bounds.zw;
    gl_Position = vec4(pixel / p.viewport * 2.0 - 1.0, 0, 1);
}
