#version 450

layout(set = 0, binding = 0) uniform sampler2D depthMap;
layout(set = 0, binding = 1) uniform sampler2D normalMap;

layout(push_constant) uniform CameraProjection
{
    vec4 projection;
} camera;

layout(location = 0) out float outVisibility;

const float radius = 1.0;

bool outside(ivec2 pixel, ivec2 size)
{
    return any(lessThan(pixel, ivec2(0))) || any(greaterThanEqual(pixel, size));
}

vec3 viewPosition(ivec2 pixel, ivec2 size, float depth)
{
    float linearDepth = camera.projection.w / (depth + camera.projection.z);
    vec2 offset = vec2(pixel) + 0.5 - vec2(size) * 0.5;
    return vec3(offset / camera.projection.xy, -1.0) * linearDepth;
}

vec3 viewNormal(ivec2 pixel)
{
    return normalize(texelFetch(normalMap, pixel, 0).xyz * 2.0 - 1.0);
}

float depthPrecision(float viewZ)
{
    return viewZ * viewZ * 1.1920929e-7 / abs(camera.projection.w);
}
