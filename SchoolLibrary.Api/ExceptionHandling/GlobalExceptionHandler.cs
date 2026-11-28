using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Application.Common.Exceptions;

namespace SchoolLibrary.Api.ExceptionHandling
{
    public class GlobalExceptionHandler : IExceptionHandler
    {
        private readonly ILogger<GlobalExceptionHandler> logger;

        public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
        {
            this.logger = logger;
        }

        public async ValueTask<bool> TryHandleAsync(
            HttpContext httpContext,
            Exception exception,
            CancellationToken cancellationToken)
        {
            if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
            {
                httpContext.Response.StatusCode = 499;
                return true;
            }

            ProblemDetails problemDetails;

            switch (exception)
            {
                case ValidationException validationException:
                    problemDetails = CreateValidationProblem(
                        httpContext,
                        validationException);
                    break;

                case UnauthorizedAccessException:
                    problemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status401Unauthorized,
                        Title = "Необходим е вход в системата.",
                        Instance = httpContext.Request.Path
                    };
                    break;

                case DbUpdateConcurrencyException:
                    problemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "Данните са променени.",
                        Detail = "Данните са променени от друга заявка. Презаредете страницата и опитайте отново.",
                        Instance = httpContext.Request.Path
                    };
                    break;

                case NotFoundException:
                    problemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status404NotFound,
                        Title = "Обектът не е намерен.",
                        Detail = exception.Message,
                        Instance = httpContext.Request.Path
                    };
                    break;

                default:
                    problemDetails = new ProblemDetails
                    {
                        Status =
                            StatusCodes.Status500InternalServerError,
                        Title = "Възникна вътрешна грешка.",
                        Detail =
                            "Заявката не можа да бъде обработена.",
                        Instance = httpContext.Request.Path
                    };
                    break;
            }

            var statusCode = problemDetails.Status
                ?? StatusCodes.Status500InternalServerError;

            // Do not log exception messages, request bodies or query strings.
            logger.Log(statusCode >= 500 ? LogLevel.Error : LogLevel.Warning,
                "Request failed with {StatusCode} ({ExceptionType}) for {Method} {Path}; trace {TraceId}",
                statusCode, exception.GetType().Name, httpContext.Request.Method,
                httpContext.Request.Path, httpContext.TraceIdentifier);

            httpContext.Response.StatusCode = statusCode;

            if (problemDetails is ValidationProblemDetails validationProblem)
            {
                await httpContext.Response.WriteAsJsonAsync(
                    validationProblem,
                    options: (System.Text.Json.JsonSerializerOptions?)null,
                    contentType: "application/problem+json",
                    cancellationToken: cancellationToken);
            }
            else
            {
                await httpContext.Response.WriteAsJsonAsync(
                    problemDetails,
                    options: (System.Text.Json.JsonSerializerOptions?)null,
                    contentType: "application/problem+json",
                    cancellationToken: cancellationToken);
            }

            return true;
        }

        private static ValidationProblemDetails CreateValidationProblem(
            HttpContext httpContext,
            ValidationException exception)
        {
            var errors = exception.Errors.Count > 0
                ? exception.Errors
                : new Dictionary<string, string[]>
                {
                    ["general"] = [exception.Message]
                };

            return new ValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Грешка при валидацията.",
                Detail = exception.Message,
                Instance = httpContext.Request.Path
            };
        }
    }
}
