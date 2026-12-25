//
// SurfaceCases.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Scripts.Tests;

/// <summary>
///     Surfaces that together use everything a surface can. The tests calculate them in .NET and compile their shaders, and
///     tests/Fluint.Editor.Map.Speed draws them with a graphics card and compares: see its README.
/// </summary>
internal static class SurfaceCases
{
    // Every case works out "x". It is moved into what a glow can be, so that numbers below 0 are seen as well.
    private const string Frame = """
        {"fluint_script":1}
        {"name":"p","box":"point"}
        {"name":"on","box":"parts-of-place","from":{"place":"p.on"}}
        {"name":"at","box":"parts-of-place","from":{"place":"p.at"}}
        {"name":"half","box":"round","from":{"a":"on.east"}}
        {"name":"shift","box":"plus","from":{"a":"x"},"set":{"b":20}}
        {"name":"surface","box":"surface","from":{"glow":"shift"}}

        """;

    /// <summary>By name.</summary>
    public static IEnumerable<(string Name, string Text)> All
    {
        get
        {
            foreach (var name in new[] { "plus", "minus", "times", "divided-by", "remainder", "smaller-of", "larger-of", "limit", "power" })
            {
                yield return (name, Calculated($$$"""{"name":"x","box":"{{{name}}}","from":{"{{{(name == "limit" ? "value" : "a")}}}":"on.east","{{{(name == "limit" ? "least" : "b")}}}":"on.up"}}"""));
            }

            foreach (var name in new[] { "absolute", "round", "round-down", "round-up", "square-root", "sine", "cosine" })
            {
                var isAngle = name is "sine" or "cosine";
                yield return (name, Calculated($$$"""
                    {"name":"by","box":"times","from":{"a":"{{{(isAngle ? "at.east" : "on.east")}}}"},"set":{"b":{{{(isAngle ? 100 : 1)}}}}}
                    {"name":"x","box":"{{{name}}}","from":{"a":"by"}}
                    """));
            }

            foreach (var name in new[] { "equal", "not-equal", "more-than", "less-than", "at-least", "at-most" })
            {
                yield return (name, Calculated($$$"""
                    {"name":"is","box":"{{{name}}}","from":{"a":"half"},"set":{"b":1}}
                    {"name":"x","box":"choose","from":{"is":"is"},"set":{"yes":3,"no":-2}}
                    """));
            }

            yield return ("truths", Calculated("""
                {"name":"a","box":"more-than","from":{"a":"on.east"},"set":{"b":0}}
                {"name":"b","box":"more-than","from":{"a":"on.up"},"set":{"b":0}}
                {"name":"all","box":"all-of","from":{"a":"a","b":"b"}}
                {"name":"any","box":"any-of","from":{"a":"a","b":"b"}}
                {"name":"none","box":"not","from":{"a":"any"}}
                {"name":"y","box":"choose","from":{"is":"none"},"set":{"yes":1,"no":2}}
                {"name":"x","box":"choose","from":{"is":"all","no":"y"},"set":{"yes":3}}
                """));
            yield return ("noise", Calculated("""{"name":"x","box":"noise","from":{"at":"p.at"},"set":{"size":0.3}}"""));
            yield return ("fine noise", Calculated("""{"name":"x","box":"noise","from":{"at":"p.at"},"set":{"size":0.02}}"""));
            yield return ("places", Calculated("""
                {"name":"to","box":"place","from":{"east":"on.up","south":"on.east"},"set":{"up":1}}
                {"name":"middle","box":"mix","from":{"a":"p.at","b":"to"},"set":{"by":0.25}}
                {"name":"x","box":"distance","from":{"a":"p.at","b":"middle"}}
                """));
            yield return ("facing", Calculated("""
                {"name":"way","box":"parts-of-place","from":{"place":"p.facing"}}
                {"name":"x","box":"plus","from":{"a":"way.up","b":"p.time"}}
                """));
            yield return ("colours", """
                {"fluint_script":1}
                {"name":"p","box":"point"}
                {"name":"n","box":"noise","from":{"at":"p.at"},"set":{"size":0.5}}
                {"name":"own","box":"color","from":{"red":"n"},"set":{"green":0.3,"blue":2}}
                {"name":"mixed","box":"mix","from":{"a":"own","by":"n"},"set":{"b":"#6b2f14"}}
                {"name":"parts","box":"parts-of-color","from":{"color":"mixed"}}
                {"name":"surface","box":"surface","from":{"color":"mixed","roughness":"parts.red","metalness":"parts.green","transparency":"parts.blue","bumps":"n"}}
                """);
            yield return ("settings", Calculated("""
                {"variable":"Much","type":"number","default":0.4,"setting":true,"min":0,"max":1}
                {"variable":"Many","type":"whole","default":3,"setting":true,"min":0,"max":8}
                {"variable":"Is","type":"truth","default":true,"setting":true}
                {"variable":"Tint","type":"color","default":"#808080","setting":true}
                {"variable":"fixed","type":"number","default":1.5}
                {"name":"much","box":"get:Much"}
                {"name":"many","box":"get:Many"}
                {"name":"is","box":"get:Is"}
                {"name":"tint","box":"get:Tint"}
                {"name":"fixed","box":"get:fixed"}
                {"name":"parts","box":"parts-of-color","from":{"color":"tint"}}
                {"name":"a","box":"times","from":{"a":"much","b":"many"}}
                {"name":"b","box":"plus","from":{"a":"a","b":"parts.red"}}
                {"name":"x","box":"choose","from":{"is":"is","yes":"b","no":"fixed"}}
                """));
            yield return ("a function", Calculated("""
                {"function":"Layers","about":"Several noises over each other.","takes":[{"name":"at","type":"place"},{"name":"size","type":"number"}],"gives":[{"name":"value","type":"number"}]}
                {"in":"Layers","name":"in","box":"function"}
                {"in":"Layers","name":"smaller","box":"times","from":{"a":"in.size"},"set":{"b":0.5}}
                {"in":"Layers","name":"one","box":"noise","from":{"at":"in.at","size":"in.size"}}
                {"in":"Layers","name":"two","box":"noise","from":{"at":"in.at","size":"smaller"}}
                {"in":"Layers","name":"both","box":"mix","from":{"a":"one","b":"two"},"set":{"by":0.3}}
                {"in":"Layers","name":"out","box":"return","from":{"value":"both"}}
                {"name":"x","box":"call:Layers","from":{"at":"p.at"},"set":{"size":0.6}}
                """));
            yield return ("ways", """
                {"fluint_script":1}
                {"variable":"sum","type":"number","per":"run","default":0.25}
                {"variable":"rounds","type":"whole","default":5,"setting":true,"min":0,"max":9}
                {"function":"First","takes":[{"name":"from","type":"number"}],"gives":[{"name":"round","type":"whole"},{"name":"found","type":"truth"}]}
                {"in":"First","name":"in","box":"function","then":"look"}
                {"in":"First","name":"look","box":"repeat","set":{"times":6},"then":{"each":"which","after":"none"}}
                {"in":"First","name":"more","box":"more-than","from":{"a":"look.number","b":"in"}}
                {"in":"First","name":"which","box":"if","from":{"is":"more"},"then":{"yes":"out"}}
                {"in":"First","name":"out","box":"return","from":{"round":"look.number"},"set":{"found":true}}
                {"in":"First","name":"none","box":"return","set":{"round":0,"found":false}}
                {"name":"p","box":"point","then":"side"}
                {"name":"on","box":"parts-of-place","from":{"place":"p.on"}}
                {"name":"right","box":"more-than","from":{"a":"on.east"},"set":{"b":0}}
                {"name":"side","box":"if","from":{"is":"right"},"then":{"yes":"sum up","no":"first"}}
                {"name":"rounds","box":"get:rounds"}
                {"name":"sum up","box":"repeat","from":{"times":"rounds"},"then":{"each":"low","after":"seen"}}
                {"name":"odd","box":"remainder","from":{"a":"sum up.number"},"set":{"b":2}}
                {"name":"is odd","box":"equal","from":{"a":"odd"},"set":{"b":1}}
                {"name":"low","box":"if","from":{"is":"is odd"},"then":{"yes":"add","no":"add less"}}
                {"name":"add","box":"increase:sum","from":{"by":"on.east"}}
                {"name":"add less","box":"increase:sum","set":{"by":0.1}}
                {"name":"sum","box":"get:sum"}
                {"name":"seen","box":"surface","from":{"glow":"sum"},"set":{"roughness":0.5}}
                {"name":"first","box":"call:First","from":{"from":"on.up"},"then":"other"}
                {"name":"share","box":"choose","from":{"is":"first.found"},"set":{"yes":0.75,"no":0.25}}
                {"name":"other","box":"surface","from":{"glow":"first.round","metalness":"share"}}
                """);
        }
    }

    private static string Calculated(string lines)
    {
        return Frame + lines;
    }
}
