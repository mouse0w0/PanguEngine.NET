#version 450

layout(location = 0) in vec2 uv;
layout(set = 0, binding = 0) uniform sampler2D depthTexture;
layout(location = 0) out vec4 firstColor;
layout(location = 1) out vec4 secondColor;

void main() {
    float depth = texture(depthTexture, uv).r;
    firstColor = vec4(uv.x, depth, 0.1, 1.0);
    secondColor = vec4(0.1, uv.y, depth, 1.0);
}
