using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.Authentication.ChangePassword;

public record ChangePasswordCommand(Guid UserId, string CurrentPassword, string NewPassword);

// Replaces the signed-in user's password hash once the current password is verified (U9). Logs nothing, so
// no password reaches a log
public class ChangePasswordHandler(
    IUserRepository users,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork)
    : ICommandHandler<ChangePasswordCommand, Result<Guid>>
{
    private readonly IUserRepository _users = users;
    private readonly IPasswordHasher _hasher = hasher;
    private readonly IUnitOfWork _unitOfWork = unitOfWork;

    public async Task<Result<Guid>> Handle(
        ChangePasswordCommand command,
        CancellationToken cancellationToken)
    {
        var user = await _users.GetByIdAsync(command.UserId, cancellationToken);
        if (user is null) return Result.Failure<Guid>(Errors.UserNotFound);

        // SuccessRehashNeeded is accepted too: the new hash replaces the old one anyway (U8)
        var verification = _hasher.VerifyHashedPassword(user.HashedPassword, command.CurrentPassword);
        if (verification == PasswordVerificationResult.Failed)
            return Result.Failure<Guid>(Errors.CurrentPasswordIncorrect);

        user.ReplacePasswordHash(_hasher.HashPassword(command.NewPassword));
        await _users.UpdateAsync(user, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(user.Id);
    }
}
