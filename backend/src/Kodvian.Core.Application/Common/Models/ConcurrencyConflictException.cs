namespace Kodvian.Core.Application.Common.Models;

public sealed class ConcurrencyConflictException(
    string message = "El registro cambió mientras lo editabas. Actualiza la información e inténtalo nuevamente.")
    : Exception(message);
