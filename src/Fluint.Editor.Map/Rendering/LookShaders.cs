//
// LookShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Puts around the few lines of a look what they can use. <see cref="LookPass" /> describes it for those who write them.</summary>
internal static class LookShaders
{
    public const int MostInputs = 8, MostValues = 8, MostTargets = 4;

    /// <summary>The slot of the first input. The ones before it belong to the shapes.</summary>
    public const int FirstInput = 5;

    /// <summary>The image of a material.</summary>
    public const int Image = 4;

    // OpenGL counts the rows of a target from the bottom, everybody else from the top.
    private const string Up =
        """
        #ifdef VULKAN
        #define UP -1.0
        #else
        #define UP 1.0
        #endif

        """;

    private const string Tools =
        """
        UNIFORM_BLOCK(1, FrameConstants) {
            vec4 u_right;   // axes of the camera, and half the width and height of the view in metres, in the 3D view one metre away
            vec4 u_top;
            vec4 u_forward; // and 1 in a flat view
            vec4 u_eye;     // and the time
            vec4 u_size;    // the view in pixels, pixels per point
            vec4 u_target;  // the target in pixels, nearest and farthest depth of the level
            vec4 u_light;
            vec4 u_shade;
            vec4 u_pane;
            vec4 u_wire;
            vec4 u_surface;
            vec4 u_text;
            vec4 u_accent;
            vec4 values[8];
        };

        #define frame_size u_size.xy
        #define frame_scale u_size.z
        #define frame_time u_eye.w
        #define frame_flat (u_forward.w > 0.5)
        #define frame_near u_target.z
        #define frame_far u_target.w
        #define theme_pane u_pane.rgb
        #define theme_wire u_wire.rgb
        #define theme_surface u_surface.rgb
        #define theme_text u_text.rgb
        #define theme_accent u_accent.rgb

        const float nothing = 1e9;

        struct Surface {
            float depth;
            vec3 normal;
            float part;
            float whole;
            vec3 point;
        };

        vec2 pixel;
        vec2 place;

        float light(vec3 normal)
        {
            return clamp(u_light.w + u_shade.x * dot(normal, u_light.xyz) + u_shade.y * normal.x, u_shade.z, 1.0);
        }

        float metres(float depth)
        {
            return 2.0 * u_top.w / u_size.y * (frame_flat ? 1.0 : depth);
        }

        vec3 world(vec2 at, float depth)
        {
            vec2 from_middle = (at / u_size.xy * 2.0 - 1.0) * vec2(u_right.w, u_top.w * UP) * (frame_flat ? 1.0 : depth);
            return u_eye.xyz + u_forward.xyz * depth + u_right.xyz * from_middle.x + u_top.xyz * from_middle.y;
        }

        float depth_of(vec3 point)
        {
            return dot(point - u_eye.xyz, u_forward.xyz);
        }

        // A direction as one number: the eight sides of a diamond unfolded into a square, 12 bits for each side of it. The axes come out exactly.
        float pack_normal(vec3 normal)
        {
            vec3 n = normal / (abs(normal.x) + abs(normal.y) + abs(normal.z));
            vec2 at = n.z >= 0.0 ? n.xy : (1.0 - abs(n.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
            vec2 steps = floor((at * 0.5 + 0.5) * 4094.0 + 0.5);
            return steps.x + steps.y * 4096.0;
        }

        vec3 unpack_normal(float number)
        {
            float rows = floor(number / 4096.0);
            vec2 at = vec2(number - rows * 4096.0, rows) / 4094.0 * 2.0 - 1.0;
            vec3 n = vec3(at, 1.0 - abs(at.x) - abs(at.y));
            if (n.z < 0.0) {
                n.xy = (1.0 - abs(n.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
            }
            return normalize(n);
        }

        Surface surface_at(sampler2D from, ivec2 at)
        {
            at = clamp(at, ivec2(0), textureSize(from, 0) - 1);
            vec4 numbers = texelFetch(from, at, 0);
            Surface result;
            bool is_there = numbers.x > 0.0;
            result.depth = is_there ? numbers.x : nothing;
            result.normal = is_there ? unpack_normal(numbers.y) : -u_forward.xyz;
            result.part = numbers.z;
            result.whole = numbers.w;
            result.point = world(vec2(at) + 0.5, result.depth);
            return result;
        }

        float chance(ivec3 at)
        {
            uint n = uint(at.x) * 1597334677u ^ uint(at.y) * 3812015801u ^ uint(at.z) * 2798796415u;
            n = (n ^ (n >> 15u)) * 2246822519u;
            n = (n ^ (n >> 13u)) * 3266489917u;
            return float((n ^ (n >> 16u)) & 65535u) / 32767.5 - 1.0;
        }

        float noise(vec3 at)
        {
            ivec3 cell = ivec3(floor(at));
            vec3 t = at - floor(at);
            t = t * t * (3.0 - 2.0 * t);
            vec4 low = vec4(chance(cell), chance(cell + ivec3(1, 0, 0)), chance(cell + ivec3(0, 1, 0)), chance(cell + ivec3(1, 1, 0)));
            vec4 high = vec4(chance(cell + ivec3(0, 0, 1)), chance(cell + ivec3(1, 0, 1)), chance(cell + ivec3(0, 1, 1)), chance(cell + ivec3(1, 1, 1)));
            vec4 between = mix(low, high, t.z);
            vec2 row = mix(between.xy, between.zw, t.y);
            return mix(row.x, row.y, t.x);
        }

        """;

    /// <summary>The vertex shader for lines and things needs this in front of it.</summary>
    public const string LookVertex = "#define LOOK\n" + Up;

    /// <summary>A triangle that is larger than the target, so that it covers all of it.</summary>
    public const string ScreenVertex =
        """
        void main()
        {
            gl_Position = vec4(VERTEX_ID == 1 ? 3.0 : -1.0, VERTEX_ID == 2 ? 3.0 : -1.0, 0.0, 1.0);
        }
        """;

    /// <summary>The faces of blocks, from a <see cref="SkinBatch" />. The place is calculated as in the other shaders for them.</summary>
    public const string HandFaceVertex =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec2 i_uv;
        layout(location = 2) in vec3 i_normal;
        layout(location = 3) in vec3 i_facts; // colour, number of the block

        UNIFORM_BLOCK(0, HandConstants) {
            mat4 model;
            mat4 view;
            mat4 projection;
            vec4 u_tint; // a colour instead of its own, when there is a 1 at the end
        };

        VARYING(0) out vec2 v_uv;
        VARYING(1) flat out vec4 v_color;
        VARYING(2) flat out vec3 v_normal;
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_numbers;

        void main()
        {
            float red = floor(i_facts.x / 65536.0);
            float green = floor((i_facts.x - red * 65536.0) / 256.0);
            float blue = i_facts.x - red * 65536.0 - green * 256.0;
            v_uv = i_uv;
            v_color = vec4(u_tint.w > 0.5 ? u_tint.rgb : vec3(red, green, blue) / 255.0, 1.0);
            v_normal = i_normal;
            v_depth = -(view * vec4(i_position, 1.0)).z;
            v_numbers = vec2(i_facts.y, 0.0);
            gl_Position = projection * view * model * vec4(i_position, 1.0);
        }
        """;

    private const string Faces =
        """
        VARYING(0) in vec2 v_uv;
        VARYING(1) flat in vec4 v_color;
        VARYING(2) flat in vec3 v_normal;
        VARYING(3) in float v_depth;
        VARYING(4) flat in vec2 v_numbers;

        vec3 color;
        vec3 normal;
        float depth;
        float part;
        float whole;

        vec4 surface()
        {
            return vec4(depth, pack_normal(normal), part, whole);
        }

        """;

    private const string Lines =
        """
        VARYING(0) in vec4 v_color;
        VARYING(1) in float v_side;
        VARYING(2) in float v_half;
        VARYING(3) in float v_depth;
        VARYING(4) flat in vec2 v_across;
        VARYING(5) flat in float v_whole;

        vec3 color;
        float strength;
        float side;
        vec2 across;
        float depth;
        vec3 point;
        float whole;

        float cover(float width)
        {
            return clamp(width * 0.5 + 0.5 - abs(side), 0.0, 1.0);
        }

        """;

    /// <summary>The whole pixel shader of a pass.</summary>
    public static string PixelOf(LookPass pass)
    {
        if (pass.Inputs.Count > MostInputs || pass.Values.Count > MostValues || pass.Into.Count > MostTargets)
        {
            throw new ArgumentException($"The pass '{pass.Name}' has more than {MostInputs} inputs, {MostValues} values or {MostTargets} targets.");
        }

        var text = new StringBuilder(Up).Append(Tools);
        for (var i = 0; i < Math.Max(pass.Into.Count, 1); i++)
        {
            text.Append($"layout(location = {i}) out vec4 out_color{(i == 0 ? "" : i)};\n");
        }

        for (var i = 0; i < pass.Inputs.Count; i++)
        {
            text.Append($"TEXTURE_2D({FirstInput + i}, input{i});\n");
        }

        var (parts, start) = pass switch
        {
            FacePass faces => (Faces, "color = v_color.rgb; normal = v_normal; depth = v_depth; part = v_numbers.x; whole = v_numbers.y;\n"
                                      + (faces.WithImages ? "color *= texture(u_image, v_uv).rgb;\n" : "")),
            LinePass => (Lines, "color = v_color.rgb; strength = v_color.a; side = v_side; across = v_across; depth = v_depth; whole = v_whole; point = world(pixel - across * side, depth);\n"),
            _ => ("", "")
        };
        if (pass is FacePass { WithImages: true })
        {
            text.Append($"TEXTURE_2D({Image}, u_image);\n");
        }

        // The numbers of lines in messages are those of the look's own text.
        return text.Append(parts).Append(Lined(pass.Functions)).Append("\nvoid look()\n{\n").Append(Lined(pass.Shader!)).Append("\n}\n\nvoid main()\n{\n")
            .Append("pixel = gl_FragCoord.xy; place = pixel / u_target.xy;\n").Append(start).Append("look();\n}\n").ToString();

        static string Lined(string own)
        {
            return own.Length == 0 ? "" : "#line 1\n" + own;
        }
    }
}
