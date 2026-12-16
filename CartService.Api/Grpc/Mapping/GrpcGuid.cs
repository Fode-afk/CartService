using Grpc.Core;

namespace CartService.Api.Grpc.Mapping;

internal static class GrpcGuid
{
    public static Guid ToGuid(this string value, string field) =>
        Guid.TryParse(value, out var id)
            ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a valid GUID"));
}