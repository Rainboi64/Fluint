//
// MapShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The shaders for lines and for things that there are many of. The faces of blocks have theirs in <see cref="LookShaders" />, and what the editor lays over them uses the shaders for coloured triangles that come with every backend.</summary>
/// <remarks>
///     A graphics card draws lines exactly one pixel wide and with jagged edges. So every line is a thin rectangle here:
///     six corners that the first shader calculates from the two ends. The second one calculates for every pixel how far away the line is.
/// </remarks>
internal static class MapShaders
{
    /// <summary>Before a vertex shader that also says how far a place is from the plane at which a view is cut. The pixel shader then leaves out what is behind it.</summary>
    public const string Cut = "#define CUT\n";

    /// <summary>What a pixel shader needs for that: the first belongs before its functions, the second at its beginning. As much is left out as <see cref="Fluint.Layer.Levels.Map.ViewSection.Slack" /> says.</summary>
    public const string CutIn = "VARYING(8) in float v_cut;\n", LeaveOut = "if (v_cut > -0.0005) {\ndiscard;\n}\n";

    /// <summary>What a pixel knows about a line. The distance is that to a line with round ends, so where two of them meet there is neither a gap nor a knot.</summary>
    public const string LineIn =
        """
        VARYING(0) in vec4 v_color;
        VARYING(1) flat in vec4 v_line;
        VARYING(2) flat in vec4 v_span;

        vec2 on_line;    // the point of the line next to the pixel
        float line_at;   // where that is between both ends, from 0 to 1
        float line_away; // how far away it is in pixels

        void find_line()
        {
            vec2 way = gl_FragCoord.xy - v_line.xy;
            float at = clamp(dot(way, v_line.zw), v_span.x, v_span.y);
            on_line = v_line.xy + v_line.zw * at;
            line_at = clamp((at - v_span.x) / max(v_span.y - v_span.x, 0.0001), 0.0, 1.0);
            line_away = length(way - v_line.zw * at);
        }

        // How much of the pixel is covered by a line of this width. What is thinner than a pixel is not thinner on the screen but weaker, so it never breaks into dots.
        float cover(float width)
        {
            float t = clamp((max(width, 1.0) * 0.5 - line_away) / 1.3 + 0.5, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t) * min(width, 1.0);
        }

        """;

    // Everything about a line except where its ends come from.
    private const string Line =
        """
        #ifndef UP
        #ifdef VULKAN
        #define UP -1.0
        #else
        #define UP 1.0
        #endif
        #endif

        VARYING(0) out vec4 v_color;
        VARYING(1) flat out vec4 v_line; // in pixels: a point of the line, and its direction
        VARYING(2) flat out vec4 v_span; // from there to both ends, half of the width, 1 for a speck
        #ifdef LOOK
        VARYING(3) flat out vec2 v_depths; // of both ends
        VARYING(4) flat out vec2 v_numbers; // what it belongs to, 1 for a seam
        float line_whole = 0.0;
        #endif

        // Where an outline has the outside of its body. 0: the line is no outline.
        vec3 line_out = vec3(0.0);

        // How strong the line is, and whether it is a seam, see SolidShading.
        float line_strength = 1.0;
        float line_seam = 0.0;

        // Whether the viewer sees only one of two faces that meet in a line at this place.
        bool is_outline(vec3 at, vec3 left, vec3 right)
        {
            line_out = left + right;
            vec3 to_eye = u_screen.w > 0.0 ? -(view * vec4(at, 1.0)).xyz : vec3(0.0, 0.0, 1.0);
            return dot((view * vec4(left, 0.0)).xyz, to_eye) > 0.0 != dot((view * vec4(right, 0.0)).xyz, to_eye) > 0.0;
        }

        // Whether there is a line at all at an edge of something round: where it is the outline, and at a seam when the look wants those. A seam gets
        // weaker the less room there is to the next line on the screen, in the direction that the surface has there.
        bool is_drawn(vec3 start, vec3 end, vec3 left, vec3 right, float room, int corner)
        {
            if (is_outline(start, left, right)) {
                return true;
            }
            if (room <= 0.0 || u_seam.x <= 0.0) {
                return false;
            }
            vec3 seen = (view * vec4((corner == 2 || corner == 4 || corner == 5) ? end : start, 1.0)).xyz;
            vec3 way = (view * vec4(normalize(cross(end - start, line_out)) * room, 0.0)).xyz;
            float away = max(-seen.z, u_screen.w);
            vec2 on_screen = u_screen.w > 0.0 ? (way.xy + seen.xy * way.z / away) / away : way.xy;
            float points = length(on_screen) * abs(projection[1][1]) * u_screen.y * 0.5 / u_seam.z;
            line_strength = u_seam.x * smoothstep(4.0, 12.0, points);
            line_seam = 1.0;
            line_out = vec3(0.0);
            return line_strength > 0.0;
        }

        void no_line()
        {
            gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
            v_color = vec4(0.0);
            v_line = vec4(0.0);
            v_span = vec4(0.0);
            #ifdef LOOK
            v_depths = vec2(0.0);
            v_numbers = vec2(0.0);
            #endif
        }

        vec2 pixel_of(vec4 clip)
        {
            return (clip.xy / clip.w * vec2(0.5, 0.5 * UP) + 0.5) * u_screen.xy;
        }

        void draw_line(vec3 start, vec3 end, float width, float packed_color, int corner)
        {
            float at_end = (corner == 2 || corner == 4 || corner == 5) ? 1.0 : 0.0;
            float side = (corner == 1 || corner == 2 || corner == 4) ? 1.0 : -1.0;
            no_line();

            #ifdef CUT
            // What is behind the plane is cut off here, so the line has a clean end.
            float cut_from = dot(start, u_cut.xyz) - u_cut.w + 0.0005;
            float cut_to = dot(end, u_cut.xyz) - u_cut.w + 0.0005;
            if (min(cut_from, cut_to) > 0.0) {
                return;
            }
            if (cut_from > 0.0) {
                start = mix(start, end, cut_from / (cut_from - cut_to));
            } else if (cut_to > 0.0) {
                end = mix(end, start, cut_to / (cut_to - cut_from));
            }
            #endif

            vec4 from = view * vec4(start, 1.0);
            vec4 to = view * vec4(end, 1.0);
            float half_width = u_screen.z * width * (line_seam > 0.5 ? u_seam.y : 1.0) * 0.5;
            float fade = line_strength;
            vec2 depths = vec2(-from.z, -to.z);
            float speck = 0.0;
            float speck_size = 24.0 * u_seam.z * 2.0 / (projection[1][1] * u_screen.y); // in metres, in a 3D view one metre away
            if (u_screen.w > 0.0) {
                // A point behind the viewer has no place on the screen, so that part of the line is cut off.
                float limit = -u_screen.w;
                if (from.z > limit && to.z > limit) {
                    return;
                }
                if (from.z > limit) {
                    from = mix(from, to, (from.z - limit) / (from.z - to.z));
                } else if (to.z > limit) {
                    to = mix(to, from, (to.z - limit) / (to.z - from.z));
                }
                depths = vec2(-from.z, -to.z);
                // A little closer to the viewer, on the same spot of the screen: a line on a face wins against it.
                vec2 distances = vec2(length(from.xyz), length(to.xyz));
                vec2 pulls = vec2(u_style.y);
                #ifdef LOOK
                if (u_style.z > 0.0 && line_whole > 0.0) {
                    pulls = min(vec2(0.05), u_style.z / distances);
                    // The edges of the leaves of a forest are a few pixels long. The depth buffer is exact enough for what hides them, and the shader of the
                    // look needs not look. So it wins only against the face that it is on.
                    if (length(to.xyz - from.xyz) < speck_size * min(distances.x, distances.y)) {
                        speck = 1.0;
                        pulls = vec2(3.0 / (projection[1][1] * u_screen.y)) + 0.003 / distances;
                    }
                }
                #endif
                from.xyz *= 1.0 - pulls.x + u_style.w / distances.x;
                to.xyz *= 1.0 - pulls.y + u_style.w / distances.y;
            } else {
                float push = u_style.w;
                #ifdef LOOK
                if (u_style.z > 0.0 && line_whole > 0.0 && length(to.xyz - from.xyz) < speck_size) {
                    speck = 1.0;
                    push = -3.0 / (projection[1][1] * u_screen.y);
                }
                #endif
                from.z -= push;
                to.z -= push;
            }

            vec4 clip_from = projection * from;
            vec4 clip_to = projection * to;
            vec2 pixel_from = pixel_of(clip_from);
            vec2 pixel_to = pixel_of(clip_to);
            vec2 along = pixel_to - pixel_from;
            float pixels = length(along);
            if (u_short.y > 0.0) {
                // Drawing what has faded completely costs as much as drawing what can be seen.
                if (pixels / u_screen.z <= u_short.z && min(length(from.xyz), length(to.xyz)) >= u_short.y) {
                    return;
                }
                float distant = smoothstep(u_short.x, u_short.y, length(mix(from.xyz, to.xyz, at_end)));
                fade *= 1.0 - distant * (1.0 - smoothstep(u_short.z, u_short.w, pixels / u_screen.z));
            }
            along = pixels > 0.0001 ? along / pixels : vec2(1.0, 0.0);
            vec2 across = vec2(-along.y, along.x);

            // An end can be far outside of the picture. Numbers from there would be too coarse, so everything is measured from the point next to its middle.
            float middle = clamp(dot(u_screen.xy * 0.5 - pixel_from, along), 0.0, pixels);
            vec2 point = pixel_from + along * middle;
            if (u_seam.w > 0.5 && dot(line_out, line_out) > 0.0) {
                // Where the depth buffer decides, the round face there hides what is on it. So a little more is beside the body than on it.
                vec3 away = (view * vec4(line_out, 0.0)).xyz;
                vec2 outwards = (u_screen.w > 0.0 ? from.xy * away.z - away.xy * from.z : away.xy) * vec2(1.0, UP);
                point += across * (dot(across, outwards) < 0.0 ? -0.5 : 0.5) * half_width;
            }

            half_width *= 1.0 - 0.25 * speck; // It is never an outline with its whole width.
            // Room for the round ends and the soft border.
            float reach = max(half_width, 0.5) + 0.75;
            float past = reach;
            #ifdef LOOK
            if (line_whole > 0.0 && pixels < 24.0 * u_seam.z) {
                past = 1.0; // Round ends would be half of all that is drawn of a leaf, and nobody sees them.
            }
            #endif
            vec2 at = point + along * (at_end > 0.5 ? pixels - middle + past : -middle - past) + across * side * reach;
            vec4 clip = at_end > 0.5 ? clip_to : clip_from;
            clip.xy = (at / u_screen.xy - 0.5) * vec2(2.0, 2.0 * UP) * clip.w;
            gl_Position = clip;

            v_line = vec4(point, along);
            v_span = vec4(-middle, pixels - middle, half_width, speck);
            #ifdef LOOK
            v_depths = depths;
            v_numbers = vec2(line_whole, line_seam);
            #endif
            float red = floor(packed_color / 65536.0);
            float green = floor((packed_color - red * 65536.0) / 256.0);
            float blue = packed_color - red * 65536.0 - green * 256.0;
            v_color = vec4(vec3(red, green, blue) / 255.0, u_style.x * fade);
        }

        """;

    /// <summary>Per line two entries: (start, colour) and (end, width). The colour is packed into one number. With a width below 0 the next two are where the faces beside it look, see <see cref="LineBatch.Outline" />. The first of them has <see cref="Scene.SoftEdge.Room" /> instead of a colour.</summary>
    public const string LineVertex =
        """
        UNIFORM_BLOCK(0, LineConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_screen; // width and height in pixels, line width in pixels, near plane (0 in a flat view)
            vec4 u_style;  // opacity, how far to pull towards the viewer, at most so many metres for what belongs to a tree or a copy (0: any), how far to push away in metres
            vec4 u_short;  // short lines fade: from this distance, fully at this one (0: never), gone at this many pixels, whole at this many
            vec4 u_seam;   // seams, see SolidShading: their strength (0: none) and width in parts of that of other lines, pixels per point; 1 when the depth buffer decides what is seen
            #ifdef CUT
            vec4 u_cut;    // the plane at which the view is cut: its direction, and how far away it is
            #endif
        };

        STRUCTURED_BUFFER(0, u_lines);

        """ + Line +
        """
        void main()
        {
            int line_index = VERTEX_ID / 6;
            vec4 a = STRUCTURED_LOAD(u_lines, line_index * 2);
            vec4 b = STRUCTURED_LOAD(u_lines, line_index * 2 + 1);
            bool is_there = b.w != 0.0;
            if (b.w < 0.0) {
                vec4 left = STRUCTURED_LOAD(u_lines, line_index * 2 + 2);
                is_there = is_drawn(a.xyz, b.xyz, left.xyz, STRUCTURED_LOAD(u_lines, line_index * 2 + 3).xyz, left.w, VERTEX_ID % 6);
            }
            if (!is_there) {
                no_line();
                return;
            }
            draw_line(a.xyz, b.xyz, abs(b.w), a.w, VERTEX_ID % 6);
        }
        """;

    /// <summary>For <see cref="LookBlend.Most" />: where lines meet or lie on each other, they are no stronger than one.</summary>
    public const string LinePixel = LineIn +
        """
        layout(location = 0) out vec4 out_color;

        void main()
        {
            find_line();
            float ink = v_color.a * cover(v_span.z * 2.0);
            out_color = vec4(v_color.rgb * ink, ink);
        }
        """;

    /// <summary>One picture as it is.</summary>
    public const string CopyPixel =
        """
        TEXTURE_2D(0, u_from);

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = texelFetch(u_from, ivec2(gl_FragCoord.xy), 0);
        }
        """;

    /// <summary>One with another over it. The colours of both are already multiplied with their opacity.</summary>
    public const string JoinPixel =
        """
        TEXTURE_2D(0, u_from);
        TEXTURE_2D(1, u_over);

        layout(location = 0) out vec4 out_color;

        void main()
        {
            vec4 over = texelFetch(u_over, ivec2(gl_FragCoord.xy), 0);
            out_color = over + texelFetch(u_from, ivec2(gl_FragCoord.xy), 0) * (1.0 - over.a);
        }
        """;

    private const string Ground =
        """
        UNIFORM_BLOCK(0, GroundConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_place;  // its middle (x, z), half its width, all of that in metres; how wide a line is in pixels
            vec4 u_steps;  // how far the lines are apart in metres, how far on the way to twice as much, the distance at which they are gone, how strong they are
            vec4 u_minor;  // colours
            vec4 u_major;
            vec4 u_axis_x;
            vec4 u_axis_z;
        };

        """;

    /// <summary>The grid on the ground: one large square. It counts as a little nearer than it is, so that it does not mix in stripes with a floor at the same height.</summary>
    public const string GroundVertex = Ground +
        """
        VARYING(0) out vec2 v_at;
        VARYING(1) out vec3 v_seen;

        void main()
        {
            int corner = VERTEX_ID;
            v_at = vec2((corner == 1 || corner == 2 || corner == 4) ? 1.0 : -1.0, (corner == 2 || corner == 4 || corner == 5) ? 1.0 : -1.0) * u_place.z;
            vec4 seen = view * vec4(u_place.x + v_at.x, 0.0, u_place.y + v_at.y, 1.0);
            v_seen = seen.xyz;
            gl_Position = projection * vec4(seen.xyz * 0.9995, 1.0);
        }
        """;

    /// <summary>Every pixel calculates how far the next lines are. Where they come closer together than a few pixels they fade, before they could become a pattern of their own. After Ben Golus, "The Best Darn Grid Shader (Yet)".</summary>
    public const string GroundPixel = Ground +
        """
        VARYING(0) in vec2 v_at;
        VARYING(1) in vec3 v_seen;

        layout(location = 0) out vec4 out_color;

        // What the lines cover that are across the first and those across the second direction, for lines that are so far apart.
        vec2 lines(vec2 one, float apart, float width)
        {
            vec2 cells = v_at / apart;
            vec2 each = one / apart; // cells per pixel
            vec2 away = abs(fract(cells + 0.5) - 0.5) / each;
            vec2 t = clamp((max(width, 1.0) * 0.5 - away) / 1.3 + 0.5, 0.0, 1.0);
            vec2 line = t * t * (3.0 - 2.0 * t) * min(width, 1.0);
            vec2 even = min(width * each, vec2(0.12)); // As much as the lines cover on the whole, but no bright horizon.
            return mix(line, even, smoothstep(0.03, 0.15, each)) * (1.0 - smoothstep(0.3, 1.2, each));
        }

        float both(vec2 lines)
        {
            return max(lines.x, lines.y);
        }

        void main()
        {
            vec2 one = max(vec2(length(vec2(dFdx(v_at.x), dFdy(v_at.x))), length(vec2(dFdx(v_at.y), dFdy(v_at.y)))), 1e-7);
            float apart = u_steps.x;
            float minor = mix(both(lines(one, apart, u_place.w)), both(lines(one, apart * 2.0, u_place.w)), u_steps.y);
            float major = mix(both(lines(one, apart * 8.0, u_place.w)), both(lines(one, apart * 16.0, u_place.w)), u_steps.y);
            vec2 away = abs(v_at + u_place.xy) / one;
            vec2 axes = clamp((u_place.w * 0.7 - away) / 1.3 + 0.5, 0.0, 1.0);
            axes *= axes * (3.0 - 2.0 * axes);
            vec4 color = vec4(u_minor.rgb, 1.0) * minor;
            color = mix(color, vec4(u_major.rgb, 1.0), major);
            color = mix(color, vec4(u_axis_z.rgb, 1.0), axes.x);
            color = mix(color, vec4(u_axis_x.rgb, 1.0), axes.y);
            float strength = u_steps.w * (1.0 - smoothstep(u_steps.z * 0.2, u_steps.z, length(v_seen)));
            out_color = color * strength;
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
            vec4 u_thing_eye;   // where the viewer is, or with a 0 at the end the direction to it
            vec4 u_thing_light; // direction, and the light that is everywhere
            vec4 u_thing_shade; // how much the direction counts, how much east does, the darkest
            vec4 u_tint;   // what an image is multiplied with
            vec4 u_first;  // first place in the list, number of the material with this image (0: without), width and height of the image in metres
            vec4 u_seam;   // as for a line
            #ifdef CUT
            vec4 u_cut;    // the plane at which the view is cut: its direction, and how far away it is
            #endif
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

        // See PackedNormal.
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

        """;

    // The colour of a face, for things that have one. It gives a face that this draw call is not about no size at all.
    private const string ThingFace =
        """
        STRUCTURED_BUFFER(3, u_looks); // two per material: colour, 1 when it has an image; roughness, metalness, glow, transparency

        VARYING(0) out vec2 v_uv;
        VARYING(1) flat out vec4 v_color;
        #ifdef LOOK
        VARYING(2) out vec3 v_normal;
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_numbers;
        VARYING(5) flat out vec4 v_values;
        #endif

        #ifdef CUT
        VARYING(8) out float v_cut;
        #endif

        const vec4 nothing = vec4(2.0, 2.0, 2.0, 1.0);

        // In a finished picture what means something to the game has its own materials as well.
        float mode_of(int thing)
        {
            float mode = STRUCTURED_LOAD(u_things, thing + 3).y;
            #ifdef FINISHED
            return mode < 1.5 ? 0.0 : mode;
            #endif
            return mode;
        }

        bool has_color(int thing, float material)
        {
            float mode = mode_of(thing);
            #ifdef LOOK
            v_values = mode > 0.5 ? vec4(1.0, 0.0, 0.0, 0.0) : STRUCTURED_LOAD(u_looks, int(material) * 2 + 1);
            if (!is_wanted(material, v_values.w)) {
                return false;
            }
            #endif
            #ifdef ALL_FACES
            return true;
            #endif
            float image = mode > 0.5 ? 0.0 : STRUCTURED_LOAD(u_looks, int(material) * 2).w * material;
            return image == u_first.y;
        }

        vec4 color_of(int thing, float material, vec3 normal)
        {
            float mode = mode_of(thing);
            vec4 color = STRUCTURED_LOAD(u_things, thing + 2);
            if (mode > 1.5) {
                return color;
            }
            vec3 own = u_first.y > 0.5 ? u_tint.rgb : mode > 0.5 ? color.rgb : STRUCTURED_LOAD(u_looks, int(material) * 2).rgb;
            #ifdef LOOK
            return vec4(own, 1.0);
            #endif
            float light = u_thing_light.w + u_thing_shade.x * dot(normal, u_thing_light.xyz) + u_thing_shade.y * normal.x;
            return vec4(own * clamp(light, u_thing_shade.z, 1.0), 1.0);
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
            v_values = vec4(0.0);
            #endif
            #ifdef CUT
            v_cut = 0.0;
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
            vec3 eye = turn_back(box_turn, turn_back(thing_turn, u_thing_eye.xyz - place.xyz * u_thing_eye.w) - middle.xyz * u_thing_eye.w);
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
            #ifdef CUT
            v_cut = dot(turn(thing_turn, inside) + place.xyz, u_cut.xyz) - u_cut.w;
            #endif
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
            v_values = vec4(0.0);
            #endif
            #ifdef CUT
            v_cut = 0.0;
            #endif
            if (item >= int(block.z)) {
                return;
            }

            vec4 a = STRUCTURED_LOAD(u_items, entry);
            float material = floor(a.w / 128.0);
            float flags = a.w - material * 128.0;
            bool is_round = flags > 1.5;
            bool is_there = true;
            #ifndef FINISHED
            is_there = flags - (is_round ? 2.0 : 0.0) < 0.5; // The others are only for a finished picture.
            #endif
            if (!is_there || !has_color(thing, material)) {
                return;
            }

            vec4 b = STRUCTURED_LOAD(u_items, entry + 1);
            vec4 c = STRUCTURED_LOAD(u_items, entry + 2);
            vec4 normal = STRUCTURED_LOAD(u_items, entry + 3);
            vec4 places = STRUCTURED_LOAD(u_items, entry + 4);
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);
            vec3 at = corner == 0 ? a.xyz : corner == 1 ? b.xyz : c.xyz;
            vec3 own_normal = is_round ? unpack_normal(normal[corner]) : normal.xyz;
            v_color = color_of(thing, material, turn(thing_turn, own_normal));
            if (u_first.y > 0.5) {
                v_uv = corner == 0 ? vec2(b.w, c.w) : corner == 1 ? vec2(normal.w, places.x) : places.yz;
                v_uv = vec2(v_uv.x / u_first.z, -v_uv.y / u_first.w);
            }
            gl_Position = projection * view * vec4(turn(thing_turn, at) + place.xyz, 1.0);
            #ifdef CUT
            v_cut = dot(turn(thing_turn, at) + place.xyz, u_cut.xyz) - u_cut.w;
            #endif
            #ifdef LOOK
            v_normal = turn(thing_turn, own_normal);
            v_depth = -(view * vec4(turn(thing_turn, at) + place.xyz, 1.0)).z;
            v_numbers = vec2(places.w, block.y + 1.0);
            #endif
        }
        """;

    public const string ThingPixel =
        """
        VARYING(0) in vec2 v_uv;
        VARYING(1) flat in vec4 v_color;
        #ifdef CUT
        VARYING(8) in float v_cut;
        #endif

        layout(location = 0) out vec4 out_color;

        void main()
        {
            #ifdef CUT
            if (v_cut > -0.0005) {
                discard;
            }
            #endif
            out_color = v_color;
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
                no_line();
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

    /// <summary>Any other line, three entries each. See <c>SceneEdge</c>.</summary>
    public const string EdgeLineVertex = Things + Line +
        """
        void main()
        {
            vec4 block = STRUCTURED_LOAD(u_blocks, int(u_first.x) + INSTANCE_ID);
            int item = VERTEX_ID / 6;
            bool is_there = item < int(block.z);
            #ifdef FINISHED
            is_there = is_there && STRUCTURED_LOAD(u_items, (int(block.x) + item) * 3).w != 1.0; // No marks.
            #endif
            if (!is_there) {
                no_line();
                return;
            }

            int thing = int(block.y) * 4;
            int entry = (int(block.x) + item) * 3;
            vec4 place = STRUCTURED_LOAD(u_things, thing);
            vec4 thing_turn = STRUCTURED_LOAD(u_things, thing + 1);
            vec4 a = STRUCTURED_LOAD(u_items, entry);
            vec4 b = STRUCTURED_LOAD(u_items, entry + 1);
            vec3 from = turn(thing_turn, a.xyz) + place.xyz;
            vec3 to = turn(thing_turn, b.xyz) + place.xyz;
            if (a.w > 1.5) {
                vec4 sides = STRUCTURED_LOAD(u_items, entry + 2);
                if (!is_drawn(from, to, turn(thing_turn, unpack_normal(sides.x)), turn(thing_turn, unpack_normal(sides.y)), b.w, VERTEX_ID % 6)) {
                    no_line();
                    return;
                }
            }
            #ifdef LOOK
            line_whole = block.y + 1.0;
            #endif
            draw_line(from, to, STRUCTURED_LOAD(u_things, thing + 3).x, place.w, VERTEX_ID % 6);
        }
        """;

    /// <summary>Coloured triangles as in the usual shaders for them, in a view that is cut.</summary>
    public const string CutTriangleVertex =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec4 i_color;

        UNIFORM_BLOCK(0, FaceConstants) {
            mat4 model;
            mat4 view;
            mat4 projection;
            vec4 u_cut;
        };

        VARYING(0) out vec4 v_color;
        VARYING(8) out float v_cut;

        void main()
        {
            v_color = i_color;
            v_cut = dot(i_position, u_cut.xyz) - u_cut.w;
            gl_Position = projection * view * model * vec4(i_position, 1.0);
        }
        """;

    public const string CutTrianglePixel =
        """
        VARYING(0) in vec4 v_color;
        VARYING(8) in float v_cut;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            if (v_cut > -0.0005) {
                discard;
            }
            out_color = v_color;
        }
        """;

    private const string Section =
        """
        UNIFORM_BLOCK(0, SectionConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_paper;  // its colour, and how much of that of the material is in it
            vec4 u_ink;    // its colour, and how strong the hatching is
            vec4 u_across; // the directions in the plane, and how far apart the lines are in metres
            vec4 u_along;  // and how wide they are in pixels
        };

        """;

    /// <summary>The faces that a section leaves, see <see cref="SectionBatch" />. Per triangle three entries: (corner, colour), (corner, pattern), (corner, nothing).</summary>
    public const string SectionVertex = Section +
        """
        STRUCTURED_BUFFER(0, u_corners);

        VARYING(0) out vec2 v_place;
        VARYING(1) flat out vec4 v_color;
        VARYING(2) out float v_depth;

        void main()
        {
            int first = VERTEX_ID / 3 * 3;
            vec4 a = STRUCTURED_LOAD(u_corners, first);
            vec4 b = STRUCTURED_LOAD(u_corners, first + 1);
            vec3 at = STRUCTURED_LOAD(u_corners, VERTEX_ID).xyz;
            float red = floor(a.w / 65536.0);
            float green = floor((a.w - red * 65536.0) / 256.0);
            v_color = vec4(vec3(red, green, a.w - red * 65536.0 - green * 256.0) / 255.0, b.w);
            v_place = vec2(dot(at, u_across.xyz), dot(at, u_along.xyz));
            vec4 seen = view * vec4(at, 1.0);
            v_depth = -seen.z;
            gl_Position = projection * seen;
        }
        """;

    /// <summary>The hatching. Every material has one of eight, as in a drawing of a machine; the first one is for what has no material.</summary>
    public const string SectionPixel = Section +
        """
        VARYING(0) in vec2 v_place;
        VARYING(1) flat in vec4 v_color;
        VARYING(2) in float v_depth;

        layout(location = 0) out vec4 out_color;

        // Lines across a direction. When they come too close to each other they become an even tone.
        float lines(vec2 at, vec2 direction, float apart, float shift)
        {
            float along = dot(at, direction) / apart + shift;
            float one = max(length(vec2(dFdx(along), dFdy(along))), 1e-6);
            float away = abs(fract(along + 0.5) - 0.5) / one;
            float ink = clamp(u_along.w * 0.5 + 0.5 - away, 0.0, 1.0);
            return mix(ink, min(u_along.w * one, 1.0), smoothstep(0.2, 0.45, one));
        }

        // The same, but broken.
        float dashes(vec2 at, vec2 direction, float apart, float shift)
        {
            float row = floor(dot(at, direction) / apart + shift + 0.5);
            float along = dot(at, vec2(-direction.y, direction.x)) / apart * 0.4 + row * 0.5;
            float one = max(length(vec2(dFdx(along), dFdy(along))), 1e-6);
            return lines(at, direction, apart, shift) * clamp((0.32 - abs(fract(along) - 0.5)) / one + 0.5, 0.0, 1.0);
        }

        void main()
        {
            const float half_turn = 0.70710678;
            vec2 up = vec2(-half_turn, half_turn);
            vec2 down = vec2(half_turn, half_turn);
            float apart = u_across.w;
            int pattern = int(v_color.a + 0.5);
            float ink = 0.0;
            if (u_ink.w > 0.0) {
                if (pattern == 0) {
                    ink = lines(v_place, up, apart, 0.0);
                } else if (pattern == 1) {
                    ink = lines(v_place, down, apart, 0.0);
                } else if (pattern == 2) {
                    ink = max(lines(v_place, up, apart * 1.5, 0.0), lines(v_place, up, apart * 1.5, 0.25));
                } else if (pattern == 3) {
                    ink = dashes(v_place, up, apart * 0.75, 0.0);
                } else if (pattern == 4) {
                    ink = max(lines(v_place, up, apart * 1.25, 0.0), lines(v_place, down, apart * 1.25, 0.0));
                } else if (pattern == 5) {
                    ink = max(lines(v_place, down, apart * 1.5, 0.0), dashes(v_place, down, apart * 1.5, 0.5));
                } else if (pattern == 6) {
                    ink = lines(v_place, vec2(0.5, 0.866), apart, 0.0);
                } else {
                    ink = dashes(v_place, down, apart * 0.75, 0.0);
                }
            }
            out_color = vec4(mix(mix(u_paper.rgb, v_color.rgb, u_paper.w), u_ink.rgb, ink * u_ink.w), 1.0);
        }
        """;

    /// <summary>For the picture of a shadow: only how far away they are.</summary>
    public const string SectionDepthPixel =
        """
        VARYING(0) in vec2 v_place;
        VARYING(1) flat in vec4 v_color;
        VARYING(2) in float v_depth;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = vec4(v_depth, 0.0, 0.0, 1.0);
        }
        """;
}
