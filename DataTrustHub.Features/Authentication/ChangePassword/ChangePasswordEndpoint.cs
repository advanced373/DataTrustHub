using Carter;
using DataTrustHub.Features._Shared.Extensions;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.Features._Shared.RateLimiting;
using DataTrustHub.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataTrustHub.Features.Authentication.ChangePassword;

public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

// Any authenticated user may call, for their own password only: the user is the one in the token.
// Rate limited per caller, which limits guessing the current password from an open session; it shares the
// UserLookup budget (ADR-0025)
public class ChangePasswordEndpoint : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapPost(Constants.EndpointRoute, Handle)
           .WithTags(Constants.EndpointTag)
           .RequireAuthorization()
           .RequireRateLimiting(RateLimitPolicies.UserLookup);

    // The passwords are optional here so that a missing one reaches the validator and gets its 400
    private static async Task<IResult> Handle(
        ChangePasswordRequest request,
        ICommandHandler<ChangePasswordCommand, Result<Guid>> handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var userId = httpContext.User.GetUserId();
        if (userId is null) return Results.Unauthorized();

        var command = new ChangePasswordCommand(
            userId.Value, request.CurrentPassword ?? string.Empty, request.NewPassword ?? string.Empty);
        var result = await handler.Handle(command, cancellationToken);

        // The token's user no longer exists, so the session is not valid any more
        if (result.IsFailure && result.Error == Errors.UserNotFound) return Results.Unauthorized();

        return result.ToHttpResult(_ => Results.NoContent());
    }
}
