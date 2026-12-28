using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Muhaasib.IntegrationTests.Identity;

[Collection("postgres")]
public class DevTokenGatingTests
{
    private readonly PostgresTestFixture _fixture;

    public DevTokenGatingTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task DevToken_OutsideDevelopment_Returns404(string environmentName)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Jwt:SigningKey", "integration-test-non-dev-signing-key-minimum-32-bytes!");
        });
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/auth/dev-token", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DevToken_InDevelopment_Returns200WithAccessToken()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/auth/dev-token", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("accessToken").GetString().Should().NotBeNullOrWhiteSpace();
    }
}
