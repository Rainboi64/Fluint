//
// MapShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Editor.Map.Rendering;

/// <summary>The shaders for lines, for faces with an image, and for things that there are many of. Other faces use the shaders for coloured triangles that come with every backend.</summary>
/// <remarks>
///     A graphics card draws lines exactly one pixel wide and with jagged edges. So every line is a thin rectangle here:
///     six corners that the first shader calculates from the two ends, and the second one fades its long sides.
/// </remarks>
internal static class MapShaders
{
    // Everything about a line except where its ends come from.
    private const string Line =
        """
        VARYING(0) out vec4 v_color;
        VARYING(1) out float v_side;
        VARYING(2) out float v_half;
        #ifdef LOOK
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_across;
        VARYING(5) flat out float v_whole;
        float line_whole = 0.0;
        #endif

        void draw_line(vec3 start, vec3 end, float width, float packed_color, int corner)
        {
            float at_end = (corner == 2 || corner == 4 || corner == 5) ? 1.0 : 0.0;
            float side = (corner == 1 || corner == 2 || corner == 4) ? 1.0 : -1.0;

            vec4 from = view * vec4(start, 1.0);
            vec4 to = view * vec4(end, 1.0);
            float half_width = max(u_screen.z * width, 1.0) * 0.5 + 1.0;
            float fade = 1.0;

            v_side = side * half_width;
            v_half = half_width;
            v_color = vec4(0.0);
            #ifdef LOOK
            v_depth = 0.0;
            v_across = vec2(0.0);
            v_whole = line_whole;
            #endif

            if (u_screen.w > 0.0) {
                // A point behind the viewer has no place on the screen, so that part of the line is cut off.
                float limit = -u_screen.w;
                if (from.z > limit && to.z > limit) {
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                    return;
                }
                if (from.z > limit) {
                    from = mix(from, to, (from.z - limit) / (from.z - to.z));
                } else if (to.z > limit) {
                    to = mix(to, from, (to.z - limit) / (to.z - from.z));
                }
                if (u_style.z > 0.0) {
                    fade = 1.0 - smoothstep(u_style.z * 0.25, u_style.z, length(mix(from.xyz, to.xyz, at_end)));
                }
                #ifdef LOOK
                v_depth = -mix(from.z, to.z, at_end);
                #endif
                // A little closer to the viewer, on the same spot of the screen: a line on a face wins against it.
                from.xyz *= 1.0 - u_style.y + u_style.w / length(from.xyz);
                to.xyz *= 1.0 - u_style.y + u_style.w / length(to.xyz);
            } else {
                #ifdef LOOK
                v_depth = -mix(from.z, to.z, at_end);
                #endif
                from.z -= u_style.w;
                to.z -= u_style.w;
            }

            vec4 clip_from = projection * from;
            vec4 clip_to = projection * to;
            vec2 pixel_from = clip_from.xy / clip_from.w * u_screen.xy * 0.5;
            vec2 pixel_to = clip_to.xy / clip_to.w * u_screen.xy * 0.5;
            vec2 along = pixel_to - pixel_from;
            float pixels = length(along);
            if (u_short.y > 0.0) {
                // Drawing what has faded completely costs as much as drawing what can be seen.
                if (pixels / u_screen.z <= u_short.z && min(length(from.xyz), length(to.xyz)) >= u_short.y) {
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                    return;
                }
                float distant = smoothstep(u_short.x, u_short.y, length(mix(from.xyz, to.xyz, at_end)));
                fade *= 1.0 - distant * (1.0 - smoothstep(u_short.z, u_short.w, pixels / u_screen.z));
            }
            along = pixels > 0.0001 ? along / pixels : vec2(1.0, 0.0);
            #ifdef LOOK
            v_across = vec2(-along.y, along.x * UP);
            #endif

            // Half a pixel longer at both ends, so that the corners of a box have no gaps.
            vec2 offset = vec2(-along.y, along.x) * side * half_width + along * (at_end * 2.0 - 1.0) * 0.5;
            vec4 clip = at_end > 0.5 ? clip_to : clip_from;
            clip.xy += offset / (u_screen.xy * 0.5) * clip.w;
            gl_Position = clip;

            float red = floor(packed_color / 65536.0);
            float green = floor((packed_color - red * 65536.0) / 256.0);
            float blue = packed_color - red * 65536.0 - green * 256.0;
            v_color = vec4(vec3(red, green, blue) / 255.0, u_style.x * fade);
        }

        """;

    /// <summary>Per line two entries: (start, colour) and (end, width). The colour is packed into one number.</summary>
    public const string LineVertex =
        """
        UNIFORM_BLOCK(0, LineConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_screen; // width and height in pixels, line width in pixels, near plane (0 in a flat view)
            vec4 u_style;  // opacity, how far to pull towards the viewer, distance at which lines are gone (0: never), how far to push away in metres
            vec4 u_short;  // short lines fade: from this distance, fully at this one (0: never), gone at this many pixels, whole at this many
        };

        STRUCTURED_BUFFER(0, u_lines);

        """ + Line +
        """
        void main()
        {
            int line_index = VERTEX_ID / 6;
            vec4 a = STRUCTURED_LOAD(u_lines, line_index * 2);
            vec4 b = STRUCTURED_LOAD(u_lines, line_index * 2 + 1);
            draw_line(a.xyz, b.xyz, b.w, a.w, VERTEX_ID % 6);
        }
        """;

    public const string LinePixel =
        """
        VARYING(0) in vec4 v_color;
        VARYING(1) in float v_side;
        VARYING(2) in float v_half;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            float edge = clamp(v_half - 0.5 - abs(v_side), 0.0, 1.0);
            out_color = vec4(v_color.rgb, v_color.a * edge);
        }
        """;

    // Things, see ThingBatch: which block of a page this is, what it belongs to, and where that is.
    private const string Things =
        """
        UNIFORM_BLOCK(0, ThingConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_screen; // the first three are those of a line
            vec4 u_style;
            vec4 u_short;
            vec4 u_eye;    // where the viewer is, or with a 0 at the end the direction to it
            vec4 u_light;  // direction, and the light that is everywhere
            vec4 u_shade;  // how much the direction counts, how much east does, the darkest
            vec4 u_tint;   // what an image is multiplied with
            vec4 u_first;  // first place in the list, number of the material with this image (0: without), width and height of the image in metres
        };

        STRUCTURED_BUFFER(0, u_items);
        STRUCTURED_BUFFER(1, u_blocks); // first item in the page, thing, number of items
        STRUCTURED_BUFFER(2, u_things); // (place, colour of lines), turn, colour of faces, (width of lines, 0: colours of materials, 1: that colour in the light, 2: that colour)

        vec3 turn(vec4 q, vec3 v)
        {
            vec3 c = cross(q.xyz, v);
            return v + (c * q.w + cross(q.xyz, c)) * (2.0 / dot(q, q));
        }

        vec3 turn_back(vec4 q, vec3 v)
        {
            return turn(vec4(-q.xyz, q.w), v);
        }

        """;

    // The colour of a face, for things that have one. It gives a face that this draw call is not about no size at all.
    private const string ThingFace =
        """
        STRUCTURED_BUFFER(3, u_looks); // per material: colour, 1 when it has an image

        VARYING(0) out vec2 v_uv;
        VARYING(1) flat out vec4 v_color;
        #ifdef LOOK
        VARYING(2) flat out vec3 v_normal;
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_numbers;
        #endif

        const vec4 nothing = vec4(2.0, 2.0, 2.0, 1.0);

        bool has_color(int thing, float material)
        {
            #ifdef ALL_FACES
            return true;
            #endif
            float mode = STRUCTURED_LOAD(u_things, thing + 3).y;
            float image = mode > 0.5 ? 0.0 : STRUCTURED_LOAD(u_looks, int(material)).w * material;
            return image == u_first.y;
        }

        vec4 color_of(int thing, float material, vec3 normal)
        {
            float mode = STRUCTURED_LOAD(u_things, thing + 3).y;
            vec4 color = STRUCTURED_LOAD(u_things, thing + 2);
            if (mode > 1.5) {
                return color;
            }
            vec3 own = u_first.y > 0.5 ? u_tint.rgb : mode > 0.5 ? color.rgb : STRUCTURED_LOAD(u_looks, int(material)).rgb;
            #ifdef LOOK
            return vec4(own, 1.0);
            #endif
            float light = u_light.w + u_shade.x * dot(normal, u_light.xyz) + u_shade.y * normal.x;
            return vec4(own * clamp(light, u_shade.z, 1.0), 1.0);
        }

        """;

    /// <summary>The three sides of a box that look towards the viewer: 18 corners. Per box four entries: (middle, look), turn, size, what to add for the place in an image. See <c>SceneBox</c>.</summary>
    public const string BoxFaceVertex = Things + ThingFace +
        """
        // Images follow the axis a side is closest to, see TextureMapping.
        vec2 place_on(int axis, float direction, vec3 at)
        {
            float u = axis == 0 ? -at.z : at.x;
            return vec2(u * (direction < 0.0 ? -1.0 : 1.0), axis == 1 ? -at.z : at.y);
        }

        void main()
        {
            vec4 block = STRUCTURED_LOAD(u_blocks, int(u_first.x) + INSTANCE_ID);
            int item = VERTEX_ID / 18;
            int thing = int(block.y) * 4;
            gl_Position = nothing;
            v_uv = vec2(0.0);
            v_color = vec4(0.0);
            #ifdef LOOK
            v_normal = vec3(0.0);
            v_depth = 0.0;
            v_numbers = vec2(0.0);
            #endif
            if (item >= int(block.z)) {
                return;
            }

            int entry = (int(block.x) + item) * 4;
            vec4 middle = STRUCTURED_LOAD(u_items, entry);
            float material = floor(middle.w / 128.0);
            if (!has_color(thing, material)) {
                return;
            }

            vec4 box_turn = STRUCTURED_LOAD(u_items, entry + 1);
            vec4 size_and_part = STRUCTURED_LOAD(u_items, entry + 2);
            vec3 size = size_and_part.xyz;
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);

            // Which side of this axis can be seen. From between both, none can, and this one is a back that is left out later.
            int axis = (VERTEX_ID % 18) / 6;
            int corner = VERTEX_ID % 6;
            vec3 eye = turn_back(box_turn, turn_back(thing_turn, u_eye.xyz - place.xyz * u_eye.w) - middle.xyz * u_eye.w);
            float side = eye[axis] < 0.0 ? -1.0 : 1.0;
            float across = (corner == 1 || corner == 2 || corner == 4) ? 1.0 : -1.0;
            float along = (corner == 2 || corner == 4 || corner == 5) ? 1.0 : -1.0;
            vec3 own_normal = vec3(0.0);
            own_normal[axis] = side;
            vec3 at = vec3(0.0);
            at[axis] = side;
            at[(axis + 1) % 3] = across * side;
            at[(axis + 2) % 3] = along;
            at *= size * 0.5;

            vec3 normal = turn(box_turn, own_normal);
            vec3 inside = turn(box_turn, at) + middle.xyz;
            v_color = color_of(thing, material, turn(thing_turn, normal));
            if (u_first.y > 0.5) {
                int look = int(middle.w - material * 128.0);
                int closest = axis == 0 ? look % 4 : axis == 1 ? (look / 4) % 4 : (look / 16) % 4;
                vec3 shift = STRUCTURED_LOAD(u_items, entry + 3).xyz;
                v_uv = look >= 64 ? place_on(axis, side, at + shift) : place_on(closest, normal[closest], inside + shift);
                v_uv = vec2(v_uv.x / u_first.z, -v_uv.y / u_first.w);
            }
            gl_Position = projection * view * vec4(turn(thing_turn, inside) + place.xyz, 1.0);
            #ifdef LOOK
            v_normal = turn(thing_turn, normal);
            v_depth = -(view * vec4(turn(thing_turn, inside) + place.xyz, 1.0)).z;
            v_numbers = vec2(size_and_part.w, block.y + 1.0);
            #endif
        }
        """;

    /// <summary>Any other face, in triangles of five entries. See <c>SceneTriangle</c>.</summary>
    public const string TriangleFaceVertex = Things + ThingFace +
        """
        void main()
        {
            vec4 block = STRUCTURED_LOAD(u_blocks, int(u_first.x) + INSTANCE_ID);
            int item = VERTEX_ID / 3;
            int corner = VERTEX_ID % 3;
            int thing = int(block.y) * 4;
            int entry = (int(block.x) + item) * 5;
            gl_Position = nothing;
            v_uv = vec2(0.0);
            v_color = vec4(0.0);
            #ifdef LOOK
            v_normal = vec3(0.0);
            v_depth = 0.0;
            v_numbers = vec2(0.0);
            #endif
            if (item >= int(block.z)) {
                return;
            }

            vec4 a = STRUCTURED_LOAD(u_items, entry);
            float material = floor(a.w / 128.0);
            if (!has_color(thing, material)) {
                return;
            }

            vec4 b = STRUCTURED_LOAD(u_items, entry + 1);
            vec4 c = STRUCTURED_LOAD(u_items, entry + 2);
            vec4 normal = STRUCTURED_LOAD(u_items, entry + 3);
            vec4 places = STRUCTURED_LOAD(u_items, entry + 4);
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);
            vec3 at = corner == 0 ? a.xyz : corner == 1 ? b.xyz : c.xyz;
            v_color = color_of(thing, material, turn(thing_turn, normal.xyz));
            if (u_first.y > 0.5) {
                v_uv = corner == 0 ? vec2(b.w, c.w) : corner == 1 ? vec2(normal.w, places.x) : places.yz;
                v_uv = vec2(v_uv.x / u_first.z, -v_uv.y / u_first.w);
            }
            gl_Position = projection * view * vec4(turn(thing_turn, at) + place.xyz, 1.0);
            #ifdef LOOK
            v_normal = turn(thing_turn, normal.xyz);
            v_depth = -(view * vec4(turn(thing_turn, at) + place.xyz, 1.0)).z;
            v_numbers = vec2(places.w, block.y + 1.0);
            #endif
        }
        """;

    public const string ThingPixel =
        """
        VARYING(0) in vec2 v_uv;
        VARYING(1) flat in vec4 v_color;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = v_color;
        }
        """;

    public const string ThingImagePixel =
        """
        TEXTURE_2D(4, u_image);

        VARYING(0) in vec2 v_uv;
        VARYING(1) flat in vec4 v_color;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = vec4(texture(u_image, v_uv).rgb * v_color.rgb, 1.0);
        }
        """;

    /// <summary>The twelve lines of a box: 72 corners.</summary>
    public const string BoxLineVertex = Things + Line +
        """
        void main()
        {
            vec4 block = STRUCTURED_LOAD(u_blocks, int(u_first.x) + INSTANCE_ID);
            int item = VERTEX_ID / 72;
            if (item >= int(block.z)) {
                gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                v_color = vec4(0.0);
                v_side = 0.0;
                v_half = 0.0;
                return;
            }

            int thing = int(block.y) * 4;
            int entry = (int(block.x) + item) * 4;
            vec3 middle = STRUCTURED_LOAD(u_items, entry).xyz;
            vec4 box_turn = STRUCTURED_LOAD(u_items, entry + 1);
            vec3 half_size = STRUCTURED_LOAD(u_items, entry + 2).xyz * 0.5;
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);
            int number = (VERTEX_ID % 72) / 6;
            int axis = number / 4;
            vec3 from = vec3(0.0);
            from[(axis + 1) % 3] = number % 2 == 0 ? -1.0 : 1.0;
            from[(axis + 2) % 3] = number % 4 < 2 ? -1.0 : 1.0;
            vec3 to = from;
            from[axis] = -1.0;
            to[axis] = 1.0;
            from = turn(thing_turn, turn(box_turn, from * half_size) + middle) + place.xyz;
            to = turn(thing_turn, turn(box_turn, to * half_size) + middle) + place.xyz;
            #ifdef LOOK
            line_whole = block.y + 1.0;
            #endif
            draw_line(from, to, STRUCTURED_LOAD(u_things, thing + 3).x, place.w, VERTEX_ID % 6);
        }
        """;

    /// <summary>Any other line, two entries each.</summary>
    public const string EdgeLineVertex = Things + Line +
        """
        void main()
        {
            vec4 block = STRUCTURED_LOAD(u_blocks, int(u_first.x) + INSTANCE_ID);
            int item = VERTEX_ID / 6;
            if (item >= int(block.z)) {
                gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                v_color = vec4(0.0);
                v_side = 0.0;
                v_half = 0.0;
                return;
            }

            int thing = int(block.y) * 4;
            int entry = (int(block.x) + item) * 2;
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);
            vec3 from = turn(thing_turn, STRUCTURED_LOAD(u_items, entry).xyz) + place.xyz;
            vec3 to = turn(thing_turn, STRUCTURED_LOAD(u_items, entry + 1).xyz) + place.xyz;
            #ifdef LOOK
            line_whole = block.y + 1.0;
            #endif
            draw_line(from, to, STRUCTURED_LOAD(u_things, thing + 3).x, place.w, VERTEX_ID % 6);
        }
        """;

    /// <summary>
    ///     A face with an image. The place is calculated exactly as for faces without one, because the tint of the selection is
    ///     drawn over both and must land on the same depth. The light is that of <see cref="Palette.Shade" />.
    /// </summary>
    public const string SkinVertex =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec2 i_uv;
        layout(location = 2) in vec3 i_normal;

        UNIFORM_BLOCK(0, SkinConstants) {
            mat4 model;
            mat4 view;
            mat4 projection;
            vec4 u_tint;
            vec4 u_light; // direction, and the light that is everywhere
            vec4 u_shade; // how much the direction counts, how much east does, the darkest
        };

        VARYING(0) out vec2 v_uv;
        VARYING(1) out vec3 v_color;

        void main()
        {
            float light = u_light.w + u_shade.x * dot(i_normal, u_light.xyz) + u_shade.y * i_normal.x;
            v_uv = i_uv;
            v_color = u_tint.rgb * clamp(light, u_shade.z, 1.0);
            gl_Position = projection * view * model * vec4(i_position, 1.0);
        }
        """;

    public const string SkinPixel =
        """
        TEXTURE_2D(0, u_image);

        VARYING(0) in vec2 v_uv;
        VARYING(1) in vec3 v_color;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = vec4(texture(u_image, v_uv).rgb * v_color, 1.0);
        }
        """;
}
