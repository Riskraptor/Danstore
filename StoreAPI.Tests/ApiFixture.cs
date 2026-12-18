using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace StoreAPI.Tests;

/// <summary>
/// Hosts the real API in-process for the endpoint tests.
/// </summary>
public sealed class ApiFixture : IDisposable
{
    public WebApplicationFactory<Program> Factory { get; }

    public ApiFixture()
    {
        // Program.cs reads configuration from the environment at startup, so
        // it must be in place before the factory builds the host.
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
        Environment.SetEnvironmentVariable("DANSTORE_API_SECRET", "test-shared-secret");
        // Keep the rate limiter out of the way for a burst of test requests.
        Environment.SetEnvironmentVariable("DANSTORE_RATE_LIMIT_PER_MIN", "10000");

        Factory = new WebApplicationFactory<Program>();
    }

    public HttpClient Client() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public void Dispose() => Factory.Dispose();
}

/// <summary>
/// ApiFixture sets process-wide environment variables before building a host,
/// so every class that hosts the API shares one fixture and runs one after another.
/// </summary>
[CollectionDefinition("Api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;
