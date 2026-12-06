using DataTrustHub.Domain.Registrations;

namespace DataTrustHub.Features.Tests.Administration.Helpers;

// The registration notification port in memory (ADR-0027): each call is recorded with the decision it tells, the
// email, the token it was given and the commits made before it, so a test sees whether the email went out only
// after the use case's single save
internal sealed class FakeRegistrationNotifier(Func<int> commitsSoFar) : IRegistrationNotifier
{
    internal enum Decision { Approved, Rejected }

    internal sealed record Notification(Decision Decision, string Email, CancellationToken Token, int CommitsBefore);

    internal List<Notification> Notifications { get; } = [];

    public Task NotifyApprovedAsync(string email, CancellationToken cancellationToken) =>
        Record(Decision.Approved, email, cancellationToken);

    public Task NotifyRejectedAsync(string email, CancellationToken cancellationToken) =>
        Record(Decision.Rejected, email, cancellationToken);

    private Task Record(Decision decision, string email, CancellationToken cancellationToken)
    {
        Notifications.Add(new Notification(decision, email, cancellationToken, commitsSoFar()));
        return Task.CompletedTask;
    }
}
