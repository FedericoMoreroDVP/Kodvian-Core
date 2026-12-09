namespace Kodvian.Core.Infrastructure.Storage;

public interface IFileStorageHealthCheck
{
    Task CheckHealthAsync(CancellationToken cancellationToken = default);
}
