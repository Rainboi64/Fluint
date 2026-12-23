//
// CollectingLogger.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Diagnostics;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     Keeps what the backend logs so a failing check can print it. Nothing is written while checks pass.
/// </summary>
internal sealed class CollectingLogger : ILogger
{
    public List<string> Lines
    {
        get;
    } = [];

    public bool Echo
    {
        get;
        set;
    }

    private void Write(string level, string template, params object[] values)
    {
        string text;
        try
        {
            text = values is { Length: > 0 } ? string.Format(template, values) : template;
        }
        catch (FormatException)
        {
            text = template + " " + string.Join(", ", values);
        }

        var line = $"[{level}] {text}";
        Lines.Add(line);

        if (Echo)
        {
            Console.WriteLine(line);
        }
    }

    public void Information(string messageTemplate)
    {
        Write("Information", messageTemplate);
    }

    public void Information(string messageTemplate, params object[] propertyValue)
    {
        Write("Information", messageTemplate, propertyValue);
    }

    public void Information(string messageTemplate, object first)
    {
        Write("Information", messageTemplate, first);
    }

    public void Information(string messageTemplate, object first, object second)
    {
        Write("Information", messageTemplate, first, second);
    }

    public void Information(string messageTemplate, object first, object second, object third)
    {
        Write("Information", messageTemplate, first, second, third);
    }

    public void Information(Exception exception, string messageTemplate)
    {
        Write("Information", messageTemplate + " " + exception);
    }

    public void Information(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Information", messageTemplate + " " + exception, propertyValue);
    }

    public void Debug(string messageTemplate)
    {
        Write("Debug", messageTemplate);
    }

    public void Debug(string messageTemplate, params object[] propertyValue)
    {
        Write("Debug", messageTemplate, propertyValue);
    }

    public void Debug(Exception exception, string messageTemplate)
    {
        Write("Debug", messageTemplate + " " + exception);
    }

    public void Debug(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Debug", messageTemplate + " " + exception, propertyValue);
    }

    public void Warning(string messageTemplate)
    {
        Write("Warning", messageTemplate);
    }

    public void Warning(string messageTemplate, params object[] propertyValue)
    {
        Write("Warning", messageTemplate, propertyValue);
    }

    public void Warning(Exception exception, string messageTemplate)
    {
        Write("Warning", messageTemplate + " " + exception);
    }

    public void Warning(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Warning", messageTemplate + " " + exception, propertyValue);
    }

    public void Warning(string messageTemplate, object first)
    {
        Write("Warning", messageTemplate, first);
    }

    public void Warning(string messageTemplate, object first, object second)
    {
        Write("Warning", messageTemplate, first, second);
    }

    public void Warning(string messageTemplate, object first, object second, object third)
    {
        Write("Warning", messageTemplate, first, second, third);
    }

    public void Error(string messageTemplate)
    {
        Write("Error", messageTemplate);
    }

    public void Error(string messageTemplate, params object[] propertyValue)
    {
        Write("Error", messageTemplate, propertyValue);
    }

    public void Error(Exception exception, string messageTemplate)
    {
        Write("Error", messageTemplate + " " + exception);
    }

    public void Error(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Error", messageTemplate + " " + exception, propertyValue);
    }

    public void Error(string messageTemplate, object first)
    {
        Write("Error", messageTemplate, first);
    }

    public void Error(string messageTemplate, object first, object second)
    {
        Write("Error", messageTemplate, first, second);
    }

    public void Error(string messageTemplate, object first, object second, object third)
    {
        Write("Error", messageTemplate, first, second, third);
    }

    public void Verbose(string messageTemplate)
    {
        Write("Verbose", messageTemplate);
    }

    public void Verbose(string messageTemplate, params object[] propertyValue)
    {
        Write("Verbose", messageTemplate, propertyValue);
    }

    public void Verbose(Exception exception, string messageTemplate)
    {
        Write("Verbose", messageTemplate + " " + exception);
    }

    public void Verbose(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Verbose", messageTemplate + " " + exception, propertyValue);
    }

    public void Verbose(string messageTemplate, object first)
    {
        Write("Verbose", messageTemplate, first);
    }

    public void Verbose(string messageTemplate, object first, object second)
    {
        Write("Verbose", messageTemplate, first, second);
    }

    public void Verbose(string messageTemplate, object first, object second, object third)
    {
        Write("Verbose", messageTemplate, first, second, third);
    }

    public void Fatal(string messageTemplate)
    {
        Write("Fatal", messageTemplate);
    }

    public void Fatal(string messageTemplate, params object[] propertyValue)
    {
        Write("Fatal", messageTemplate, propertyValue);
    }

    public void Fatal(Exception exception, string messageTemplate)
    {
        Write("Fatal", messageTemplate + " " + exception);
    }

    public void Fatal(Exception exception, string messageTemplate, params object[] propertyValue)
    {
        Write("Fatal", messageTemplate + " " + exception, propertyValue);
    }

    public void Fatal(string messageTemplate, object first)
    {
        Write("Fatal", messageTemplate, first);
    }

    public void Fatal(string messageTemplate, object first, object second)
    {
        Write("Fatal", messageTemplate, first, second);
    }

    public void Fatal(string messageTemplate, object first, object second, object third)
    {
        Write("Fatal", messageTemplate, first, second, third);
    }
}
