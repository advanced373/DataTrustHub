using System.Text.RegularExpressions;
using DataTrustHub.Features.Tests.AzureSetup.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.AzureSetup;

// #180 AC2-AC5, AC7: infra/setup.ps1 creates the email resources of ADR-0027 when they are missing (data location
// Europe), links the Communication Services resource to the Azure-managed domain, grants the API's managed identity
// the role Communication and Email Service Owner, sets the three Email__* settings from host names read from Azure,
// plans all of it with placeholders in a dry run and says how to add the missing communication extension.
// "Nothing changed when everything exists" and the idempotent second run are SetupScriptRunTests (FullyConfigured
// holds the email setup). Runs against the stateful fake az; the real Azure CLI is never on PATH.
public class SetupScriptEmailTests
{
    private const string AddExtensionCommand = "az extension add --name communication";
    private const string EmailServiceCreate = "communication email create ";
    private const string DomainCreate = "communication email domain create ";
    private const string CommunicationServiceCreate = "communication create ";
    private const string LinkCommand = "communication update ";
    private const string RoleCreate = "role assignment create ";
    private const string GlobalLocation = "--location global";
    private const string DataLocationEurope = "--data-location Europe";
    private const string StaleValue = "stale-value";
    private const string OtherPrincipalId = "99999999-8888-7777-6666-555555555555";

    // A printed dry-run command: "  az <command> ..."
    private static readonly Regex PlannedCommand = new(@"^\s*az (?<call>.*)$", RegexOptions.Multiline);

    // A placeholder in a printed command, quoted when it holds spaces: <...> or "<...>"
    private const string Placeholder = "\"?<[^>]+>\"?";

    // AC2: each email resource is created once, global, with the spec's flags
    [Theory]
    [InlineData(EmailServiceCreate, "--name " + FakeAzure.EmailServiceName, GlobalLocation, DataLocationEurope)]
    [InlineData(DomainCreate, "--domain-name " + FakeAzure.ManagedDomainName,
        "--email-service-name " + FakeAzure.EmailServiceName, "--domain-management AzureManaged")]
    [InlineData(CommunicationServiceCreate, "--name " + FakeAzure.CommunicationServiceName, GlobalLocation, DataLocationEurope)]
    public void RealRun_NothingConfigured_CreatesTheEmailResourceOnce(string command, params string[] flags)
    {
        var result = SetupScriptRun.RealRun(FakeAzure.NothingConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        var call = Assert.Single(result.ChangeCalls, call => call.StartsWith(command, StringComparison.Ordinal));
        Assert.All(flags, flag => Assert.Contains(flag, call));
    }

    // AC2.4: the Communication Services resource ends up linked to the managed domain the run created
    [Fact]
    public void RealRun_NothingConfigured_LinksTheManagedDomain()
    {
        var result = SetupScriptRun.RealRun(FakeAzure.NothingConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        var service = Assert.Single(result.FinalState.CommunicationServices);
        Assert.Equal(new[] { FakeAzure.ManagedDomainId }, service.LinkedDomains);
    }

    [Fact]
    public void RealRun_DomainNotLinked_OnlyLinksIt()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationServices[0].LinkedDomains.Clear();

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        var call = Assert.Single(result.ChangeCalls);
        Assert.StartsWith(LinkCommand, call);
        Assert.Contains("--linked-domains " + FakeAzure.ManagedDomainId, call);
    }

    // AC3: the API's managed identity, enabled by the same run, gets the role on the Communication Services resource
    [Fact]
    public void RealRun_NothingConfigured_GrantsTheApiIdentityTheEmailRole()
    {
        var result = SetupScriptRun.RealRun(FakeAzure.NothingConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        var expected = new FakeRoleAssignment(FakeAzure.ApiPrincipalId, FakeAzure.EmailRoleName, FakeAzure.CommunicationServiceId);
        Assert.Equal(new[] { expected }, result.FinalState.RoleAssignments);
    }

    // AC3: another principal holding the role does not count; the API's identity gets it, nothing else changes
    [Fact]
    public void RealRun_OnlyAnotherPrincipalHasTheRole_GrantsItToTheApiOnly()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.RoleAssignments = [new FakeRoleAssignment(OtherPrincipalId, FakeAzure.EmailRoleName, FakeAzure.CommunicationServiceId)];

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.StartsWith(RoleCreate, Assert.Single(result.ChangeCalls));
        Assert.Contains(new FakeRoleAssignment(FakeAzure.ApiPrincipalId, FakeAzure.EmailRoleName, FakeAzure.CommunicationServiceId),
            result.FinalState.RoleAssignments);
    }

    // AC4: the three settings, built from the host names of the resources the run created and of the WebApp
    [Theory]
    [InlineData(FakeAzure.EmailEndpointSetting, FakeAzure.EmailEndpoint)]
    [InlineData(FakeAzure.EmailSenderAddressSetting, FakeAzure.EmailSenderAddress)]
    [InlineData(FakeAzure.EmailSignInUrlSetting, FakeAzure.EmailSignInUrl)]
    public void RealRun_NothingConfigured_SetsTheEmailSetting(string settingName, string expectedValue)
    {
        var result = SetupScriptRun.RealRun(FakeAzure.NothingConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        var setting = Assert.Single(result.FinalState.Apps[FakeAzure.ApiAppName].Settings, setting => setting.Name == settingName);
        Assert.Equal(expectedValue, setting.Value);
    }

    // AC4: only the setting that differs is written
    [Theory]
    [InlineData(FakeAzure.EmailEndpointSetting, FakeAzure.EmailEndpoint)]
    [InlineData(FakeAzure.EmailSenderAddressSetting, FakeAzure.EmailSenderAddress)]
    [InlineData(FakeAzure.EmailSignInUrlSetting, FakeAzure.EmailSignInUrl)]
    public void RealRun_EmailSettingDiffers_WritesOnlyThatSetting(string settingName, string expectedValue)
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        var settings = azure.Apps[FakeAzure.ApiAppName].Settings;
        settings[settings.FindIndex(setting => setting.Name == settingName)] = new FakeSetting(settingName, StaleValue);

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(new[] { new FakeSetting(settingName, expectedValue) }, result.FinalState.ReceivedSettings);
    }

    // AC5: a dry run on an environment without the email resources prints every new command, with placeholders
    // for the ids that do not exist yet (the change calls themselves are SetupScriptRunTests.DryRun_SignedIn_ChangesNothing)
    [Theory]
    [InlineData(EmailServiceCreate + ".*" + DataLocationEurope)]
    [InlineData(DomainCreate + ".*--domain-management AzureManaged")]
    [InlineData(CommunicationServiceCreate + ".*" + DataLocationEurope)]
    [InlineData(LinkCommand + ".*--linked-domains " + Placeholder)]
    [InlineData(RoleCreate + ".*--assignee-object-id " + Placeholder + ".*--scope " + Placeholder)]
    public void DryRun_NothingConfigured_PrintsTheEmailCommand(string commandPattern)
    {
        var result = SetupScriptRun.DryRun(FakeAzure.NothingConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        var planned = PlannedCommand.Matches(result.StandardOutput).Select(match => match.Groups["call"].Value.Trim());
        Assert.Single(planned, call => Regex.IsMatch(call, "^" + commandPattern));
        Assert.Empty(result.FinalState.EmailServices);
    }

    // AC2: the missing extension stops a real run before any change, saying how to add it
    [Fact]
    public void RealRun_CommunicationExtensionMissing_StopsSayingHowToAddIt()
    {
        var azure = FakeAzure.NothingConfigured(FakeAzure.FreeTier);
        azure.CommunicationExtension = false;

        var result = SetupScriptRun.RealRun(azure);

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(result.ErrorContains(AddExtensionCommand), result.Output);
        Assert.Empty(result.ChangeCalls);
    }

    [Fact]
    public void DryRun_CommunicationExtensionMissing_SaysHowToAddIt()
    {
        var azure = FakeAzure.NothingConfigured(FakeAzure.FreeTier);
        azure.CommunicationExtension = false;

        var result = SetupScriptRun.DryRun(azure);

        Assert.True(result.OutputContains(AddExtensionCommand), result.Output);
        Assert.Empty(result.ChangeCalls);
    }
}
