namespace Crave.Analytics.Infrastructure.CoreClient;

public sealed class RbacClient(CoreClient coreClient)
{
    public async Task<IReadOnlyList<string>> GetPermissionsByRole(string role,
        CancellationToken cancellationToken = default)
    {
        var response = await coreClient.GetPermissionsByRoleAsync(role, cancellationToken);
        return response.Permissions;
    }
}
