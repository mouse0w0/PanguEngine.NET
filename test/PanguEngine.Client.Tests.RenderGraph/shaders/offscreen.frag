#version 450

layout(location = 0) in vec2 uv;
layout(set = 0, binding = 0) uniform sampler2D depthTexture;
layout(location = 0) out vec4 sceneColor;
layout(location = 1) out uint objectId;

void main() {
    float depth = texture(depthTexture, uv).r;
    sceneColor = vec4(uv.x, depth, 0.1, 0.8);
    objectId = 0x80000001u + uint(uv.y * 16.0);
}
