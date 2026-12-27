//
// FolderDialog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Graphics.API.Common.MacOS;
using Fluint.Layer.Windowing;

namespace Fluint.Graphics.API.Common.Windowing;

/// <summary>On macOS its own panel. On Windows and Linux a small program that comes with the system shows the dialog and prints the folder.</summary>
public sealed class FolderDialog : IFolderDialog, IDisposable
{
    // What to say and where to begin goes to the program beside the script, so that no name of a folder can be read as a part of it.
    private const string Script = """
                                  [Console]::OutputEncoding = [Text.Encoding]::UTF8
                                  Add-Type -AssemblyName System.Windows.Forms
                                  $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
                                  $dialog.Description = $env:FLUINT_MESSAGE
                                  $dialog.SelectedPath = $env:FLUINT_FROM
                                  $above = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true }
                                  if ($dialog.ShowDialog($above) -eq 'OK') { [Console]::Write($dialog.SelectedPath) }
                                  """;

    private readonly Lazy<string?> _linux = new(() => new[] { "zenity", "kdialog" }.FirstOrDefault(IsInstalled));
    private readonly CancellationTokenSource _over = new();

    private Task<string?>? _asked;
    private OpenPanel? _panel;

    public bool IsAvailable => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && _linux.Value != null);

    public Task<string?> ChooseAsync(string message, string? from = null)
    {
        if (_asked is { IsCompleted: false })
        {
            _panel?.Raise();
            return _asked;
        }

        if (OperatingSystem.IsMacOS())
        {
            var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _asked = answer.Task;
            _panel = OpenPanel.Show(message, from, folder =>
            {
                _panel = null;
                answer.TrySetResult(folder);
            });
            return _asked;
        }

        var program = OperatingSystem.IsWindows() ? OnWindows(message, from)
            : _linux.Value is { } name ? OnLinux(name, message, from)
            : throw new InvalidOperationException("This system has no dialog to choose a folder.");
        return _asked = Task.Run(() => AnswerOf(program, _over.Token));
    }

    public void Dispose()
    {
        _panel?.Cancel();
        _over.Cancel();
    }

    private static ProcessStartInfo OnWindows(string message, string? from)
    {
        return new ProcessStartInfo("powershell.exe", ["-NoProfile", "-STA", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))])
        {
            Environment = { ["FLUINT_MESSAGE"] = message, ["FLUINT_FROM"] = from ?? "" }
        };
    }

    private static ProcessStartInfo OnLinux(string program, string message, string? from)
    {
        var folder = from == null ? null : from.TrimEnd('/') + "/";
        return new ProcessStartInfo(program, program == "zenity"
            ? ["--file-selection", "--directory", $"--title={message}", .. folder == null ? Array.Empty<string>() : [$"--filename={folder}"]]
            : ["--title", message, "--getexistingdirectory", folder ?? "."]);
    }

    // No folder is what every one of these programs prints when the person cancels.
    private static async Task<string?> AnswerOf(ProcessStartInfo start, CancellationToken over)
    {
        (start.UseShellExecute, start.CreateNoWindow, start.RedirectStandardOutput, start.StandardOutputEncoding) = (false, true, true, Encoding.UTF8);
        try
        {
            using var process = Process.Start(start)!;
            await using var end = over.Register(() => End(process));
            var folder = (await process.StandardOutput.ReadToEndAsync(over)).TrimEnd('\r', '\n');
            return folder.Length == 0 ? null : folder;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It has ended by itself.
        }
    }

    private static bool IsInstalled(string program)
    {
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(folder => folder.Length > 0 && File.Exists(Path.Combine(folder, program)));
    }
}
