using System.ComponentModel.DataAnnotations;
using System.Globalization;
using DataTrustHub.Services.Api;

namespace DataTrustHub.Models;

public sealed class UploadDataViewModel
{
    [Required(ErrorMessage = Messages.FileRequired)]
    public IFormFile? File { get; set; }

    // Empty keeps the file personal: only you see it
    [Display(Name = "Policy")]
    public Guid? PolicyId { get; set; }

    [Display(Name = "Classification level")]
    public int? LevelPriority { get; set; }

    // What the user may choose; filled by the controller, not posted back
    public ClassificationOptionsResponse Options { get; set; } = new([], []);
}

// The owner shares one of their items with a user, named by email, with an optional expiry date
public sealed class ShareDataItemViewModel
{
    [Required, EmailAddress, StringLength(Constants.MaxEmailLength), Display(Name = "Recipient email")]
    public string RecipientEmail { get; set; } = string.Empty;

    // A UTC day: the share expires at the end of it; empty means it never expires
    [Display(Name = "Expires after")]
    public DateOnly? ExpiresOn { get; set; }

    // Filled by the controller from the route and the API, not posted back
    public Guid DataItemId { get; set; }

    public string DataItemName { get; set; } = string.Empty;

    public IReadOnlyList<ShareResponse> Shares { get; set; } = [];

    // The value of the date input, so the entered date is kept after a refusal
    public string? ExpiresOnInput => ExpiresOn?.ToString(ShareDisplay.DateInputFormat, CultureInfo.InvariantCulture);

    // The end of the chosen UTC day, which is the start of the next one; null without an expiry date
    public DateTime? ExpiresAt => ExpiresOn?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
