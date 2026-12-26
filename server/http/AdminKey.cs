#nullable enable
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System;
using System.Security.Cryptography;
using System.Text;

namespace Maps.HTTP
{
    internal static class AdminKey
    {
        /// <summary>
        /// Requires ?key={adminKey} on every /admin request. With no key configured, all are refused.
        /// </summary>
        public static IApplicationBuilder UseAdminKey(this IApplicationBuilder app, string? adminKey)
        {
            return app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase)
                    && !Matches(adminKey, context.Request.Query["key"].ToString()))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsync("Forbidden");
                    return;
                }
                await next(context);
            });
        }

        private static bool Matches(string? expected, string actual) =>
            !string.IsNullOrEmpty(expected)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
    }
}
