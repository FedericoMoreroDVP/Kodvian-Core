using Kodvian.Core.Application.Common.Models;

namespace Kodvian.Core.Infrastructure.Services;

internal static class ConcurrencyGuard
{
    public static void EnsureExpectedUpdatedAt(DateTime? expectedUpdatedAt, DateTime? currentUpdatedAt)
    {
        if (!expectedUpdatedAt.HasValue)
        {
            return;
        }

        var expected = ToUtc(expectedUpdatedAt.Value);
        var current = currentUpdatedAt.HasValue ? ToUtc(currentUpdatedAt.Value) : (DateTime?)null;
        if (!current.HasValue || current.Value != expected)
        {
            throw new ConcurrencyConflictException();
        }
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
}
