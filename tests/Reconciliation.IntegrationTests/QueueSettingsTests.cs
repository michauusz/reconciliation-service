using System.Text.Json;
using AwesomeAssertions;
using Reconciliation.IntegrationTests.Setup;

namespace Reconciliation.IntegrationTests;

/// <summary>Settings that nobody misses until a message is lost, so no other test would notice that they are gone.</summary>
public sealed class QueueSettingsTests(Containers containers) : IntegrationTest(containers)
{
    [Theory]
    [InlineData(TestSystem.RequestQueue, TestSystem.DeadLetterQueue)]
    [InlineData(TestSystem.RequestQueue + ".retry-1s", TestSystem.RequestQueue)]
    [InlineData(TestSystem.RequestQueue + ".retry-2s", TestSystem.RequestQueue)]
    public async Task Queues_do_not_lose_a_message_on_its_way_to_the_next_queue(string queue, string nextQueue)
    {
        await StartWorkerAsync();

        var arguments = (await App.GetQueueAsync(queue)).GetProperty("arguments");

        arguments.GetProperty("x-queue-type").GetString().Should().Be("quorum");
        arguments.GetProperty("x-dead-letter-routing-key").GetString().Should().Be(nextQueue);
        arguments.GetProperty("x-dead-letter-strategy").GetString().Should().Be("at-least-once");
        arguments.GetProperty("x-overflow").GetString().Should().Be("reject-publish", "at-least-once does not work without it");
    }

    [Fact]
    public async Task RabbitMQ_does_not_give_up_on_a_message_by_itself()
    {
        await StartWorkerAsync();

        var arguments = (await App.GetQueueAsync(TestSystem.RequestQueue)).GetProperty("arguments");

        arguments.GetProperty("x-delivery-limit").GetInt32().Should().Be(-1, "the default is 20, and then the message would be gone before its run");
    }

    [Fact]
    public async Task Worker_takes_one_message_at_a_time_and_confirms_it()
    {
        await StartWorkerAsync();
        var consumers = new List<JsonElement>();
        await TestSystem.WaitUntilAsync("the management API shows the consumer", async () =>
        {
            consumers = [.. (await App.GetConsumersAsync()).EnumerateArray()];
            return consumers.Count > 0;
        });

        var consumer = consumers.Should().ContainSingle().Subject;
        consumer.GetProperty("prefetch_count").GetInt32().Should().Be(1, "the others are for the other workers");
        consumer.GetProperty("ack_required").GetBoolean().Should().BeTrue();
    }

    private async Task StartWorkerAsync()
    {
        var worker = await App.StartWorkerAsync();
        await TestSystem.WaitUntilAsync("the worker has declared the queues", worker.IsReadyAsync);
    }
}
