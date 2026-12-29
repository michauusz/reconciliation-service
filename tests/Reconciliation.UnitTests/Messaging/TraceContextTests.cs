using System.Diagnostics;
using AwesomeAssertions;
using Reconciliation.Infrastructure.Messaging;

namespace Reconciliation.UnitTests.Messaging;

public sealed class TraceContextTests
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";
    private const string TraceParent = $"00-{TraceId}-b7ad6b7169203331-01";

    [Fact]
    public void Step_belongs_to_the_given_trace_and_passes_it_on()
    {
        using var step = TraceContext.Continue("test", TraceParent);

        step.TraceId.ToString().Should().Be(TraceId);
        TraceContext.Current.Should().StartWith($"00-{TraceId}-").And.NotBe(TraceParent, "it is a new step of the same trace")
            .And.HaveLength(OutboxMessage.TraceParentLength);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a trace")]
    [InlineData("|0af76519.1.")] // the format before W3C
    public void Without_a_usable_trace_a_new_one_starts(string? traceParent)
    {
        using var step = TraceContext.Continue("test", traceParent);

        step.IdFormat.Should().Be(ActivityIdFormat.W3C);
        step.ParentId.Should().BeNull();
        TraceContext.Current.Should().Be(step.Id);
    }
}
