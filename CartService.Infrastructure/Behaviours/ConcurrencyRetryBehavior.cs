using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Results;
using System.Reflection;

namespace CartService.Infrastructure.Behaviours;

internal sealed class ConcurrencyRetryBehavior<TRequest, TResponse>(
    IAppDbContext context,
    ILogger<ConcurrencyRetryBehavior<TRequest, TResponse>> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand
    where TResponse : Result
{
    private const int MaxAttempts = 3;

    private static readonly Func<Error, TResponse> CreateFailure = BuildFailureFactory();

    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await next(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                context.ClearChangeTracker();

                if (attempt == MaxAttempts)
                {
                    logger.LogError(
                        ex,
                        "Concurrency conflict in {Request}: all {MaxAttempts} attempts failed",
                        typeof(TRequest).Name,
                        MaxAttempts);

                    return CreateFailure(CartErrors.Conflict());
                }

                logger.LogWarning(
                    ex,
                    "Concurrency conflict in {Request}, retrying (attempt {Attempt} of {MaxAttempts})",
                    typeof(TRequest).Name,
                    attempt,
                    MaxAttempts);

                await Task.Delay(Random.Shared.Next(10, 50) * attempt, cancellationToken);
            }
        }
    }

    private static Func<Error, TResponse> BuildFailureFactory()
    {
        var conversion = typeof(TResponse).GetMethod(
            "op_Implicit",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
            binder: null,
            types: [typeof(Error)],
            modifiers: null);

        if (conversion is null || conversion.ReturnType != typeof(TResponse))
            throw new InvalidOperationException(
                $"{typeof(TResponse).Name} must declare an implicit conversion from {nameof(Error)} " +
                $"so {nameof(ConcurrencyRetryBehavior<,>)} can return a conflict.");

        return (Func<Error, TResponse>)Delegate.CreateDelegate(typeof(Func<Error, TResponse>), conversion);
    }
}