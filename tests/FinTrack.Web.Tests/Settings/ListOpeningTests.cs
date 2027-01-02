using FinTrack.Web.Settings;

namespace FinTrack.Web.Tests.Settings;

/// <summary>When an opened list is scrolled to the current value.</summary>
public class ListOpeningTests
{
    private static readonly string[] Items = ["Africa/Abidjan", "Europe/London", "Europe/Warsaw"];

    private readonly ListOpening opening = new();

    [Fact]
    public void AfterOpeningWithTheValuesText_TheValueIsScrolledTo()
    {
        opening.Changed(true);

        opening.IndexToShow(Items, "Europe/Warsaw", "Europe/Warsaw", "Warsaw", "Warsaw").ShouldBe(2);
    }

    // The mark is drawn again when the arrows or the typing move the selection.
    [Fact]
    public void OncePerOpening()
    {
        opening.Changed(true);
        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBe(2);

        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBeNull();

        opening.Changed(false);
        opening.Changed(true);
        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBe(2);
    }

    [Theory]
    [InlineData("europe/", "Europe/Warsaw")]
    [InlineData("", "Europe/Warsaw")]
    [InlineData(null, "Europe/Warsaw")]
    [InlineData("Europe/Warsaw", null)]
    [InlineData("Europe/Warsaw", "Europe/London")]
    public void OpenedWithOtherText_OrWithoutThatValue_NothingIsScrolled_AlsoLater(string? text, string? value)
    {
        opening.Changed(true);

        Index("Europe/Warsaw", value, text).ShouldBeNull();
        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBeNull();
    }

    [Fact]
    public void AClosedList_IsNotScrolled()
    {
        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBeNull();

        opening.Changed(true);
        opening.Changed(false);

        Index("Europe/Warsaw", "Europe/Warsaw", "Europe/Warsaw").ShouldBeNull();
    }

    private int? Index(string option, string? value, string? text) => opening.IndexToShow(Items, option, value, text, value);
}
