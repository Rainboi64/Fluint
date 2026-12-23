using System.Collections.Concurrent;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Jobs;
using Fluint.Layer.SDK;
using Fluint.Layer.Threading;
using Fluint.SDK.Base;
using Fluint.Tasks.Base;

namespace Fluint.Implementation.Threading.Tests;

internal static class TestPacket
{
    /// <summary>
    ///     A module packet with the real dispatcher, parser and listener, and the given lambdas and jobs.
    /// </summary>
    public static ModulePacket Create(params Type[] instanced)
    {
        var modules = new ModuleCollection();

        modules.MapTransient(typeof(ILambdaParser), typeof(LambdaParser));
        modules.MapTransient(typeof(ILambdaListener), typeof(LambdaListener));
        modules.MapTransient(typeof(IJobManager), typeof(JobManager));

        modules.MapSingleton(typeof(IMainThreadDispatcher), typeof(MainThreadDispatcher));
        modules.MapSingleton(typeof(ILogger), typeof(RecordingLogger));
        modules.MapSingleton(typeof(IConfigurationManager), typeof(InMemoryConfigurationManager));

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
    public void Warning(string messageTemplate, object first, object second) { }
    public void Warning(string messageTemplate, object first, object second, object third) { }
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
///     A lambda with no attribute: it must run on the main thread. Returns the id of the thread it ran on.
/// </summary>
public class WhereAmI : ILambda
{
    public SemaphoreSlim Ran
    {
        get;
    } = new(0);

    public int LastThreadId
    {
        get;
        private set;
    }

    public string Command => "whereami";

    public LambdaObject Run(string[] args)
    {
        LastThreadId = Environment.CurrentManagedThreadId;
        Ran.Release();

        return new LambdaObject(LastThreadId, LambdaStatus.Success);
    }
}

/// <summary>
///     A lambda that opted out of the main thread, as 'sleep' and 'listen' do.
/// </summary>
[LambdaThread(LambdaThread.Caller)]
public class WhereAmIOnCaller : ILambda
{
    public string Command => "whereami-caller";

    public LambdaObject Run(string[] args)
    {
        return new LambdaObject(Environment.CurrentManagedThreadId, LambdaStatus.Success);
    }
}

public class Boom : ILambda
{
    public string Command => "boom";

    public LambdaObject Run(string[] args)
    {
        throw new InvalidOperationException("boom");
    }
}

public class ReturnsNothing : ILambda
{
    public string Command => "nothing";

    public LambdaObject Run(string[] args)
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
        Release.Wait(TimeSpan.FromSeconds(30));
    }
}
