layout(location = 0) out vec4 outColor;

void main()
{
    vec4 albedo = texture(blockAtlas, fragTexCoord);
    outColor = vec4(albedo.rgb * worldLighting(), albedo.a);
}
