// Dear ImGui, vertex stage: positions are in window points and are scaled to clip space by one matrix.

layout(location = 0) in vec2 i_position;
layout(location = 1) in vec2 i_uv;
layout(location = 2) in vec4 i_color;

UNIFORM_BLOCK(0, UiConstants) {
    mat4 projection;
};

VARYING(0) out vec4 fs_color;
VARYING(1) out vec2 fs_uv;

void main() {
    fs_color    = i_color;
    fs_uv       = i_uv;
    gl_Position = projection * vec4(i_position, 0.0, 1.0);
}
