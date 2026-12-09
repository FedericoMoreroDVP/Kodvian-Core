using Kodvian.Core.Application.Common.Models;
using Kodvian.Core.Application.Common.Files;
using Kodvian.Core.Application.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kodvian.Core.Api.Middleware;

public class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (UnauthorizedAccessException exception)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (AiProviderUnavailableException exception)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (AiLiveDataApprovalRequiredException exception)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (AiConversationConflictException exception)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (AiToolRejectedException exception)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (ConcurrencyConflictException exception)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(
                "El registro cambió mientras lo editabas. Actualiza la información e inténtalo nuevamente."));
        }
        catch (KeyNotFoundException exception)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (FileNotFoundException)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail("Archivo no encontrado"));
        }
        catch (StorageUnavailableException exception)
        {
            _logger.LogError(exception, "Storage unavailable while processing request.");
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(ApiResponseDto<object>.Fail(exception.Message));
        }
        catch (ArgumentException exception)
        {
            _logger.LogWarning(exception, "Validation error while processing request.");
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";

            var response = ApiResponseDto<object>.Fail(exception.Message);
            await context.Response.WriteAsJsonAsync(response);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unhandled error while processing request.");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json";

            var response = ApiResponseDto<object>.Fail("Ocurrió un error interno al procesar la solicitud");
            await context.Response.WriteAsJsonAsync(response);
        }
    }
}
