using Azure;
using Azure.Communication.Email;
using Azure.Core;
using Azure.Identity;
using DataTrustHub.Domain.Registrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataTrustHub.Infrastructure.Notifications
{
    // Sends the registration notifications with Azure Communication Services Email, authenticated with the API's
    // system-assigned managed identity: no connection string, no key (ADR-0027). It only starts the send and does
    // not wait for delivery. Best effort: a failed, throttled, timed-out or cancelled send is logged as a warning
    // and dropped, never rethrown and never retried. The log names the failure only, never the recipient or the
    // content, and never the exception message, which may quote the recipient. Thread-safe, a singleton
    public sealed class AcsRegistrationNotifier : IRegistrationNotifier
    {
        // Short, so an ACS outage does not slow the admin's approve or reject down (ADR-0027)
        internal static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);

        private const int NoRetries = 0;
        private const string SendFailedLog = "A registration notification email was not sent: {ExceptionType}.";
        private const string RequestFailedLog =
            "A registration notification email was not sent: status {Status}, error code {ErrorCode}.";

        private readonly EmailClient _client;
        private readonly string _senderAddress;
        private readonly string? _signInUrl;
        private readonly ILogger<AcsRegistrationNotifier> _logger;

        public AcsRegistrationNotifier(IOptions<EmailOptions> options, ILogger<AcsRegistrationNotifier> logger)
        {
            var emailOptions = options.Value;
            if (!emailOptions.TryGetEndpointUri(out var endpointUri))
                throw new InvalidOperationException(EmailOptions.InvalidEndpointMessage);

            _client = new EmailClient(endpointUri, CreateCredential(), CreateClientOptions());
            _senderAddress = emailOptions.SenderAddress!;
            _signInUrl = emailOptions.SignInUrl;
            _logger = logger;
        }

        public Task NotifyApprovedAsync(string email, CancellationToken cancellationToken) =>
            SendAsync(email, RegistrationEmails.Approved(_signInUrl), cancellationToken);

        public Task NotifyRejectedAsync(string email, CancellationToken cancellationToken) =>
            SendAsync(email, RegistrationEmails.Rejected(), cancellationToken);

        private async Task SendAsync(string email, EmailContent content, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(SendTimeout);
            try
            {
                var message = new EmailMessage(_senderAddress, email, content);
                await _client.SendAsync(WaitUntil.Started, message, timeout.Token);
            }
            catch (RequestFailedException exception)
            {
                // Includes 429 when the domain's sending limit is reached
                _logger.LogWarning(RequestFailedLog, exception.Status, exception.ErrorCode);
            }
            catch (Exception exception)
            {
                // A timeout, a cancellation, a credential failure or anything else: the decision
                // is already saved, so the use case's answer must not change
                _logger.LogWarning(SendFailedLog, exception.GetType().Name);
            }
        }

        // The API's system-assigned managed identity holds the role on the Communication Services resource
        private static TokenCredential CreateCredential() =>
            new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);

        // No retries (ADR-0027), and no single attempt longer than the send timeout
        private static EmailClientOptions CreateClientOptions()
        {
            var clientOptions = new EmailClientOptions();
            clientOptions.Retry.MaxRetries = NoRetries;
            clientOptions.Retry.NetworkTimeout = SendTimeout;
            return clientOptions;
        }
    }
}
