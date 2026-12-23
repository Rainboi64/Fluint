using Fluint.Layer.Jobs;

namespace Fluint.Implementation.Threading.Tests;

public class JobManagerTests
{
    [Fact]
    public void StopAll_WhileABackgroundJobIsStillRunning_DoesNotThrow()
    {
        var packet = TestPacket.Create(typeof(EndlessJob));
        var job = packet.GetInstances<EndlessJob>().Single();
        var manager = packet.CreateScoped<IJobManager>();

        manager.Invoke(JobSchedule.Background, new JobArgs());
        Assert.True(job.Started.Wait(TimeSpan.FromSeconds(10)), "The job did not start.");

        try
        {
            // Used to throw InvalidOperationException: a running Task cannot be disposed.
            manager.StopAll();
            manager.StopAll();
        }
        finally
        {
            job.Release.Set();
        }
    }
}
