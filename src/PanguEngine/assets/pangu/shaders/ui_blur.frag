#version 450

layout(set = 0, binding = 0) uniform sampler2D source;
layout(push_constant) uniform BlurParameters
{
    ivec2 direction;
    int radius;
    float sigma;
} blur;
layout(location = 0) out float coverage;

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float sum = texelFetch(source, pixel, 0).r;
    float weights = 1.0;
    for (int i = 1; i <= blur.radius; ++i)
    {
        float t = float(i) / blur.sigma;
        float weight = exp(-0.5 * t * t);
        ivec2 stepOffset = i * blur.direction;
        sum += (texelFetch(source, pixel - stepOffset, 0).r
              + texelFetch(source, pixel + stepOffset, 0).r) * weight;
        weights += 2.0 * weight;
    }
    coverage = sum / weights;
}
