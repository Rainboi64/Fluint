//
// WorkEventLogger.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     Writes to the log what somebody should know about jobs nobody is watching. The logger may be called from
///     any thread, so unlike an observer that touches the UI this one needs no dispatcher.
/// </summary>
public class WorkEventLogger : IWorkObserver
{
    private readonly ILogger _logger;

    public WorkEventLogger(ModulePacket packet)
    {
        _logger = packet.GetSingleton<ILogger>();
    }

    public void OnWorkEvent(WorkEvent workEvent)
    {
        var item = workEvent.Item;

        switch (workEvent.Kind)
        {
            case WorkEventKind.Failed:
                _logger.Error("[Work] Job {0} ({1}) failed: {2}", item.Id, item.Name, item.Error);
                break;
            case WorkEventKind.Retrying:
                _logger.Warning("[Work] Job {0} ({1}) failed and will be tried again: {2}", item.Id, item.Name,
                    item.Error);
                break;
            case WorkEventKind.Stalled:
                _logger.Warning("[Work] Job {0} ({1}) was running when the program last died", item.Id, item.Name);
                break;
            case WorkEventKind.Interrupted:
                _logger.Warning("[Work] Job {0} ({1}) was interrupted and will run again", item.Id, item.Name);
                break;
            default:
                _logger.Debug("[Work] Job {0} ({1}): {2}", item.Id, item.Name, workEvent.Kind);
                break;
        }
    }
}
