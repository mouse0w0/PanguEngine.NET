layout(location = 0) out vec4 accumulation;
layout(location = 1) out float revealage;

void main()
{
    vec4 albedo = texture(blockAtlas, fragTexCoord);
    if (albedo.a == 0.0) discard;
    vec4 color = vec4(albedo.rgb * worldLighting(1.0), albedo.a);
    float weight = clamp(pow(min(1.0, color.a * 10.0) + 0.01, 3.0) * 1e8
        * pow(1.0 - gl_FragCoord.z * 0.9, 3.0), 1e-2, 3e3);
    accumulation = vec4(color.rgb * color.a, color.a) * weight;
    revealage = color.a;
}
