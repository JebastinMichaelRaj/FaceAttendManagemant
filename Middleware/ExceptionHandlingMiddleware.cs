using System.Text.Json;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Routing;

namespace FaceAttend.Middleware;

/// <summary>
/// Last line of defence. AppException -> friendly message (JSON for /api, flash + redirect/error page for MVC).
/// Anything else is logged and shown as a generic error (no stack traces leak to users).
/// </summary>
public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { /* client went away */ }
        catch (Exception ex)
        {
            if (ctx.Response.HasStarted) { log.LogError(ex, "Error after response started"); throw; }

            var app = ex as AppException;
            var status = app?.StatusCode ?? 500;
            var message = app?.Message ?? "Something went wrong on the server. Please try again.";
            if (app is null) log.LogError(ex, "Unhandled exception for {Path}", ctx.Request.Path);
            else if (app.Kind is ErrorKind.Unavailable) log.LogWarning("Service unavailable: {Message}", message);

            if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Headers.Accept.ToString().Contains("application/json"))
            {
                ctx.Response.Clear();
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new ApiError { Error = message, Kind = (app?.Kind ?? ErrorKind.Validation).ToString() },
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                return;
            }

            ctx.Response.Clear();
            ctx.Response.StatusCode = status;
            ctx.Items["ErrorMessage"] = message;
            ctx.Items["ErrorStatus"] = status;
            ctx.SetEndpoint(null);
            ctx.Features.Get<IRouteValuesFeature>()?.RouteValues.Clear();
            ctx.Request.Path = "/Error";
            await next(ctx);   // re-run pipeline to the error page
        }
    }
}
