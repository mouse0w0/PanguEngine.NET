layout(set = 3, binding = 0) uniform sampler2D ambientVisibilityMap;
layout(set = 3, binding = 1) uniform sampler2D blueNoiseMap;

layout(location = 0) out vec4 outColor;

vec3 ditherColor(vec3 color, ivec2 pixel)
{
    float noise = texelFetch(blueNoiseMap, (pixel + ivec2(32)) & ivec2(63), 0).r;
    vec3 srgb = mix(1.055 * pow(color, vec3(1.0 / 2.4)) - 0.055, 12.92 * color,
        lessThanEqual(color, vec3(0.0031308)));
    srgb = clamp(srgb + (noise - 0.5) / 256.0, 0.0, 1.0);
    return mix(pow((srgb + 0.055) / 1.055, vec3(2.4)), srgb / 12.92,
        lessThanEqual(srgb, vec3(0.04045)));
}

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float ambientVisibility = texelFetch(ambientVisibilityMap, pixel, 0).r;
    vec4 albedo = texture(blockAtlas, fragTexCoord);
    vec3 color = albedo.rgb * worldLighting(ambientVisibility);
    outColor = vec4(ditherColor(color, pixel), albedo.a);
}
