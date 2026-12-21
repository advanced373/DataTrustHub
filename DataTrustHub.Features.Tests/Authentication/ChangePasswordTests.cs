using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features.Tests.Authentication.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using static DataTrustHub.Features.Tests.Authentication.Helpers.ChangePasswordSetup;

namespace DataTrustHub.Features.Tests.Authentication;

// #219 AC1 to AC6, end to end: a signed-in user changes their own password (U9). The endpoint is rate limited per
// caller, so every test uses users of its own
public class ChangePasswordTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string SevenCharacters = "Abcde1!";
    private const string EightCharacters = "Abcdef1!";
    private const string EightSpaces = "        ";
    private const string OtherSigningKey = "another-signing-key-not-the-api-one-0123456789";
    private const string RoleClaim = "role";
    private const byte IdentityV3FormatMarker = 0x01;

    // --- AC1: the right current password and a valid new one ---

    [Fact]
    public async Task ChangePassword_RightCurrentPassword_Returns204WithoutBody()
    {
        var (caller, _) = await CreateCallerAsync("change_ok");

        var response = await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ChangePassword_Changed_NewPasswordSignsInAndTheOldOneDoesNot()
    {
        var (caller, email) = await CreateCallerAsync("change_signin");

        await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(factory, email, NewPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(factory, email, CurrentPassword));
    }

    [Fact]
    public async Task ChangePassword_ChangedTwice_TheSecondChangeNeedsTheNewCurrentPassword()
    {
        var (caller, _) = await CreateCallerAsync("change_twice");
        await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        var withOldPassword = await PostChangePasswordAsync(caller, CurrentPassword, EightCharacters);
        var withNewPassword = await PostChangePasswordAsync(caller, NewPassword, EightCharacters);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.NoContent), (withOldPassword.StatusCode, withNewPassword.StatusCode));
    }

    [Fact]
    public async Task ChangePassword_PlatformAdmin_ChangesOnlyThePasswordHash()
    {
        var (caller, email) = await CreateCallerAsync("change_admin", UserRoles.Admin);
        var before = await StoredUserAsync(factory, email);

        var response = await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        var after = await StoredUserAsync(factory, email);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotEqual(before.HashedPassword, after.HashedPassword);
        Assert.Equal((before.Id, before.Email, before.Role), (after.Id, after.Email, after.Role));
    }

    // --- AC2: a wrong current password ---

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400CurrentPasswordIncorrect()
    {
        var (caller, _) = await CreateCallerAsync("change_wrong");

        var response = await PostChangePasswordAsync(caller, WrongPassword, NewPassword);

        Assert.Equal((HttpStatusCode.BadRequest, AuthErrorCodes.CurrentPasswordIncorrect), (response.StatusCode, await ErrorCodeAsync(response)));
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_ChangesNothing()
    {
        var (caller, email) = await CreateCallerAsync("change_wrong_keeps");
        var before = await StoredHashAsync(factory, email);

        await PostChangePasswordAsync(caller, WrongPassword, NewPassword);

        Assert.Equal(before, await StoredHashAsync(factory, email));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(factory, email, CurrentPassword));
    }

    // --- AC3: validation ---

    [Theory]
    [InlineData("current_null", null, NewPassword)]
    [InlineData("current_empty", "", NewPassword)]
    [InlineData("new_null", CurrentPassword, null)]
    [InlineData("new_empty", CurrentPassword, "")]
    [InlineData("new_spaces", CurrentPassword, EightSpaces)]
    [InlineData("new_seven", CurrentPassword, SevenCharacters)]
    [InlineData("new_same", CurrentPassword, CurrentPassword)]
    public async Task ChangePassword_InvalidInput_Returns400ValidationErrorAndChangesNothing(
        string name, string? currentPassword, string? newPassword)
    {
        var (caller, email) = await CreateCallerAsync($"change_invalid_{name}");
        var before = await StoredHashAsync(factory, email);

        var response = await PostChangePasswordAsync(caller, currentPassword, newPassword);

        Assert.Equal((HttpStatusCode.BadRequest, AuthErrorCodes.ValidationGeneral), (response.StatusCode, await ErrorCodeAsync(response)));
        Assert.Equal(before, await StoredHashAsync(factory, email));
    }

    [Fact]
    public async Task ChangePassword_FieldsMissingFromTheBody_Returns400ValidationError()
    {
        var (caller, _) = await CreateCallerAsync("change_no_fields");

        var response = await caller.PostAsJsonAsync(ChangePasswordEndpoint, new { });

        Assert.Equal((HttpStatusCode.BadRequest, AuthErrorCodes.ValidationGeneral), (response.StatusCode, await ErrorCodeAsync(response)));
    }

    [Fact]
    public async Task ChangePassword_NewPasswordOfEightCharacters_Returns204()
    {
        var (caller, _) = await CreateCallerAsync("change_eight");

        var response = await PostChangePasswordAsync(caller, CurrentPassword, EightCharacters);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Passwords are case-sensitive, so another case is another password
    [Fact]
    public async Task ChangePassword_NewPasswordDiffersOnlyInCase_Returns204()
    {
        var (caller, _) = await CreateCallerAsync("change_case");

        var response = await PostChangePasswordAsync(caller, CurrentPassword, CurrentPassword.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // --- AC4: the user is the one in the token (a token without a user id: CallerIdEndpointTests) ---

    [Fact]
    public async Task ChangePassword_Anonymous_Returns401()
    {
        var response = await PostChangePasswordAsync(factory.CreateClient(), CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_TokenSignedWithAnotherKey_Returns401AndChangesNothing() =>
        await AssertTokenRefusedAsync("change_forged", OtherSigningKey, DateTime.UtcNow.AddMinutes(10));

    // One hour ago: past the token validation's clock skew
    [Fact]
    public async Task ChangePassword_ExpiredToken_Returns401AndChangesNothing() =>
        await AssertTokenRefusedAsync("change_expired", TestJwt.SigningKey, DateTime.UtcNow.AddHours(-1));

    // Both users have the same current password, so a body that could name the user would change the other one
    [Fact]
    public async Task ChangePassword_BodyNamesAnotherUser_ChangesTheCallerOnly()
    {
        var (caller, callerEmail) = await CreateCallerAsync("change_body_caller");
        var (_, otherEmail) = await CreateCallerAsync("change_body_other");
        var other = await StoredUserAsync(factory, otherEmail);

        var response = await caller.PostAsJsonAsync($"{ChangePasswordEndpoint}?userId={other.Id}&email={otherEmail}", new
        {
            UserId = other.Id, other.Id, Email = otherEmail, CurrentPassword, NewPassword
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(other.HashedPassword, await StoredHashAsync(factory, otherEmail));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(factory, callerEmail, NewPassword));
    }

    // --- AC5: the token's user was deleted ---

    [Fact]
    public async Task ChangePassword_UserDeleted_Returns401AndChangesNothing()
    {
        var (caller, email) = await CreateCallerAsync("change_deleted");
        var (_, otherEmail) = await CreateCallerAsync("change_deleted_other");
        var otherHash = await StoredHashAsync(factory, otherEmail);
        await DeleteUserAsync(factory, await TestUsers.GetIdAsync(factory, email));

        var response = await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.False(await UserExistsAsync(email));
        Assert.Equal(otherHash, await StoredHashAsync(factory, otherEmail));
    }

    // --- AC6: only a hash is stored; a hash that needs a re-hash is accepted ---

    [Fact]
    public async Task ChangePassword_Changed_StoresAHashOfTheNewPassword()
    {
        var (caller, email) = await CreateCallerAsync("change_hash");

        await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        await AssertCurrentHashOfAsync(email, NewPassword);
    }

    [Fact]
    public async Task ChangePassword_LegacyHashAndRightCurrentPassword_Returns204AndStoresACurrentHash()
    {
        var (caller, email) = await CreateCallerAsync("change_legacy");
        await StoreLegacyHashAsync(factory, email, CurrentPassword);

        var response = await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertCurrentHashOfAsync(email, NewPassword);
    }

    [Fact]
    public async Task ChangePassword_LegacyHashAndWrongCurrentPassword_Returns400AndKeepsTheHash()
    {
        var (caller, email) = await CreateCallerAsync("change_legacy_wrong");
        var legacyHash = await StoreLegacyHashAsync(factory, email, CurrentPassword);

        var response = await PostChangePasswordAsync(caller, WrongPassword, NewPassword);

        Assert.Equal((HttpStatusCode.BadRequest, AuthErrorCodes.CurrentPasswordIncorrect), (response.StatusCode, await ErrorCodeAsync(response)));
        Assert.Equal(legacyHash, await StoredHashAsync(factory, email));
    }

    // --- helpers ---

    private async Task<(HttpClient Caller, string Email)> CreateCallerAsync(string name, string role = UserRoles.User)
    {
        var email = $"{name}@example.com";
        return (await TestUsers.CreateClientAsync(factory, email, role), email);
    }

    private async Task AssertTokenRefusedAsync(string name, string signingKey, DateTime expires)
    {
        var (_, email) = await CreateCallerAsync(name);
        var before = await StoredUserAsync(factory, email);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(before.Id, email, signingKey, expires));

        var response = await PostChangePasswordAsync(client, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before.HashedPassword, await StoredHashAsync(factory, email));
    }

    private static string CreateToken(Guid userId, string email, string signingKey, DateTime expires) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: TestJwt.Issuer,
            audience: TestJwt.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, email),
                new Claim(RoleClaim, UserRoles.User)
            ],
            expires: expires,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256)));

    private async Task AssertCurrentHashOfAsync(string email, string password)
    {
        var storedHash = await StoredHashAsync(factory, email);
        using var scope = factory.Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        Assert.Equal(IdentityV3FormatMarker, Convert.FromBase64String(storedHash)[0]);
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(storedHash, password));
    }

    private async Task<bool> UserExistsAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DContext>().Users.AnyAsync(u => u.Email == email);
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Code;

    private record ErrorResponse(string Code);
}
