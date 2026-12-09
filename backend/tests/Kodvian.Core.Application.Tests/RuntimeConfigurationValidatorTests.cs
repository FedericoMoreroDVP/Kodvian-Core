using Kodvian.Core.Api.Configuration;
using Microsoft.Extensions.Configuration;

namespace Kodvian.Core.Application.Tests;

public sealed class RuntimeConfigurationValidatorTests
{
    [Fact]
    public void ProductionRequiresAdminConfigurationEvenWhenSeedIsDisabled()
    {
        var configuration = BuildConfiguration(("AuthSeed:AdminPassword", ""));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            RuntimeConfigurationValidator.Validate(configuration, isDevelopment: false));

        Assert.Equal("AuthSeed is incomplete for this environment.", exception.Message);
    }

    [Fact]
    public void ProductionRejectsForwardedHeadersWithoutTrustedProxy()
    {
        var configuration = BuildConfiguration(("ForwardedHeaders:Enabled", "true"));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            RuntimeConfigurationValidator.Validate(configuration, isDevelopment: false));

        Assert.Contains("no trusted proxy", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProductionAcceptsExplicitTrustedProxy()
    {
        var configuration = BuildConfiguration(
            ("ForwardedHeaders:Enabled", "true"),
            ("ForwardedHeaders:KnownProxies", "10.0.0.10"));

        var exception = Record.Exception(() =>
            RuntimeConfigurationValidator.Validate(configuration, isDevelopment: false));

        Assert.Null(exception);
    }

    [Fact]
    public void DevelopmentAllowsLocalDefaultsWithoutAdminSeed()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "SET_JWT_KEY_IN_ENVIRONMENT_32_CHARS_MINIMUM",
                ["Jwt:Issuer"] = "issuer",
                ["Jwt:Audience"] = "audience"
            })
            .Build();

        var exception = Record.Exception(() =>
            RuntimeConfigurationValidator.Validate(configuration, isDevelopment: true));

        Assert.Null(exception);
    }

    private static IConfiguration BuildConfiguration(params (string Key, string Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "a-production-key-with-at-least-32-characters",
            ["Jwt:Issuer"] = "Kodvian.Core.Api",
            ["Jwt:Audience"] = "Kodvian.Core.Frontend",
            ["ConnectionStrings:DefaultConnection"] = "Host=database;Database=kodvian;Username=app;Password=another-secure-password",
            ["Storage:Provider"] = "S3",
            ["Storage:Bucket"] = "kodvian-production",
            ["Storage:AccessKey"] = "access-key",
            ["Storage:SecretKey"] = "secret-key",
            ["Storage:Region"] = "auto",
            ["AuthSeed:AdminEmail"] = "admin@example.test",
            ["AuthSeed:AdminPassword"] = "a-unique-admin-password",
            ["AuthSeed:AdminFullName"] = "Administrador"
        };

        foreach (var (key, value) in overrides)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }
}
