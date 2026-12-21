using FluentValidation;

namespace DataTrustHub.Features.Authentication.ChangePassword;

internal class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();

        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(Constants.MinPasswordLength)
            .NotEqual(x => x.CurrentPassword)
            .WithMessage(Constants.NewPasswordNotDifferentMessage);
    }
}
