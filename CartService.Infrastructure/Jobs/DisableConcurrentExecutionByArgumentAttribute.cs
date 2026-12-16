using Hangfire.Common;
using Hangfire.Server;

namespace CartService.Infrastructure.Jobs;

[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableConcurrentExecutionByArgumentAttribute(
    int argumentIndex,
    int timeoutInSeconds) : JobFilterAttribute, IServerFilter
{
    private const string LockKey = "DisableConcurrentExecutionByArgument.Lock";

    public void OnPerforming(PerformingContext context)
    {
        var job = context.BackgroundJob.Job;

        var resource = $"{job.Type.FullName}.{job.Method.Name}:{job.Args[argumentIndex]}";

        context.Items[LockKey] = context.Connection.AcquireDistributedLock(
            resource, TimeSpan.FromSeconds(timeoutInSeconds));
    }

    public void OnPerformed(PerformedContext context)
    {
        if (context.Items.TryGetValue(LockKey, out var held) && held is IDisposable distributedLock)
            distributedLock.Dispose();
    }
}