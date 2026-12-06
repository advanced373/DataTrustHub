using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataTrustHub.Infrastructure.Notifications
{
    // Logs once at startup that notification emails are disabled, when the Email settings are not set. The log
    // names the section only, no setting's value
    public sealed class EmailNotificationsStartupLog(
        IOptions<EmailOptions> options,
        ILogger<EmailNotificationsStartupLog> logger) : IHostedService
    {
        private const string DisabledLog =
            "Notification emails are disabled: {Section}:Endpoint or {Section}:SenderAddress is not configured.";

        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!options.Value.IsEnabled)
                logger.LogInformation(DisabledLog, EmailOptions.SectionName, EmailOptions.SectionName);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
