layout(set = 1, binding = 0) uniform sampler2D rawVisibility;

const int creaseRadius = 6;
const float creaseCosine = 0.8;

float spatialWeight(ivec2 offset)
{
    int d = offset.x * offset.x + offset.y * offset.y;
    if (d == 1) return 0.75;
    if (d == 2) return 0.375;
    return d == 4 ? 0.125 : 0.0;
}

float surfaceWeight(float error, float alignment, float tolerance)
{
    return exp2(-abs(error) / tolerance) * pow(max(alignment, 0.0), 16.0);
}

float planeWeight(ivec2 tap, ivec2 size, vec3 position, vec4 plane, float tolerance)
{
    if (outside(tap, size)) return 0.0;
    float depth = texelFetch(depthMap, tap, 0).r;
    if (depth == 1.0) return 0.0;
    vec3 delta = viewPosition(tap, size, depth) - position;
    return surfaceWeight(dot(plane.xyz, delta) + plane.w, dot(plane.xyz, viewNormal(tap)), tolerance);
}

vec2 filterAlongCrease(ivec2 pixel, ivec2 size, vec3 position, vec3 normal, float tolerance,
    ivec2 oppositeOffset, vec4 oppositePlane)
{
    vec3 tangent = cross(normal, oppositePlane.xyz);
    vec2 direction = camera.projection.xy * (tangent.xy - position.xy * (tangent.z / position.z));
    float span = max(abs(direction.x), abs(direction.y));
    if (span == 0.0) return vec2(0.0);
    direction /= span;

    vec2 result = vec2(0.0);
    for (int side = -1; side <= 1; side += 2)
    for (int i = 1; i <= creaseRadius; ++i)
    {
        ivec2 offset = ivec2(round(direction * float(side * i)));
        ivec2 tap = pixel + offset;
        float weight = planeWeight(tap, size, position, vec4(normal, 0.0), tolerance);
        if (weight < 0.5 || planeWeight(tap + oppositeOffset, size, position, oppositePlane, tolerance) < 0.5)
            break;

        float extra = float(creaseRadius + 1 - i) * 0.125 - spatialWeight(offset);
        if (extra > 0.0)
            result += extra * weight * vec2(texelFetch(rawVisibility, tap, 0).r, 1.0);
    }
    return result;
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
    float pixelWidth = -position.z / camera.projection.x;
    float tolerance = 0.5 * pixelWidth + depthPrecision(position.z);
    vec2 result = vec2(texelFetch(rawVisibility, pixel, 0).r, 1.0);
    vec4 oppositePlane = vec4(0.0);
    ivec2 oppositeOffset = ivec2(0);
    float creaseStrength = 0.0;
    bool corner = false;
    for (int y = -2; y <= 2; ++y)
    for (int x = -2 + abs(y); x <= 2 - abs(y); ++x)
    {
        ivec2 offset = ivec2(x, y);
        ivec2 tap = pixel + offset;
        if ((x == 0 && y == 0) || outside(tap, size)) continue;
        float tapDepth = texelFetch(depthMap, tap, 0).r;
        if (tapDepth == 1.0) continue;

        // Measure depth discontinuities relative to the receiver plane so slopes stay smooth.
        vec3 delta = viewPosition(tap, size, tapDepth) - position;
        vec3 tapNormal = viewNormal(tap);
        float height = dot(normal, delta);
        float alignment = dot(normal, tapNormal);
        float spatial = spatialWeight(offset);
        float weight = spatial * surfaceWeight(height, alignment, tolerance);
        result += weight * vec2(texelFetch(rawVisibility, tap, 0).r, 1.0);

        if (abs(alignment) >= creaseCosine || height <= 0.0) continue;
        float oppositeHeight = -dot(tapNormal, delta);
        if (oppositeHeight <= 0.0) continue;
        float d = length(delta);
        if (d >= radius) continue;
        if (creaseStrength > 0.0 && dot(oppositePlane.xyz, tapNormal) < creaseCosine)
            corner = true;

        float strength = min(1.0, 2.0 * spatial) * (1.0 - smoothstep(0.5 * radius, radius, d));
        if (strength > creaseStrength)
        {
            creaseStrength = strength;
            oppositePlane = vec4(tapNormal, oppositeHeight);
            oppositeOffset = offset;
        }
    }
    if (creaseStrength > 0.0 && !corner)
        result += creaseStrength * filterAlongCrease(pixel, size, position, normal, tolerance,
            oppositeOffset, oppositePlane);
    outVisibility = result.x / result.y;
}
