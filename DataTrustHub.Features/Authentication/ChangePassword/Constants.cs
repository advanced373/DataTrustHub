using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.Authentication.ChangePassword;

internal static class Constants
{
    internal const string EndpointRoute = "/auth/change-password";
    internal const string EndpointTag = "Authentication";

    // Same value as the account and registration validators (U2)
    internal const int MinPasswordLength = 8;

    // Replaces FluentValidation's default message, which quotes the compared value: the current password
    internal const string NewPasswordNotDifferentMessage =
        "The new password must be different from the current password.";
}

internal static class Errors
{
    // A validation error, so the client gets 400 with the reason; not 401, because the session is valid
    internal static readonly Error CurrentPasswordIncorrect = new(
        "User.CurrentPasswordIncorrect",
        "The current password is incorrect.",
        ErrorType.Validation);

    // The token outlived its user; the endpoint answers 401
    internal static readonly Error UserNotFound = Error.NotFound(
        "User.NotFound",
        "The user was not found.");
}
