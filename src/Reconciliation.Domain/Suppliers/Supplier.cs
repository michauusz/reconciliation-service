using Reconciliation.Domain.Common;

namespace Reconciliation.Domain.Suppliers;

public sealed class Supplier
{
    private Supplier(Guid id, string name, string country)
    {
        Id = id;
        Name = name;
        Country = country;
    }

    public Guid Id { get; }

    public string Name { get; }

    /// <summary>ISO 3166 two-letter code, for example PL or DE.</summary>
    public string Country { get; }

    public static Supplier Create(string name, string country)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("A supplier needs a name.");
        }

        var code = country?.Trim().ToUpperInvariant();
        if (code is not { Length: 2 } || !code.All(char.IsAsciiLetterUpper))
        {
            throw new DomainException($"'{country}' is not a two-letter country code.");
        }

        return new Supplier(Guid.CreateVersion7(), name.Trim(), code);
    }
}
