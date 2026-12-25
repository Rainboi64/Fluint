using System.Collections.Concurrent;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Jobs;
using Fluint.Layer.Commands;
using Fluint.Layer.Threading;
using Fluint.SDK.Base;
using Fluint.Tasks.Base;

namespace Fluint.Implementation.Threading.Tests;

internal static class TestPacket
{
    /// <summary>
    ///     A module packet with the real dispatcher, parser and listener, and the given commands and jobs.
    /// </summary>
    public static ModulePacket Create(params Type[] instanced)
    {
        var modules = new ModuleCollection();

        modules.MapTransient(typeof(ICommandRunner), typeof(CommandRunner));
        modules.MapSingleton(typeof(ICommandRegistry), typeof(CommandRegistry));
        modules.MapSingleton(typeof(ICommandGateway), typeof(CommandGateway));
        modules.MapSingleton(typeof(ICommandAccessPolicy), typeof(CommandAccessPolicy));
        modules.AddInstance<ICommandAuditLog>(new RecordingAuditLog());
        modules.MapTransient(typeof(ICommandConsole), typeof(CommandConsole));
        modules.MapTransient(typeof(IJobManager), typeof(JobManager));

        modules.MapSingleton(typeof(IMainThreadDispatcher), typeof(MainThreadDispatcher));
        modules.MapSingleton(typeof(ILogger), typeof(RecordingLogger));
        modules.MapSingleton(typeof(IConfigurationManager), typeof(InMemoryConfigurationManager));

        // 'help' and 'list' live beside the runner, so they are always there.
        modules.AddInstanced(typeof(HelpCommand));
        modules.AddInstanced(typeof(ListCommand));

        foreach (var type in instanced)
        {
            modules.AddInstanced(type);
        }

        return modules.GenerateModulePacket(null);
    }
}

public class InMemoryConfigurationManager : IConfigurationManager
{
    private readonly ConcurrentDictionary<Type, IConfiguration> _configurations = new();

    public T Get<T>() where T : IConfiguration
    {
        return (T)_configurations.GetOrAdd(typeof(T), type => (IConfiguration)Activator.CreateInstance(type));
    }

    public void Add(IConfiguration configuration)
    {
        _configurations[configuration.GetType()] = configuration;
    }

    public void Save()
    {
    }

    public bool Contains<T>() where T : IConfiguration
    {
        return _configurations.ContainsKey(typeof(T));
    }
}

/// <summary>
///     Keeps the error messages it is given, and lets a test wait for one.
/// </summary>
public class RecordingLogger : ILogger
{
    public ConcurrentQueue<string> Errors
    {
        get;
    } = new();

    public SemaphoreSlim ErrorLogged
    {
        get;
    } = new(0);

    public ConcurrentQueue<string> Warnings
    {
        get;
    } = new();

    private void RecordError(string messageTemplate, params object[] values)
    {
        Errors.Enqueue($"{messageTemplate} | {string.Join(", ", values)}");
        ErrorLogged.Release();
    }

    public void Error(string messageTemplate) => RecordError(messageTemplate);
    public void Error(string messageTemplate, params object[] propertyValue) => RecordError(messageTemplate, propertyValue);
    public void Error(Exception exception, string messageTemplate) => RecordError(messageTemplate, exception);
    public void Error(Exception exception, string messageTemplate, params object[] propertyValue) => RecordError(messageTemplate, [exception, ..propertyValue]);
    public void Error(string messageTemplate, object first) => RecordError(messageTemplate, first);
    public void Error(string messageTemplate, object first, object second) => RecordError(messageTemplate, first, second);
    public void Error(string messageTemplate, object first, object second, object third) => RecordError(messageTemplate, first, second, third);

    public void Information(string messageTemplate) { }
    public void Information(string messageTemplate, params object[] propertyValue) { }
    public void Information(string messageTemplate, object first) { }
    public void Information(string messageTemplate, object first, object second) { }
    public void Information(string messageTemplate, object first, object second, object third) { }
    public void Information(Exception exception, string messageTemplate) { }
    public void Information(Exception exception, string messageTemplate, params object[] propertyValue) { }
    public void Debug(string messageTemplate) { }
    public void Debug(string messageTemplate, params object[] propertyValue) { }
    public void Debug(Exception exception, string messageTemplate) { }
    public void Debug(Exception exception, string messageTemplate, params object[] propertyValue) { }
    public void Warning(string messageTemplate) { }
    public void Warning(string messageTemplate, params object[] propertyValue) { }
    public void Warning(Exception exception, string messageTemplate) { }
    public void Warning(Exception exception, string messageTemplate, params object[] propertyValue) { }
    public void Warning(string messageTemplate, object first) { }
    public void Warning(string messageTemplate, object first, object second) => Warnings.Enqueue($"{messageTemplate} | {first}, {second}");
    public void Warning(string messageTemplate, object first, object second, object third) => Warnings.Enqueue($"{messageTemplate} | {first}, {second}, {third}");
    public void Verbose(string messageTemplate) { }
    public void Verbose(string messageTemplate, params object[] propertyValue) { }
    public void Verbose(Exception exception, string messageTemplate) { }
    public void Verbose(Exception exception, string messageTemplate, params object[] propertyValue) { }
    public void Verbose(string messageTemplate, object first) { }
    public void Verbose(string messageTemplate, object first, object second) { }
    public void Verbose(string messageTemplate, object first, object second, object third) { }
    public void Fatal(string messageTemplate) { }
    public void Fatal(string messageTemplate, params object[] propertyValue) { }
    public void Fatal(Exception exception, string messageTemplate) { }
    public void Fatal(Exception exception, string messageTemplate, params object[] propertyValue) { }
    public void Fatal(string messageTemplate, object first) { }
    public void Fatal(string messageTemplate, object first, object second) { }
    public void Fatal(string messageTemplate, object first, object second, object third) { }
}

/// <summary>
///     Keeps the audit entries in memory, so the tests write no file.
/// </summary>
public class RecordingAuditLog : ICommandAuditLog
{
    public ConcurrentQueue<CommandAuditEntry> Entries
    {
        get;
    } = new();

    public void Record(CommandAuditEntry entry)
    {
        Entries.Enqueue(entry);
    }
}

/// <summary>
///     A command with no attribute: it must run on the main thread. Returns the id of the thread it ran on.
/// </summary>
[Command("whereami", "Returns the id of the thread it ran on.", Access = CommandAccess.Read)]
public class WhereAmI : Command<WhereAmI.Arguments>
{
    public sealed class Arguments
    {
        [Parameter("Ignored. Only here so the command can be called with something after its name.", Rest = true)]
        public string Note
        {
            get;
            init;
        }
    }

    public SemaphoreSlim Ran
    {
        get;
    } = new(0);

    public int LastThreadId
    {
        get;
        private set;
    }

    public CommandCaller LastCaller
    {
        get;
        private set;
    }

    public override CommandResult Run(Arguments arguments)
    {
        LastThreadId = Environment.CurrentManagedThreadId;
        LastCaller = Context.Caller;
        Ran.Release();

        return CommandResult.Ok(LastThreadId);
    }
}

/// <summary>
///     A command that opted out of the main thread, as 'sleep' and 'listen' do.
/// </summary>
[Command("whereami-caller", "Returns the id of the thread it ran on.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class WhereAmIOnCaller : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        return CommandResult.Ok(Environment.CurrentManagedThreadId);
    }
}

[Command("boom", "Always throws.")]
public class Boom : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        throw new InvalidOperationException("boom");
    }
}

[Command("nothing", "Returns null instead of a result.")]
public class ReturnsNothing : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        return null;
    }
}

/// <summary>
///     A background job that runs until the test lets it go, like a server loop.
/// </summary>
public class EndlessJob : IJob
{
    public ManualResetEventSlim Started
    {
        get;
    } = new(false);

    public ManualResetEventSlim Release
    {
        get;
    } = new(false);

    public JobSchedule Schedule => JobSchedule.Background;
    public int Priority => 0;

    public void Start(JobArgs args)
    {
        Started.Set();
        Release.Wait(Patient.Limit);
    }
}
