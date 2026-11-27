using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class AuthService(Db db)
{
    public async Task<AppUser?> ValidateAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var user = await connection.QuerySingleOrDefaultAsync<AppUser>(new CommandDefinition(
            "SELECT * FROM app_users WHERE email = @Email LIMIT 1", new { Email = email.Trim() },
            cancellationToken: cancellationToken));
        if (user is null) return null;

        return Verify(password, user.PasswordHash) ? user : null;
    }

    public async Task<AppUser?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<AppUser>(new CommandDefinition(
            "SELECT * FROM app_users WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<(bool Ok, string? Error)> ChangePasswordAsync(int userId, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        if (newPassword.Length < 6) return (false, "The new password must be at least 6 characters.");

        var user = await GetAsync(userId, cancellationToken);
        if (user is null) return (false, "Account not found.");
        if (!Verify(currentPassword, user.PasswordHash)) return (false, "The current password is not correct.");

        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE app_users SET password_hash = @Hash WHERE id = @Id",
            new { Hash = BCrypt.Net.BCrypt.HashPassword(newPassword), Id = userId },
            cancellationToken: cancellationToken));
        return (true, null);
    }

    public async Task ResetPasswordAsync(string email, string newPassword, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE app_users SET password_hash = @Hash WHERE email = @Email",
            new { Hash = BCrypt.Net.BCrypt.HashPassword(newPassword), Email = email.Trim() },
            cancellationToken: cancellationToken));
        if (affected == 0) throw new InvalidOperationException($"No account found for '{email}'.");
    }

    private static bool Verify(string password, string hash)
    {
        // Laravel (Crater) hashes use the $2y$ prefix; the algorithm is identical to $2a$.
        var normalized = hash.StartsWith("$2y$", StringComparison.Ordinal) ? "$2a$" + hash[4..] : hash;
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, normalized);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }
}
