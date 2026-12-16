using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using migApp.Shared.Results;

namespace CartService.FunctionalTests;

internal static class RpcAssertions
{
    public static void ShouldBe(this RpcException ex, StatusCode status, Error error)
    {
        using var _ = new AssertionScope();
        ex.StatusCode.Should().Be(status);
        ex.Status.Detail.Should().Be(error.Code);
        ex.Trailers.GetValue("error-code").Should().Be(error.Code);
    }
}