using DataTrustHub.Domain.Users;
using DataTrustHub.Features.Authentication.ChangePassword;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Authentication.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.Authentication;

// #219 AC2, AC5 and AC6 with fakes: what is stored is exactly what the IPasswordHasher port made, in one save, and
// a refused change saves nothing. The fake hasher's legacy prefix stands for a hash that needs a re-hash (U8)
public class ChangePasswordHandlerTests
{
    private const string Email = "change.handler@example.com";
    private const string CurrentPassword = "Password1!";
    private const string NewPassword = "NewPassword1!";
    private const string WrongPassword = "WrongPassword1!";

    private readonly FakeUserRepository _users = new();
    private readonly FakePasswordHasher _hasher = new();
    private readonly CountingUnitOfWork _unitOfWork = new();

    [Theory]
    [InlineData(FakePasswordHasher.HashPrefix)]
    [InlineData(FakePasswordHasher.LegacyHashPrefix)]
    public async Task ChangePassword_RightCurrentPassword_StoresTheHashersHashInOneSave(string storedHashPrefix)
    {
        var user = Seed(storedHashPrefix + CurrentPassword);

        var result = await Handler().Handle(new ChangePasswordCommand(user.Id, CurrentPassword, NewPassword), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(FakePasswordHasher.HashPrefix + NewPassword, user.HashedPassword);
        Assert.Same(user, Assert.Single(_users.Updated));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_FailsWithoutSaving()
    {
        var user = Seed(FakePasswordHasher.HashPrefix + CurrentPassword);

        var result = await Handler().Handle(new ChangePasswordCommand(user.Id, WrongPassword, NewPassword), default);

        Assert.Equal(AuthErrorCodes.CurrentPasswordIncorrect, result.Error.Code);
        Assert.Equal(FakePasswordHasher.HashPrefix + CurrentPassword, user.HashedPassword);
        AssertNothingSaved();
    }

    [Fact]
    public async Task ChangePassword_UnknownUser_FailsWithoutSaving()
    {
        Seed(FakePasswordHasher.HashPrefix + CurrentPassword);

        var result = await Handler().Handle(new ChangePasswordCommand(Guid.NewGuid(), CurrentPassword, NewPassword), default);

        Assert.True(result.IsFailure);
        AssertNothingSaved();
    }

    private User Seed(string hashedPassword)
    {
        var user = User.Register(Email, hashedPassword);
        _users.Stored.Add(user);
        return user;
    }

    private ChangePasswordHandler Handler() => new(_users, _hasher, _unitOfWork);

    private void AssertNothingSaved()
    {
        Assert.Empty(_users.Updated);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }
}
