#version 450

layout(location = 0) in vec2 uv;
layout(set = 0, binding = 0) uniform sampler2D firstTexture;
layout(set = 0, binding = 1) uniform sampler2D secondTexture;
layout(location = 0) out vec4 color;

void main() {
    color = mix(texture(firstTexture, uv), texture(secondTexture, uv), 0.25);
}
