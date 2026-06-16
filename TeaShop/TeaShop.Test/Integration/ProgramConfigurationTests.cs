using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net;
using TeaShop.IntegrationTests;
using Xunit;

namespace TeaShop.Test.Integration;

public class EnvironmentConfigurationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public EnvironmentConfigurationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DevelopmentEnvironment_ShouldConfigureSettingsAndMiddlewareCorrectly()
    {
        var devFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
        });

        using var scope = devFactory.Services.CreateScope();
        var jwtOptions = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("Bearer");
        jwtOptions.RequireHttpsMetadata.Should().BeFalse();

        var client = devFactory.CreateClient();
        await client.GetAsync("/api/catalog");
    }

    [Fact]
    public async Task ProductionEnvironment_ShouldConfigureSettingsAndMiddlewareCorrectly()
    {
        var prodFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((context, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "NetworkSettings:KnownNetworkIP", "10.0.0.1" },
                    { "NetworkSettings:KnownNetworkPrefix", "8" }
                });
            });
        });

        using var scope = prodFactory.Services.CreateScope();
        var jwtOptions = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("Bearer");
        var forwardedOptions = scope.ServiceProvider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        jwtOptions.RequireHttpsMetadata.Should().BeTrue();
        forwardedOptions.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor).Should().BeTrue();
        forwardedOptions.KnownIPNetworks.Should().NotBeEmpty();
        forwardedOptions.KnownIPNetworks[0].PrefixLength.Should().Be(8);

        var client = prodFactory.CreateClient();
        await client.GetAsync("/api/catalog");
    }

    [Fact]
    public async Task CiEnvironment_ShouldConfigureSettingsAndMiddlewareCorrectly()
    {
        var ciFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("CI");
        });

        using var scope = ciFactory.Services.CreateScope();
        var jwtOptions = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("Bearer");
        jwtOptions.RequireHttpsMetadata.Should().BeTrue();

        var client = ciFactory.CreateClient();
        await client.GetAsync("/api/catalog");
    }

    [Fact]
    public void ProductionEnvironment_WithInvalidPrefix_ShouldThrowExceptionOnStart()
    {
        var invalidFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((context, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "NetworkSettings:KnownNetworkIP", "10.0.0.1" },
                    { "NetworkSettings:KnownNetworkPrefix", "InvalidInteger" }
                });
            });
        });

        Action act = () =>
        {
            using var scope = invalidFactory.Services.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        };

        act.Should().Throw<FormatException>();
    }
}

