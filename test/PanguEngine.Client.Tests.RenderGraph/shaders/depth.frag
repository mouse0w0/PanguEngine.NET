#version 450

layout(location = 0) in vec2 uv;

void main() {
    gl_FragDepth = 0.45 + 0.2 * uv.x;
}
