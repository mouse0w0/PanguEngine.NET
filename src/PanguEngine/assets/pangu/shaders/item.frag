#version 450

layout(set = 0, binding = 0) uniform sampler2D blockAtlas;
layout(location = 0) in vec2 fragTexCoord;
layout(location = 1) in vec3 fragNormal;
layout(location = 0) out vec4 outColor;

void main()
{
    vec4 albedo = texture(blockAtlas, fragTexCoord);
    if (albedo.a == 0.0) discard;
    float diffuse = max(dot(normalize(fragNormal), normalize(vec3(1, 2, 1))), 0.0);
    outColor = vec4(albedo.rgb * (0.2 + 0.8 * diffuse), albedo.a);
}
