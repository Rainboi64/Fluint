//
// FaceLightShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Editor.Map.Rendering;

/// <summary>The shaders of <see cref="FaceLight" />.</summary>
internal static class FaceLightShaders
{
    private const string Constants =
        """
        UNIFORM_BLOCK(0, FaceConstants) {
            vec4 u_work;       // the target in pixels, how many rays, how much or how many rounds before
            vec4 u_round;      // its number, and which directions its rays take
            vec4 u_spans[240]; // first pixel, row, last pixel; where the thing is, the number of the first place, where that is in the part
        };

        """;

    /// <summary>A rectangle for each piece of a row.</summary>
    public const string SpanVertex =
        """
        #ifdef VULKAN
        #define UP -1.0
        #else
        #define UP 1.0
        #endif

        """ + Constants +
        """
        VARYING(0) flat out vec4 v_what;

        void main()
        {
            int number = VERTEX_ID / 6;
            int corner = VERTEX_ID % 6;
            vec4 span = u_spans[number * 2];
            vec4 what = u_spans[number * 2 + 1];
            float x = corner == 0 || corner == 2 || corner == 5 ? span.x : span.z;
            float y = span.y + (corner == 0 || corner == 1 || corner == 3 ? 0.0 : 1.0);
            v_what = vec4(what.xyz, span.x);
            gl_Position = vec4(x / u_work.x * 2.0 - 1.0, (y / u_work.y * 2.0 - 1.0) * UP, 0.0, 1.0);
        }
        """;

    private const string In = Constants + "VARYING(0) flat in vec4 v_what;\nlayout(location = 0) out vec4 out_color;\n";

    private const string From = "TEXTURE_2D(5, u_from);\n";

    public const string Nothing = In + "void main()\n{\nout_color = vec4(0.0);\n}\n";

    /// <summary>From the part to the place. What has not arrived there is 0 and changes nothing.</summary>
    public const string Keep = In + From +
        """
        void main()
        {
            int number = int(v_what.z) + int(gl_FragCoord.x) - int(v_what.w);
            vec4 light = texelFetch(u_from, ivec2(number & 1023, number >> 10), 0);
            if (!(light.a > 0.5 && light.r >= 0.0 && light.g >= 0.0 && light.b >= 0.0 && light.r + light.g + light.b < 1e4)) {
                discard;
            }
            out_color = light;
        }
        """;

    /// <summary>The light of the old place for each new one, four of whose numbers are in a pixel. Whether something cuts through its cell has to be found out again.</summary>
    public const string Fetch = In + From + "TEXTURE_2D(4, u_old);\n" +
        """
        void main()
        {
            int number = int(v_what.z) + int(gl_FragCoord.x) - int(v_what.w);
            int old = int(texelFetch(u_old, ivec2((number >> 2) & 1023, number >> 12), 0)[number & 3]);
            vec4 light = old < 0 ? vec4(0.0) : texelFetch(u_from, ivec2(old & 1023, old >> 10), 0);
            light.a -= light.a > 3.0 ? 4.0 : 0.0;
            out_color = light;
        }
        """;

    /// <summary>From the part to the place, whatever it is.</summary>
    public const string Lay = In + From +
        """
        void main()
        {
            int number = int(v_what.z) + int(gl_FragCoord.x) - int(v_what.w);
            out_color = texelFetch(u_from, ivec2(number & 1023, number >> 10), 0);
        }
        """;

    public const string Copy = "layout(location = 0) out vec4 out_color;\n" + From +
        """
        void main()
        {
            ivec2 at = ivec2(gl_FragCoord.xy);
            out_color = at.y < textureSize(u_from, 0).y ? texelFetch(u_from, at, 0) : vec4(0.0);
        }
        """;

    /// <summary>
    ///     For each place whether light may be mixed with that of its neighbours in the net: how many places a row has, and then 1, 2, 4 and 8 for the one before, the next one, and those in the
    ///     row before and in the next. Only where one of the two cells beside the way to it is whole, so that nothing is ever mixed through a wall.
    /// </summary>
    public static readonly string Links = In + From + SolidShaders.Numbers +
        """
        bool is_whole_cell(int number)
        {
            return texelFetch(u_from, ivec2(number & 1023, number >> 10), 0).a > 3.0;
        }

        void main()
        {
            int number = int(v_what.y) + int(gl_FragCoord.x) - int(v_what.w);
            vec4 root = solid_at(int(v_what.x) + 3);
            int form = int(root.z);
            vec4 begin = solid_at(form);
            vec4 both = solid_at(form + int(begin.z) + int(begin.x) + number / 2);
            ivec2 net = ivec2((number & 1) == 0 ? both.xy : both.zw);
            out_color = vec4(0.0);
            if (net.x == 0) {
                return;
            }
            ivec2 size = net / 2000;
            ivec2 at = net - size * 2000;
            int home = int(root.w) + number;
            bool left = at.x > 0;
            bool right = at.x < size.x - 1;
            bool below = at.y > 0;
            bool above = at.y < size.y - 1;
            bool here = is_whole_cell(home);
            bool before = left && is_whole_cell(home - 1);
            bool under = below && is_whole_cell(home - size.x);
            float ways = 0.0;
            ways += left && (before || (below && is_whole_cell(home - size.x - 1))) ? 1.0 : 0.0;
            ways += right && (here || under) ? 2.0 : 0.0;
            ways += below && (under || (left && is_whole_cell(home - size.x - 1))) ? 4.0 : 0.0;
            ways += above && (here || before) ? 8.0 : 0.0;
            out_color = vec4(float(size.x), ways, 0.0, 0.0);
        }
        """;

    /// <summary>Mixes the light of each place a little with that of its neighbours. As often as this is done, as far does it go.</summary>
    public const string Smooth = Constants + "layout(location = 0) out vec4 out_color;\n" + From + "TEXTURE_2D(4, u_links);\n" +
        """
        vec4 light_there(int number)
        {
            vec4 light = texelFetch(u_from, ivec2(number & 1023, number >> 10), 0);
            light.a -= light.a > 3.0 ? 4.0 : 0.0;
            return light.a > 0.0 && light.a <= 1.4 ? vec4(light.rgb, 1.0) : vec4(0.0);
        }

        void main()
        {
            ivec2 at = ivec2(gl_FragCoord.xy);
            int home = at.x + at.y * 1024;
            vec4 light = light_there(home);
            vec2 links = texelFetch(u_links, at, 0).xy;
            int ways = int(links.y);
            if (light.a > 0.0 && ways > 0) {
                int row = int(links.x);
                vec4 all = vec4(0.0);
                all += (ways & 1) != 0 ? light_there(home - 1) : vec4(0.0);
                all += (ways & 2) != 0 ? light_there(home + 1) : vec4(0.0);
                all += (ways & 4) != 0 ? light_there(home - row) : vec4(0.0);
                all += (ways & 8) != 0 ? light_there(home + row) : vec4(0.0);
                light.rgb += (all.rgb - light.rgb * all.a) * u_work.w;
            }
            out_color = light;
        }
        """;

    /// <summary>A step from what is shown to what was found.</summary>
    public const string Follow = Constants + "layout(location = 0) out vec4 out_color;\n" + From +
        """
        void main()
        {
            vec4 found = texelFetch(u_from, ivec2(gl_FragCoord.xy), 0);
            found.a -= found.a > 3.0 ? 4.0 : 0.0;
            // 1 and how much of what it sees are the backs of faces. A place that sees mostly those is inside of something, or right under it. Nobody sees it, and it must not say to
            // others that it is dark there.
            if (found.a <= 0.0 || found.a > 1.4) {
                discard;
            }
            out_color = vec4(found.rgb, 1.0) * u_work.w;
        }
        """;

    /// <summary>A number, when the last place of a part has its light, or always when there is no part.</summary>
    public const string Sign = Constants + "layout(location = 0) out vec4 out_color;\n" + From +
        """
        void main()
        {
            int number = int(u_work.z);
            vec4 light = number < 0 ? vec4(1.0) : texelFetch(u_from, ivec2(number & 1023, number >> 10), 0);
            out_color = vec4(light.a > 0.5 ? u_work.w : 0.0);
        }
        """;

    /// <summary>The rays of a place.</summary>
    /// <param name="slower">See <see cref="CardTrial" />.</param>
    public static string Gather(int slower)
    {
        return slower <= 1 ? AllRays : AllRays.Replace("Hit hit = meet(start, way, 1e6);", $"Hit hit;\nfor (int again = 0; again < {slower}; again++) {{\nhit = meet(start + normal * float(again) * 1e-6, way, 1e6);\n}}");
    }

    private static readonly string AllRays = LookShaders.Lit + SolidShaders.Rays + "#define AS_FOUND\n" + SolidShaders.Light + In + From +
        """
        // Of the sun and the lamps, with exact shadows.
        vec3 straight_light(vec3 point, vec3 normal)
        {
            vec3 from = point + normal * 0.004;
            vec3 all = vec3(0.0);
            float towards = dot(normal, to_sun);
            if (towards > 0.0 && dot(sun_color, vec3(1.0)) > 0.0 && sees(from, from + to_sun * 4000.0)) {
                all += sun_color * towards;
            }
            int count = int(u_sun_color.w);
            for (int i = 0; i < count; i++) {
                vec3 way = u_lamps[i * 2].xyz - point;
                float squared = max(dot(way, way), 0.01);
                float reach = u_lamps[i * 2 + 1].w;
                float far = squared / (reach * reach);
                float slant = dot(normal, way) / sqrt(squared);
                if (far < 1.0 && slant > 0.0 && sees_lamp(from, i)) {
                    all += u_lamps[i * 2 + 1].rgb / squared * (1.0 - far * far) * (1.0 - far * far) * slant;
                }
            }
            return all;
        }

        // Whether something cuts through the cell that begins at a place: nothing stands on its sides and between its corners.
        bool is_cell_whole(int thing, int number, vec3 point, vec3 normal)
        {
            Hit hit = meet(point + normal * 0.02, -normal, 0.05);
            if (hit.far < 0.0 || hit.is_behind || hit.thing != thing) {
                return false;
            }
            Net net = net_at(thing, hit.face, point);
            if (net.last.x < 0) {
                return false;
            }
            number -= net.first - int(solid_at(thing + 3).w);
            ivec2 first = ivec2(number % (net.last.x + 1), number / (net.last.x + 1));
            bool has_right = first.x < net.last.x;
            bool has_top = first.y < net.last.y;
            vec3 a = above_place(net, first);
            vec3 b = has_right ? above_place(net, first + ivec2(1, 0)) : a;
            vec3 c = has_top ? above_place(net, first + ivec2(0, 1)) : a;
            vec3 d = has_right && has_top ? above_place(net, first + 1) : a;
            return (!has_right || sees(a, b)) && (!has_top || sees(a, c)) && (!has_right || !has_top || (sees(a, d) && sees(b, c) && sees(b, d) && sees(c, d)));
        }

        void main()
        {
            int thing = int(v_what.x);
            int number = int(v_what.y) + int(gl_FragCoord.x) - int(v_what.w);
            vec4 x = solid_at(thing);
            vec4 y = solid_at(thing + 1);
            vec4 z = solid_at(thing + 2);
            vec4 root = solid_at(thing + 3);
            int form = int(root.z);
            vec4 begin = solid_at(form);
            vec4 place = solid_at(form + int(begin.z) + number);
            vec3 looks = unpack_normal(place.w);
            vec3 normal = x.xyz * looks.x + y.xyz * looks.y + z.xyz * looks.z;
            vec3 there = place.xyz - vec3(x.w, y.w, z.w);
            vec3 start = x.xyz * there.x + y.xyz * there.y + z.xyz * there.z + normal * begin.w;
            vec3 side = normalize(abs(normal.y) < 0.9 ? cross(normal, vec3(0.0, 1.0, 0.0)) : cross(normal, vec3(1.0, 0.0, 0.0)));
            vec3 other = cross(normal, side);
            int count = int(u_work.z);
            vec3 all = vec3(0.0);
            vec3 back = vec3(0.0);     // how much of its light a face gives on, for all rays together
            vec3 unknown = vec3(0.0);  // the same only of faces whose light nobody knows yet
            vec4 known = vec4(0.0);
            int inside = 0;
            for (int i = 0; i < count; i++) {
                // Evenly over the half of all directions that the face sees, more of them straight away from it, because from there more light arrives.
                float part = (float(i) + fract(0.5 + u_round.y * 0.61803399)) / float(count);
                float angle = float(i) * 2.39996323 + fract(u_round.y * 0.75487767) * 6.2831853;
                vec3 way = (side * cos(angle) + other * sin(angle)) * sqrt(part) + normal * sqrt(1.0 - part);
                Hit hit = meet(start, way, 1e6);
                if (hit.far < 0.0) {
                    all += has_sky ? sky(way, 0.25) : vec3(0.0);
                    continue;
                }
                // Right under something that lies on the face it is the same as inside of it.
                if (hit.is_behind || (hit.far * dot(way, normal) < 0.03 && dot(hit.normal, normal) < -0.5)) {
                    inside++;
                    continue;
                }
                vec3 on = start + way * hit.far;
                vec4 around = light_beside(hit.thing, hit.face, on, hit.normal, fract(vec2(float(i) * 0.75487767, float(i) * 0.56984029) + 0.5));
                vec3 color = min(hit.color, vec3(0.9));
                all += color * (straight_light(on, hit.normal) + around.rgb);
                back += color;
                unknown += around.a > 0.0 ? vec3(0.0) : color;
                known += around;
            }
            vec4 light = vec4(all, float(count + inside)) / float(count);
            // What nobody knows yet is most likely as bright as what is around it, and not black.
            light.rgb += unknown / float(count) * known.rgb / max(known.a, 1.0);
            int home = int(root.w) + number;
            vec4 before = texelFetch(u_from, ivec2(home & 1023, home >> 10), 0);
            bool was_whole = before.a > 3.0;
            before.a -= was_whole ? 4.0 : 0.0;
            if (u_work.w > 0.5) {
                // In a white room most of the light comes at the end of a long way. What is missing here is missing at the faces around as well, and comes back from them again and again:
                // 1 + back + back * back and so on. Without that every round before would hold it up.
                float part = 1.0 / (u_work.w + 1.0);
                vec3 parts = min(vec3(part) / (1.0 - back / float(count)), vec3(1.0));
                light = before.a > 0.0 ? vec4(max(mix(before.rgb, light.rgb, parts), vec3(0.0)), mix(before.a, light.a, part)) : light;
            }
            // Only what changes in the level changes this.
            bool is_now = u_round.x < 0.5 ? is_cell_whole(thing, number, start - normal * begin.w, normal) : was_whole;
            light.a += is_now ? 4.0 : 0.0;
            out_color = light;
        }
        """;
}
