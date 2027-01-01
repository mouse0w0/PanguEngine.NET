#version 450

layout(push_constant) uniform CameraRotation
{
    mat4 view;
} camera;

layout(location = 1) in vec3 fragNormal;
layout(location = 0) out vec4 outNormal;

void main()
{
    vec3 normal = normalize(mat3(camera.view) * fragNormal);
    outNormal = vec4(normal * 0.5 + 0.5, 1.0);
}
