namespace CartService.Application.Interfaces.Jobs;

public interface ICleanupDeletedSnapshotsJob
{
    Task Execute(CancellationToken cancellationToken = default);
}