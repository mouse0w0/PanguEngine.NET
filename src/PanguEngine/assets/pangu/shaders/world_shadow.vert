#version 450

layout(location = 0) in vec3 inPosition;

layout(set = 0, binding = 0, std430) readonly buffer ChunkData
{
    vec4 translatedWorldPositions[];
} chunks;

layout(push_constant) uniform ShadowTransform
{
    mat4 viewProjection;
} shadow;

void main()
{
    vec3 position = inPosition + chunks.translatedWorldPositions[gl_InstanceIndex].xyz;
    gl_Position = shadow.viewProjection * vec4(position, 1.0);
}
