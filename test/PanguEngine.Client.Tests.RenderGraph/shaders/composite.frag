#version 450

layout(location = 0) in vec2 uv;
layout(set = 0, binding = 0) uniform sampler2D sceneTexture;
layout(set = 0, binding = 1) uniform usampler2D objectIds;
layout(location = 0) out vec4 color;

void main() {
    vec3 scene = texture(sceneTexture, uv).rgb;
    uint id = texture(objectIds, uv).r;
    if (id == 0xffffffffu)
        color = vec4(0.0, 0.85, 0.8, 1.0);
    else if (id == 0xfffffffeu)
        color = vec4(1.0, 0.5, 0.0, 1.0);
    else if (id >= 0x80000001u && id <= 0x80000010u)
        color = vec4(scene.rg, float(id - 0x80000001u) / 15.0, 1.0);
    else
        color = vec4(1.0, 0.0, 1.0, 1.0);
}
