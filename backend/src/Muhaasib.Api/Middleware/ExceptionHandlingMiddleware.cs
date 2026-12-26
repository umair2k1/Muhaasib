using System.Net;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Npgsql;
using Serilog.Context;

namespace Muhaasib.Api.Middleware;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, ICorrelationContextAccessor correlation)
    {
        try
        {
            await _next(context);
        }
        catch (ValidationException vex)
        {
            context.Items["ErrorCode"] = "validation_error";
            using (LogContext.PushProperty("ErrorCode", "validation_error"))
            using (LogContext.PushProperty("StatusCode", (int)HttpStatusCode.BadRequest))
            {
                _logger.LogWarning("Request validation failed with {ErrorCount} errors", vex.Errors.Count());
            }
            await WriteProblemAsync(context, correlation.CorrelationId, HttpStatusCode.BadRequest,
                "validation_error", "One or more fields are invalid.",
                vex.Errors.GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()));
        }
        catch (DomainException dex)
        {
            var status = ErrorCatalog.StatusFor(dex.Code);
            context.Items["ErrorCode"] = dex.Code;
            using (LogContext.PushProperty("ErrorCode", dex.Code))
            using (LogContext.PushProperty("StatusCode", (int)status))
            {
                _logger.LogWarning(dex, "Domain rule violated: {Code}", dex.Code);
            }
            if (dex.Code == "serialization_conflict")
            {
                context.Response.Headers["Retry-After"] = "1";
            }
            await WriteProblemAsync(context, correlation.CorrelationId,
                status, dex.Code, dex.Message, null, dex.Extensions);
        }
        catch (DbUpdateException dbEx) when (
            dbEx.InnerException is PostgresException pgEx
            && pgEx.SqlState == PostgresErrorCodes.UniqueViolation
            && pgEx.ConstraintName == "ix_sales_tenant_credit_limit_approval")
        {
            const string code = "credit_limit_approval_already_used";
            var status = ErrorCatalog.StatusFor(code);
            context.Items["ErrorCode"] = code;
            using (LogContext.PushProperty("ErrorCode", code))
            using (LogContext.PushProperty("StatusCode", (int)status))
            {
                _logger.LogWarning(dbEx, "Credit-limit approval reuse rejected by unique index: {Constraint}", pgEx.ConstraintName);
            }
            await WriteProblemAsync(context, correlation.CorrelationId,
                status, code, "This credit-limit approval request has already been used on a completed sale.", null);
        }
        catch (Exception ex)
        {
            context.Items["ErrorCode"] = "internal_error";
            using (LogContext.PushProperty("ErrorCode", "internal_error"))
            using (LogContext.PushProperty("StatusCode", (int)HttpStatusCode.InternalServerError))
            {
                _logger.LogError(ex, "Unhandled exception");
            }
            await WriteProblemAsync(context, correlation.CorrelationId,
                HttpStatusCode.InternalServerError, "internal_error",
                "An unexpected error occurred.", null);
        }
    }

    private static async Task WriteProblemAsync(HttpContext context, string correlationId,
        HttpStatusCode status, string code, string title, Dictionary<string, string[]>? errors,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        context.Response.ContentType = "application/problem+json";
        context.Response.StatusCode = (int)status;
        var problem = new ProblemDetails
        {
            Status = (int)status,
            Title = title,
            Type = $"https://muhaasib.io/errors/{code}",
        };
        problem.Extensions["correlationId"] = correlationId;
        problem.Extensions["code"] = code;
        if (errors != null) problem.Extensions["errors"] = errors;
        if (extensions != null)
        {
            foreach (var (key, value) in extensions)
            {
                problem.Extensions[key] = value;
            }
        }
        await context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }
}
