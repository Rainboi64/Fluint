// Dear ImGui, pixel stage. Text, icons and plain shapes all go through here: a plain shape samples a white pixel
// of the font texture.

TEXTURE_2D(0, u_texture);

VARYING(0) in vec4 fs_color;
VARYING(1) in vec2 fs_uv;

layout(location = 0) out vec4 out_color;

void main() {
    out_color = fs_color * texture(u_texture, fs_uv);
}
