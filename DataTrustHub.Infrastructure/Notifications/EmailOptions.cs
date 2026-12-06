namespace DataTrustHub.Infrastructure.Notifications
{
    // The notification email settings (ADR-0027), read from configuration: Email:Endpoint, Email:SenderAddress and
    // Email:SignInUrl. None is a secret: the API sends with its managed identity. When Endpoint or SenderAddress
    // is empty or missing, notification emails are disabled, so the host runs without any Email section. A set
    // Endpoint that is not an absolute https address stops the host at startup
    public sealed class EmailOptions
    {
        public const string SectionName = "Email";

        // The message names the setting and the rule; the value is not a secret, but it is not needed either
        public const string InvalidEndpointMessage =
            $"{SectionName}:{nameof(Endpoint)} must be an absolute https address, "
            + "https://<name>.communication.azure.com. Leave it empty to disable notification emails.";

        // The Azure Communication Services endpoint, https://<name>.communication.azure.com
        public string? Endpoint { get; init; }

        // The sender, DoNotReply@<domain>.azurecomm.net
        public string? SenderAddress { get; init; }

        // The WebApp's sign-in page, named in the approval email; empty: the email names no link
        public string? SignInUrl { get; init; }

        public bool IsEnabled => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(SenderAddress);

        // Checked whenever Endpoint is set, even without a SenderAddress; an empty Endpoint just disables emails
        internal bool HasValidEndpoint() =>
            string.IsNullOrWhiteSpace(Endpoint) || TryGetEndpointUri(out _);

        internal bool TryGetEndpointUri(out Uri endpointUri) =>
            Uri.TryCreate(Endpoint, UriKind.Absolute, out endpointUri!) && endpointUri.Scheme == Uri.UriSchemeHttps;
    }
}
