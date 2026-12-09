using System.Text.RegularExpressions;
using DataTrustHub.Features.Tests.AzureSetup.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.AzureSetup;

// #180 follow-up AC1-AC5: before its first az communication command, infra/setup.ps1 reads the registration state of
// the resource provider Microsoft.Communication with a read that stops the script when it fails, registers the
// subscription for it (--wait) only when it is not Registered, reads the state back and stops when it is still not
// Registered; a dry run (signed in or out) plans the registration and changes nothing, even without the communication
// extension. AC8: a signed-in dry run on an unregistered provider reads no email resource and plans them all.
// The "nothing to change" second run is SetupScriptRunTests (FullyConfigured holds a registered provider).
// Runs against the stateful fake az; the real Azure CLI is never on PATH.
public class SetupScriptProviderTests
{
    private const string ProviderShow = "provider show --namespace " + FakeAzure.CommunicationProviderNamespace +
        " --query registrationState --output tsv";
    // Any register command for the provider, with or without --wait
    private const string ProviderRegisterPrefix = "provider register --namespace " + FakeAzure.CommunicationProviderNamespace;
    private const string ProviderRegister = ProviderRegisterPrefix + " --wait";
    private const string PlannedProviderRegister = "az " + ProviderRegister;
    private const string CommunicationCommand = "communication ";
    private const string Unregistered = "Unregistered";
    private const string Registering = "Registering";

    // #180 follow-up AC8: the email resource commands and the placeholders a dry run plans them with
    private const string EmailServiceList = "communication email list ";
    private const string CommunicationServiceList = "communication list ";
    private const string EmailServiceCreate = "communication email create ";
    private const string DomainCreate = "communication email domain create ";
    private const string CommunicationServiceCreate = "communication create ";
    private const string LinkCommand = "communication update ";
    private const string RoleCreate = "role assignment create ";
    private const string DomainIdPlaceholder = "<managed domain resource id>";
    private const string CommunicationIdPlaceholder = "<Communication Services resource id>";

    // The line of infra/setup.ps1 that keeps a dry run from reading the email resources after it only planned
    // the registration (removed by a variant to show the fake catches the regression)
    private const string SkipCommunicationReads = "if ($WhatIf) { $script:CanReadCommunication = $false }";

    // A printed dry-run command: "  az <command> ..."
    private static readonly Regex PlannedCommand = new(@"^\s*az (?<call>.*)$", RegexOptions.Multiline);

    // AC1: the state is read, with the spec's command, before the first az communication command
    [Theory]
    [InlineData(FakeAzure.ProviderNotRegistered)]
    [InlineData(FakeAzure.ProviderRegistered)]
    public void RealRun_AnyProviderState_ReadsTheStateBeforeTheFirstCommunicationCommand(string providerState)
    {
        var azure = FakeAzure.NothingConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = providerState;

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        var calls = result.AzCalls.ToList();
        var read = calls.IndexOf(ProviderShow);
        var firstCommunication = calls.FindIndex(call => call.StartsWith(CommunicationCommand, StringComparison.Ordinal));
        Assert.True(read >= 0, $"No provider state read in:{Environment.NewLine}{string.Join(Environment.NewLine, calls)}");
        Assert.True(firstCommunication > read, $"An az communication command runs before the provider state read:{Environment.NewLine}{string.Join(Environment.NewLine, calls)}");
    }

    // AC1: a failed read stops the script with an error naming the step, before any az communication command
    [Fact]
    public void RealRun_ProviderStateReadFails_StopsNamingTheStep()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;
        azure.FailingReads.Add(FakeRead.ProviderState);

        var result = SetupScriptRun.RealRun(azure);

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(result.ErrorContains(FakeAzure.CommunicationProviderNamespace), result.StandardError);
        Assert.Empty(result.ChangeCalls);
        Assert.DoesNotContain(result.AzCalls, call => call.StartsWith(CommunicationCommand, StringComparison.Ordinal));
    }

    // AC2: a registered provider is left alone
    [Fact]
    public void RealRun_ProviderRegistered_RunsNoRegisterCommand()
    {
        var result = SetupScriptRun.RealRun(FakeAzure.FullyConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.DoesNotContain(result.AzCalls, call => call.StartsWith(ProviderRegisterPrefix, StringComparison.Ordinal));
    }

    // AC3: any state other than Registered (an empty answer included) registers the provider once, with --wait,
    // and nothing else changes on an otherwise configured environment
    [Theory]
    [InlineData(FakeAzure.ProviderNotRegistered)]
    [InlineData(Unregistered)]
    [InlineData(Registering)]
    [InlineData("")]
    public void RealRun_ProviderNotRegistered_RegistersItOnce(string providerState)
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = providerState;

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        var change = Assert.Single(result.ChangeCalls);
        Assert.StartsWith(ProviderRegister, change);
        Assert.Equal(FakeAzure.ProviderRegistered, result.FinalState.CommunicationProviderState);
    }

    // AC3: after the registration the state is read back with the same read
    [Fact]
    public void RealRun_ProviderNotRegistered_ReadsTheStateBack()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;

        var result = SetupScriptRun.RealRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        var calls = result.AzCalls.ToList();
        var register = calls.FindIndex(call => call.StartsWith(ProviderRegister, StringComparison.Ordinal));
        Assert.True(register >= 0, string.Join(Environment.NewLine, calls));
        Assert.Contains(ProviderShow, calls.Skip(register + 1));
    }

    // AC3: az exits 0 but the provider stays unregistered: the script stops naming the step, before any az
    // communication command
    [Fact]
    public void RealRun_RegistrationNotApplied_StopsNamingTheStep()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;
        azure.IgnoredChanges.Add(FakeChange.ProviderRegistration);

        var result = SetupScriptRun.RealRun(azure);

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(result.ErrorContains("register", StringComparison.OrdinalIgnoreCase), result.StandardError);
        Assert.True(result.ErrorContains(FakeAzure.CommunicationProviderNamespace), result.StandardError);
        Assert.DoesNotContain(result.AzCalls, call => call.StartsWith(CommunicationCommand, StringComparison.Ordinal));
    }

    // AC2/AC3: the second run after a first one that registered the provider does not register it again
    [Fact]
    public void RealRun_SecondRunAfterRegistration_RunsNoRegisterCommand()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;
        var first = SetupScriptRun.RealRun(azure);
        Assert.True(first.ExitCode == 0, first.Output);

        var second = SetupScriptRun.RealRun(first.FinalState);

        Assert.True(second.ExitCode == 0, second.Output);
        Assert.Empty(second.ChangeCalls);
    }

    // AC4: a signed-in dry run prints the register command once, runs no change and reads nothing back
    [Fact]
    public void DryRun_ProviderNotRegistered_PrintsTheRegisterCommandAndChangesNothing()
    {
        var azure = FakeAzure.FullyConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;

        var result = SetupScriptRun.DryRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        var planned = PlannedCommand.Matches(result.StandardOutput).Select(match => "az " + match.Groups["call"].Value.Trim());
        Assert.Single(planned, call => call == PlannedProviderRegister);
        Assert.Empty(result.ChangeCalls);
        Assert.Equal(FakeAzure.ProviderNotRegistered, result.FinalState.CommunicationProviderState);
        Assert.Single(result.AzCalls, call => call == ProviderShow);
    }

    [Fact]
    public void DryRun_ProviderRegistered_DoesNotPlanTheRegisterCommand()
    {
        var result = SetupScriptRun.DryRun(FakeAzure.FullyConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.DoesNotContain(PlannedProviderRegister, result.StandardOutput);
    }

    // AC4: a signed-out dry run reads nothing and plans the registration
    [Fact]
    public void DryRun_SignedOut_PlansTheRegisterCommand()
    {
        var result = SetupScriptDryRun.Run(DryRunScenario.SignedOut, SetupScriptDryRun.WhatIfSwitch);

        Assert.True(result.ExitCode == 0, result.Output);
        var planned = PlannedCommand.Matches(result.Output).Select(match => "az " + match.Groups["call"].Value.Trim());
        Assert.Single(planned, call => call == PlannedProviderRegister);
    }

    // AC5: without the communication extension a signed-in dry run still reads the state and plans the registration
    [Fact]
    public void DryRun_CommunicationExtensionMissing_StillPlansTheRegisterCommand()
    {
        var azure = FakeAzure.NothingConfigured(FakeAzure.FreeTier);
        azure.CommunicationExtension = false;

        var result = SetupScriptRun.DryRun(azure);

        Assert.Contains(ProviderShow, result.AzCalls);
        Assert.True(result.OutputContains(PlannedProviderRegister), result.Output);
        Assert.Empty(result.ChangeCalls);
    }

    // AC8: a signed-in dry run on an unregistered provider runs no az communication command at all (not even a
    // list, which fails in real Azure and in the fake), whether the email resources exist or not, and succeeds
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DryRun_ProviderNotRegistered_RunsNoCommunicationCommand(bool emailResourcesExist)
    {
        var azure = UnregisteredProvider(emailResourcesExist);

        var result = SetupScriptRun.DryRun(azure);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.DoesNotContain(result.AzCalls, call => call.StartsWith(CommunicationCommand, StringComparison.Ordinal));
        Assert.Empty(result.ChangeCalls);
    }

    // AC8: the email resources are treated as not existing, so each create is planned once
    [Theory]
    [InlineData(EmailServiceCreate, false)]
    [InlineData(DomainCreate, false)]
    [InlineData(CommunicationServiceCreate, false)]
    [InlineData(EmailServiceCreate, true)]
    [InlineData(DomainCreate, true)]
    [InlineData(CommunicationServiceCreate, true)]
    public void DryRun_ProviderNotRegistered_PlansTheEmailResourceCreate(string command, bool emailResourcesExist)
    {
        var result = SetupScriptRun.DryRun(UnregisteredProvider(emailResourcesExist));

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Single(PlannedCalls(result), call => call.StartsWith(command, StringComparison.Ordinal));
    }

    // AC8: the link and the role assignment are planned with the existing placeholders for the ids not read
    [Theory]
    [InlineData(LinkCommand, DomainIdPlaceholder)]
    [InlineData(RoleCreate, CommunicationIdPlaceholder)]
    public void DryRun_ProviderNotRegistered_PlansTheWiringWithPlaceholders(string command, string placeholder)
    {
        var result = SetupScriptRun.DryRun(UnregisteredProvider(emailResourcesExist: true));

        Assert.True(result.ExitCode == 0, result.Output);
        var call = Assert.Single(PlannedCalls(result), call => call.StartsWith(command, StringComparison.Ordinal));
        Assert.Contains(placeholder, call);
    }

    // AC8: the fake models real Azure: a dry run that would still list the email resources after only planning
    // the registration fails, so the tests above would catch that regression
    [Fact]
    public void DryRunOfVariant_ReadsEmailResourcesOnUnregisteredProvider_Fails()
    {
        var result = SetupScriptRun.DryRunOfVariant(UnregisteredProvider(emailResourcesExist: false), SkipCommunicationReads, string.Empty);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(result.AzCalls, call => call.StartsWith(CommunicationCommand, StringComparison.Ordinal));
    }

    // AC8: real runs are unchanged: they register the provider first, so their lists succeed and the email
    // resources are created
    [Fact]
    public void RealRun_ProviderNotRegistered_RegistersThenCreatesTheEmailResources()
    {
        var result = SetupScriptRun.RealRun(UnregisteredProvider(emailResourcesExist: false));

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains(result.AzCalls, call => call.StartsWith(EmailServiceList, StringComparison.Ordinal));
        Assert.Single(result.FinalState.EmailServices);
        Assert.Single(result.FinalState.CommunicationServices);
    }

    // AC8: with the provider registered a signed-in dry run still reads the email resources and plans no create
    [Theory]
    [InlineData(EmailServiceList)]
    [InlineData(CommunicationServiceList)]
    public void DryRun_ProviderRegistered_ReadsTheEmailResources(string list)
    {
        var result = SetupScriptRun.DryRun(FakeAzure.FullyConfigured(FakeAzure.FreeTier));

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains(result.AzCalls, call => call.StartsWith(list, StringComparison.Ordinal));
        Assert.DoesNotContain(PlannedCalls(result), call => call.StartsWith(EmailServiceCreate, StringComparison.Ordinal));
    }

    // A subscription not registered for Microsoft.Communication, with or without the email resources in the fake
    private static FakeAzure UnregisteredProvider(bool emailResourcesExist)
    {
        var azure = emailResourcesExist
            ? FakeAzure.FullyConfigured(FakeAzure.FreeTier)
            : FakeAzure.NothingConfigured(FakeAzure.FreeTier);
        azure.CommunicationProviderState = FakeAzure.ProviderNotRegistered;
        return azure;
    }

    // The az commands a dry run printed, without the leading "az "
    private static IEnumerable<string> PlannedCalls(SetupRunResult result) =>
        PlannedCommand.Matches(result.StandardOutput).Select(match => match.Groups["call"].Value.Trim());
}
