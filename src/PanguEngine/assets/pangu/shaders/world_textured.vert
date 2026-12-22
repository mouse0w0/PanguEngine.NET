#version 450

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec2 inTexCoord;
layout(location = 2) in vec3 inNormal;
layout(location = 3) in uint inLight;

layout(set = 0, binding = 0, std140) uniform WorldUniform
{
    mat4 viewProjection;
    vec4 lightDirection;
    vec4 lightColor;
    vec4 ambientColor;
    vec4 skyColor;
    vec4 skySettings;
} world;

layout(set = 2, binding = 0, std430) readonly buffer ChunkData
{
    vec4 translatedWorldPositions[];
} chunks;

layout(location = 0) out vec2 fragTexCoord;
layout(location = 1) out vec3 fragNormal;
layout(location = 2) out vec4 fragLight;
layout(location = 3) out vec4 fragPositionDepth;

void main()
{
    vec3 translatedVertexPosition = inPosition + chunks.translatedWorldPositions[gl_InstanceIndex].xyz;
    gl_Position = world.viewProjection * vec4(translatedVertexPosition, 1.0);
    fragPositionDepth = vec4(translatedVertexPosition, gl_Position.w);
    fragTexCoord = inTexCoord;
    fragNormal = inNormal;
    fragLight = vec4(
        float((inLight >> 12u) & 15u),
        float((inLight >> 8u) & 15u),
        float((inLight >> 4u) & 15u),
        float(inLight & 15u)) / 15.0;
}
