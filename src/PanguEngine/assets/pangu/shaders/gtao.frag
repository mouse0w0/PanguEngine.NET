layout(set = 0, binding = 2) uniform sampler2D blueNoiseMap;

const int sliceCount = 3;
const int samplesPerSide = 5;
const float pi = 3.14159265;

float searchHorizon(ivec2 pixel, ivec2 size, vec3 position, vec3 normal, vec3 viewDir,
    vec2 screenRadius, float jitter, float baseCos)
{
    float horizon = baseCos;
    float bias = depthPrecision(position.z);
    for (int i = 0; i < samplesPerSide; ++i)
    {
        float t = (float(i) + jitter) / float(samplesPerSide);
        ivec2 tap = pixel + ivec2(round(screenRadius * (t * t)));
        if (all(equal(tap, pixel)) || outside(tap, size)) continue;
        float depth = texelFetch(depthMap, tap, 0).r;
        if (depth == 1.0) continue;

        vec3 delta = viewPosition(tap, size, depth) - position;
        float d = length(delta);
        // Allow for depth precision and the angular error of the quantized normal.
        if (d >= radius || dot(normal, delta) <= bias + 0.008 * d) continue;
        float sampleCos = clamp(dot(viewDir, delta) / d, -1.0, 1.0);
        float falloff = smoothstep(0.5 * radius, radius, d);
        horizon = max(horizon, mix(sampleCos, baseCos, falloff));
    }
    return horizon;
}

float integrateSlice(float facing, float tangent, vec2 horizonCos)
{
    // Integrate (facing * cos(h) +/- tangent * sin(h)) * sin(h) on each side.
    vec2 s = sqrt(max(vec2(0.0), 1.0 - horizonCos * horizonCos));
    vec2 arc = acos(horizonCos) - s * horizonCos;
    return 0.5 * (facing * dot(s, s) + tangent * (arc.x - arc.y));
}

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float depth = texelFetch(depthMap, pixel, 0).r;
    if (depth == 1.0)
    {
        outVisibility = 1.0;
        return;
    }

    ivec2 size = textureSize(depthMap, 0);
    vec3 position = viewPosition(pixel, size, depth);
    vec3 normal = viewNormal(pixel);
    vec3 viewDir = normalize(-position);
    vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), viewDir));
    vec3 up = cross(viewDir, right);
    float facing = max(0.0, dot(normal, viewDir));
    vec2 noise = texelFetch(blueNoiseMap, pixel & ivec2(63), 0).rg;
    vec2 offsets = (noise * 255.0 + 0.5) / 256.0;
    float rotation = offsets.x;
    float jitter = offsets.y;
    float visible = 0.0;
    float unoccluded = 0.0;
    for (int i = 0; i < sliceCount; ++i)
    {
        float angle = (float(i) + rotation) * (pi / float(sliceCount));
        vec3 axis = cos(angle) * right + sin(angle) * up;
        float tangent = dot(normal, axis);
        float projectedLength = length(vec2(facing, tangent));
        if (projectedLength == 0.0) continue;

        // Project a view-aligned slice onto the screen, including off-axis perspective.
        vec2 direction = axis.xy - viewDir.xy * (axis.z / viewDir.z);
        vec2 screenRadius = direction * camera.projection.xy * (radius / -position.z);
        float tilt = clamp(tangent / projectedLength, -1.0, 1.0);
        vec2 horizon;
        horizon.x = searchHorizon(pixel, size, position, normal, viewDir, screenRadius, jitter, -tilt);
        horizon.y = searchHorizon(pixel, size, position, normal, viewDir, -screenRadius, 1.0 - jitter, tilt);
        visible += integrateSlice(facing, tangent, horizon);
        unoccluded += facing + tangent * asin(tilt);
        jitter = fract(jitter + 0.61803399);
    }
    outVisibility = clamp(visible / unoccluded, 0.0, 1.0);
}
