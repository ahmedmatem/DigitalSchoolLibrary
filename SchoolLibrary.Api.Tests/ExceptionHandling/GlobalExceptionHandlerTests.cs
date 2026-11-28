using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SchoolLibrary.Api.ExceptionHandling;
using SchoolLibrary.Application.Common.Exceptions;
using Xunit;

namespace SchoolLibrary.Api.Tests.ExceptionHandling;

public class GlobalExceptionHandlerTests
{
    [Theory]
    [InlineData("validation", 400)]
    [InlineData("missing", 404)]
    [InlineData("unauthorized", 401)]
    [InlineData("concurrency", 409)]
    [InlineData("database", 500)]
    [InlineData("unexpected", 500)]
    [InlineData("server-cancellation", 500)]
    public async Task Handle_MapsStatusAndHidesTechnicalErrors(string kind, int status)
    {
        const string sensitive = "password=do-not-expose;token=do-not-expose";
        Exception exception = kind switch
        {
            "validation" => new ValidationException("Невалидни данни.", new Dictionary<string, string[]> { ["Title"] = ["Заглавието е задължително."] }),
            "missing" => new NotFoundException("Записът не е намерен."),
            "unauthorized" => new UnauthorizedAccessException(sensitive),
            "concurrency" => new DbUpdateConcurrencyException(sensitive),
            "database" => new DbUpdateException(sensitive),
            "server-cancellation" => new OperationCanceledException(sensitive),
            _ => new InvalidOperationException(sensitive)
        };
        var logger = new TestLogger();
        var context = CreateContext();

        Assert.True(await new GlobalExceptionHandler(logger).TryHandleAsync(context, exception, CancellationToken.None));

        Assert.Equal(status, context.Response.StatusCode);
        Assert.StartsWith("application/problem+json", context.Response.ContentType);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(status, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("/api/probe", json.RootElement.GetProperty("instance").GetString());
        var payload = json.RootElement.GetRawText();
        Assert.DoesNotContain(sensitive, payload);
        Assert.DoesNotContain("stackTrace", payload);
        if (kind == "validation")
            Assert.Equal("Заглавието е задължително.", json.RootElement.GetProperty("errors").GetProperty("Title")[0].GetString());
        Assert.DoesNotContain(sensitive, string.Join(" ", logger.Messages));
        Assert.All(logger.Exceptions, item => Assert.Null(item));
    }

    [Fact]
    public async Task Handle_ClientCancellation_DoesNotWriteOrLogServerError()
    {
        var logger = new TestLogger();
        var context = CreateContext();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        context.RequestAborted = cancellation.Token;

        Assert.True(await new GlobalExceptionHandler(logger).TryHandleAsync(
            context, new OperationCanceledException(), cancellation.Token));

        Assert.Equal(499, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
        Assert.Empty(logger.Messages);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/probe";
        context.Request.QueryString = new QueryString("?password=do-not-expose;token=do-not-expose");
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class TestLogger : ILogger<GlobalExceptionHandler>
    {
        public List<string> Messages { get; } = [];
        public List<Exception?> Exceptions { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            Exceptions.Add(exception);
        }
    }
}
