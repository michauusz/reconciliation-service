using AwesomeAssertions;
using Reconciliation.Application.Common;

namespace Reconciliation.UnitTests.Application;

public sealed class PagedResultTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(11, 2)]
    public void Last_page_may_be_partly_filled(int totalCount, int totalPages)
    {
        new PagedResult<string>([], Page: 1, PageSize: 10, totalCount).TotalPages.Should().Be(totalPages);
    }
}
