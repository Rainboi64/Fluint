# Lambda System Upgrade Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Upgrade the lambda system with O(1) command lookup, `$variable` substitution backed by `ILambdaMemory`, a `let` command for storing results, a `|` pipe operator for chaining commands, and a `script` command for executing lambda script files.

**Architecture:** `LambdaParser` becomes the single authoritative execution engine — it holds a dictionary of commands, resolves `$variables`, handles pipe chains, and owns the `ILambdaMemory` singleton. `LambdaListener` becomes a thin REPL shell that delegates all execution to `LambdaParser`. New lambdas (`let`, `script`) are discovered via the module system like any other command.

**Tech Stack:** C# 10, .NET 6, xUnit, Fluint module/DI system (`ModulePacket`), `Fluint.Layer.SDK` interfaces.

---

## File Map

| Action | Path | Purpose |
|--------|------|---------|
| Modify | `src/Fluint.Layer/SDK/LambdaStatus.cs` | Add `Skipped` value |
| Modify | `src/Fluint.Layer/SDK/ILambdaParser.cs` | Add `Execute(string rawInput)` method |
| Modify | `src/Fluint.SDK.Base/LambdaParser.cs` | Dictionary lookup, `$var` substitution, pipe chaining, inject memory |
| Modify | `src/Fluint.SDK.Base/LambdaListener.cs` | Remove unused field, delegate to `Execute` |
| Create | `src/Fluint.SDK.Lambdas.Base/Let.cs` | `let varname command [args]` — store result in memory |
| Create | `src/Fluint.SDK.Lambdas.Base/Script.cs` | `script path` — execute a `.flscript` file line-by-line |
| Create | `tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs` | Unit tests for new parser behavior |
| Create | `tests/Fluint.SDK.Lambda.Tests/Fluint.SDK.Lambda.Tests.csproj` | Test project |

---

## Task 1: Add `LambdaStatus.Skipped` and clean up `LambdaListener`

**Files:**
- Modify: `src/Fluint.Layer/SDK/LambdaStatus.cs`
- Modify: `src/Fluint.SDK.Base/LambdaListener.cs`

- [ ] **Step 1: Add `Skipped` to `LambdaStatus`**

Open `src/Fluint.Layer/SDK/LambdaStatus.cs`. Current content:
```csharp
public enum LambdaStatus
{
    Unknown,
    Success,
    Failure
}
```

Replace with:
```csharp
public enum LambdaStatus
{
    Unknown,
    Success,
    Failure,
    Skipped   // used for comments and no-op inputs, distinct from Unknown
}
```

- [ ] **Step 2: Add `LambdaObject.Skipped` static property**

Open `src/Fluint.Layer/SDK/LambdaObject.cs`. Add after the existing static properties:
```csharp
public static LambdaObject Skipped => new(LambdaStatus.Skipped);
```

- [ ] **Step 3: Remove unused `lambdas` variable from `LambdaListener`**

Open `src/Fluint.SDK.Base/LambdaListener.cs`. The constructor currently contains:
```csharp
public LambdaListener(ModulePacket packet)
{
    var lambdas = packet.GetInstances().OfType<ILambda>().ToList();  // never used
    _lambdaParser = packet.CreateScoped<ILambdaParser>();
    ...
}
```

Remove the unused line:
```csharp
public LambdaListener(ModulePacket packet)
{
    _lambdaParser = packet.CreateScoped<ILambdaParser>();
    _configurationManager = packet.GetSingleton<IConfigurationManager>();
    _sdkHistory = _configurationManager.Get<SDKHistory>();
    _promptConfiguration = _configurationManager.Get<PromptConfiguration>();
    _prompt = _promptConfiguration.DefaultPrompt;
}
```

- [ ] **Step 4: Build and verify clean**

```bash
cd /Users/yaman/Developer/Fluint
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup" 2>&1 | tail -5
```
Expected: `Build succeeded.`

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Layer/SDK/LambdaStatus.cs \
        src/Fluint.Layer/SDK/LambdaObject.cs \
        src/Fluint.SDK.Base/LambdaListener.cs
git commit -m "refactor: add LambdaStatus.Skipped, remove unused lambdas variable"
```

---

## Task 2: Create test project

**Files:**
- Create: `tests/Fluint.SDK.Lambda.Tests/Fluint.SDK.Lambda.Tests.csproj`
- Create: `tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs`

- [ ] **Step 1: Create the test project file**

Create `tests/Fluint.SDK.Lambda.Tests/Fluint.SDK.Lambda.Tests.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net6.0</TargetFramework>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.3.2" />
    <PackageReference Include="xunit" Version="2.4.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.4.5">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\Fluint.SDK.Base\Fluint.SDK.Base.csproj" />
    <ProjectReference Include="..\..\src\Fluint.Layer\Fluint.Layer.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Add test project to solution**

```bash
cd /Users/yaman/Developer/Fluint
~/.dotnet/dotnet sln add tests/Fluint.SDK.Lambda.Tests/Fluint.SDK.Lambda.Tests.csproj
```

- [ ] **Step 3: Create the test file with a helper**

`LambdaParser` takes `ModulePacket` which requires the full DI system. Add an `internal` seam constructor to `LambdaParser` for testing — do this now so tests can use it.

Open `src/Fluint.SDK.Base/LambdaParser.cs`. After the existing constructor, add:
```csharp
// For unit testing only
internal LambdaParser(IEnumerable<ILambda> commands, ILambdaMemory memory)
{
    _memory = memory;
    _commands = commands.ToDictionary(c => c.Command.ToLower(), c => c);
}
```

(The `_memory` field and dictionary will be added in Task 3. Add the constructor now, compilation will fail until Task 3 is done — that's expected.)

- [ ] **Step 4: Write the first failing test**

Create `tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs`:
```csharp
using Fluint.Layer.SDK;
using Fluint.SDK.Base;
using Xunit;

namespace Fluint.SDK.Lambda.Tests;

public class LambdaParserTests
{
    private static LambdaMemory Memory() => new LambdaMemory();

    private sealed class EchoLambda : ILambda
    {
        public string Command => "echo";
        public LambdaObject Run(string[] args) =>
            new LambdaObject(string.Join(" ", args));
    }

    private static LambdaParser Parser(ILambdaMemory? memory = null, params ILambda[] extras)
    {
        var lambdas = new List<ILambda> { new EchoLambda() };
        lambdas.AddRange(extras);
        return new LambdaParser(lambdas, memory ?? Memory());
    }

    [Fact]
    public void Parse_KnownCommand_ReturnsSuccess()
    {
        var parser = Parser();
        var result = parser.Parse("echo", new[] { "hello" });
        Assert.Equal(LambdaStatus.Success, result.Status);
        Assert.Equal("hello", result.Data);
    }

    [Fact]
    public void Parse_UnknownCommand_ReturnsFailure()
    {
        var parser = Parser();
        var result = parser.Parse("nope", Array.Empty<string>());
        Assert.Equal(LambdaStatus.Failure, result.Status);
    }

    [Fact]
    public void Parse_Comment_ReturnsSkipped()
    {
        var parser = Parser();
        var result = parser.Parse("#comment", Array.Empty<string>());
        Assert.Equal(LambdaStatus.Skipped, result.Status);
    }
}
```

- [ ] **Step 5: Run the tests — expect compile failure (seam constructor not wired yet)**

```bash
cd /Users/yaman/Developer/Fluint
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ 2>&1 | tail -10
```
Expected: compile errors about `_memory` and dictionary. That's correct — continue to Task 3.

---

## Task 3: Dictionary lookup + `ILambdaMemory` injection + `$variable` substitution

**Files:**
- Modify: `src/Fluint.Layer/SDK/ILambdaParser.cs`
- Modify: `src/Fluint.SDK.Base/LambdaParser.cs`

- [ ] **Step 1: Add `Execute(string rawInput)` to `ILambdaParser`**

Open `src/Fluint.Layer/SDK/ILambdaParser.cs`. Replace entirely:
```csharp
namespace Fluint.Layer.SDK;

[Initialization(InitializationMethod.Scoped)]
public interface ILambdaParser : IModule
{
    void Add(ILambda command);
    LambdaObject Parse(string command, string[] args);
    // Handles $var substitution and | piping from a raw input string
    LambdaObject Execute(string rawInput);
}
```

- [ ] **Step 2: Rewrite `LambdaParser` with dictionary, memory, and `$var` substitution**

Replace `src/Fluint.SDK.Base/LambdaParser.cs` entirely:
```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Base;

public class LambdaParser : ILambdaParser
{
    private readonly Dictionary<string, ILambda> _commands;
    private readonly ILambdaMemory _memory;

    public LambdaParser(ModulePacket packet)
    {
        _memory = packet.GetSingleton<ILambdaMemory>();
        _commands = packet.GetInstances()
            .OfType<ILambda>()
            .ToDictionary(c => c.Command.ToLower(), c => c);
    }

    // For unit testing
    internal LambdaParser(IEnumerable<ILambda> commands, ILambdaMemory memory)
    {
        _memory = memory;
        _commands = commands.ToDictionary(c => c.Command.ToLower(), c => c);
    }

    public LambdaObject Execute(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
            return LambdaObject.Skipped;

        // Pipe: split on " | " and chain results left to right
        var segments = rawInput.Split(" | ", StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > 1)
        {
            LambdaObject result = LambdaObject.Success;
            foreach (var segment in segments)
            {
                var (cmd, args) = SplitInput(segment.Trim());
                // Append previous result data as a trailing arg when available
                var fullArgs = result.Data is not null
                    ? args.Append(result.Data.ToString()).ToArray()
                    : args;
                result = Parse(cmd.ToLower(), fullArgs);
                if (result.Status == LambdaStatus.Failure)
                    return result;
            }
            return result;
        }

        var (command, arguments) = SplitInput(rawInput.Trim());
        return Parse(command.ToLower(), arguments);
    }

    public LambdaObject Parse(string command, string[] args)
    {
        if (command.StartsWith("#"))
            return LambdaObject.Skipped;

        var resolvedArgs = SubstituteVariables(args);

        if (_commands.TryGetValue(command, out var lambda))
        {
            try
            {
                return lambda.Run(resolvedArgs);
            }
            catch (Exception e)
            {
                return LambdaObject.Error($"[{e.GetType().Name}] {e.Message}");
            }
        }

        return command switch
        {
            "help" => Help(resolvedArgs.FirstOrDefault()),
            "list" => List(),
            _ => LambdaObject.Error($"Lambda '{command}' not found")
        };
    }

    public void Add(ILambda command)
    {
        _commands[command.Command.ToLower()] = command;
    }

    private string[] SubstituteVariables(string[] args)
    {
        return args.Select(arg =>
        {
            if (!arg.StartsWith("$"))
                return arg;
            var key = arg[1..];
            try { return _memory.Get(key)?.ToString() ?? arg; }
            catch { return arg; }
        }).ToArray();
    }

    // Reuse LambdaListener's quote-aware split logic here
    private static (string command, string[] args) SplitInput(string input)
    {
        var inQuotes = false;
        var segments = Split(input, c =>
            {
                if (c == '"') inQuotes = !inQuotes;
                return !inQuotes && c == ' ';
            })
            .Select(s => TrimMatchingQuotes(s.Trim(), '"'))
            .Where(s => !string.IsNullOrEmpty(s))
            .ToArray();

        var command = segments.FirstOrDefault() ?? string.Empty;
        var args = segments.Skip(1).ToArray();
        return (command, args);
    }

    private LambdaObject List()
    {
        var table = new ConsoleTable();
        table.AddColumn(new[] { "Command", "Name", "Description" });
        foreach (var (key, lambda) in _commands)
        {
            var attr = lambda.GetType()
                .GetCustomAttributes(false)
                .OfType<ModuleAttribute>()
                .FirstOrDefault();
            table.AddRow($"'{key}'", attr?.ModuleName, attr?.Description);
        }
        Console.WriteLine($"\n{table.ToMarkDownString()}");
        return LambdaObject.Success;
    }

    private LambdaObject Help(string? commandName)
    {
        if (commandName is null)
            return LambdaObject.Error("help requires a command name as argument");

        if (!_commands.TryGetValue(commandName.ToLower(), out var lambda))
            return LambdaObject.Error($"Lambda '{commandName}' not found");

        var attr = lambda.GetType()
            .GetCustomAttributes(typeof(ModuleAttribute), false)
            .FirstOrDefault() as ModuleAttribute;

        if (attr?.Help is null)
            return LambdaObject.Error($"Lambda '{commandName}' has no help text");

        Console.WriteLine(attr.Help);
        return LambdaObject.Success;
    }

    private static IEnumerable<string> Split(string str, Func<char, bool> controller)
    {
        var nextPiece = 0;
        for (var c = 0; c < str.Length; c++)
        {
            if (!controller(str[c])) continue;
            yield return str.Substring(nextPiece, c - nextPiece);
            nextPiece = c + 1;
        }
        yield return str[nextPiece..];
    }

    private static string TrimMatchingQuotes(string input, char quote)
    {
        if (input.Length >= 2 && input[0] == quote && input[^1] == quote)
            return input.Substring(1, input.Length - 2);
        return input;
    }
}
```

- [ ] **Step 3: Update `LambdaListener` to use `Execute` and remove duplicate parse logic**

Replace `src/Fluint.SDK.Base/LambdaListener.cs` `Call` and `Execute` methods:
```csharp
public void Execute(string command)
{
    if (string.IsNullOrWhiteSpace(command))
        return;
    _lambdaParser.Execute(command);
}

private void Call(string input)
{
    if (string.IsNullOrWhiteSpace(input))
    {
        Console.WriteLine();
        return;
    }

    var timer = new Stopwatch();
    timer.Start();

    Console.WriteLine();
    var response = _lambdaParser.Execute(input);

    timer.Stop();

    var lambdaColor = response.Status switch
    {
        LambdaStatus.Success => "green",
        LambdaStatus.Failure => "red",
        LambdaStatus.Skipped => "yellow",
        _ => "yellow"
    };

    _prompt = string.Format(_promptConfiguration.Prompt, lambdaColor, timer.ElapsedMilliseconds / 1000f);

    if (response.Data is null)
        return;

    if (response.Data is string text)
    {
        ConsoleHelper.WriteEmbeddedColorLine(text);
        return;
    }

    var json = JsonConvert.SerializeObject(response.Data);
    ConsoleHelper.WriteEmbeddedColorLine(ColorizeJson(json));
}
```

Also remove the duplicate `Parse` and `SplitInput` helpers from `LambdaListener` since they now live in `LambdaParser`. Keep the `Parse(string input)` method on `ILambdaListener` delegating to the parser:
```csharp
public (string command, string[] arguments) Parse(string input)
{
    // Kept for ILambdaListener compatibility; prefer Execute(rawInput) for new code
    var inQuotes = false;
    var segments = Split(input, c =>
        {
            if (c == '\"') inQuotes = !inQuotes;
            return !inQuotes && c == ' ';
        })
        .Select(arg => TrimMatchingQuotes(arg.Trim(), '\"'))
        .Where(arg => !string.IsNullOrEmpty(arg));
    var arr = segments.ToArray();
    return (arr.FirstOrDefault() ?? string.Empty, arr.Skip(1).ToArray());
}
```

- [ ] **Step 4: Run tests — expect 3 passing**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | tail -15
```
Expected:
```
Passed: LambdaParserTests.Parse_KnownCommand_ReturnsSuccess
Passed: LambdaParserTests.Parse_UnknownCommand_ReturnsFailure
Passed: LambdaParserTests.Parse_Comment_ReturnsSkipped
```

- [ ] **Step 5: Add `$variable` substitution tests**

Add to `LambdaParserTests.cs`:
```csharp
[Fact]
public void Execute_SubstitutesVariableInArgs()
{
    var memory = Memory();
    memory.Add("target", "world");
    var parser = Parser(memory);

    var result = parser.Execute("echo $target");

    Assert.Equal(LambdaStatus.Success, result.Status);
    Assert.Equal("world", result.Data);
}

[Fact]
public void Execute_UnknownVariable_LeavesTokenUnchanged()
{
    var parser = Parser();
    var result = parser.Execute("echo $notset");
    Assert.Equal("$notset", result.Data);
}
```

- [ ] **Step 6: Run tests — expect 5 passing**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | tail -15
```
Expected: 5 passed.

- [ ] **Step 7: Build full solution**

```bash
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup" 2>&1 | tail -5
```
Expected: `Build succeeded.`

- [ ] **Step 8: Commit**

```bash
git add src/Fluint.Layer/SDK/ILambdaParser.cs \
        src/Fluint.SDK.Base/LambdaParser.cs \
        src/Fluint.SDK.Base/LambdaListener.cs \
        tests/Fluint.SDK.Lambda.Tests/
git commit -m "feat: dictionary lookup, ILambdaMemory injection, \$variable substitution"
```

---

## Task 4: `let` lambda

**Files:**
- Create: `src/Fluint.SDK.Lambdas.Base/Let.cs`

`let varname command [args...]` runs the given command with args and stores the result data in memory under `varname`.

Example: `let myfile echo hello` → memory["myfile"] = "hello"

- [ ] **Step 1: Add test for `let`**

Add to `LambdaParserTests.cs`:
```csharp
private sealed class LetLambda : ILambda
{
    private readonly ILambdaParser _parser;
    private readonly ILambdaMemory _memory;

    public LetLambda(ILambdaParser parser, ILambdaMemory memory)
    {
        _parser = parser;
        _memory = memory;
    }

    public string Command => "let";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 2)
            return LambdaObject.Error("usage: let <varname> <command> [args...]");
        var varName = args[0];
        var command = args[1].ToLower();
        var rest = args.Skip(2).ToArray();
        var result = _parser.Parse(command, rest);
        if (result.Data is not null)
            _memory.Add(varName, result.Data);
        return result;
    }
}

[Fact]
public void Let_StoresResultInMemory()
{
    var memory = Memory();
    var parser = Parser(memory);
    var letLambda = new LetLambda(parser, memory);
    var parserWithLet = new LambdaParser(new ILambda[] { new EchoLambda(), letLambda }, memory);

    var result = parserWithLet.Execute("let greeting echo hello");

    Assert.Equal(LambdaStatus.Success, result.Status);
    Assert.Equal("hello", memory.Get("greeting"));
}

[Fact]
public void Let_StoredVariable_IsSubstitutedInNextCommand()
{
    var memory = Memory();
    var parser = Parser(memory);
    var letLambda = new LetLambda(parser, memory);
    var parserWithLet = new LambdaParser(new ILambda[] { new EchoLambda(), letLambda }, memory);

    parserWithLet.Execute("let msg echo world");
    var result = parserWithLet.Execute("echo $msg");

    Assert.Equal("world", result.Data);
}
```

- [ ] **Step 2: Run tests — expect 2 new failures**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | grep -E "Passed|Failed"
```
Expected: 5 passed, 2 failed (`Let_*`).

- [ ] **Step 3: Create `Let.cs`**

Create `src/Fluint.SDK.Lambdas.Base/Let.cs`:
```csharp
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

public class Let : ILambda
{
    private readonly ILambdaParser _parser;
    private readonly ILambdaMemory _memory;

    public Let(ModulePacket packet)
    {
        _parser = packet.CreateScoped<ILambdaParser>();
        _memory = packet.GetSingleton<ILambdaMemory>();
    }

    public string Command => "let";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 2)
            return LambdaObject.Error("usage: let <varname> <command> [args...]");

        var varName = args[0];
        var command = args[1].ToLower();
        var rest = args.Skip(2).ToArray();

        var result = _parser.Parse(command, rest);
        if (result.Data is not null)
            _memory.Add(varName, result.Data);

        return result;
    }
}
```

- [ ] **Step 4: Run tests — expect 7 passing**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | tail -15
```
Expected: 7 passed.

- [ ] **Step 5: Build full solution**

```bash
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup" 2>&1 | tail -5
```
Expected: `Build succeeded.`

- [ ] **Step 6: Commit**

```bash
git add src/Fluint.SDK.Lambdas.Base/Let.cs \
        tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs
git commit -m "feat: add let lambda for storing command results in memory"
```

---

## Task 5: Pipe operator `|`

The pipe chain is already implemented in `LambdaParser.Execute` from Task 3. This task adds tests to verify it works end-to-end, and adds a `store` lambda so pipes can save their final result.

**Files:**
- Modify: `tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs`
- Create: `src/Fluint.SDK.Lambdas.Base/Store.cs`

- [ ] **Step 1: Add pipe tests**

Add to `LambdaParserTests.cs`:
```csharp
private sealed class UpperLambda : ILambda
{
    public string Command => "upper";
    public LambdaObject Run(string[] args) =>
        new LambdaObject(string.Join(" ", args).ToUpper());
}

[Fact]
public void Pipe_PassesResultToNextCommand()
{
    var parser = new LambdaParser(
        new ILambda[] { new EchoLambda(), new UpperLambda() },
        Memory());

    var result = parser.Execute("echo hello | upper");

    Assert.Equal(LambdaStatus.Success, result.Status);
    Assert.Equal("HELLO", result.Data);
}

[Fact]
public void Pipe_StopsOnFirstFailure()
{
    var parser = new LambdaParser(
        new ILambda[] { new EchoLambda(), new UpperLambda() },
        Memory());

    var result = parser.Execute("nope | upper");

    Assert.Equal(LambdaStatus.Failure, result.Status);
}

[Fact]
public void Pipe_ThreeStages_ChainsProperly()
{
    var memory = Memory();
    var letLambda = new LetLambda(
        new LambdaParser(new ILambda[] { new EchoLambda() }, memory),
        memory);
    var parser = new LambdaParser(
        new ILambda[] { new EchoLambda(), new UpperLambda(), letLambda },
        memory);

    var result = parser.Execute("echo hello | upper | let result echo");

    // "let result echo HELLO" → memory["result"] = "HELLO"
    Assert.Equal("HELLO", memory.Get("result").ToString());
}
```

- [ ] **Step 2: Run tests — expect 3 new passing (pipe was already implemented)**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | tail -15
```
Expected: 10 passed.

- [ ] **Step 3: Create `Store.cs` lambda**

`store varname` — reads the last piped value (trailing arg) and saves it to memory. Useful at the end of a pipe chain without needing `let`.

Create `src/Fluint.SDK.Lambdas.Base/Store.cs`:
```csharp
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

public class Store : ILambda
{
    private readonly ILambdaMemory _memory;

    public Store(ModulePacket packet)
    {
        _memory = packet.GetSingleton<ILambdaMemory>();
    }

    public string Command => "store";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 2)
            return LambdaObject.Error("usage: store <varname> <value> (or pipe into store <varname>)");

        var varName = args[0];
        var value = string.Join(" ", args[1..]);
        _memory.Add(varName, value);

        return new LambdaObject(value);
    }
}
```

Usage: `echo hello world | store greeting` → memory["greeting"] = "hello world"

- [ ] **Step 4: Build full solution**

```bash
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup" 2>&1 | tail -5
```
Expected: `Build succeeded.`

- [ ] **Step 5: Commit**

```bash
git add tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs \
        src/Fluint.SDK.Lambdas.Base/Store.cs
git commit -m "feat: add pipe operator tests and store lambda"
```

---

## Task 6: `script` lambda

`script path/to/file.flscript` — reads a text file and executes each non-blank, non-comment line as a lambda command, with pipe and variable support.

Example `.flscript`:
```
# load a model and store its path
echo /models/box.obj | store model_path
let name echo box
rebuild base
```

**Files:**
- Create: `src/Fluint.SDK.Lambdas.Base/Script.cs`
- Modify: `tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs`

- [ ] **Step 1: Add script test**

Add to `LambdaParserTests.cs`:
```csharp
[Fact]
public void Execute_MultilineScript_RunsEachLine()
{
    var memory = Memory();
    var parser = new LambdaParser(
        new ILambda[] { new EchoLambda(), new UpperLambda() },
        memory);

    // Simulate what Script does: execute each line
    var lines = new[]
    {
        "# this is a comment",
        "echo first | upper | echo",
        "",
        "echo second"
    };

    LambdaObject last = LambdaObject.Skipped;
    foreach (var line in lines)
        last = parser.Execute(line);

    Assert.Equal(LambdaStatus.Success, last.Status);
    Assert.Equal("second", last.Data);
}
```

- [ ] **Step 2: Run test — expect it passes (logic is already in Execute)**

```bash
~/.dotnet/dotnet test tests/Fluint.SDK.Lambda.Tests/ -v 2>&1 | tail -15
```
Expected: 11 passed.

- [ ] **Step 3: Create `Script.cs`**

Create `src/Fluint.SDK.Lambdas.Base/Script.cs`:
```csharp
using System;
using System.IO;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

public class Script : ILambda
{
    private readonly ILambdaParser _parser;

    public Script(ModulePacket packet)
    {
        _parser = packet.CreateScoped<ILambdaParser>();
    }

    public string Command => "script";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: script <path>");

        var path = args[0];
        if (!File.Exists(path))
            return LambdaObject.Error($"Script file not found: {path}");

        var lines = File.ReadAllLines(path);
        LambdaObject last = LambdaObject.Skipped;
        var lineNumber = 0;

        foreach (var line in lines)
        {
            lineNumber++;
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#"))
                continue;

            last = _parser.Execute(trimmed);
            if (last.Status == LambdaStatus.Failure)
                return LambdaObject.Error($"Script failed at line {lineNumber}: {last.Data}");
        }

        return last;
    }
}
```

- [ ] **Step 4: Build full solution**

```bash
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup" 2>&1 | tail -5
```
Expected: `Build succeeded.`

- [ ] **Step 5: Run all tests**

```bash
~/.dotnet/dotnet test tests/ -v 2>&1 | grep -E "Passed|Failed|Error"
```
Expected: all pass.

- [ ] **Step 6: Commit**

```bash
git add src/Fluint.SDK.Lambdas.Base/Script.cs \
        tests/Fluint.SDK.Lambda.Tests/LambdaParserTests.cs
git commit -m "feat: add script lambda for executing .flscript files"
```

---

## Out of scope (follow-up work)

- JSON syntax highlighting in `ColorizeJson` (existing TODO)
- `Repeat.cs` — verify it uses `ILambdaParser.Execute` not the old path
- `Async.cs` — same check; it creates its own `ILambdaParser` which is fine since it gets a fresh scoped instance with the same module registry
- Conditional branching (`if result == x then ...`) — warrants its own plan
