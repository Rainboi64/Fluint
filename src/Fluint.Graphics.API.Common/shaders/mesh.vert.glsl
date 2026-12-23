// Lit surfaces, vertex stage.
// The backend puts the #version line and the binding macros in front of this file; see ShaderText.cs.

layout(location = 0) in vec3 i_position;
layout(location = 1) in vec3 i_normal;

UNIFORM_BLOCK(0, MeshConstants) {
    mat4 model;
    mat4 view;
    mat4 projection;
    vec4 light_dir_ambient;
    vec4 light_color;
    vec4 base_color;
    vec4 view_pos_pad;
};

VARYING(0) out vec3 fs_normal;
VARYING(1) out vec3 fs_world_pos;
VARYING(2) out vec4 fs_base_color;

void main() {
    vec4 world_pos = model * vec4(i_position, 1.0);
    fs_world_pos   = world_pos.xyz;
    fs_normal      = normalize(mat3(transpose(inverse(model))) * i_normal);
    fs_base_color  = base_color;

    gl_Position = projection * view * world_pos;
}
