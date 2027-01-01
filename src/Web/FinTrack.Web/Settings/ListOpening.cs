namespace FinTrack.Web.Settings;

/// <summary>
/// Whether a list that has just opened is to be scrolled to the current value. MudBlazor asks for that itself, but before the
/// popover has drawn its options, so nothing moves (MudAutocomplete.OpenMenuAsync, 9.17.0).
/// </summary>
public sealed class ListOpening
{
    private bool justOpened;

    /// <summary>The field's <c>OpenChanged</c>.</summary>
    public void Changed(bool open) => justOpened = open;

    /// <summary>
    /// The index to scroll to, once the selected option is drawn: only at the first one drawn after an opening, and only when the
    /// list then shows everything, that is when the field's text is that of the value.
    /// </summary>
    /// <param name="items">The whole list.</param>
    /// <param name="option">The selected option that has been drawn.</param>
    /// <param name="value">The field's value.</param>
    /// <param name="text">The field's text.</param>
    /// <param name="label">The text the value has in the field.</param>
    public int? IndexToShow(IEnumerable<string> items, string option, string? value, string? text, string? label)
    {
        var opened = justOpened;
        justOpened = false;
        return opened && option == value && text == label ? items.TakeWhile(item => item != option).Count() : null;
    }
}
