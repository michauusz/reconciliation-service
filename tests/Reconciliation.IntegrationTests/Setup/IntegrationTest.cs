namespace Reconciliation.IntegrationTests.Setup;

/// <summary>Gives every test a system of its own, so tests cannot disturb each other and can run in parallel.</summary>
public abstract class IntegrationTest(Containers containers) : IAsyncLifetime
{
    protected TestSystem App { get; private set; } = null!;

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => App = await TestSystem.CreateAsync(containers);

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
