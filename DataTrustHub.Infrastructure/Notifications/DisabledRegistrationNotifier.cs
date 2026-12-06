using DataTrustHub.Domain.Registrations;

namespace DataTrustHub.Infrastructure.Notifications
{
    // The notifier when Email:Endpoint or Email:SenderAddress is not set (development, tests, and production before
    // the email service exists): it sends nothing. EmailNotificationsStartupLog says so once at startup
    public sealed class DisabledRegistrationNotifier : IRegistrationNotifier
    {
        public Task NotifyApprovedAsync(string email, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task NotifyRejectedAsync(string email, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
