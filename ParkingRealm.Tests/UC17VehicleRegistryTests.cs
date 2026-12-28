using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using ParkingRealm.Registry;

namespace ParkingRealm.Tests;

[Trait("UseCase", "UC17")]
public class UC17VehicleRegistryTests
{
    // UC17: The registry client sends an escaped GET request and accepts a matching plate.
    [Fact]
    public async Task Lookup_sends_the_correct_request_and_matches_the_plate()
    {
        // Arrange
        HttpMethod? method = null;
        Uri? uri = null;
        using var http = CreateClient(request =>
        {
            method = request.Method;
            uri = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"registrationNumber":" ab 12345 "}""")
            };
        });
        var registry = new HttpVehicleRegistry(http, NullLogger<HttpVehicleRegistry>.Instance);

        // Act
        var result = await registry.LookupAsync("AB 12345", CancellationToken.None);

        // Assert
        Assert.Equal(HttpMethod.Get, method);
        Assert.Equal("https://registry.example/vehicles/AB%2012345", uri?.AbsoluteUri);
        Assert.Equal(RegistryOutcome.Found, result);
    }

    // UC17: Invalid JSON and a server error produce different lookup results.
    [Theory]
    [InlineData(HttpStatusCode.OK, "invalid JSON", RegistryOutcome.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, "", RegistryOutcome.Unavailable)]
    public async Task Lookup_classifies_invalid_responses(HttpStatusCode status, string body, RegistryOutcome expected)
    {
        // Arrange
        using var http = CreateClient(_ => new HttpResponseMessage(status) { Content = new StringContent(body) });
        var registry = new HttpVehicleRegistry(http, NullLogger<HttpVehicleRegistry>.Instance);

        // Act
        var result = await registry.LookupAsync("AB12345", CancellationToken.None);

        // Assert
        Assert.Equal(expected, result);
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new RegistryHandler(respond)) { BaseAddress = new Uri("https://registry.example/") };

    private sealed class RegistryHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
