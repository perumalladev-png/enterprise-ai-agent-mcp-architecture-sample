using BackendApi.Data;

namespace BackendApi.Security;

/// <summary>
/// Role-based access control: user -> groups -> permissions, loaded from SampleData/*.json.
/// Permissions are resolved on every request (not baked into the JWT) so changes take effect immediately.
/// </summary>
public sealed class RbacService
{
    public IReadOnlyList<User> Users { get; }
    public IReadOnlyList<Group> Groups { get; }
    public IReadOnlyList<Permission> Permissions { get; }

    public RbacService(IWebHostEnvironment env)
    {
        Users = JsonFile.Load<List<User>>(env, "users.json");
        Groups = JsonFile.Load<List<Group>>(env, "groups.json");
        Permissions = JsonFile.Load<List<Permission>>(env, "permissions.json");
    }

    public User? FindUser(string username) =>
        Users.FirstOrDefault(u => u.Username.Equals(username, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> GetPermissions(string username)
    {
        var user = FindUser(username);
        if (user is null) return [];

        var granted = Groups.Where(g => user.Groups.Contains(g.Name))
                            .SelectMany(g => g.Permissions)
                            .ToHashSet();

        return granted.Contains("*")
            ? Permissions.Select(p => p.Name).ToList()
            : granted.Order().ToList();
    }

    public bool HasPermission(string username, string permission) =>
        GetPermissions(username).Contains(permission);
}
