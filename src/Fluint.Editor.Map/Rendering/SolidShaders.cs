//
// SolidShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Editor.Map.Rendering;

/// <summary>What shaders need to follow rays through a <see cref="SolidTree" />, and to read the light on the faces that they meet.</summary>
internal static class SolidShaders
{
    /// <summary>The slots of the pictures: the solids, the light on their faces as it is shown, and as it was found. In a pass on the screen nothing else uses them.</summary>
    public const int Solids = LookShaders.Image, FaceLight = 11, FaceFound = 10;

    /// <summary>What one can be sure of when a ray is on its way through a form in the tree over all things.</summary>
    private const int Remembered = SolidTree.Levels + SolidForm.Levels;

    /// <summary><c>vec4 solid_at(int i)</c>: one of the numbers of <see cref="SolidTree" />.</summary>
    public static readonly string Numbers = $"TEXTURE_2D({Solids}, u_solids);\nvec4 solid_at(int i)\n{{\nreturn texelFetch(u_solids, ivec2(i & 1023, i >> 10), 0);\n}}\n";

    /// <summary>
    ///     <c>Hit meet(from, way, far)</c> is the first thing on a way, and <c>bool sees(from, to)</c> whether nothing is between two places. Lamps shine through what
    ///     glows around them: <c>sees_lamp</c>.
    /// </summary>
    /// <remarks>
    ///     At most one place for each level has to be remembered on the way down, because the nearer half comes first and only the other one waits. The tree is
    ///     never deeper than there is room, see <see cref="BoxTree" />.
    /// </remarks>
    public static readonly string Rays = Numbers + $"#define REMEMBERED {Remembered}\n" +
        """

        struct Hit {
            float far;     // in metres, or -1 when there is nothing
            vec3 normal;   // of the side that the ray has met
            vec3 color;    // as light, not as the screen shows it
            bool is_behind; // whether it came out of something, so it was inside
            int thing;     // where in the picture it says where the thing is
            int face;      // which of its faces
        };

        // Boxes are a little larger than they are, so that no ray slips between two that touch.
        float into_box(vec3 low, vec3 high, vec3 from, vec3 one)
        {
            vec3 a = (low - 1e-4 - from) * one;
            vec3 b = (high + 1e-4 - from) * one;
            vec3 n = min(a, b);
            vec3 f = max(a, b);
            float near = max(max(n.x, n.y), max(n.z, 0.0));
            return near <= min(f.x, min(f.y, f.z)) ? near : 1e30;
        }

        vec3 one_over(vec3 way)
        {
            return 1.0 / mix(way, vec3(1e-9), lessThan(abs(way), vec3(1e-9)));
        }

        vec3 solid_color(float number)
        {
            number = number < 0.0 ? -number - 1.0 : number;
            vec3 shown = vec3(floor(number / 65536.0), mod(floor(number / 256.0), 256.0), mod(number, 256.0)) / 255.0;
            return to_light(shown);
        }

        // How far a ray gets, at most so far. kind 0: up to the nearest thing, 1: whether there is any, 2: any that does not glow, 3: up to the nearest face that looks at it.
        float follow_ray(vec3 start, vec3 direction, float most, int kind, out Hit hit)
        {
            vec3 waiting[REMEMBERED];
            int top = 0;
            int base = -1;
            int first = 0;
            int thing = 0;
            vec3 from = start;
            vec3 way = direction;
            vec3 one = one_over(way);
            float best = most;
            float color = 0.0;
            vec3 local = vec3(0.0);
            int owner = 0;
            hit.is_behind = false;
            hit.thing = 0;
            hit.face = 0;
            vec2 now = solid_at(0).xy;
            bool goes_on = now.y > 0.5;
            while (goes_on) {
                int what = int(now.y);
                int at = first + int(now.x);
                bool is_down = false;
                if (what == 1) {
                    vec4 a = solid_at(at);
                    vec4 b = solid_at(at + 1);
                    vec4 c = solid_at(at + 2);
                    vec4 d = solid_at(at + 3);
                    vec3 near = vec3(a.w, b.w, into_box(a.xyz, b.xyz, from, one));
                    vec3 other = vec3(c.w, d.w, into_box(c.xyz, d.xyz, from, one));
                    if (other.z < near.z) {
                        vec3 kept = near;
                        near = other;
                        other = kept;
                    }
                    if (other.z < best) {
                        waiting[top] = other;
                        top++;
                    }
                    if (near.z < best) {
                        now = near.xy;
                        is_down = true;
                    }
                } else if (what == 3) {
                    // Into a form. Whoever is done with it goes back to the level.
                    vec4 x = solid_at(at);
                    vec4 y = solid_at(at + 1);
                    vec4 z = solid_at(at + 2);
                    vec4 root = solid_at(at + 3);
                    from = vec3(dot(x.xyz, start) + x.w, dot(y.xyz, start) + y.w, dot(z.xyz, start) + z.w);
                    way = vec3(dot(x.xyz, direction), dot(y.xyz, direction), dot(z.xyz, direction));
                    one = one_over(way);
                    base = top;
                    first = int(root.z);
                    thing = at;
                    now = root.xy;
                    is_down = true;
                } else if (what == 2) {
                    vec4 middle = solid_at(at);
                    if (kind != 2 || middle.w >= 0.0) {
                        vec4 x = solid_at(at + 1);
                        vec4 y = solid_at(at + 2);
                        vec4 z = solid_at(at + 3);
                        vec3 q = from - middle.xyz;
                        vec3 o = vec3(dot(x.xyz, q), dot(y.xyz, q), dot(z.xyz, q));
                        vec3 d = vec3(dot(x.xyz, way), dot(y.xyz, way), dot(z.xyz, way));
                        vec3 i = one_over(d);
                        vec3 size = vec3(x.w, y.w, z.w);
                        vec3 a = (-size - o) * i;
                        vec3 b = (size - o) * i;
                        vec3 n = min(a, b);
                        vec3 f = max(a, b);
                        float near = max(n.x, max(n.y, n.z));
                        float far = min(f.x, min(f.y, f.z));
                        float met = near > 0.0 ? near : far;
                        if (near <= far && met > 0.0 && met < best && (kind != 3 || near > 0.0)) {
                            best = met;
                            hit.is_behind = near <= 0.0;
                            int axis = hit.is_behind ? (f.x <= far ? 0 : f.y <= far ? 1 : 2) : (n.x >= near ? 0 : n.y >= near ? 1 : 2);
                            float side = (d[axis] < 0.0) == hit.is_behind ? -1.0 : 1.0;
                            local = (axis == 0 ? x.xyz : axis == 1 ? y.xyz : z.xyz) * side;
                            color = middle.w;
                            int number = int(solid_at(at + 4).x);
                            hit.face = number < 0 ? -1 - number : number + axis * 2 + (side > 0.0 ? 1 : 0);
                            owner = thing;
                        }
                    }
                } else {
                    vec4 a = solid_at(at);
                    if (kind != 2 || a.w >= 0.0) {
                        vec4 e = solid_at(at + 1);
                        vec4 last = solid_at(at + 2);
                        vec3 f = last.xyz;
                        vec3 h = cross(way, f);
                        float det = dot(e.xyz, h);
                        if (abs(det) > 1e-12) {
                            vec3 s = from - a.xyz;
                            float u = dot(s, h) / det;
                            vec3 q = cross(s, e.xyz);
                            float v = dot(way, q) / det;
                            float met = dot(f, q) / det;
                            if (u >= 0.0 && v >= 0.0 && (last.w > 0.5 ? max(u, v) : u + v) <= 1.0 && met > 0.0 && met < best && (kind != 3 || det > 0.0)) {
                                best = met;
                                local = normalize(cross(e.xyz, f));
                                hit.is_behind = det < 0.0;
                                color = a.w;
                                hit.face = int(e.w);
                                owner = thing;
                            }
                        }
                    }
                }
                if (is_down) {
                    continue;
                }
                if (kind != 0 && kind != 3 && best < most) {
                    break;
                }
                goes_on = false;
                while (top > 0 || base >= 0) {
                    if (top == base) {
                        from = start;
                        way = direction;
                        one = one_over(way);
                        base = -1;
                        first = 0;
                        continue;
                    }
                    top--;
                    if (waiting[top].z < best) {
                        now = waiting[top].xy;
                        goes_on = true;
                        break;
                    }
                }
            }
            hit.far = best < most ? best : -1.0;
            hit.normal = vec3(0.0);
            hit.color = vec3(0.0);
            hit.thing = owner;
            if ((kind == 0 || kind == 3) && best < most) {
                hit.normal = normalize(solid_at(owner).xyz * local.x + solid_at(owner + 1).xyz * local.y + solid_at(owner + 2).xyz * local.z);
                hit.color = solid_color(color);
            }
            return best;
        }

        Hit meet(vec3 from, vec3 way, float far)
        {
            Hit hit;
            follow_ray(from, way, far, 0, hit);
            return hit;
        }

        // The same for faces that look at whoever asks. What is around the beginning does not count.
        Hit meet_face(vec3 from, vec3 way, float far)
        {
            Hit hit;
            follow_ray(from, way, far, 3, hit);
            return hit;
        }

        bool sees_as(vec3 from, vec3 to, int kind)
        {
            vec3 way = to - from;
            float far = length(way);
            if (far < 1e-4) {
                return true;
            }
            Hit hit;
            return follow_ray(from, way / far, far - 1e-4, kind, hit) >= far - 1e-4;
        }

        bool sees(vec3 from, vec3 to)
        {
            return sees_as(from, to, 1);
        }

        bool sees_lamp(vec3 from, int lamp)
        {
            return sees_as(from, u_lamps[lamp * 2].xyz, 2);
        }

        """;

    /// <summary>
    ///     <c>vec4 light_on(hit_thing, face, point)</c>: the light that comes to a point of a face from everything around it, and 1 when it is known. It only asks
    ///     places of the same face, and of those only the ones that nothing stands in front of. So light never comes around a wall or through it. Where nothing
    ///     cuts through the four places around a point, which <see cref="FaceLightShaders.Gather" /> has found out, there is nothing to ask.
    /// </summary>
    public static readonly string Light = $"TEXTURE_2D({FaceLight}, u_face_light);\n#ifdef AS_FOUND\n#define u_face_found u_face_light\n#else\nTEXTURE_2D({FaceFound}, u_face_found);\n#endif\n" +
        """

        vec4 light_of(int number)
        {
            vec4 light = texelFetch(u_face_light, ivec2(number & 1023, number >> 10), 0);
        #ifdef AS_FOUND
            // As it was found and not as it is shown: there alpha is 1 and how much of what a place sees is the inside of something, and 4 more when nothing cuts through its cell.
            float covered = light.a > 3.0 ? light.a - 4.0 : light.a;
            light = covered > 0.0 && covered <= 1.4 ? vec4(light.rgb, 1.0) : vec4(0.0);
        #endif
            return light;
        }

        // The net of places on a face, and where a point is on it.
        struct Net {
            vec4 x; // how to get from the level into the form
            vec4 y;
            vec4 z;
            vec3 up;
            int first;  // where the light of its places begins
            int places; // and where they are
            ivec2 last; // -1 when many small things share it, -2 when it is a small face that has four places from anywhere
            ivec4 four;
            ivec2 cell;
            vec2 part;
            vec3 start;
        };

        Net net_at(int thing, int face, vec3 point)
        {
            Net net;
            net.x = solid_at(thing);
            net.y = solid_at(thing + 1);
            net.z = solid_at(thing + 2);
            vec4 root = solid_at(thing + 3);
            int form = int(root.z);
            vec4 begin = solid_at(form);
            int record = form + int(begin.y) + face * 4;
            vec4 origin = solid_at(record);
            vec4 u = solid_at(record + 1);
            vec4 v = solid_at(record + 2);
            vec4 up = solid_at(record + 3);
            net.first = int(root.w) + int(origin.w);
            net.places = form + int(begin.z) + int(origin.w);
            net.last = ivec2(int(u.w), int(v.w));
            float lift = up.w;
            net.four = ivec4(0);
            if (u.w < -1.5) {
                net.four = ivec4(root.w) + ivec4(int(origin.w), int(-2.0 - u.w), int(v.w), int(up.w));
                net.last = ivec2(-2);
                u.w = 1.0;
                v.w = 1.0;
                lift = 0.004;
            }
            net.up = (net.x.xyz * up.x + net.y.xyz * up.y + net.z.xyz * up.z) * lift;
            net.start = point + net.up;
            vec3 at = vec3(dot(net.x.xyz, point) + net.x.w, dot(net.y.xyz, point) + net.y.w, dot(net.z.xyz, point) + net.z.w) - origin.xyz;
            vec2 on = clamp(vec2(dot(at, u.xyz), dot(at, v.xyz)), vec2(0.0), max(vec2(u.w, v.w) - 0.0001, vec2(0.0)));
            net.cell = ivec2(on);
            net.part = on - vec2(net.cell);
            return net;
        }

        // Whether nothing cuts through the cell that the point is in.
        bool is_whole(Net net)
        {
            int number = net.first + net.cell.x + net.cell.y * (net.last.x + 1);
            return texelFetch(u_face_found, ivec2(number & 1023, number >> 10), 0).a > 3.0;
        }

        // A little above a place.
        vec3 above_place(Net net, ivec2 which)
        {
            vec3 there = solid_at(net.places + which.x + which.y * (net.last.x + 1)).xyz - vec3(net.x.w, net.y.w, net.z.w);
            return net.x.xyz * there.x + net.y.xyz * there.y + net.z.xyz * there.z + net.up;
        }

        // The light at a place of it when that is known and nothing is between, and 0 otherwise.
        vec4 light_at(Net net, ivec2 which, bool is_sure)
        {
            if (which.x < 0 || which.y < 0 || which.x > net.last.x || which.y > net.last.y) {
                return vec4(0.0);
            }
            int number = which.x + which.y * (net.last.x + 1);
            vec4 light = light_of(net.first + number);
            if (light.a <= 0.0) {
                return vec4(0.0);
            }
            return is_sure || sees(net.start, above_place(net, which)) ? vec4(light.rgb / light.a, 1.0) : vec4(0.0);
        }

        // Many small things together have one light for each direction.
        vec4 light_of_many(Net net, vec3 looks)
        {
            vec3 n = vec3(dot(net.x.xyz, looks), dot(net.y.xyz, looks), dot(net.z.xyz, looks));
            vec4 sum = vec4(0.0);
            for (int i = 0; i < 3; i++) {
                vec4 light = light_of(net.first + i * 2 + (n[i] < 0.0 ? 1 : 0));
                sum += light.a > 0.0 ? vec4(light.rgb / light.a, 1.0) * n[i] * n[i] : vec4(0.0);
            }
            return sum.a > 0.001 ? vec4(sum.rgb / sum.a, 1.0) : vec4(0.0);
        }

        // The places of a small face are at its corners or beside it, so nothing is between.
        vec4 light_of_small(Net net)
        {
            vec4 sum = vec4(0.0);
            for (int i = 0; i < 4; i++) {
                vec4 light = light_of(net.four[i]);
                vec2 near = mix(1.0 - net.part, net.part, vec2(i & 1, i >> 1));
                sum += light.a > 0.0 ? vec4(light.rgb / light.a, 1.0) * max(near.x * near.y, 0.0005) : vec4(0.0);
            }
            return sum.a > 0.0 ? vec4(sum.rgb / sum.a, 1.0) : vec4(0.0);
        }

        // From the four places around it. When none of them can be reached, from the twelve around those.
        vec4 light_on(int thing, int face, vec3 point, vec3 looks)
        {
            Net net = net_at(thing, face, point);
            if (net.last.x < 0) {
                return net.last.x == -1 ? light_of_many(net, looks) : light_of_small(net);
            }
            vec4 all = vec4(0.0);
            bool is_sure = is_whole(net);
            for (int i = 0; i < 4; i++) {
                ivec2 away = ivec2(i & 1, i >> 1);
                vec2 near = mix(1.0 - net.part, net.part, vec2(away));
                all += light_at(net, net.cell + away, is_sure) * max(near.x * near.y, 0.0005);
            }
            for (int i = 0; i < 16 && all.a <= 0.0; i++) {
                all = light_at(net, net.cell + ivec2(i & 3, i >> 2) - 1, false);
            }
        #ifndef AS_FOUND
            // Under something that lies there nobody knows the light, and nobody sees it, until what lies there is faded because somebody works on something else. Then it is as around it.
            if (all.a <= 0.0) {
                // Really under it, and not just in the corner beside it: what is on the other side of a wall must not come out there.
                bool is_under = true;
                vec3 beside = normalize(cross(looks, abs(looks.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0))) * 0.01;
                for (int i = 0; i < 4 && is_under; i++) {
                    Hit over = meet(net.start + beside, looks, 1000.0);
                    is_under = over.is_behind && over.far >= 0.0;
                    beside = cross(looks, beside);
                }
                for (int step = 1; step <= 16 && is_under && all.a <= 0.0; step *= 2) {
                    for (int i = 0; i < 16; i++) {
                        all += light_at(net, net.cell + (ivec2(i & 3, i >> 2) - 1) * step, true);
                    }
                }
            }
        #endif
            return all.a > 0.0 ? vec4(all.rgb / all.a, 1.0) : vec4(0.0);
        }

        // For a ray among many: only one of the four, the nearer ones more often. The dice are two numbers from 0 to 1.
        vec4 light_beside(int thing, int face, vec3 point, vec3 looks, vec2 dice)
        {
            Net net = net_at(thing, face, point);
            if (net.last.x < 0) {
                return net.last.x == -1 ? light_of_many(net, looks) : light_of_small(net);
            }
            ivec2 first = ivec2(dice.x < net.part.x ? 1 : 0, dice.y < net.part.y ? 1 : 0);
            bool is_sure = is_whole(net);
            vec4 light = light_at(net, net.cell + first, is_sure);
            for (int i = 1; i < 4 && light.a <= 0.0; i++) {
                light = light_at(net, net.cell + ((first + ivec2(i & 1, i >> 1)) & 1), is_sure);
            }
            return light;
        }

        """;
}
