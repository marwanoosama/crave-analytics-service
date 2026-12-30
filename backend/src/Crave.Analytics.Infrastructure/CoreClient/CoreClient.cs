namespace Crave.Analytics.Infrastructure.CoreClient;

using Crave.Analytics.Infrastructure.Config;
using Crave.Analytics.Infrastructure.Http;
using Crave.Contracts.Core.V1;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Http;

public sealed class CoreClient : IDisposable
{
    private const int Attempts = 3;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(500);

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly GrpcChannel _channel;
    private readonly RbacService.RbacServiceClient _rbacClient;

    public CoreClient(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
        _channel = GrpcChannel.ForAddress(Env.CoreGrpcUrl);
        _rbacClient = new RbacService.RbacServiceClient(_channel);
    }

    public Task<GetPermissionsByRoleResponse> GetPermissionsByRoleAsync(
        string role,
        CancellationToken cancellationToken = default) =>
        CallUnaryAsync(
            (headers, deadline, ct) =>
                _rbacClient.GetPermissionsByRoleAsync(
                    new GetPermissionsByRoleRequest { Role = role },
                    headers,
                    deadline,
                    ct).ResponseAsync,
            cancellationToken);

    private async Task<TResponse> CallUnaryAsync<TResponse>(
        Func<Metadata, DateTime, CancellationToken, Task<TResponse>> invoke,
        CancellationToken cancellationToken)
    {
        var delay = InitialDelay;
        AppException? lastError = null;

        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            lastError = null;
            try
            {
                var headers = BuildMetadata();
                var deadline = DateTime.UtcNow.Add(CallTimeout);
                return await invoke(headers, deadline, cancellationToken);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(ex.Message, ex, cancellationToken);
            }
            catch (RpcException ex) when (IsRetryable(ex.StatusCode))
            {
                lastError = new AppException($"core-service unavailable ({ex.StatusCode})",
                    StatusCodes.Status503ServiceUnavailable);
            }
            catch (RpcException ex)
            {
                throw MapRpcError(ex);
            }

            if (attempt < Attempts)
            {
                await Task.Delay(delay, cancellationToken);
                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, MaxDelay.TotalMilliseconds));
            }
        }

        throw lastError!;
    }

    private Metadata BuildMetadata()
    {
        var metadata = new Metadata
        {
            { "api-key", Env.CoreInternalApiKey }
        };

        var correlationId = _httpContextAccessor.HttpContext?
            .Request.Headers["X-CorrelationId"].FirstOrDefault();
        if (!string.IsNullOrEmpty(correlationId))
            metadata.Add("x-correlation-id", correlationId);

        return metadata;
    }

    private static bool IsRetryable(StatusCode code) =>
        code is StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.Internal or StatusCode.Unknown;

    private static AppException MapRpcError(RpcException ex)
    {
        var httpStatus = ex.StatusCode switch
        {
            StatusCode.InvalidArgument => StatusCodes.Status400BadRequest,
            StatusCode.Unauthenticated => StatusCodes.Status401Unauthorized,
            StatusCode.PermissionDenied => StatusCodes.Status403Forbidden,
            StatusCode.NotFound => StatusCodes.Status404NotFound,
            StatusCode.FailedPrecondition or StatusCode.AlreadyExists => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status503ServiceUnavailable,
        };
        return new AppException($"core-service {httpStatus}: {ex.Status.Detail}", httpStatus);
    }

    public void Dispose() => _channel.Dispose();
}
