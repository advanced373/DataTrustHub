using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DataTrustHub.Features.Tests.WebApp.Helpers;

// The WebApp pages, API routes, API bodies and error codes issue #190 is about: the edit forms of an
// organization (platform admin), a policy and a clearance (organization admin)
internal static partial class AdminEditSpec
{
    // WebApp pages
    internal const string OrganizationsPath = "/Admin/Organizations";
    internal const string MyOrganizationsPath = "/Organizations";
    internal const string CreateOrganizationPath = "/Admin/Organizations/Create";

    // The API routes the WebApp calls, relative to its base address
    internal const string ApiOrganizations = "admin/organizations";
    internal const string ApiMyOrganizations = "organizations/mine";

    // The API's membership role of an organization admin (ADR-0014)
    internal const string OrgAdminRole = "OrgAdmin";
    internal const string MemberRole = "Member";

    // The API's error codes and descriptions (the WebApp shows the description)
    internal const string OrganizationNameInUseCode = "Organization.NameAlreadyInUse";
    internal const string OrganizationNameInUseDescription = "An organization with this name already exists.";
    internal const string OrganizationNotFoundCode = "Organization.NotFound";
    internal const string OrganizationNotFoundDescription = "The organization was not found.";
    internal const string PolicyNameInUseCode = "Policy.NameAlreadyInUse";
    internal const string PolicyNameInUseDescription = "A policy with this name already exists for the given organization.";
    internal const string PolicyNotFoundCode = "Policy.NotFound";
    internal const string PolicyNotFoundDescription = "The policy was not found.";
    internal const string CannotChangeOwnCode = "Clearance.CannotChangeOwn";
    internal const string CannotChangeOwnDescription =
        "An organization admin cannot change their own clearance. Another organization admin must change it.";
    internal const string ClearanceNotFoundCode = "Clearance.NotFound";
    internal const string ClearanceNotFoundDescription = "The clearance was not found.";
    internal const string ValidationCode = "Validation.General";
    internal const string ValidationDescription = "One or more validation errors occurred";

    // The fields of the WebApp's edit forms
    internal const string NameInput = "Name";
    internal const string LevelInput = "LevelPriority";

    // The request fields of the update endpoints (ADR-0029)
    internal const string NameField = "name";
    internal const string LevelNameField = "classificationLevelName";
    internal const string LevelPriorityField = "classificationLevelPriority";

    internal static string EditOrganizationPath(Guid organizationId) => $"{OrganizationsPath}/{organizationId}/Edit";

    internal static string PoliciesPath(Guid organizationId) => $"{MyOrganizationsPath}/{organizationId}/Policies";

    internal static string CreatePolicyPath(Guid organizationId) => $"{PoliciesPath(organizationId)}/Create";

    internal static string EditPolicyPath(Guid organizationId, Guid policyId) =>
        $"{PoliciesPath(organizationId)}/{policyId}/Edit";

    internal static string ClearancesPath(Guid organizationId) => $"{MyOrganizationsPath}/{organizationId}/Clearances";

    internal static string GrantClearancePath(Guid organizationId) => $"{ClearancesPath(organizationId)}/Grant";

    internal static string EditClearancePath(Guid organizationId, Guid clearanceId) =>
        $"{ClearancesPath(organizationId)}/{clearanceId}/Edit";

    internal static string ApiOrganization(Guid organizationId) => $"{ApiOrganizations}/{organizationId}";

    internal static string ApiPolicies(Guid organizationId) => $"organizations/{organizationId}/policies";

    internal static string ApiPolicy(Guid organizationId, Guid policyId) => $"{ApiPolicies(organizationId)}/{policyId}";

    internal static string ApiMembers(Guid organizationId) => $"organizations/{organizationId}/members";

    internal static string ApiClearances(Guid organizationId) => $"organizations/{organizationId}/clearances";

    internal static string ApiClearance(Guid organizationId, Guid clearanceId) =>
        $"{ApiClearances(organizationId)}/{clearanceId}";

    internal static string ErrorBody(string code, string description) =>
        JsonSerializer.Serialize(new { code, description });

    // A ValidationError body: the summary plus one error per invalid field
    internal static string ValidationBody(params string[] descriptions) =>
        JsonSerializer.Serialize(new
        {
            code = ValidationCode,
            description = ValidationDescription,
            errors = descriptions.Select(description => new { code = NameField, description })
        });

    internal static string OrganizationBody(Guid id, string name) => JsonSerializer.Serialize(new { id, name });

    internal static string OrganizationsBody(Guid id, string name) =>
        JsonSerializer.Serialize(new[] { new { id, name } });

    internal static string MyOrganizationsBody(Guid organizationId, string organizationName, string role) =>
        JsonSerializer.Serialize(new[] { new { organizationId, organizationName, membershipId = Guid.NewGuid(), role } });

    internal static string PolicyBody(Guid id, string name, Guid organizationId) =>
        JsonSerializer.Serialize(new { id, name, organizationId });

    internal static string PoliciesBody(Guid id, string name, Guid organizationId) =>
        JsonSerializer.Serialize(new[] { new { id, name, organizationId } });

    internal static string MembersBody(Guid userId, string email) =>
        JsonSerializer.Serialize(new[] { new { membershipId = Guid.NewGuid(), userId, email, role = MemberRole } });

    internal static string ClearanceBody(EditedClearance clearance) => JsonSerializer.Serialize(ClearanceJson(clearance));

    internal static string ClearancesBody(EditedClearance clearance) =>
        JsonSerializer.Serialize(new[] { ClearanceJson(clearance) });

    // The value of a field of a JSON request body, matched without regard to case
    internal static JsonElement? FieldOf(string body, string field)
    {
        using var document = JsonDocument.Parse(body);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (string.Equals(property.Name, field, StringComparison.OrdinalIgnoreCase))
                return property.Value.Clone();
        }
        return null;
    }

    internal static bool HasField(string body, string field) => FieldOf(body, field) is not null;

    // The options of the <select> whose name is the given field: each value with its text
    internal static IReadOnlyList<(string Value, string Text)> OptionsOf(string html, string field)
    {
        var select = new Regex($"<select[^>]*name=\"{field}\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline)
            .Match(html);
        if (!select.Success) throw new InvalidOperationException($"The page has no select named {field}.");
        return OptionElement().Matches(select.Groups["options"].Value)
            .Select(match => (match.Groups["value"].Value, match.Groups["text"].Value.Trim()))
            .ToList();
    }

    // The value of the selected option of the <select> whose name is the given field, or null
    internal static string? SelectedOptionOf(string html, string field)
    {
        var select = new Regex($"<select[^>]*name=\"{field}\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline)
            .Match(html);
        if (!select.Success) return null;
        var selected = SelectedOption().Match(select.Groups["options"].Value);
        return selected.Success ? selected.Groups["value"].Value : null;
    }

    // The value attribute of the <input> whose name is the given field, or null
    internal static string? InputValueOf(string html, string field)
    {
        var input = new Regex($"<input[^>]*name=\"{field}\"[^>]*>", RegexOptions.Singleline).Match(html);
        if (!input.Success) return null;
        var value = ValueAttribute().Match(input.Value);
        return value.Success ? WebUtility.HtmlDecode(value.Groups["value"].Value) : null;
    }

    internal static bool HasFormField(string html, string field) =>
        Regex.IsMatch(html, $"<(input|select|textarea)[^>]*name=\"{field}\"", RegexOptions.IgnoreCase);

    internal static bool IsPostTo(string formTag, string path) =>
        formTag.Contains($"action=\"{path}\"", StringComparison.OrdinalIgnoreCase)
        && formTag.Contains("method=\"post\"", StringComparison.OrdinalIgnoreCase);

    // Collapses runs of whitespace so alert markup can be matched regardless of indentation
    internal static string Collapse(string html) => Regex.Replace(html, "\\s+", " ");

    internal static bool HasSuccessAlert(string html) =>
        Collapse(html).Contains("class=\"alert alert-success", StringComparison.Ordinal);

    // An error shown as an alert after a redirect (warning or danger), not as a success
    internal static bool HasErrorAlert(string html, string message) =>
        Regex.IsMatch(Collapse(html),
            $"class=\"alert alert-(warning|danger)[^\"]*\" role=\"alert\"> {Regex.Escape(message)}");

    private static object ClearanceJson(EditedClearance clearance) => new
    {
        id = clearance.Id,
        name = clearance.Name,
        userId = clearance.UserId,
        policyId = clearance.PolicyId,
        classificationLevelName = clearance.LevelName,
        classificationLevelPriority = clearance.LevelPriority
    };

    [GeneratedRegex("<option[^>]*value=\"(?<value>[^\"]*)\"[^>]*>(?<text>[^<]*)</option>")]
    private static partial Regex OptionElement();

    [GeneratedRegex("<option[^>]*selected=\"selected\"[^>]*value=\"(?<value>[^\"]*)\"|<option[^>]*value=\"(?<value>[^\"]*)\"[^>]*selected=\"selected\"")]
    private static partial Regex SelectedOption();

    [GeneratedRegex("value=\"(?<value>[^\"]*)\"")]
    private static partial Regex ValueAttribute();
}

// A clearance as the API returns it
internal sealed record EditedClearance(
    Guid Id, string Name, Guid UserId, Guid PolicyId, string LevelName, int LevelPriority);
