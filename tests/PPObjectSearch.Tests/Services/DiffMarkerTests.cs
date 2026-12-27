using PPObjectSearch.Views;

namespace PPObjectSearch.Tests.Services;

/// <summary>A changed line in a diff is marked in the gutter, not by its colour alone.</summary>
public class DiffMarkerTests
{
    [Theory]
    [InlineData(DiffSide.Left, "−")]
    [InlineData(DiffSide.Right, "+")]
    [InlineData(null, "")]
    public void A_changed_line_is_marked_minus_where_it_went_and_plus_where_it_came(DiffSide? side, string marker)
    {
        Assert.Equal(marker, DiffDocument.Marker(side));
    }
}
