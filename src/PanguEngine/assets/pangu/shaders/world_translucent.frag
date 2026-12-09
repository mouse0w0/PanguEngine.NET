#version 450

layout(set = 0, binding = 0, std140) uniform WorldUniform
{
    mat4 viewProjection;
    vec4 lightDirection;
    vec4 lightColor;
    vec4 ambientColor;
} world;

layout(set = 1, binding = 0) uniform sampler2D blockAtlas;
layout(location = 0) in vec2 fragTexCoord;
layout(location = 1) in vec3 fragNormal;
layout(location = 0) out vec4 accumulation;
layout(location = 1) out float revealage;

void main()
{
    vec4 albedo = texture(blockAtlas, fragTexCoord);
    if (albedo.a == 0.0) discard;
    float diffuse = max(dot(normalize(fragNormal), world.lightDirection.xyz), 0.0);
    vec3 lighting = clamp(world.ambientColor.rgb + diffuse * world.lightColor.rgb, 0.0, 1.0);
    vec4 color = vec4(albedo.rgb * lighting, albedo.a);
    float weight = clamp(pow(min(1.0, color.a * 10.0) + 0.01, 3.0) * 1e8
        * pow(1.0 - gl_FragCoord.z * 0.9, 3.0), 1e-2, 3e3);
    accumulation = vec4(color.rgb * color.a, color.a) * weight;
    revealage = color.a;
}
