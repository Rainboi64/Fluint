// Debug geometry, vertex stage: coloured vertices drawn as one-pixel lines.

layout(location = 0) in vec3 i_position;
layout(location = 1) in vec4 i_color;

UNIFORM_BLOCK(0, DebugConstants) {
    mat4 model;
    mat4 view;
    mat4 projection;
};

VARYING(0) out vec4 fs_color;

void main() {
    fs_color    = i_color;
    gl_Position = projection * view * model * vec4(i_position, 1.0);
}
