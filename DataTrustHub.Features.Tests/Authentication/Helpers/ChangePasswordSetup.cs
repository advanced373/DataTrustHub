using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DataTrustHub.Features.Tests.Authentication.Helpers;

// The contract of change a password (#219) and what its tests read back: the stored user and who can sign in
internal static class ChangePasswordSetup
{
    internal const string ChangePasswordEndpoint = "/auth/change-password";
    internal const string LoginEndpoint = "/auth/login";
    internal const string CurrentPassword = TestUsers.Password;
    internal const string NewPassword = "Brand-New-Secret2!";
    internal const string WrongPassword = "Wrong-Guess-Secret3!";

    internal static Task<HttpResponseMessage> PostChangePasswordAsync(
        HttpClient caller, string? currentPassword, string? newPassword) =>
        caller.PostAsJsonAsync(ChangePasswordEndpoint, new { CurrentPassword = currentPassword, NewPassword = newPassword });

    internal static async Task<HttpStatusCode> SignInStatusAsync(ApiFactory factory, string email, string password) =>
        (await factory.CreateClient().PostAsJsonAsync(LoginEndpoint, new { Email = email, Password = password })).StatusCode;

    internal static async Task<DbUser> StoredUserAsync(ApiFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DContext>().Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }

    internal static async Task<string> StoredHashAsync(ApiFactory factory, string email) =>
        (await StoredUserAsync(factory, email)).HashedPassword;

    // Puts back the unsalted SHA-256 hash of before #167, which needs a re-hash (U8)
    internal static async Task<string> StoreLegacyHashAsync(ApiFactory factory, string email, string password)
    {
        var legacyHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DContext>();
        (await db.Users.SingleAsync(u => u.Email == email)).HashedPassword = legacyHash;
        await db.SaveChangesAsync();
        return legacyHash;
    }

    internal static async Task DeleteUserAsync(ApiFactory factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        await users.RemoveAsync((await users.GetByIdAsync(userId, default))!, default);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(default);
    }
}
