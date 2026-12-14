namespace Parley.Crm.Shared;

/// <summary>
/// The name a contact is shown with: given and family name joined by one space, or the email when the contact has no name.
/// The same rule the contacts list shows, applied wherever a view names a contact.
/// </summary>
public static class ContactDisplayName
{
    public static string Of(string? firstName, string? lastName, string? email)
    {
        var name = string.Join(' ', new[] { firstName, lastName }.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
        return name.Length > 0 ? name : email ?? string.Empty;
    }
}
