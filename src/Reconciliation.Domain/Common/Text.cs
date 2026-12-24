namespace Reconciliation.Domain.Common;

internal static class Text
{
    /// <summary>
    /// Returns the value without surrounding spaces, or throws if it is blank or too long. The database
    /// columns use the same limits, so a document the domain accepts can always be saved.
    /// </summary>
    public static string Required(string? value, int maxLength, string name)
    {
        var text = value?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            throw new DomainException($"{name} is required.");
        }

        if (text.Length > maxLength)
        {
            throw new DomainException($"{name} cannot be longer than {maxLength} characters.");
        }

        return text;
    }
}
