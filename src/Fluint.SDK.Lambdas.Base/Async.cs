using System;
using System.Linq;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

// Only starts a thread. The command it runs is marshalled by the parser like any other.
[LambdaThread(LambdaThread.Caller)]
public class Async : ILambda
{
    private readonly ModulePacket _packet;

    public Async(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "async";

    public LambdaObject Run(string[] args)
    {
        // Checked here, where an error can be returned. Inside the thread below nobody is listening:
        // an exception that escapes a thread's entry method ends the whole process.
        if (args.Length < 1)
        {
            return LambdaObject.Error("usage: async <command> [arguments]");
        }

        var parser = _packet.CreateScoped<ILambdaParser>();
        var logger = _packet.GetSingleton<ILogger>();

        var command = args[0];
        var arguments = args.Skip(1).ToArray();

        var thread = new Thread(() =>
        {
            try
            {
                var result = parser.Parse(command, arguments);

                if (result.Status == LambdaStatus.Failure)
                {
                    logger.Error("[{0}] '{1}' failed: {2}", "Async", command, result.Data);
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "[{0}] '{1}' threw", "Async", command);
            }
        })
        {
            // A background thread does not keep the process alive after the window closes.
            IsBackground = true,
            Name = $"async {command}"
        };

        thread.Start();

        return LambdaObject.Success;
    }
}