using Azure.Communication.Email;
using System.Net;

namespace DataTrustHub.Infrastructure.Notifications
{
    // The texts of the registration notification emails (ADR-0027), plain text and simple HTML. They hold no
    // password, no hash and no internal id; only the approval names the sign-in page, when one is configured
    internal static class RegistrationEmails
    {
        internal const string ApprovedSubject = "Your DataTrustHub account is ready";
        internal const string ApprovedText = "Your DataTrustHub registration request was approved. Your account is ready.";
        // No full stop after the URL on purpose: mail clients that auto-link plain text would take it as part of the URL
        internal const string SignInTextFormat = "You can sign in at {0}";
        internal const string ApprovedHtml = "<p>Your DataTrustHub registration request was approved. Your account is ready.</p>";
        internal const string SignInHtmlFormat = "<p>You can sign in at <a href=\"{0}\">{0}</a>.</p>";

        internal const string RejectedSubject = "Your DataTrustHub registration request";
        internal const string RejectedText =
            "Your DataTrustHub registration request was not approved, so no account was created.";
        internal const string RejectedHtml =
            "<p>Your DataTrustHub registration request was not approved, so no account was created.</p>";

        private const string TextLineBreak = "\n\n";

        internal static EmailContent Approved(string? signInUrl)
        {
            if (string.IsNullOrWhiteSpace(signInUrl))
                return Content(ApprovedSubject, ApprovedText, ApprovedHtml);

            var text = ApprovedText + TextLineBreak + string.Format(SignInTextFormat, signInUrl);
            var html = ApprovedHtml + string.Format(SignInHtmlFormat, WebUtility.HtmlEncode(signInUrl));
            return Content(ApprovedSubject, text, html);
        }

        internal static EmailContent Rejected() =>
            Content(RejectedSubject, RejectedText, RejectedHtml);

        private static EmailContent Content(string subject, string text, string html) =>
            new(subject) { PlainText = text, Html = html };
    }
}
