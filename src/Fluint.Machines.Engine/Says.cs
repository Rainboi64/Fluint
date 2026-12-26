//
// Says.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Localization;

namespace Fluint.Machines.Engine;

/// <summary>What is wrong with a machine in the words of somebody who builds one for the first time.</summary>
internal static class Says
{
    /// <param name="name">Without the <c>problem.</c> in front.</param>
    /// <param name="english">One short sentence, without numbers that change and without advice.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static LocalText That(string name, string english, params string[] values)
    {
        return new LocalText($"problem.{name}", english, values);
    }

    /// <summary>A distance as one would say it: 35 cm, 2.4 mm or 1.2 m.</summary>
    public static string Length(double metres)
    {
        var (number, unit) = metres switch
        {
            >= 1 => (metres.ToString("0.##", CultureInfo.InvariantCulture), "m"),
            >= 0.0995 => ((metres * 100).ToString("0", CultureInfo.InvariantCulture), "cm"),
            >= 0.01 => ((metres * 100).ToString("0.#", CultureInfo.InvariantCulture), "cm"),
            _ => ((metres * 1000).ToString("0.#", CultureInfo.InvariantCulture), "mm")
        };
        return $"{number} {unit}";
    }
}
