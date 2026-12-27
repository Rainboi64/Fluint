//
// LookShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Scripts;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Puts around the few lines of a look what they can use. <see cref="LookPass" /> describes it for those who write them.</summary>
internal static class LookShaders
{
    public const int MostInputs = 7, MostValues = 8, MostTargets = 4;

    /// <summary>The slot of the first input. The ones before it belong to the shapes.</summary>
    public const int FirstInput = 5;

    /// <summary>The image of a material, and that of its bumps.</summary>
    public const int Image = 4, Bumps = FirstInput + MostInputs;

    /// <summary>The constant buffer for the settings of a material that is a script.</summary>
    public const int Settings = 3;

    /// <summary>The slots of the images that such a material looks into. It has no image of its own, and no pass that draws materials has as many inputs.</summary>
    public static readonly int[] ScriptImages = [Image, Bumps, Bumps - 1, Bumps - 2];

    /// <summary>The shadows of the lamps, those of the sun in the whole level, and those of the sun near the camera.</summary>
    public const int LampShadows = Bumps + 1, AllShadows = Bumps + 2, NearShadows = Bumps + 3;

    /// <summary>What the sky looks like, and what the sky sees of the level. A pass with light has fewer inputs for that.</summary>
    public const int Sky = 8, SkyShadows = 9;

    /// <summary>See <see cref="LookPass.WithLight" />.</summary>
    public const int MostInputsWithLight = Sky - FirstInput;

    /// <summary>From how many directions the sky looks at the level, how many pixels wide each of its pictures is, and how many are in a row.</summary>
    public const int SkyWays = 16, SkyPixels = 512, SkyInRow = 4;

    /// <summary>How many lamps a view can have.</summary>
    public const int MostLamps = 16;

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
            vec4 u_size;    // the view in pixels, pixels per point, the round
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
        #define frame_round u_size.w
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

        // Where in its pixel everything is in this round, up in the picture being up. The same as MapRenderer.Shift.
        vec2 shift()
        {
            return frame_round < 0.5 ? vec2(0.0) : fract(0.5 + frame_round * vec2(0.75487767, 0.56984029)) - 0.5;
        }

        vec3 world(vec2 at, float depth)
        {
            vec2 from_middle = ((at / u_size.xy * 2.0 - 1.0) * vec2(1.0, UP) - 2.0 * shift() / u_size.xy) * vec2(u_right.w, u_top.w) * (frame_flat ? 1.0 : depth);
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

        vec3 to_light(vec3 shown)
        {
            return mix(shown / 12.92, pow((shown + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), shown));
        }

        // The tone curve is the bright half of Khronos PBR Neutral: what the screen can show comes out as it is, and what is brighter is pressed
        // together and becomes white without going through another hue. The dark half takes 0.04 from everything, for a product before something
        // white. In a room that is dimmer than that, black iron would become blue and bricks would glare.
        vec3 to_screen(vec3 light)
        {
            const float straight = 0.8;
            light = max(light, 0.0);
            float most = max(light.r, max(light.g, light.b));
            if (most > straight) {
                float pressed = 1.0 - (1.0 - straight) * (1.0 - straight) / (most + 1.0 - 2.0 * straight);
                light = mix(vec3(pressed), light * (pressed / most), 1.0 / (0.15 * (most - pressed) + 1.0));
            }
            return mix(light * 12.92, 1.055 * pow(max(light, vec3(1e-6)), vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), light));
        }

        // The four places of a smaller picture around this pixel, and of them only those that are as far away. At the edge of something nothing of what is
        // behind it comes through.
        vec3 on_surface(sampler2D from, float depth)
        {
            ivec2 last = textureSize(from, 0) - 1;
            vec2 at = pixel / u_size.xy * vec2(last + 1) - 0.5;
            ivec2 cell = ivec2(floor(at));
            vec2 t = at - vec2(cell);
            float room = metres(depth) * 4.0 + depth * 0.004;
            vec4 all = vec4(0.0);
            float nearest = 1e9;
            vec3 likely = vec3(1.0);
            for (int i = 0; i < 4; i++) {
                ivec2 away = ivec2(i & 1, i >> 1);
                vec4 there = texelFetch(from, clamp(cell + away, ivec2(0), last), 0);
                float apart = abs(there.y - depth);
                float weight = (away.x == 1 ? t.x : 1.0 - t.x) * (away.y == 1 ? t.y : 1.0 - t.y) * max(1.0 - apart / room, 0.0);
                all += vec4(there.xzw, 1.0) * weight;
                if (apart < nearest) {
                    nearest = apart;
                    likely = there.xzw;
                }
            }
            return all.w > 0.001 ? all.xyz / all.w : likely;
        }

        // Light between 0 and 1, however bright it is, and the way back. Pixels and samples are mixed like that, because the eye sees the edge of a bright thing
        // where half of a pixel is covered, and not where a little of it outshines the rest (Karis, "Tone Mapping", 2013).
        vec3 pressed(vec3 light)
        {
            return light / (1.0 + max(light.r, max(light.g, light.b)));
        }

        vec3 released(vec3 light)
        {
            return light / max(1.0 - max(light.r, max(light.g, light.b)), 0.002);
        }

        // Half a step of the screen up or down, another one for each pixel, the same for red, green and blue. A wall in soft light has no bands then.
        vec3 with_grain(vec3 shown)
        {
            return shown + (chance(ivec3(pixel, 1)) + chance(ivec3(pixel, 2))) * 0.5 / 255.0;
        }

        // Which place in a pixel of the smaller picture it is about: another one in every round, so that all of them together are as fine as the picture.
        vec2 walls_place()
        {
            return frame_round < 0.5 ? vec2(0.5) : fract(vec2(0.75487767, 0.56984029) * frame_round + 0.5);
        }

        // The light around a place from a smaller picture, as on_surface(), and how much of it is known. Red is below 0 where nothing is. Where two faces meet both are as far away, so
        // what counts is whether it was found on the same plane.
        vec4 walls_beside(sampler2D from, vec3 point, vec3 normal, float depth)
        {
            ivec2 last = textureSize(from, 0) - 1;
            vec2 one = u_size.xy / vec2(last + 1);
            vec2 which = walls_place();
            float thick = metres(depth) * 0.75 + depth * 0.00002;
            vec2 at = pixel / u_size.xy * vec2(last + 1) - 0.5;
            ivec2 cell = ivec2(floor(at));
            vec2 t = at - vec2(cell);
            float room = metres(depth) * 4.0 + depth * 0.004;
            // world() minus the point, along the normal, with everything that is the same for all of them outside.
            vec2 aside = vec2(dot(u_right.xyz, normal) * u_right.w, dot(u_top.xyz, normal) * u_top.w);
            vec2 across = 2.0 / u_size.xy * vec2(1.0, UP) * aside;
            float start = -dot(vec2(1.0, UP) + 2.0 * shift() / u_size.xy, aside);
            float ahead = dot(u_forward.xyz, normal);
            float back = dot(u_eye.xyz - point, normal);
            vec4 all = vec4(0.0);
            float weights = 0.0;
            float nearest = 1e9;
            vec4 likely = vec4(0.0);
            // The four around it. At the edge of a face it can be that none of them is on it, and then those around these.
            for (int i = 0; i < 16 && (i < 4 || nearest > 1.0); i++) {
                ivec2 away = i < 4 ? ivec2(i & 1, i >> 1) : ivec2(i & 3, i >> 2) - 1;
                ivec2 there = clamp(cell + away, ivec2(0), last);
                vec4 found = texelFetch(from, there, 0);
                vec4 light = found.x < 0.0 ? vec4(0.0) : vec4(found.xzw, 1.0);
                // How far it is away in depth and from the plane, both in parts of what may be. Along a face that one sees from the side the depth changes quickly.
                float side = start + dot(floor((vec2(there) + which) * one) + 0.5, across);
                float apart = abs(found.y - depth) / room * max(abs(ahead + side), 0.03);
                float off = found.y <= 0.0 ? 100.0 : abs(back + ahead * found.y + side * (frame_flat ? 1.0 : found.y)) / thick * 0.5;
                if (i < 4) {
                    float weight = (away.x == 1 ? t.x : 1.0 - t.x) * (away.y == 1 ? t.y : 1.0 - t.y) * max(1.0 - apart, 0.0) * max(1.0 - off, 0.0);
                    all += light * weight;
                    weights += weight;
                }
                if (max(apart, off) < nearest) {
                    nearest = max(apart, off);
                    likely = light;
                }
            }
            all = weights > 0.001 ? all / weights : likely;
            return vec4(all.a > 0.0 ? all.rgb / all.a : vec3(0.0), all.a);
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

    // The sun is a direction and a colour, everything else around the level is grey: Fluint adds no colour of its own.
    private const string Light =
        """
        UNIFORM_BLOCK(2, LightConstants) {
            vec4 u_sun;            // direction to it, 1 when there are shadows
            vec4 u_sun_color;      // and how many lamps there are
            vec4 u_shadow_right;   // axes of the pictures of the shadows, and where the point 0 is on them
            vec4 u_shadow_top;
            vec4 u_shadow_forward;
            vec4 u_all_shadows;    // middle, half the width in metres, pixels
            vec4 u_near_shadows;   // the same, no pixels when there is no such picture
            vec4 u_shades;         // of the shadows of lamps the rows of pixels in all, in the third number; then how fast the soft edge of a shadow of the sun gets wider
            vec4 u_sky;            // 1 when there is one; how much the light on the faces counts, from 0 to 1; 1 when the view is cut open
            vec4 u_sky_form;       // the middle of the level and how far it reaches
            vec4 u_mist;           // how much a metre takes away where it is thickest, up to where that is, how many metres above it is a third
            vec4 u_mist_color;
            vec4 u_lamps[32];      // place and the number of its shadows from 1, colour and how far it reaches
        };

        TEXTURE_2D(8, u_sky_map);
        TEXTURE_2D(9, u_sky_shadows);
        TEXTURE_2D(13, u_lamp_map);
        TEXTURE_2D(14, u_all_map);
        TEXTURE_2D(15, u_near_map);

        #define to_sun u_sun.xyz
        #define sun_color u_sun_color.rgb

        #define has_sky (u_sky.x > 0.5)

        // The light that goes from wall to wall, where it is known, and how much of it counts. Whoever has found it says so before asking for the light of a face.
        vec4 from_walls = vec4(0.0);
        #define has_mist (u_mist.x > 0.0)

        // How much of all light reaches a place: of what is around it, of the sun, and of the sky on a matt face and in a mirror.
        struct Shade {
            float open;
            float sunny;
            float sky;
            float mirrored;
        };

        struct Reflected {
            vec3 scattered;
            vec3 mirrored;
            float share;
        };

        // How much light passes, from sixteen pixels around the place. Every pixel is compared with the plane of the face at that pixel and
        // not at the place itself, so a face never shades itself and nothing has to be moved away from walls.
        float passes(sampler2D map, vec4 form, vec3 at, vec2 slope)
        {
            float size = 2.0 * form.z / form.w;
            vec2 place = ((at.xy - form.xy) / form.z * vec2(0.5, 0.5 * UP) + 0.5) * form.w - 0.5;
            vec2 cell = floor(place);
            vec2 t = place - cell;
            vec2 s = 1.0 - t;
            vec2 weights[4];
            weights[0] = s * s * s / 6.0;
            weights[1] = (3.0 * t * t * t - 6.0 * t * t + 4.0) / 6.0;
            weights[2] = (3.0 * s * s * s - 6.0 * s * s + 4.0) / 6.0;
            weights[3] = t * t * t / 6.0;
            float room = size * 1.2 + 0.002 + 0.01 * size * (abs(slope.x) + abs(slope.y));
            ivec2 last = ivec2(int(form.w) - 1);
            float light = 0.0;
            for (int j = 0; j < 4; j++) {
                for (int i = 0; i < 4; i++) {
                    vec2 away = vec2(float(i - 1), float(j - 1));
                    float hit = texelFetch(map, clamp(ivec2(cell + away), ivec2(0), last), 0).x;
                    float own = at.z + dot(slope, (away - t) * vec2(1.0, UP)) * size;
                    light += weights[i].x * weights[j].y * (hit > 0.0 && hit < own - room ? 0.0 : 1.0);
                }
            }
            return light;
        }

        // A point as the sun sees it, how a face leans there, and whether the finer picture knows about it.
        vec3 in_sun(vec3 point)
        {
            return vec3(dot(point, u_shadow_right.xyz) + u_shadow_right.w, dot(point, u_shadow_top.xyz) + u_shadow_top.w, dot(point, u_shadow_forward.xyz) + u_shadow_forward.w);
        }

        vec2 sun_slope(vec3 normal)
        {
            vec3 n = vec3(dot(normal, u_shadow_right.xyz), dot(normal, u_shadow_top.xyz), dot(normal, u_shadow_forward.xyz));
            return clamp(n.xy / max(-n.z, 0.0001), -30.0, 30.0);
        }

        float in_near(vec3 at)
        {
            if (u_near_shadows.w <= 0.0) {
                return 0.0;
            }
            vec2 away = abs(at.xy - u_near_shadows.xy) / u_near_shadows.z;
            return 1.0 - smoothstep(0.8, 0.95, max(away.x, away.y));
        }

        float sunlight(vec3 point, vec3 normal)
        {
            if (dot(normal, to_sun) <= 0.0) {
                return 0.0;
            }
            if (u_sun.w < 0.5) {
                return 1.0;
            }
            vec3 at = in_sun(point);
            vec2 slope = sun_slope(normal);
            float inside = in_near(at);
            float near = inside > 0.0 ? passes(u_near_map, u_near_shadows, at, slope) : 1.0;
            float far = inside < 1.0 ? passes(u_all_map, u_all_shadows, at, slope) : 1.0;
            return mix(far, near, inside);
        }

        // What was found for this pixel or one beside it, on a face that is as far away and turned to the sun too. On an edge between a face in the sun and one
        // that is turned away, a sample must not take the light of the other face, or thin things in the sun waver. When nothing fits, it asks for itself.
        float sunlit(sampler2D from, vec3 point, vec3 normal, float depth)
        {
            if (dot(normal, to_sun) <= 0.0) {
                return 0.0;
            }
            float room = metres(depth) * 4.0 + depth * 0.002;
            vec2 own = texelFetch(from, ivec2(pixel), 0).xy;
            if (own.x >= 0.0 && abs(own.y - depth) < room) {
                return own.x;
            }
            ivec2 last = textureSize(from, 0) - 1;
            float nearest = room;
            float light = -1.0;
            for (int i = 0; i < 8; i++) {
                int j = i < 4 ? i : i + 1;
                vec2 there = texelFetch(from, clamp(ivec2(pixel) + ivec2(j % 3 - 1, j / 3 - 1), ivec2(0), last), 0).xy;
                if (there.x >= 0.0 && abs(there.y - depth) < nearest) {
                    nearest = abs(there.y - depth);
                    light = there.x;
                }
            }
            return light >= 0.0 ? light : sunlight(point, normal);
        }

        // How much of a lamp arrives at a face. There are six pictures around it, and the comparison is that of the sun. Only here the plane of
        // the face is seen from a point, so how far away it is in a pixel follows from where the way through that pixel meets it.
        float lamplight(int lamp, vec3 point, vec3 normal)
        {
            vec3 way = point - u_lamps[lamp * 2].xyz;
            if (dot(way, normal) >= 0.0) {
                return 0.0;
            }
            int number = int(u_lamps[lamp * 2].w) - 1;
            if (number < 0) {
                return 1.0;
            }
            vec3 size = abs(way);
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            float side = way[axis] < 0.0 ? -1.0 : 1.0;
            vec3 forward = vec3(axis == 0 ? side : 0.0, axis == 1 ? side : 0.0, axis == 2 ? side : 0.0);
            vec3 top = axis == 1 ? vec3(0.0, 0.0, 1.0) : vec3(0.0, 1.0, 0.0);
            vec3 right = cross(forward, top);
            float depth = max(size[axis], 0.0001);
            vec2 at = vec2(dot(way, right), dot(way, top)) / depth;
            vec3 n = vec3(dot(normal, right), dot(normal, top), dot(normal, forward));
            float straight = dot(n, vec3(at, 1.0));

            // The first four have large pictures below each other, the others small ones, two in a row.
            int pixels = number < 4 ? 512 : 256;
            ivec2 first = number < 4 ? ivec2(0, number * 512) : ivec2(((number - 4) & 1) * 1536, 2048 + ((number - 4) >> 1) * 256);
            first.x += (axis * 2 + (side < 0.0 ? 1 : 0)) * pixels;
            float width = float(pixels);
            float reach = width / (width - 6.0);
            float one = 2.0 * reach / width;
            vec2 place = (at / reach * vec2(0.5, 0.5 * UP) + 0.5) * width - 0.5;
            vec2 cell = floor(place);
            vec2 t = place - cell;
            vec2 s = 1.0 - t;
            vec2 weights[4];
            weights[0] = s * s * s / 6.0;
            weights[1] = (3.0 * t * t * t - 6.0 * t * t + 4.0) / 6.0;
            weights[2] = (3.0 * s * s * s - 6.0 * s * s + 4.0) / 6.0;
            weights[3] = t * t * t / 6.0;
            #ifndef VULKAN
            first.y = int(u_shades.z) - first.y - pixels;
            #endif
            float room = depth * one * 1.2 + 0.002;
            float light = 0.0;
            for (int j = 0; j < 4; j++) {
                for (int i = 0; i < 4; i++) {
                    vec2 away = vec2(float(i - 1), float(j - 1));
                    float hit = texelFetch(u_lamp_map, first + clamp(ivec2(cell + away), ivec2(0), ivec2(pixels - 1)), 0).x;
                    float own = depth * straight / min(dot(n, vec3(at + (away - t) * vec2(one, one * UP), 1.0)), straight * 0.05);
                    light += weights[i].x * weights[j].y * (hit > 0.0 && hit < own - room ? 0.0 : 1.0);
                }
            }
            return light;
        }

        // The sky from sharp to blurred, or the light that it gives to a matt face that looks there.
        vec3 sky(vec3 direction, float softness)
        {
            vec2 place = sky_place(direction, to_sun);
            if (softness >= 1.0) {
                return sky_part(u_sky_map, place, vec4(0.0, 256.0, 64.0, 32.0));
            }
            float number = softness * 4.0;
            int from = int(number);
            vec3 a = from == 0 ? sky_part(u_sky_map, place, vec4(0.0, 0.0, 256.0, 128.0)) : sky_part(u_sky_map, place, vec4(float((from - 1) & 1) * 128.0, 128.0 + float((from - 1) >> 1) * 64.0, 128.0, 64.0));
            vec3 b = sky_part(u_sky_map, place, vec4(float(from & 1) * 128.0, 128.0 + float(from >> 1) * 64.0, 128.0, 64.0));
            return mix(a, b, number - float(from));
        }

        // Whether a place sees the sky in one of sixteen directions, which are evenly spread over it. The comparison is that of the sun.
        float sees_sky(int number, vec3 to, vec3 point, vec3 normal, vec2 aside)
        {
            vec3 forward = -to;
            vec3 right = normalize(cross(forward, abs(forward.y) > 0.99 ? vec3(0.0, 0.0, -1.0) : vec3(0.0, 1.0, 0.0)));
            vec3 top = cross(right, forward);
            vec3 from = point - u_sky_form.xyz;
            vec3 at = vec3(dot(from, right), dot(from, top), dot(from, forward) + u_sky_form.w + 1.0);
            float size = 2.0 * u_sky_form.w / 512.0;
            vec2 place = (at.xy / u_sky_form.w * vec2(0.5, 0.5 * UP) + 0.5) * 512.0;
            vec2 cell = floor(place + aside);
            if (cell.x < 0.0 || cell.y < 0.0 || cell.x >= 512.0 || cell.y >= 512.0) {
                return 1.0;
            }
            ivec2 first = ivec2(number & 3, number >> 2) * 512;
            #ifndef VULKAN
            first.y = 2048 - first.y - 512;
            #endif
            vec3 n = vec3(dot(normal, right), dot(normal, top), dot(normal, forward));
            vec2 slope = n.z < 0.0 ? clamp(n.xy / max(-n.z, 0.05), -8.0, 8.0) : vec2(0.0);
            float own = at.z + dot(slope, (cell + 0.5 - place) * vec2(1.0, UP)) * size;
            float hit = texelFetch(u_sky_shadows, first + ivec2(cell), 0).x;
            return hit > 0.0 && hit < own - size * 1.5 - 0.01 ? 0.0 : 1.0;
        }

        vec3 sky_way(int number)
        {
            float y = 1.0 - (float(number) + 0.5) / 16.0 * 0.95;
            float angle = float(number) * 2.39996323;
            return vec3(cos(angle) * sqrt(1.0 - y * y), y, sin(angle) * sqrt(1.0 - y * y));
        }

        // How much of the sky a matt face sees, and how much of what a mirror there shows is sky. A place that sees none of it gets nothing from below either.
        // Whoever averages it with the pixels beside it needs only some of the directions, one of so many beginning with the first, when those take the others.
        vec2 sky_seen(vec3 point, vec3 normal, vec3 mirrored, float turned, int first, int each)
        {
            if (!has_sky || u_sky_form.w <= 0.0) {
                return vec2(1.0);
            }
            vec2 all = vec2(0.0);
            vec2 seen = vec2(0.0);
            float whole = 0.0;
            // Each direction stands for all those around it, so its shadows have wide edges: a hand on the face, or a few pixels where those are larger.
            float wide = max(0.12 / (2.0 * u_sky_form.w / 512.0), 2.5);
            for (int i = first; i < 16; i += each) {
                vec3 to = sky_way(i);
                float angle = (turned + float(i) * 0.618) * 6.2831853;
                // Beside a face that leans away from it the next place is already outside of the wall.
                float room = wide * clamp(dot(normal, to) * 3.0, 0.0, 1.0);
                float light = sees_sky(i, to, point, normal, vec2(cos(angle), sin(angle)) * room * sqrt(fract(turned * 7.0 + float(i) * 0.41421356 + 0.5)));
                float near = max(dot(mirrored, to), 0.0);
                vec2 weight = vec2(max(dot(normal, to), 0.0), near * near * near * near);
                all += weight;
                seen += weight * light;
                whole += light;
            }
            float part = 1.0 / float(each);
            whole /= 16.0 * part;
            return (seen + whole * 0.5 * part) / (all + 0.5 * part);
        }

        vec2 sky_seen(vec3 point, vec3 normal, vec3 mirrored, float turned)
        {
            return sky_seen(point, normal, mirrored, turned, 0, 1);
        }

        // How thick the mist is at a height, and how much of it is on a straight way.
        float mist_at(float height)
        {
            return u_mist.x * exp(-max(height - u_mist.y, 0.0) / u_mist.z);
        }

        float mist_between(vec3 from, vec3 to)
        {
            vec2 above = vec2(from.y, to.y) - u_mist.y;
            vec2 below = mix(above, u_mist.z * (1.0 - exp(-max(above, 0.0) / u_mist.z)), step(vec2(0.0), above));
            float rise = to.y - from.y;
            float thick = abs(rise) < 0.01 ? mist_at((from.y + to.y) * 0.5) : u_mist.x * (below.y - below.x) / rise;
            return thick * distance(from, to);
        }

        // Whether a place in the air is in the sun.
        float is_sunny(vec3 point)
        {
            if (u_sun.w < 0.5) {
                return 1.0;
            }
            vec3 at = in_sun(point);
            bool is_near = in_near(at) > 0.5;
            vec4 form = is_near ? u_near_shadows : u_all_shadows;
            vec2 place = ((at.xy - form.xy) / form.z * vec2(0.5, 0.5 * UP) + 0.5) * form.w;
            if (place.x < 0.0 || place.y < 0.0 || place.x >= form.w || place.y >= form.w) {
                return 1.0;
            }
            float hit = is_near ? texelFetch(u_near_map, ivec2(place), 0).x : texelFetch(u_all_map, ivec2(place), 0).x;
            return hit > 0.0 && hit < at.z ? 0.0 : 1.0;
        }

        // Light that comes through the mist to the viewer, and the light in the mist itself: how much of it is in the sun, and how much sees the sky. The sun is the brighter the more one looks towards it.
        vec3 through_mist(vec3 light, vec3 from, vec3 to, vec2 lit)
        {
            float left = exp(-mist_between(from, to));
            float towards = dot(normalize(to - from), to_sun);
            const float g = 0.6;
            float bright = 0.25 * (1.0 - g * g) / pow(1.0 + g * g - 2.0 * g * towards, 1.5);
            vec3 around = has_sky ? (sky(vec3(0.0, 1.0, 0.0), 1.0) + sky(vec3(0.0, -1.0, 0.0), 1.0)) * 0.5 : vec3(0.3);
            return light * left + (sun_color * bright * lit.x + around * mix(0.2, 1.0, lit.y)) * u_mist_color.rgb * (1.0 - left);
        }

        vec3 surroundings(vec3 direction, float softness)
        {
            if (has_sky) {
                return sky(direction, softness);
            }
            float from_all = mix(0.16, 0.42, direction.y * 0.5 + 0.5);
            float above = mix(1.0, 0.4, sqrt(max(direction.y, 0.0)));
            float below = mix(0.45, 0.16, sqrt(max(-direction.y, 0.0)));
            float width = 0.02 + softness * 0.5;
            return vec3(mix(mix(below, above, smoothstep(-width, width, direction.y)), from_all, softness * (2.0 - softness)));
        }

        // How much of a mirrored direction falls on a lit panel far away. The panel stands upright on its middle, and a rough face sees it blurred.
        float panel(vec3 direction, vec3 middle, vec2 half_size, float blur)
        {
            float towards = dot(direction, middle);
            if (towards <= 0.01) {
                return 0.0;
            }
            vec3 right = normalize(cross(vec3(0.0, 1.0, 0.02), middle));
            vec3 top = cross(middle, right);
            vec2 outside = abs(vec2(dot(direction, right), dot(direction, top)) / towards) - half_size;
            vec2 inside = 1.0 - smoothstep(vec2(-blur), vec2(blur), outside);
            return inside.x * inside.y;
        }

        // What a face mirrors: the grey surroundings, and in them the white panels of somebody who takes pictures of products. Metal is only as
        // good as what it has to mirror. They light nothing, and plaster, which is as rough as can be, does not know about them.
        vec3 mirrored_surroundings(vec3 direction, float roughness)
        {
            if (has_sky) {
                return sky(direction, min(roughness, 0.999));
            }
            float blur = 0.04 + roughness * 0.7;
            float panels = 1.5 * panel(direction, vec3(0.17, 0.955, 0.24), vec2(0.75, 0.5), blur)
                + 1.25 * panel(direction, vec3(-0.80, 0.36, 0.48), vec2(0.28, 0.85), blur)
                + 0.9 * panel(direction, vec3(0.67, 0.30, 0.68), vec2(0.16, 0.8), blur)
                + 0.7 * panel(direction, vec3(0.62, 0.42, -0.66), vec2(0.35, 0.7), blur);
            // Two cards near the ground, for upright faces that somebody looks at from above. Their edges are soft: a flat face shows a gradient.
            float cards = 0.8 * panel(direction, vec3(0.48, -0.30, 0.82), vec2(0.45, 0.25), blur + 0.35)
                + 0.8 * panel(direction, vec3(-0.48, -0.30, -0.82), vec2(0.45, 0.25), blur + 0.35);
            return surroundings(direction, roughness) + (panels + cards) * (1.0 - roughness * roughness * roughness);
        }

        // The usual model (GGX, Smith, Schlick), and what is lost between the small mirrors of a rough face given back, so that a white
        // face in white light is white however rough it is. A light of 1 that falls on it straight makes it 1. Shadows belong to the face itself
        // and not to its bumps, so they ask for its own direction.
        // Where only a part of the surroundings can be seen, light also comes from the faces around it, which most likely have the same colour (Jimenez).
        // And a mirror there shows less of what is far away, the less the smoother it is (Lagarde and de Rousiers).
        Reflected reflect_light(vec3 color, float roughness, float metalness, vec3 point, vec3 normal, vec3 face, Shade shade)
        {
            float open = shade.open;
            vec3 view = frame_flat ? -u_forward.xyz : normalize(u_eye.xyz - point);
            float n_view = clamp(dot(normal, view), 0.001, 1.0);
            float alpha = max(roughness * roughness, 0.002);
            vec3 straight = mix(vec3(0.04), color, metalness);

            // How much is mirrored in all, after Karis.
            vec4 r = roughness * vec4(-1.0, -0.0275, -0.572, 0.022) + vec4(1.0, 0.0425, 1.04, -0.04);
            float a = min(r.x * r.x, exp2(-9.28 * n_view)) * r.x + r.y;
            vec2 parts = vec2(-1.04, 1.04) * a + r.zw;
            vec3 again = 1.0 + straight * (1.0 / max(parts.x + parts.y, 0.01) - 1.0);
            vec3 mirrored = clamp((straight * parts.x + parts.y) * again, 0.0, 1.0);
            float share = max(mirrored.r, max(mirrored.g, mirrored.b));
            vec3 scattering = color * (1.0 - metalness) * (1.0 - share);

            Reflected result;
            result.share = share;
            vec3 around = max(vec3(open), ((open * (2.0404 * color - 0.3324) + (0.6417 - 4.7951 * color)) * open + (2.7552 * color + 0.6903)) * open);
            float in_mirror = clamp(pow(n_view + open, exp2(-16.0 * roughness - 1.0)) - 1.0 + open, 0.0, 1.0);
            vec3 from_all = surroundings(normal, 1.0);
            vec3 in_it = mirrored_surroundings(reflect(-view, normal), roughness);
            if (has_sky) {
                // In a room there is light that came in and went from wall to wall. As long as nobody follows it, it is a little of that of the sky, and grey.
                float inside = dot(sky(vec3(0.0, 1.0, 0.0), 1.0), vec3(0.2126, 0.7152, 0.0722)) * mix(0.25, 0.4, normal.y * 0.5 + 0.5);
                vec3 from_sky = mix(vec3(inside), from_all, shade.sky);
                // The light on the faces is that of the whole level. What is cut open has that and what falls in from above now.
                from_all = mix(from_sky, u_sky.z > 0.5 ? max(from_walls.rgb, from_sky) : from_walls.rgb, from_walls.a);
                in_it = mix(mix(vec3(inside), from_walls.rgb, from_walls.a), in_it, shade.mirrored);
            }
            result.scattered = scattering * from_all * around;
            vec3 all = from_all * around;
            result.mirrored = mirrored * in_it * in_mirror;
            int count = int(u_sun_color.w) + 1;
            for (int i = 0; i < count; i++) {
                vec3 to = to_sun;
                vec3 light = sun_color;
                if (i > 0) {
                    vec3 way = u_lamps[i * 2 - 2].xyz - point;
                    float squared = max(dot(way, way), 0.01);
                    float reach = u_lamps[i * 2 - 1].w;
                    float far = squared / (reach * reach);
                    if (far >= 1.0) {
                        continue;
                    }
                    to = way / sqrt(squared);
                    light = u_lamps[i * 2 - 1].rgb / squared * (1.0 - far * far) * (1.0 - far * far);
                }
                float n_light = dot(normal, to);
                if (n_light <= 0.0) {
                    continue;
                }
                light *= n_light * (i > 0 ? lamplight(i - 1, point, face) : shade.sunny);
                vec3 middle = normalize(to + view);
                float n_middle = clamp(dot(normal, middle), 0.0, 1.0);
                float d = n_middle * n_middle * (alpha * alpha - 1.0) + 1.0;
                float spread = alpha * alpha / (d * d);
                float hidden = 0.5 / (n_light * sqrt(n_view * n_view * (1.0 - alpha * alpha) + alpha * alpha) + n_view * sqrt(n_light * n_light * (1.0 - alpha * alpha) + alpha * alpha));
                vec3 edge = straight + (1.0 - straight) * pow(1.0 - clamp(dot(middle, view), 0.0, 1.0), 5.0);
                result.scattered += scattering * light;
                all += light;
                result.mirrored += edge * again * (spread * hidden) * light;
            }
            if (!has_sky) {
                // Nobody balances the brightness of such a level, and the grey light around everything stays. What comes from the walls fills up what is missing to white, and so
                // paper in the sun stays as bright as it is. It never is more than white itself, or a face in the shade would be brighter than the same one in the light.
                vec3 filling = mix(from_walls.rgb, 1.0 - 0.4 * exp((0.6 - from_walls.rgb) / 0.4), step(0.6, from_walls.rgb));
                result.scattered += scattering * filling * from_walls.a * around * (1.0 - clamp(all, 0.0, 1.0));
            }
            return result;
        }

        Reflected reflect_light(vec3 color, float roughness, float metalness, vec3 point, vec3 normal, vec3 face)
        {
            vec3 view = frame_flat ? -u_forward.xyz : normalize(u_eye.xyz - point);
            vec2 seen = sky_seen(point, face, reflect(-view, normal), 0.0);
            return reflect_light(color, roughness, metalness, point, normal, face, Shade(1.0, sunlight(point, face), seen.x, seen.y));
        }

        """;

    /// <summary>For shaders that are not of a look but calculate with the light of the level: everything that a pass with light can use.</summary>
    public static readonly string Lit = Up + Tools + Atmosphere.Places + Light;

    /// <summary>The vertex shader for lines and things needs this in front of it.</summary>
    /// <param name="isFinished">Whether it is for a finished picture, see <see cref="ViewLookAttribute.IsFinished" />.</param>
    public static string LookVertex(bool isFinished)
    {
        return "#define LOOK\n" + (isFinished ? "#define FINISHED\n" : "") + Up;
    }

    /// <summary>What shaders for faces need in front of them.</summary>
    /// <param name="which">See <see cref="FacePass.Which" />.</param>
    /// <param name="withImages">See <see cref="FacePass.WithImages" />.</param>
    /// <param name="isFinished">See <see cref="LookVertex" />.</param>
    public static string FaceVertex(LookFaces which, bool withImages, bool isFinished)
    {
        var wanted = which switch
        {
            LookFaces.Solid => "transparency <= 0.0",
            LookFaces.SeeThrough => "transparency > 0.0",
            _ => "true"
        };
        return $"{LookVertex(isFinished)}{(withImages ? "" : "#define ALL_FACES\n")}bool is_wanted(float material, float transparency)\n{{\nreturn {(isFinished ? "material > 0.5 && " : "")}{wanted};\n}}\n";
    }

    /// <summary>The same as <see cref="ScreenVertex" />, but as far away as the depth buffer can count.</summary>
    public const string FarVertex =
        """
        void main()
        {
            gl_Position = vec4(VERTEX_ID == 1 ? 3.0 : -1.0, VERTEX_ID == 2 ? 3.0 : -1.0, 1.0, 1.0);
        }
        """;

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
        layout(location = 3) in vec3 i_facts; // colour, number of the block, number of the material (0: a mark that is not there in the level)

        UNIFORM_BLOCK(0, HandConstants) {
            mat4 model;
            mat4 view;
            mat4 projection;
            vec4 u_tint; // a colour instead of its own, when there is a 1 at the end
            #ifdef CUT
            vec4 u_cut;    // the plane at which the view is cut: its direction, and how far away it is
            #endif
        };

        STRUCTURED_BUFFER(3, u_looks); // see Things in MapShaders

        VARYING(0) out vec2 v_uv;
        VARYING(1) flat out vec4 v_color;
        VARYING(2) out vec3 v_normal;
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_numbers;
        VARYING(5) flat out vec4 v_values;
        #ifdef CUT
        VARYING(8) out float v_cut;
        #endif

        void main()
        {
            #ifdef CUT
            v_cut = dot(i_position, u_cut.xyz) - u_cut.w;
            #endif
            float red = floor(i_facts.x / 65536.0);
            float green = floor((i_facts.x - red * 65536.0) / 256.0);
            float blue = i_facts.x - red * 65536.0 - green * 256.0;
            v_uv = i_uv;
            v_color = vec4(u_tint.w > 0.5 ? u_tint.rgb : vec3(red, green, blue) / 255.0, 1.0);
            v_normal = i_normal;
            v_depth = -(view * vec4(i_position, 1.0)).z;
            v_numbers = vec2(i_facts.y, 0.0);
            v_values = STRUCTURED_LOAD(u_looks, int(i_facts.z) * 2 + 1);
            gl_Position = is_wanted(i_facts.z, v_values.w) ? projection * view * model * vec4(i_position, 1.0) : vec4(2.0, 2.0, 2.0, 1.0);
        }
        """;

    /// <summary>The corners of one tile of ground, from a <see cref="GroundBatch" />. The number of a corner says where it is.</summary>
    public const string GroundVertex =
        """
        UNIFORM_BLOCK(0, GroundConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_grid;  // where the grid begins (x, z), the size of a cell, number of this ground
            vec4 u_tile;  // first corner to the east and to the south, corners in a row
            vec4 u_count; // cells to the east and to the south, number of the material
            vec4 u_image_size; // width and height of an image in metres, or 0
            vec4 u_tint;  // a colour instead of that of the material, when there is a 1 at the end
            #ifdef CUT
            vec4 u_cut;    // the plane at which the view is cut: its direction, and how far away it is
            #endif
        };

        STRUCTURED_BUFFER(0, u_corners); // height, where it looks (x, z)
        STRUCTURED_BUFFER(3, u_looks);   // see Things in MapShaders

        VARYING(0) out vec2 v_uv;
        VARYING(1) flat out vec4 v_color;
        VARYING(2) out vec3 v_normal;
        VARYING(3) out float v_depth;
        VARYING(4) flat out vec2 v_numbers;
        VARYING(5) flat out vec4 v_values;
        #ifdef CUT
        VARYING(8) out float v_cut;
        #endif

        void main()
        {
            int row = int(u_tile.z);
            int material = int(u_count.z);
            vec4 corner = STRUCTURED_LOAD(u_corners, VERTEX_ID);

            // Corners are in the middles of cells, and on the border.
            vec2 number = u_tile.xy + vec2(float(VERTEX_ID % row), float(VERTEX_ID / row));
            vec2 on = clamp(number - 0.5, vec2(0.0), u_count.xy) * u_grid.z;
            vec3 at = vec3(u_grid.x + on.x, corner.x, u_grid.y + on.y);
            #ifdef CUT
            v_cut = dot(at, u_cut.xyz) - u_cut.w;
            #endif
            vec4 seen = view * vec4(at, 1.0);
            v_normal = vec3(corner.y, sqrt(max(1.0 - corner.y * corner.y - corner.z * corner.z, 0.0)), corner.z);
            v_depth = -seen.z;
            v_numbers = vec2(u_grid.w, 0.0);
            v_values = STRUCTURED_LOAD(u_looks, material * 2 + 1);
            v_color = vec4(u_tint.w > 0.5 ? u_tint.rgb : STRUCTURED_LOAD(u_looks, material * 2).rgb, 1.0);
            // Whole repeats make no difference, and far away there are many. A script does not repeat.
            vec2 first = u_grid.xy + u_tile.xy * u_grid.z;
            v_uv = u_image_size.x > 0.0 ? at.xz / u_image_size.xy - floor(first / u_image_size.xy) : at.xz;
            gl_Position = is_wanted(float(material), v_values.w) ? projection * seen : vec4(2.0, 2.0, 2.0, 1.0);
        }
        """;

    private const string Faces =
        """
        VARYING(0) in vec2 v_uv;
        VARYING(1) flat in vec4 v_color;
        VARYING(2) in vec3 v_normal;
        VARYING(3) in float v_depth;
        VARYING(4) flat in vec2 v_numbers;
        VARYING(5) flat in vec4 v_values;

        vec3 color;
        vec3 normal;
        vec3 bent_normal;
        vec3 point;
        float roughness;
        float metalness;
        float glow;
        float transparency;
        float depth;
        float part;
        float whole;

        vec4 surface()
        {
            return vec4(depth, pack_normal(normal), part, whole);
        }

        """;

    // Which way the image runs over the face is seen from how both change from pixel to pixel. Green is up in the image, v grows down.
    private const string Bent =
        """
        vec3 bent_by(vec3 bumps)
        {
            vec3 right = dFdx(point);
            vec3 down = dFdy(point);
            vec2 to_right = dFdx(v_uv);
            vec2 to_down = dFdy(v_uv);
            vec3 a = cross(down, normal);
            vec3 b = cross(normal, right);
            float turned = dot(right, a) < 0.0 ? -1.0 : 1.0;
            vec3 u = (a * to_right.x + b * to_down.x) * turned;
            vec3 v = (a * to_right.y + b * to_down.y) * turned;
            float most = max(dot(u, u), dot(v, v));
            if (most <= 0.0) {
                return normal;
            }
            bumps = bumps * 2.0 - 1.0;
            bumps.xy *= step(vec2(0.006), abs(bumps.xy)); // 128 is meant to be the middle.
            return normalize((u * bumps.x - v * bumps.y) / sqrt(most) + normal * max(bumps.z, 0.05));
        }

        """;

    // Between what a script calculates and what a look asks for. Bumps are heights here, so how they lean follows from how the height changes
    // from pixel to pixel (Mikkelsen).
    private const string Calculated =
        """
        vec3 shown(vec3 light)
        {
            light = clamp(light, 0.0, 1.0);
            return mix(light * 12.92, 1.055 * pow(max(light, vec3(1e-6)), vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), light));
        }

        vec3 bent_by_height(float height)
        {
            vec3 right = dFdx(point);
            vec3 down = dFdy(point);
            vec3 a = cross(down, normal);
            vec3 b = cross(normal, right);
            float size = dot(right, a);
            vec3 slope = (a * dFdx(height) + b * dFdy(height)) * (size < 0.0 ? -1.0 : 1.0);
            return abs(size) < 1e-20 ? normal : normalize(abs(size) * normal - slope);
        }

        void calculate()
        {
            vec3 light;
            float height;
            script_surface(point, vec3(v_uv.x, -v_uv.y, 0.0), normal, frame_time, light, roughness, metalness, height, glow, transparency);
            color *= shown(light);
            roughness = clamp(roughness, 0.0, 1.0);
            metalness = clamp(metalness, 0.0, 1.0);
            glow = max(glow, 0.0);
            transparency = clamp(transparency, 0.0, 1.0);

        """;

    private const string Lines = MapShaders.LineIn +
        """
        VARYING(3) flat in vec2 v_depths;
        VARYING(4) flat in vec2 v_numbers;

        vec3 color;
        float strength;
        float side;
        vec2 across;
        float depth;
        vec3 point;
        float whole;
        bool is_seam;
        bool is_speck;

        void prepare_line()
        {
            find_line();
            color = v_color.rgb;
            strength = v_color.a;
            across = vec2(-v_line.w, v_line.z);
            side = dot(gl_FragCoord.xy - v_line.xy, across);
            depth = frame_flat ? mix(v_depths.x, v_depths.y, line_at) : 1.0 / mix(1.0 / v_depths.x, 1.0 / v_depths.y, line_at);
            whole = v_numbers.x;
            is_seam = v_numbers.y > 0.5;
            is_speck = v_span.w > 0.5;
            point = world(on_line, depth);
        }

        """;

    /// <summary>The whole pixel shader of a pass.</summary>
    /// <param name="pass">The pass.</param>
    /// <param name="script">For the faces that this script calculates, instead of those with an image.</param>
    /// <param name="isCut">Whether for a view that is cut, see <see cref="MapShaders.Cut" />.</param>
    public static string PixelOf(LookPass pass, ScriptShader? script = null, bool isCut = false)
    {
        isCut &= pass is FacePass; // Lines are cut off where they are calculated.
        var most = pass.WithLight ? MostInputsWithLight : MostInputs;
        if (pass.Inputs.Count > most || pass.Values.Count > MostValues || pass.Into.Count > MostTargets)
        {
            throw new ArgumentException($"The pass '{pass.Name}' has more than {most} inputs, {MostValues} values or {MostTargets} targets.");
        }

        var text = new StringBuilder(Up).Append(Tools).Append(pass.WithLight ? Atmosphere.Places + Light : "").Append(pass is ScreenPass { WithLight: true, WithSolids: true } ? SolidShaders.Rays + SolidShaders.Light : "");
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
            FacePass faces => (Faces + (script != null ? CalculatedBy(script) : faces.WithImages ? Bent : ""), "color = v_color.rgb; normal = normalize(v_normal); depth = v_depth; part = v_numbers.x; whole = v_numbers.y; point = world(pixel, depth);\n"
                                      + "roughness = v_values.x; metalness = v_values.y; glow = v_values.z; transparency = v_values.w; bent_normal = normal;\n"
                                      + (script != null ? "calculate();\n" : faces.WithImages ? "color *= texture(u_image, v_uv).rgb; bent_normal = bent_by(texture(u_bumps, v_uv).rgb);\n" : "")),
            LinePass => (Lines, "prepare_line();\n"),
            _ => ("", "")
        };
        if (pass is FacePass { WithImages: true } && script == null)
        {
            text.Append($"TEXTURE_2D({Image}, u_image);\nTEXTURE_2D({Bumps}, u_bumps);\n");
        }

        // The numbers of lines in messages are those of the look's own text.
        return text.Append(parts).Append(isCut ? MapShaders.CutIn : "").Append(Lined(pass.Functions)).Append("\nvoid look()\n{\n").Append(Lined(pass.Shader!)).Append("\n}\n\nvoid main()\n{\n").Append(isCut ? MapShaders.LeaveOut : "")
            .Append("pixel = gl_FragCoord.xy; place = pixel / u_target.xy;\n").Append(start).Append("look();\n}\n").ToString();

        static string Lined(string own)
        {
            return own.Length == 0 ? "" : "#line 1\n" + own;
        }
    }

    private static string CalculatedBy(ScriptShader script)
    {
        var text = new StringBuilder();
        if (script.Settings.Length > 0)
        {
            text.Append($"UNIFORM_BLOCK({Settings}, ScriptConstants) {{ vec4 script_settings[{ScriptShader.MostSettings}]; }};\n");
        }

        for (var i = 0; i < script.Images.Length; i++)
        {
            text.Append($"TEXTURE_2D({ScriptImages[i]}, script_image{i});\n");
        }

        return text.Append(script.Text).Append('\n').Append(Calculated).Append(script.HasBumps ? "bent_normal = bent_by_height(height);\n}\n" : "}\n").ToString();
    }
}
