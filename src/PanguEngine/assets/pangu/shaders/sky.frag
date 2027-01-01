#version 450

layout(push_constant) uniform SkyParameters
{
    vec4 projection;
    vec4 worldUp;
    vec4 zenith;
    vec4 horizon;
    vec4 sunDirection;
    vec4 sunRight;
    vec4 sunUp;
    vec4 sunColorAndHalfSize;
} sky;

layout(location = 0) out vec4 outColor;

void main()
{
    vec2 xy = (gl_FragCoord.xy - sky.projection.zw * 0.5) / sky.projection.xy;
    vec3 ray = vec3(xy, -1.0);
    float height = dot(ray, sky.worldUp.xyz);
    vec3 color = mix(sky.horizon.rgb, sky.zenith.rgb, smoothstep(0.0, 1.0, height / length(ray)));

    float extent = dot(ray, sky.sunDirection.xyz) * sky.sunColorAndHalfSize.w;
    vec2 offset = abs(vec2(dot(ray, sky.sunRight.xyz), dot(ray, sky.sunUp.xyz)));
    float edge = extent - max(offset.x, offset.y);
    float coverage = smoothstep(0.0, 1.0, edge * abs(sky.projection.y));
    outColor = vec4(mix(color, sky.sunColorAndHalfSize.rgb, coverage), 1.0);
}
