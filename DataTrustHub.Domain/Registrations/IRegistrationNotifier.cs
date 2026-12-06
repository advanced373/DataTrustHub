namespace DataTrustHub.Domain.Registrations;

// Tells the applicant the outcome of their registration request by email (ADR-0027). Called after the decision
// is saved. Best effort: an implementation never throws, never retries and never logs the email address, so a
// failed send never changes the outcome or the answer of the use case
public interface IRegistrationNotifier
{
    Task NotifyApprovedAsync(string email, CancellationToken cancellationToken);

    Task NotifyRejectedAsync(string email, CancellationToken cancellationToken);
}
