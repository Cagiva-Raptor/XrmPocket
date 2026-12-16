using System.Security.Cryptography;
using System.Text.Json;

namespace XrmPocket.Api.Auth;

public sealed record AppUser(string Username, string PasswordHash, string[] Permissions, bool Enabled, DateTimeOffset CreatedUtc);

public static class Permissions
{
    public const string Admin = "admin";
    public const string SqlRead = "sql-read";
    public const string SqlWrite = "sql-write";
    public const string Fetch = "fetchxml";
    public const string Ribbon = "ribbon";
    public const string Transporter = "transporter";
    public const string Security = "security";
    public const string Ai = "ai";
    public const string Prt = "prt";
    public const string PrtApprove = "prt-approve";

    public static readonly string[] All = [Admin, SqlRead, SqlWrite, Fetch, Ribbon, Transporter, Security, Ai, Prt, PrtApprove];
}

/// <summary>
/// Gebruikers met gehasht wachtwoord (PBKDF2-SHA256) en rechten. Opslag in ~/.config/xrmpocket/users.json.
/// </summary>
public sealed class UserStore
{
    private const int Iterations = 210_000;
    private readonly string _path;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public UserStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket")) { }

    public UserStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "users.json");
    }

    public IReadOnlyList<AppUser> List()
    {
        lock (_gate) return Load();
    }

    public AppUser? Find(string username)
    {
        lock (_gate) return Load().FirstOrDefault(user => string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Maakt het beheerdersaccount aan als er nog geen gebruikers zijn.</summary>
    public void EnsureBootstrapAdmin(string? password)
    {
        if (string.IsNullOrWhiteSpace(password)) return;
        lock (_gate)
        {
            if (Load().Count > 0) return;
            Save([new AppUser("admin", Hash(password), Permissions.All, true, DateTimeOffset.UtcNow)]);
        }
    }

    public bool Verify(string username, string password)
    {
        var user = Find(username);
        return user is { Enabled: true } && VerifyHash(password, user.PasswordHash);
    }

    public AppUser Add(string username, string password, string[] permissions)
    {
        ValidateUsername(username);
        ValidatePassword(password);
        lock (_gate)
        {
            var users = Load().ToList();
            if (users.Any(user => string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Deze gebruikersnaam bestaat al.");
            var created = new AppUser(username.Trim(), Hash(password), Normalize(permissions), true, DateTimeOffset.UtcNow);
            users.Add(created);
            Save(users);
            return created;
        }
    }

    public AppUser Update(string username, string[]? permissions, bool? enabled, string? newPassword)
    {
        lock (_gate)
        {
            var users = Load().ToList();
            var index = users.FindIndex(user => string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new ArgumentException("Gebruiker bestaat niet.");
            var current = users[index];
            if (newPassword is not null) ValidatePassword(newPassword);
            var updated = current with
            {
                Permissions = permissions is null ? current.Permissions : Normalize(permissions),
                Enabled = enabled ?? current.Enabled,
                PasswordHash = newPassword is null ? current.PasswordHash : Hash(newPassword)
            };
            if (WouldRemoveLastAdmin(users, current, updated))
                throw new ArgumentException("Er moet minstens één actieve beheerder overblijven.");
            users[index] = updated;
            Save(users);
            return updated;
        }
    }

    public void Remove(string username)
    {
        lock (_gate)
        {
            var users = Load().ToList();
            var target = users.FirstOrDefault(user => string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("Gebruiker bestaat niet.");
            if (WouldRemoveLastAdmin(users, target, null))
                throw new ArgumentException("Er moet minstens één actieve beheerder overblijven.");
            users.Remove(target);
            Save(users);
        }
    }

    private static bool WouldRemoveLastAdmin(List<AppUser> users, AppUser before, AppUser? after)
    {
        bool IsActiveAdmin(AppUser user) => user.Enabled && user.Permissions.Contains(Permissions.Admin);
        if (!IsActiveAdmin(before)) return false;
        if (after is not null && IsActiveAdmin(after)) return false;
        return users.Count(IsActiveAdmin) <= 1;
    }

    private static string[] Normalize(string[] permissions)
    {
        var unknown = permissions.Where(permission => !Permissions.All.Contains(permission)).ToArray();
        if (unknown.Length > 0) throw new ArgumentException("Onbekend recht: " + string.Join(", ", unknown));
        return permissions.Distinct().OrderBy(permission => permission, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length > 64 || username.Contains(' '))
            throw new ArgumentException("Gebruikersnaam is leeg, te lang of bevat spaties.");
    }

    private static void ValidatePassword(string password)
    {
        if (password.Length < 12)
            throw new ArgumentException("Wachtwoord moet minstens 12 tekens zijn.");
    }

    private List<AppUser> Load()
    {
        if (!File.Exists(_path)) return [];
        return JsonSerializer.Deserialize<List<AppUser>>(File.ReadAllText(_path), JsonOptions) ?? [];
    }

    private void Save(IEnumerable<AppUser> users)
    {
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(users.ToList(), JsonOptions));
        if (File.Exists(_path)) File.Replace(temporary, _path, destinationBackupFileName: null);
        else File.Move(temporary, _path);
    }

    private static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static bool VerifyHash(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256") return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, int.Parse(parts[1]), HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
