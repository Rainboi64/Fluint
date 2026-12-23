// Screen-space lines with a width in pixels, vertex stage.
// There is no vertex buffer: the draw call asks for six vertices per segment and this shader builds a quad around
// the segment from VERTEX_ID, reading both end points from a structured buffer.

UNIFORM_BLOCK(0, LineConstants) {
    mat4 model;
    mat4 view;
    mat4 projection;
    vec2 u_viewport_size;
    vec2 u_aa_radius;
};

// Each end point occupies two texels: (position.xyz, width) and (color).
STRUCTURED_BUFFER(0, u_line_data);

VARYING(0) out vec4 v_col;
VARYING(1) out float v_u;
VARYING(2) out float v_v;
VARYING(3) out float v_line_width;
VARYING(4) out float v_line_length;
VARYING(5) out vec2 _u_aa_radius;
VARYING(6) out vec4 ps_vertex_position;

void main()
{
    mat4 u_mvp = projection * view * model;

    _u_aa_radius = u_aa_radius;

    float u_width  = u_viewport_size[0];
    float u_height = u_viewport_size[1];
    float u_aspect_ratio = u_height / u_width;

    int line_id_0 = (VERTEX_ID / 6) * 2;
    int line_id_1 = line_id_0 + 1;
    int quad_id   = VERTEX_ID % 6;
    ivec2 quad[6] = ivec2[6](ivec2(0, -1), ivec2(0, 1), ivec2(1,  1),
                              ivec2(0, -1), ivec2(1, 1), ivec2(1, -1));

    vec4 pos_width_a = STRUCTURED_LOAD(u_line_data, line_id_0 * 2);
    vec4 color_a     = STRUCTURED_LOAD(u_line_data, line_id_0 * 2 + 1);
    vec4 pos_width_b = STRUCTURED_LOAD(u_line_data, line_id_1 * 2);
    vec4 color_b     = STRUCTURED_LOAD(u_line_data, line_id_1 * 2 + 1);

    vec4 clip_pos_a = u_mvp * vec4(pos_width_a.xyz, 1.0);
    vec4 clip_pos_b = u_mvp * vec4(pos_width_b.xyz, 1.0);

    vec2 ndc_pos_a = clip_pos_a.xy / clip_pos_a.w;
    vec2 ndc_pos_b = clip_pos_b.xy / clip_pos_b.w;

    vec2 line_vector          = ndc_pos_b - ndc_pos_a;
    vec2 viewport_line_vector = line_vector * u_viewport_size;
    vec2 dir                  = normalize(vec2(line_vector.x, line_vector.y * u_aspect_ratio));

    float extension_length = u_aa_radius.y;
    float line_length      = length(viewport_line_vector) + 2.0 * extension_length;
    float line_width_a     = max(pos_width_a.w, 1.0) + u_aa_radius.x;
    float line_width_b     = max(pos_width_b.w, 1.0) + u_aa_radius.x;

    vec2 normal    = vec2(-dir.y, dir.x);
    vec2 normal_a  = vec2(line_width_a / u_width, line_width_a / u_height) * normal;
    vec2 normal_b  = vec2(line_width_b / u_width, line_width_b / u_height) * normal;
    vec2 extension = vec2(extension_length / u_width, extension_length / u_height) * dir;

    ivec2 quad_pos = quad[quad_id];

    v_line_width  = (1.0 - quad_pos.x) * line_width_a + quad_pos.x * line_width_b;
    v_line_length = 0.5 * line_length;
    v_v = (2.0 * quad_pos.x - 1.0) * v_line_length;
    v_u = quad_pos.y * v_line_width;

    vec2 zw_part = (1.0 - quad_pos.x) * clip_pos_a.zw + quad_pos.x * clip_pos_b.zw;
    vec2 dir_y   = quad_pos.y * ((1.0 - quad_pos.x) * normal_a + quad_pos.x * normal_b);
    vec2 dir_x   = quad_pos.x * line_vector + (2.0 * quad_pos.x - 1.0) * extension;

    vec4 vert_color = (quad_pos.x == 0) ? color_a : color_b;
    v_col   = vert_color;
    v_col.a = min(((quad_pos.x == 0) ? pos_width_a.w : pos_width_b.w) * vert_color.a, 1.0);

    gl_Position = vec4((ndc_pos_a + dir_x + dir_y) * zw_part.y, zw_part);
    ps_vertex_position = gl_Position;
}
