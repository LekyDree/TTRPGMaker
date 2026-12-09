using System.Text.RegularExpressions;

namespace TTRPGMaker.Api.Common;

/// <summary>
/// The one place that defines what a stored email address looks like and
/// what counts as a valid one. Emails are stored trimmed and lowercase, so
/// "Bob@Example.com" and "bob@example.com" are the same account - the unique
/// index on Users.Email then only has to compare exact strings, the same
/// approach used for tag names.
///
/// Validation is deliberately strict and simple rather than a full RFC 5322
/// parser: ordinary ASCII addresses of the form local@domain.tld. It rejects
/// display names ("Bob &lt;bob@example.com&gt;"), quoted local parts, IP-address
/// domains, domains with no dot, and non-ASCII (internationalized) addresses -
/// none of which a normal sign-up form should accept.
/// </summary>
public static class EmailAddresses
{
    // RFC 5321 limits.
    private const int MaxTotalLength = 254;
    private const int MaxLocalPartLength = 64;

    // local part: letters, digits and the usual symbols, with single dots between
    //             pieces (no leading, trailing or doubled dots)
    // domain:     one or more labels of letters/digits/hyphens (1-63 characters,
    //             not starting or ending with a hyphen) ending in a letters-only
    //             top-level domain of 2-63 characters
    private static readonly Regex Pattern = new(
        @"\A[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*" +
        @"@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    /// <summary>Returns the stored form of an email: trimmed and lowercase (empty if nothing was given).</summary>
    public static string Normalize(string? email) =>
        email is null ? string.Empty : email.Trim().ToLowerInvariant();

    /// <summary>
    /// Checks an already-normalized email. Returns an error message, or null
    /// if it's a valid address.
    /// </summary>
    public static string? Validate(string normalizedEmail)
    {
        const string invalid = "Enter a valid email address, like name@example.com.";

        // Cheap checks first: they also bound how much text the pattern ever sees.
        if (normalizedEmail.Length == 0 || normalizedEmail.Length > MaxTotalLength)
        {
            return invalid;
        }

        var at = normalizedEmail.IndexOf('@');
        if (at < 1 || at > MaxLocalPartLength)
        {
            return invalid;
        }

        try
        {
            return Pattern.IsMatch(normalizedEmail) ? null : invalid;
        }
        catch (RegexMatchTimeoutException)
        {
            return invalid;
        }
    }
}
