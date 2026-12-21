using System.Net;
using DataTrustHub.Features.Tests.Authentication.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.Authentication.Helpers.ChangePasswordSetup;

namespace DataTrustHub.Features.Tests.Auditing;

// #219 AC7: every attempt to change a password that reaches the command is audited once, with the user as actor, and
// no password or hash reaches the audit record, the response or the logs (captured at every level)
public class ChangePasswordAuditTests(ChangePasswordAuditTests.LogCapturingApiFactory factory)
    : IClassFixture<ChangePasswordAuditTests.LogCapturingApiFactory>
{
    private const string ChangePasswordAction = "ChangePassword";
    private const string SucceededOutcome = "Succeeded";
    private const string RejectedOutcome = "Rejected";
    private const string ShortPassword = "Sh0rt-x";

    [Fact]
    public async Task ChangePassword_Changed_RecordsSucceededWithTheUserAsActor()
    {
        var (caller, userId, _) = await CreateCallerAsync("audit_change_ok");

        await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        await AssertSingleRecordAsync(userId, SucceededOutcome, null);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_RecordsRejectedWithItsErrorCode()
    {
        var (caller, userId, _) = await CreateCallerAsync("audit_change_wrong");

        await PostChangePasswordAsync(caller, WrongPassword, NewPassword);

        await AssertSingleRecordAsync(userId, RejectedOutcome, AuthErrorCodes.CurrentPasswordIncorrect);
    }

    [Fact]
    public async Task ChangePassword_InvalidInput_RecordsRejectedWithTheValidationCode()
    {
        var (caller, userId, _) = await CreateCallerAsync("audit_change_invalid");

        await PostChangePasswordAsync(caller, CurrentPassword, ShortPassword);

        await AssertSingleRecordAsync(userId, RejectedOutcome, AuthErrorCodes.ValidationGeneral);
    }

    // The spec names no code for this case, so only its presence is checked
    [Fact]
    public async Task ChangePassword_UserDeleted_RecordsRejectedWithTheTokensUserAsActor()
    {
        var (caller, userId, _) = await CreateCallerAsync("audit_change_deleted");
        await DeleteUserAsync(factory, userId);

        await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        var record = Assert.Single(await RecordsOfAsync(userId));
        Assert.Equal(RejectedOutcome, record.Outcome);
        Assert.False(string.IsNullOrEmpty(record.ErrorCode));
    }

    [Theory]
    [InlineData("changed", CurrentPassword, NewPassword, HttpStatusCode.NoContent)]
    [InlineData("wrong", WrongPassword, NewPassword, HttpStatusCode.BadRequest)]
    [InlineData("short", CurrentPassword, ShortPassword, HttpStatusCode.BadRequest)]
    [InlineData("same", CurrentPassword, CurrentPassword, HttpStatusCode.BadRequest)]
    public async Task ChangePassword_AnyOutcome_NoPasswordOrHashInRecordResponseOrLogs(
        string name, string currentPassword, string newPassword, HttpStatusCode expectedStatus)
    {
        var (caller, userId, email) = await CreateCallerAsync($"audit_change_leak_{name}");
        var hashBefore = await StoredHashAsync(factory, email);

        var response = await PostChangePasswordAsync(caller, currentPassword, newPassword);

        var record = Assert.Single(await RecordsOfAsync(userId));
        var body = await response.Content.ReadAsStringAsync();
        var hashAfter = await StoredHashAsync(factory, email);
        string[] secrets = [currentPassword, newPassword, hashBefore, hashAfter];
        string[] recordTexts = [record.Action, record.TargetType ?? string.Empty, record.Outcome, record.ErrorCode ?? string.Empty];
        Assert.Equal(expectedStatus, response.StatusCode);
        // Control: the capture sees the request
        Assert.True(factory.Logs.Contain(ChangePasswordEndpoint));
        Assert.All(secrets, secret =>
        {
            Assert.All(recordTexts, text => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
            Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
            Assert.False(factory.Logs.Contain(secret), "A password or a password hash reached the logs.");
        });
    }

    // --- helpers ---

    private async Task<(HttpClient Caller, Guid UserId, string Email)> CreateCallerAsync(string name)
    {
        var email = $"{name}@example.com";
        var caller = await TestUsers.CreateClientAsync(factory, email);
        return (caller, await TestUsers.GetIdAsync(factory, email), email);
    }

    private async Task AssertSingleRecordAsync(Guid actorUserId, string outcome, string? errorCode)
    {
        var record = Assert.Single(await RecordsOfAsync(actorUserId));
        Assert.Equal((outcome, errorCode), (record.Outcome, record.ErrorCode));
    }

    private async Task<List<DbAuditRecord>> RecordsOfAsync(Guid actorUserId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DContext>().AuditRecords.AsNoTracking()
            .Where(r => r.ActorUserId == actorUserId && r.Action == ChangePasswordAction)
            .ToListAsync();
    }

    public sealed class LogCapturingApiFactory : ApiFactory
    {
        internal CapturedLogs Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureLogging(Logs.AddTo);
        }
    }
}
