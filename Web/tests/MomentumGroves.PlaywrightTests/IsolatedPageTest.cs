using Microsoft.Playwright;

namespace MomentumGroves.PlaywrightTests;

public abstract class IsolatedPageTest : PageTest
{
    private SqliteWebHost _host = null!;

    /// <summary>
    /// Starts a fresh SQLite host for the current browser test.
    /// </summary>
    /// <returns>A task that completes once the host is listening.</returns>
    [SetUp]
    public async Task StartWebHost()
    {
        _host = await SqliteWebHost.StartAsync();
    }

    /// <summary>
    /// Removes the test's temporary host and all data it created.
    /// </summary>
    [TearDown]
    public void StopWebHost()
    {
        _host?.Dispose();
    }

    public string BaseUrl => _host.BaseUrl;
}
