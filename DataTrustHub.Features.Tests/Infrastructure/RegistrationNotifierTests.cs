using DataTrustHub.Domain.Registrations;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure;
using DataTrustHub.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #180 AC4 to AC7: the registration notifier in Infrastructure, without the network. The Email settings choose
// the ACS adapter or the disabled notifier, a set Endpoint that is not https stops the host, a failed send is
// swallowed and logged without the email, and the texts of the registration notification emails
public sealed class RegistrationNotifierTests : IDisposable
{
    private const string EndpointSetting = "Email:Endpoint";
    private const string SenderAddressSetting = "Email:SenderAddress";
    private const string ValidEndpoint = "https://test-email.communication.azure.com";
    private const string SenderAddress = "DoNotReply@test.azurecomm.net";
    private const string SignInUrl = "https://webapp.example.com/login";
    private const string Applicant = "Notified.Applicant@Example.com";
    private const string ApprovedSubject = "Your DataTrustHub account is ready";
    private const string RejectedSubject = "Your DataTrustHub registration request";
    private const string StartupLogCategory = "EmailNotificationsStartupLog Information:";
    private const string AdapterWarningCategory = "AcsRegistrationNotifier Warning:";

    private static readonly TimeSpan AboutTenSeconds = TimeSpan.FromSeconds(10);

    private readonly CapturedLogs _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public RegistrationNotifierTests() => _loggerFactory = LoggerFactory.Create(logging => _logs.AddTo(logging));

    public void Dispose() => _loggerFactory.Dispose();

    // --- AC6: settings choose the notifier ---

    [Fact]
    public void Notifier_NoEmailSettings_IsDisabledAndStartupValidationPasses()
    {
        using var services = InfrastructureWith(new Dictionary<string, string?>());

        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.IsType<DisabledRegistrationNotifier>(services.GetRequiredService<IRegistrationNotifier>());
    }

    [Fact]
    public void Notifier_EndpointWithoutSenderAddress_IsDisabled()
    {
        using var services = InfrastructureWith(new Dictionary<string, string?> { [EndpointSetting] = ValidEndpoint });

        Assert.IsType<DisabledRegistrationNotifier>(services.GetRequiredService<IRegistrationNotifier>());
    }

    // AC4: built without the network; the managed identity is asked for a token only when a send starts
    [Fact]
    public void Notifier_EndpointAndSenderAddress_IsTheAcsAdapter()
    {
        using var services = InfrastructureWith(EnabledSettings());

        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.IsType<AcsRegistrationNotifier>(services.GetRequiredService<IRegistrationNotifier>());
    }

    // --- AC6a: a set Endpoint that is not an absolute https address stops the host ---

    [Theory]
    [InlineData("http://test-email.communication.azure.com")]
    [InlineData("test-email.communication.azure.com")]
    public void StartupValidation_EndpointNotAbsoluteHttps_FailsNamingTheSetting(string endpoint)
    {
        using var services = InfrastructureWith(new Dictionary<string, string?> { [EndpointSetting] = endpoint });

        var exception = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains(EndpointSetting, exception.Message);
    }

    // --- AC6: disabled is said once at startup, without any setting's value ---

    [Fact]
    public async Task StartupLog_NotificationsDisabled_LogsOneInformation()
    {
        using var services = InfrastructureWith(new Dictionary<string, string?> { [SenderAddressSetting] = SenderAddress });

        foreach (var hostedService in services.GetServices<IHostedService>().OfType<EmailNotificationsStartupLog>())
            await hostedService.StartAsync(CancellationToken.None);

        Assert.Single(_logs.Lines, line => line.Contains(StartupLogCategory, StringComparison.Ordinal));
        Assert.False(_logs.Contain(SenderAddress));
    }

    // --- AC4 and AC5: a bounded send whose failure is swallowed and logged without the email ---

    [Fact]
    public void SendTimeout_IsShort()
    {
        Assert.InRange(AcsRegistrationNotifier.SendTimeout, TimeSpan.FromTicks(1), AboutTenSeconds);
    }

    [Fact]
    public async Task NotifyApproved_SendFails_DoesNotThrowAndWarnsWithoutTheEmail()
    {
        var notifier = CreateAdapter();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await notifier.NotifyApprovedAsync(Applicant, cancelled.Token);

        Assert.Single(_logs.Lines, line => line.Contains(AdapterWarningCategory, StringComparison.Ordinal));
        Assert.False(_logs.Contain(Applicant));
    }

    [Fact]
    public async Task NotifyRejected_SendFails_DoesNotThrowAndWarnsWithoutTheEmail()
    {
        var notifier = CreateAdapter();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await notifier.NotifyRejectedAsync(Applicant, cancelled.Token);

        Assert.Single(_logs.Lines, line => line.Contains(AdapterWarningCategory, StringComparison.Ordinal));
        Assert.False(_logs.Contain(Applicant));
    }

    // --- AC7: the texts ---

    [Fact]
    public void ApprovedEmail_WithSignInUrl_HasTheSubjectAndNamesTheSignInPage()
    {
        var content = RegistrationEmails.Approved(SignInUrl);

        Assert.Equal(ApprovedSubject, content.Subject);
        Assert.Contains(SignInUrl, content.PlainText);
        Assert.Contains(SignInUrl, content.Html);
    }

    [Fact]
    public void ApprovedEmail_WithoutSignInUrl_OmitsTheLinkSentence()
    {
        var withoutLink = RegistrationEmails.Approved(string.Empty);
        var withLink = RegistrationEmails.Approved(SignInUrl);

        Assert.Equal(ApprovedSubject, withoutLink.Subject);
        Assert.DoesNotContain("https://", withoutLink.PlainText + withoutLink.Html);
        Assert.True(withoutLink.PlainText.Length < withLink.PlainText.Length);
    }

    [Fact]
    public void RejectedEmail_HasTheSubjectAndATextAndHtmlBody()
    {
        var content = RegistrationEmails.Rejected();

        Assert.Equal(RejectedSubject, content.Subject);
        Assert.False(string.IsNullOrWhiteSpace(content.PlainText));
        Assert.False(string.IsNullOrWhiteSpace(content.Html));
    }

    // --- helpers ---

    private static Dictionary<string, string?> EnabledSettings() => new()
    {
        [EndpointSetting] = ValidEndpoint,
        [SenderAddressSetting] = SenderAddress
    };

    // The API's own infrastructure registrations on the given configuration, logging into the capture
    private ServiceProvider InfrastructureWith(IDictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddLogging(logging => _logs.AddTo(logging))
            .AddInfrastructure(configuration)
            .BuildServiceProvider();
    }

    // A request token that is already cancelled fails the send before it reaches the network
    private AcsRegistrationNotifier CreateAdapter()
    {
        var options = Options.Create(new EmailOptions { Endpoint = ValidEndpoint, SenderAddress = SenderAddress });
        return new AcsRegistrationNotifier(options, _loggerFactory.CreateLogger<AcsRegistrationNotifier>());
    }
}
