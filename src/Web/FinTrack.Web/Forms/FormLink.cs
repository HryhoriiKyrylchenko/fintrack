using Microsoft.AspNetCore.Components;

namespace FinTrack.Web.Forms;

/// <summary>
/// The address of one of the three forms (<c>entries/new</c>, <c>allocate</c>, <c>accounts/balances</c>). It is not a string, so
/// a link can only be made from it with <see cref="From"/>, which says where the form returns (plan 2c E20).
/// </summary>
public readonly record struct FormLink
{
    private readonly string address;

    /// <summary>The form at <paramref name="address"/>, relative to the base address, with its query.</summary>
    public FormLink(string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        this.address = address;
    }

    /// <summary>The page the owner is on, relative to the base address, with its query: the start of a form opened here.</summary>
    public static string Here(NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        return navigation.ToBaseRelativePath(navigation.Uri);
    }

    /// <summary>The link: the form's address with <c>from=</c><paramref name="start"/>, escaped once.</summary>
    public string From(string? start) =>
        $"{address}{(address.Contains('?', StringComparison.Ordinal) ? '&' : '?')}from={Uri.EscapeDataString(start ?? ReturnAddress.Overview)}";

    /// <inheritdoc />
    public override string ToString() => $"FormLink({address})";
}
