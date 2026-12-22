using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Matching;

namespace Reconciliation.UnitTests.Domain.Matching;

public sealed class AmountToleranceTests
{
    [Theory]
    [InlineData(100.00, 100.01, true)]   // exactly at the absolute limit
    [InlineData(100.00, 99.99, true)]    // the limit works in both directions
    [InlineData(100.00, 100.02, false)]  // just above it
    public void Absolute_tolerance_includes_the_limit(decimal expected, decimal actual, bool within)
    {
        new AmountTolerance(absolute: 0.01m, percent: 0m).IsWithin(expected, actual).Should().Be(within);
    }

    [Theory]
    [InlineData(1000.00, 1005.00, true)]  // 0.5% of 1000 is 5.00
    [InlineData(1000.00, 1005.01, false)]
    public void Percent_tolerance_is_relative_to_the_order_amount(decimal expected, decimal actual, bool within)
    {
        new AmountTolerance(absolute: 0m, percent: 0.5m).IsWithin(expected, actual).Should().Be(within);
    }

    [Fact]
    public void Difference_is_accepted_when_it_fits_either_limit()
    {
        var tolerance = new AmountTolerance(absolute: 0.01m, percent: 0.5m);

        tolerance.IsWithin(1000m, 1004m).Should().BeTrue("4.00 is within 0.5% even though it exceeds 0.01");
        tolerance.IsWithin(1m, 1.01m).Should().BeTrue("0.01 is within the absolute limit even though it is 1%");
    }

    [Fact]
    public void Exact_tolerance_accepts_only_equal_amounts()
    {
        AmountTolerance.Exact.IsWithin(50m, 50m).Should().BeTrue();
        AmountTolerance.Exact.IsWithin(50m, 50.01m).Should().BeFalse();
    }

    [Fact]
    public void Negative_tolerance_is_rejected()
    {
        var act = () => new AmountTolerance(-0.01m, 0m);

        act.Should().Throw<DomainException>();
    }
}
