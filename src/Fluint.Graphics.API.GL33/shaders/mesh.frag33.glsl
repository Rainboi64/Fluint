#version 410 core

in vec3 fs_normal;
in vec3 fs_world_pos;
in vec4 fs_base_color;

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

out vec4 out_color;

void main() {
    vec3  n        = normalize(fs_normal);
    float diff     = max(dot(n, light_dir), 0.0);

    vec3  view_dir = normalize(view_pos - fs_world_pos);
    vec3  halfway  = normalize(light_dir + view_dir);
    float spec     = pow(max(dot(n, halfway), 0.0), 32.0);

    vec3  lit      = fs_base_color.rgb * (ambient + diff) + vec3(spec * 0.3);
    out_color      = vec4(lit, fs_base_color.a);
}
