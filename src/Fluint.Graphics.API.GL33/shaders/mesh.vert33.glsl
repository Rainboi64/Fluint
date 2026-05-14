#version 410 core

out gl_PerVertex
{
    vec4 gl_Position;
};

layout(location = 0) in vec3 i_position;
layout(location = 1) in vec3 i_normal;

layout(std140, binding = 0) uniform MeshConstants {
    mat4  model;
    mat4  view;
    mat4  projection;
    vec3  light_dir;
    float ambient;
    vec4  light_color;
    vec4  base_color;
    vec3  view_pos;
    float _pad;
};

out vec3 fs_normal;
out vec3 fs_world_pos;
out vec4 fs_base_color;

void main() {
    vec4 world_pos = transpose(model) * vec4(i_position, 1.0);
    fs_world_pos   = world_pos.xyz;
    fs_normal      = normalize(mat3(transpose(inverse(transpose(model)))) * i_normal);
    fs_base_color  = base_color;

    gl_Position    = transpose(projection) * transpose(view) * world_pos;
    gl_Position.z += 0.0002 * gl_Position.w;
}
