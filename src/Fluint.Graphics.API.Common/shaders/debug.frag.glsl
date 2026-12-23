// Debug geometry, pixel stage.

VARYING(0) in vec4 fs_color;

layout(location = 0) out vec4 out_color;

void main() {
    out_color = fs_color;
}
