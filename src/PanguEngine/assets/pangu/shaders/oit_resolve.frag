#version 450

layout(set = 0, binding = 0) uniform sampler2D accumulationTexture;
layout(set = 0, binding = 1) uniform sampler2D revealageTexture;
layout(location = 0) out vec4 outColor;

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    vec4 accumulated = texelFetch(accumulationTexture, pixel, 0);
    float reveal = texelFetch(revealageTexture, pixel, 0).r;
    if (accumulated.a == 0.0 || reveal == 1.0) discard;
    outColor = vec4(accumulated.rgb / accumulated.a, 1.0 - reveal);
}
