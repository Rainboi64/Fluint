// Lit surfaces, pixel stage: ambient + diffuse + a Blinn-Phong highlight from one directional light.

VARYING(0) in vec3 fs_normal;
VARYING(1) in vec3 fs_world_pos;
VARYING(2) in vec4 fs_base_color;

UNIFORM_BLOCK(0, MeshConstants) {
    mat4 model;
    mat4 view;
    mat4 projection;
    vec4 light_dir_ambient;
    vec4 light_color;
    vec4 base_color;
    vec4 view_pos_pad;
};

layout(location = 0) out vec4 out_color;

void main() {
    vec3  light_dir = light_dir_ambient.xyz;
    float ambient   = light_dir_ambient.w;
    vec3  view_pos  = view_pos_pad.xyz;

    vec3  n    = normalize(fs_normal);
    float diff = max(dot(n, light_dir), 0.0);

    vec3  view_dir = normalize(view_pos - fs_world_pos);
    vec3  halfway  = normalize(light_dir + view_dir);
    float spec     = pow(max(dot(n, halfway), 0.0), 32.0);

    vec3  lit      = fs_base_color.rgb * (ambient + diff) + vec3(spec * 0.3);
    out_color      = vec4(lit, fs_base_color.a);
}
