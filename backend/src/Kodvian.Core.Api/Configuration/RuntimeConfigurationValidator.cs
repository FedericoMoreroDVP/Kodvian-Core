using System.Net;
using Microsoft.Extensions.Configuration;

namespace Kodvian.Core.Api.Configuration;

public static class RuntimeConfigurationValidator
{
    public static void Validate(IConfiguration configuration, bool isDevelopment)
    {
        var jwtKey = configuration["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
        {
            throw new InvalidOperationException("JWT key is not configured or is too short.");
        }

        if (!isDevelopment && IsPlaceholder(jwtKey))
        {
            throw new InvalidOperationException("JWT key placeholder is not allowed outside development.");
        }

        RequireValue(configuration["Jwt:Issuer"], "JWT issuer is not configured.");
        RequireValue(configuration["Jwt:Audience"], "JWT audience is not configured.");

        if (!isDevelopment)
        {
            var databaseUrl = configuration["DATABASE_URL"];
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(databaseUrl) && string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("DATABASE_URL or ConnectionStrings:DefaultConnection is required.");
            }

            if (ContainsKnownDevelopmentSecret(connectionString) || ContainsKnownDevelopmentSecret(databaseUrl))
            {
                throw new InvalidOperationException("Development database credentials are not allowed outside development.");
            }

            var storageProvider = configuration["Storage:Provider"];
            if (!string.Equals(storageProvider, "S3", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Production requires Storage:Provider=S3.");
            }

            var forwardedHeadersEnabled = configuration.GetValue<bool>("ForwardedHeaders:Enabled");
            if (forwardedHeadersEnabled && ParseKnownProxies(configuration).Count == 0)
            {
                throw new InvalidOperationException(
                    "Forwarded headers are enabled but no trusted proxy is configured in ForwardedHeaders:KnownProxies.");
            }
        }

        if (!isDevelopment || configuration.GetValue<bool>("Database:SeedOnStartup"))
        {
            ValidateSeedConfiguration(configuration, isDevelopment);
        }
    }

    public static IReadOnlyCollection<IPAddress> ParseKnownProxies(IConfiguration configuration)
    {
        var values = (configuration["ForwardedHeaders:KnownProxies"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var proxies = new List<IPAddress>(values.Length);
        foreach (var value in values)
        {
            if (!IPAddress.TryParse(value, out var address))
            {
                throw new InvalidOperationException($"ForwardedHeaders:KnownProxies contains an invalid IP address: '{value}'.");
            }

            proxies.Add(address);
        }

        return proxies;
    }

    private static void ValidateSeedConfiguration(IConfiguration configuration, bool isDevelopment)
    {
        var email = configuration["AuthSeed:AdminEmail"];
        var password = configuration["AuthSeed:AdminPassword"];
        var fullName = configuration["AuthSeed:AdminFullName"];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(fullName))
        {
            throw new InvalidOperationException("AuthSeed is incomplete for this environment.");
        }

        if (password.Length < 12 || (!isDevelopment && IsPlaceholder(password)))
        {
            throw new InvalidOperationException("AuthSeed:AdminPassword must be a unique password of at least 12 characters.");
        }
    }

    private static bool IsPlaceholder(string value) =>
        value.StartsWith("SET_", StringComparison.OrdinalIgnoreCase)
        || value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase)
        || value.Equals("Admin12345!", StringComparison.Ordinal);

    private static bool ContainsKnownDevelopmentSecret(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && (value.Contains("Password=1234", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Admin12345!", StringComparison.Ordinal));

    private static void RequireValue(string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(message);
        }
    }
}
