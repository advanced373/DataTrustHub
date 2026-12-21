namespace DataTrustHub.Features.Tests.AzureSetup.Helpers;

/// <summary>An app setting as the fake Azure holds it.</summary>
internal sealed record FakeSetting(string Name, string? Value);

/// <summary>An App Service plan as the fake Azure holds it.</summary>
internal sealed record FakePlan(string Id, string? Tier);

/// <summary>A web app as the fake Azure holds it.</summary>
internal sealed class FakeApp
{
    public string? IdentityType { get; set; }
    public string? DefaultHostName { get; set; }
    public string? PlanId { get; set; }
    public string? FtpsState { get; set; }
    public string? HealthCheckPath { get; set; }
    public string? PrincipalId { get; set; }

    /// <summary>The basic publishing credentials policies, scm and ftp: "true" while they are allowed.</summary>
    public Dictionary<string, string> BasicAuth { get; set; } = [];
    public List<FakeSetting> Settings { get; set; } = [];
}

/// <summary>A domain of an Email Communication Services resource as the fake Azure holds it.</summary>
internal sealed record FakeDomain(string Name, string Id, string MailFromSenderDomain);

/// <summary>An Email Communication Services resource as the fake Azure holds it.</summary>
internal sealed class FakeEmailService
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public List<FakeDomain> Domains { get; set; } = [];
}

/// <summary>A Communication Services resource as the fake Azure holds it.</summary>
internal sealed class FakeCommunicationService
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public List<string> LinkedDomains { get; set; } = [];
}

/// <summary>A role assignment as the fake Azure holds it.</summary>
internal sealed record FakeRoleAssignment(string PrincipalId, string Role, string Scope);

/// <summary>
/// The Azure state the stateful fake az (<see cref="SetupScriptRun"/>) reads and changes. It is written to a
/// JSON file before the run and read back after it, so a second run sees what the first one changed.
/// </summary>
internal sealed class FakeAzure
{
    internal const string ApiAppName = "datatrusthubapi";
    internal const string WebAppName = "DataTrustHub";
    internal const string FreeTier = "Free";
    internal const string BasicTier = "Basic";
    internal const string ProductionPlanId = "/subscriptions/fake/resourceGroups/DataTrustHub/providers/Microsoft.Web/serverfarms/DataTrustHubPlan";
    internal const string OtherPlanId = "/subscriptions/fake/resourceGroups/DataTrustHub/providers/Microsoft.Web/serverfarms/OtherPlan";
    internal const string ApiHostName = "fake-api.example.test";
    internal const string ApiBaseUrl = "https://" + ApiHostName;
    internal const string ExistingJwtSecret = "existing-jwt-secret-value";

    // The client key shared by both apps (#172 PR 4): the API's and the WebApp's setting
    internal const string ApiClientKeySetting = "Registration__TrustedClientKey";
    internal const string WebAppClientKeySetting = "Api__ClientKey";
    internal const string ExistingClientKey = "existing-client-key-value-0123456789abcdef";
    internal const string HealthCheckPath = "/health";
    internal const string FtpsDisabled = "Disabled";
    internal const string FirewallRuleName = "AllowAllWindowsAzureIps";
    internal const string Allowed = "true";
    internal const string NotAllowed = "false";
    internal const string ScmPolicy = "scm";
    internal const string FtpPolicy = "ftp";
    internal const string SystemAssigned = "SystemAssigned";
    internal const string WebAppHostName = "fake-webapp.example.test";
    internal const string ApiPrincipalId = "11111111-2222-3333-4444-555555555555";

    // The email resources of #180 (ADR-0027), as the fake creates them: ids and host names follow the real
    // Azure formats, the sender domain is the one Azure generates for the managed domain
    internal const string EmailServiceName = "datatrusthub-email";
    internal const string CommunicationServiceName = "datatrusthub-acs";
    internal const string ManagedDomainName = "AzureManagedDomain";
    internal const string EmailRoleName = "Communication and Email Service Owner";
    internal const string ResourceIdPrefix = "/subscriptions/fake/resourceGroups/DataTrustHub/providers/Microsoft.Communication/";
    internal const string EmailServiceId = ResourceIdPrefix + "emailServices/" + EmailServiceName;
    internal const string ManagedDomainId = EmailServiceId + "/domains/" + ManagedDomainName;
    internal const string CommunicationServiceId = ResourceIdPrefix + "communicationServices/" + CommunicationServiceName;
    internal const string CommunicationHostSuffix = ".europe.communication.azure.com";
    internal const string CommunicationHostName = CommunicationServiceName + CommunicationHostSuffix;
    internal const string MailFromSenderDomain = "fake-guid.azurecomm.net";

    // The resource provider the email resources need (#180 follow-up) and its registration states
    internal const string CommunicationProviderNamespace = "Microsoft.Communication";
    internal const string ProviderRegistered = "Registered";
    internal const string ProviderNotRegistered = "NotRegistered";

    // The API's email settings for the fake host names (#180 AC4)
    internal const string EmailEndpointSetting = "Email__Endpoint";
    internal const string EmailSenderAddressSetting = "Email__SenderAddress";
    internal const string EmailSignInUrlSetting = "Email__SignInUrl";
    internal const string EmailEndpoint = "https://" + CommunicationHostName;
    internal const string EmailSenderAddress = "DoNotReply@" + MailFromSenderDomain;
    internal const string EmailSignInUrl = "https://" + WebAppHostName + "/Account/Login";

    // The connection string the API must hold for the production defaults (managed identity, no password)
    internal const string ConnectionString = "Server=tcp:datatrusthub.database.windows.net,1433;Database=datatrusthub;" +
        "Authentication=Active Directory Managed Identity;Encrypt=True;Connect Timeout=60";

    public bool SignedIn { get; set; } = true;
    public string Subscription { get; set; } = "Fake Subscription";
    public Dictionary<string, FakeApp> Apps { get; set; } = [];
    public List<FakePlan> Plans { get; set; } = [];
    public List<string> FirewallRules { get; set; } = [];

    /// <summary>Whether the Azure CLI extension communication is installed (az extension show succeeds).</summary>
    public bool CommunicationExtension { get; set; } = true;
    public List<FakeEmailService> EmailServices { get; set; } = [];
    public List<FakeCommunicationService> CommunicationServices { get; set; } = [];
    public List<FakeRoleAssignment> RoleAssignments { get; set; } = [];

    /// <summary>
    /// The registration state of the subscription for the resource provider Microsoft.Communication, as
    /// az provider show reports it (null or empty: az prints nothing).
    /// </summary>
    public string? CommunicationProviderState { get; set; } = ProviderRegistered;

    /// <summary>Regular expressions: an az call line matching one exits with an error (a failed read).</summary>
    public List<string> FailingReads { get; set; } = [];

    /// <summary>Kinds of change (<see cref="FakeChange"/>) that exit 0 but change nothing.</summary>
    public List<string> IgnoredChanges { get; set; } = [];

    /// <summary>Every app setting the script sent to az, with its value, as the fake received it.</summary>
    public List<FakeSetting> ReceivedSettings { get; set; } = [];

    /// <summary>
    /// Both apps on one plan of the given tier, with nothing of the setup done yet: the subscription is not
    /// registered for the resource provider Microsoft.Communication either, as one that never used it.
    /// </summary>
    internal static FakeAzure NothingConfigured(string tier)
    {
        var azure = new FakeAzure
        {
            Plans = [new FakePlan(ProductionPlanId, tier)],
            CommunicationProviderState = ProviderNotRegistered,
        };
        azure.Apps[ApiAppName] = NewApp(ProductionPlanId, ApiHostName);
        azure.Apps[WebAppName] = NewApp(ProductionPlanId, WebAppHostName);
        return azure;
    }

    /// <summary>Both apps on one plan of the given tier, with the whole setup already done.</summary>
    internal static FakeAzure FullyConfigured(string tier)
    {
        var azure = NothingConfigured(tier);
        azure.FirewallRules.Add(FirewallRuleName);
        var api = azure.Apps[ApiAppName];
        api.IdentityType = SystemAssigned;
        api.PrincipalId = ApiPrincipalId;
        api.Settings.Add(new FakeSetting(DryRunScenario.ConnectionStringSetting, ConnectionString));
        api.Settings.Add(new FakeSetting(DryRunScenario.JwtSecretSetting, ExistingJwtSecret));
        api.Settings.Add(new FakeSetting(ApiClientKeySetting, ExistingClientKey));
        azure.Apps[WebAppName].Settings.Add(new FakeSetting(SetupScriptRun.ApiBaseUrlSetting, ApiBaseUrl));
        azure.Apps[WebAppName].Settings.Add(new FakeSetting(WebAppClientKeySetting, ExistingClientKey));
        AddEmailSetup(azure);
        foreach (var app in azure.Apps.Values)
        {
            app.FtpsState = FtpsDisabled;
            app.BasicAuth[ScmPolicy] = NotAllowed;
            app.BasicAuth[FtpPolicy] = NotAllowed;
            app.HealthCheckPath = tier == FreeTier ? null : HealthCheckPath;
        }
        return azure;
    }

    /// <summary>
    /// The registered resource provider, the email resources of #180, linked, the API's role on them and its
    /// three email settings.
    /// </summary>
    private static void AddEmailSetup(FakeAzure azure)
    {
        azure.CommunicationProviderState = ProviderRegistered;
        azure.EmailServices.Add(new FakeEmailService
        {
            Name = EmailServiceName, Id = EmailServiceId,
            Domains = [new FakeDomain(ManagedDomainName, ManagedDomainId, MailFromSenderDomain)],
        });
        azure.CommunicationServices.Add(new FakeCommunicationService
        {
            Name = CommunicationServiceName, Id = CommunicationServiceId,
            HostName = CommunicationHostName, LinkedDomains = [ManagedDomainId],
        });
        azure.RoleAssignments.Add(new FakeRoleAssignment(ApiPrincipalId, EmailRoleName, CommunicationServiceId));
        var api = azure.Apps[ApiAppName];
        api.Settings.Add(new FakeSetting(EmailEndpointSetting, EmailEndpoint));
        api.Settings.Add(new FakeSetting(EmailSenderAddressSetting, EmailSenderAddress));
        api.Settings.Add(new FakeSetting(EmailSignInUrlSetting, EmailSignInUrl));
    }

    /// <summary>The value of a setting the script sent to az, or null if it sent none.</summary>
    internal string? Received(string settingName) =>
        ReceivedSettings.LastOrDefault(setting => setting.Name == settingName)?.Value;

    private static FakeApp NewApp(string planId, string hostName)
    {
        var app = new FakeApp { PlanId = planId, DefaultHostName = hostName, FtpsState = "AllAllowed" };
        app.BasicAuth[ScmPolicy] = Allowed;
        app.BasicAuth[FtpPolicy] = Allowed;
        foreach (var name in DryRunScenario.ApplicationInsightsSettings)
            app.Settings.Add(new FakeSetting(name, "portal-value"));
        return app;
    }
}

/// <summary>The kinds of change the fake az can be told to ignore (exit 0, change nothing).</summary>
internal static class FakeChange
{
    internal const string Identity = "identity";
    internal const string AppSettings = "appsettings";

    // The setting names are stored, but every value is replaced by a wrong one
    internal const string AppSettingValues = "appsetting-values";
    internal const string Ftps = "ftps";
    internal const string HealthCheck = "healthcheck";
    internal const string BasicAuth = "basicauth";
    internal const string Firewall = "firewall";

    // az provider register exits 0, but the provider stays in its registration state
    internal const string ProviderRegistration = "provider-registration";
}

/// <summary>Patterns of az reads, for <see cref="FakeAzure.FailingReads"/>.</summary>
internal static class FakeRead
{
    // The real Azure CLI holds the plan id of a web app under serverFarmId (#177)
    internal const string PlanId = @"^webapp show .*serverFarmId";
    internal const string PlanTier = @"^appservice plan show .*sku\.tier";
    internal const string ProviderState = @"^provider show ";
}
