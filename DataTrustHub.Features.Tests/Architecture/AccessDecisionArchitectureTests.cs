using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DataTrustHub.Domain.Access;
using NetArchTest.Rules;
using Xunit;
using static DataTrustHub.Features.Tests.Architecture.ArchitectureConstants;

namespace DataTrustHub.Features.Tests.Architecture;

// #216 AC9 (ADR-0032): the access decision depends on nothing but its own attributes, so another kind of resource
// can use it, and its contract is subject, action, resource and context in, decision and reason out
public class AccessDecisionArchitectureTests
{
    private const string AccessNamespace = DomainNamespace + NamespaceSeparator + "Access";
    private const string SolutionPrefix = "DataTrustHub.";

    // Clocks and I/O the decision must not reach. DateTime.UtcNow is not a dependency NetArchTest can see:
    // AccessDecisionPointTests proves that the request's time alone decides
    private static readonly string[] Impure =
        ["System.TimeProvider", "System.IO", "System.Net", "System.Threading.Tasks", "System.Data"];

    private static readonly Regex FileWords =
        new("file|dataitem|content|document", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    [Fact]
    public void AccessTypes_DependOnNoOtherPartOfTheSolutionNoClockAndNoIo()
    {
        var otherNamespaces = new[] { DomainAssembly, SharedKernelAssembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(ns => ns.StartsWith(SolutionPrefix, StringComparison.Ordinal))
            .Where(ns => ns != AccessNamespace && ns != DomainNamespace)
            .Distinct()
            .ToArray();
        Assert.NotEmpty(otherNamespaces);
        var selection = Types.InAssembly(DomainAssembly).That().ResideInNamespaceMatching(NamespaceOrChildren(AccessNamespace));
        ArchitectureAssert.NotEmpty(selection, "the Domain/Access types");

        var result = selection.ShouldNot().HaveDependencyOnAny([.. otherNamespaces, .. Impure]).GetResult();

        ArchitectureAssert.Passed(result, "Domain/Access must depend on no other part of the solution, no clock and no I/O");
    }

    [Fact]
    public void AccessTypes_NameNoFile()
    {
        var types = DomainAssembly.GetTypes()
            .Where(type => type.Namespace == AccessNamespace)
            .Where(type => type.GetCustomAttribute<CompilerGeneratedAttribute>() is null)
            .ToList();
        Assert.Contains(typeof(AccessResource), types);

        var offenders = types
            .SelectMany(type => type.GetProperties().Select(property => $"{type.Name}.{property.Name}").Append(type.Name))
            .Where(name => FileWords.IsMatch(name))
            .ToList();

        ArchitectureAssert.Passed(offenders, "The access decision's types must not mention files");
    }

    [Fact]
    public void AccessRequest_HoldsExactlySubjectActionResourceAndContext()
    {
        Assert.Equal(
            [nameof(AccessRequest.Subject), nameof(AccessRequest.Action), nameof(AccessRequest.Resource), nameof(AccessRequest.Context)],
            typeof(AccessRequest).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public void Decide_TakesOnlyTheRequestAndReturnsTheDecision()
    {
        var decide = typeof(AccessDecisionPoint).GetMethod(nameof(AccessDecisionPoint.Decide))!;

        Assert.Equal([typeof(AccessRequest)], decide.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Equal(typeof(AccessDecision), decide.ReturnType);
    }
}
