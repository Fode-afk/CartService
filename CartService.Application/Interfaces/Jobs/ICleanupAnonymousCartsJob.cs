namespace CartService.Application.Interfaces.Jobs;

public interface ICleanupAnonymousCartsJob
{
    Task Execute(CancellationToken cancellationToken = default);
}