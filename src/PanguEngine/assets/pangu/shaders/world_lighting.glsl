#version 450
#extension GL_EXT_nonuniform_qualifier : require

layout(set = 0, binding = 0, std140) uniform WorldUniform
{
    mat4 viewProjection;
    vec4 lightDirection;
    vec4 lightColor;
    vec4 ambientColor;
    vec4 skyColor;
    vec4 skySettings;
} world;

layout(set = 1, binding = 1) uniform sampler2D blockAtlas;

struct ShadowCascade
{
    mat4 viewProjection;
    float endDepth;
    float blendStart;
    float texelSize;
    float depthPerTexel;
};

layout(set = 2, binding = 0, std140) uniform ShadowUniform
{
    ShadowCascade cascades[4];
} shadows;

layout(set = 2, binding = 1) uniform texture2D shadowMaps[4];
layout(set = 2, binding = 2) uniform sampler shadowSampler;

layout(location = 0) in vec2 fragTexCoord;
layout(location = 1) in vec3 fragNormal;
layout(location = 2) in vec4 fragLight;
layout(location = 3) in vec4 fragPositionDepth;

vec3 filterWeights(float offset)
{
    float left = 0.5 - offset;
    float right = 0.5 + offset;
    return vec3(0.5 * left * left, 0.75 - offset * offset, 0.5 * right * right);
}

float sampleCascade(int index, vec3 normal, float diffuse)
{
    ShadowCascade cascade = shadows.cascades[index];
    vec3 clip = (cascade.viewProjection * vec4(fragPositionDepth.xyz, 1.0)).xyz;
    ivec2 size = textureSize(sampler2D(shadowMaps[nonuniformEXT(index)], shadowSampler), 0);
    vec2 pixel = (clip.xy * 0.5 + 0.5) * vec2(size);
    ivec2 center = ivec2(floor(pixel));
    if (clip.z < 0.0 || clip.z > 1.0 || any(lessThan(center, ivec2(1))) || any(greaterThanEqual(center, size - 1)))
        return 1.0;

    vec2 offset = pixel - (vec2(center) + 0.5);
    vec3 weightsX = filterWeights(offset.x);
    vec3 weightsY = filterWeights(offset.y);
    vec2 lightNormal = (mat3(cascade.viewProjection) * normal).xy * (0.5 * cascade.texelSize * float(size.x));
    vec2 receiverSlope = lightNormal / diffuse;
    float bias = 0.02 + 0.04 * (1.0 - diffuse);
    float visibility = 0.0;
    for (int y = -1; y <= 1; ++y)
    for (int x = -1; x <= 1; ++x)
    {
        ivec2 tap = ivec2(x, y);
        float depth = texelFetch(sampler2D(shadowMaps[nonuniformEXT(index)], shadowSampler), center + tap, 0).r;
        float correction = dot(receiverSlope, vec2(tap) - offset) - bias;
        float reference = min(1.0, clip.z + correction * cascade.depthPerTexel);
        visibility += weightsX[x + 1] * weightsY[y + 1] * step(reference, depth);
    }
    return visibility;
}

float sunVisibility(vec3 normal, float diffuse)
{
    float depth = fragPositionDepth.w;
    int index = 0;
    while (index < 3 && depth > shadows.cascades[index].endDepth)
        ++index;

    float visibility = sampleCascade(index, normal, diffuse);
    ShadowCascade cascade = shadows.cascades[index];
    if (index < 3 && depth > cascade.blendStart)
    {
        float blend = smoothstep(cascade.blendStart, cascade.endDepth, depth);
        visibility = mix(visibility, sampleCascade(index + 1, normal, diffuse), blend);
    }
    return visibility;
}

vec3 worldLighting(float ambientVisibility)
{
    vec3 normal = normalize(fragNormal);
    float diffuse = max(dot(normal, world.lightDirection.xyz), 0.0);
    float visibility = diffuse > 0.0 ? sunVisibility(normal, diffuse) : 0.0;
    vec3 ambient = world.ambientColor.rgb * ambientVisibility;
    vec3 sky = pow(fragLight.x, 1.8) * world.skyColor.rgb * ambientVisibility;
    vec3 blockLight = pow(fragLight.yzw, vec3(1.8)) * (0.65 + 0.35 * ambientVisibility);
    vec3 sun = diffuse * visibility * world.lightColor.rgb;
    return clamp(ambient + blockLight + (sky + sun) * world.skySettings.x, 0.0, 1.0);
}
