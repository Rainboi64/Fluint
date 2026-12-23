// Screen-space lines, pixel stage: fades the edge of the quad for anti-aliasing and fades the whole line with
// distance.

VARYING(5) in vec2 _u_aa_radius;
VARYING(0) in vec4 v_col;
VARYING(6) in vec4 ps_vertex_position;
VARYING(1) in float v_u;
VARYING(2) in float v_v;
VARYING(3) in float v_line_width;
VARYING(4) in float v_line_length;

layout(location = 0) out vec4 frag_color;

void main()
{
    float au = 1.0 - smoothstep( 1.0 - ((2.0*_u_aa_radius[0]) / v_line_width),  1.0, abs( v_u / v_line_width ) );
    float av = 1.0 - smoothstep( 1.0 - ((2.0*_u_aa_radius[1]) / v_line_length), 1.0, abs( v_v / v_line_length ) );
    frag_color = v_col;
    frag_color.a *= min(au, av);

    float distance = length(ps_vertex_position);

    float fog_start = 100;
    float fog_end = 175;

    // linear interpolation
    float fog_factor = (distance - fog_start) / (fog_end - fog_start);
    fog_factor = 1.0 - clamp(fog_factor, 0, 1);

    frag_color = frag_color * vec4(fog_factor);
}
