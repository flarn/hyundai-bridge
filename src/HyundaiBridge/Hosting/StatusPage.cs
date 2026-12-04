using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace HyundaiBridge.Hosting;

internal static class StatusPage
{
    internal static void Map(WebApplication app, BridgeStatistics statistics, Func<bool> mqttConnected)
    {
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentSecurityPolicy =
                "default-src 'none'; style-src 'self'; script-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            await next(context);
        });
        app.MapGet("/api/status", () => Results.Json(statistics.Snapshot(mqttConnected())));
    }
}
