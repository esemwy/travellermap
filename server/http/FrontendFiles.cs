#nullable enable
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Maps.HTTP
{
    /// <summary>
    /// Serves the site's pages, scripts and data files. The application's binaries and settings
    /// share the same directory, so only the paths listed here are public.
    /// </summary>
    internal static class FrontendFiles
    {
        private static readonly string[] s_directories =
            { "/borders", "/doc", "/lib", "/make", "/print", "/res" };

        private static readonly HashSet<string> s_files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/", "/404.html", "/favicon.ico", "/favicon.svg", "/index.css", "/index.html", "/index.js",
            "/map.js", "/offline.html", "/redir.html", "/robots.txt", "/site.css", "/sitemap.xml",
            "/sw.js", "/world_util.js",
        };

        public static IApplicationBuilder UseFrontendFiles(this IApplicationBuilder app, string root)
        {
            var files = new PhysicalFileProvider(root);

            var contentTypes = new FileExtensionContentTypeProvider();
            foreach (string extension in new[] { ".sec", ".msec", ".tab", ".t5col", ".t5tab" })
                contentTypes.Mappings[extension] = "text/plain";

            // Allow extensionless page URLs, e.g. /doc/about for /doc/about.html
            app.Use((context, next) =>
            {
                string path = context.Request.Path.Value ?? "";
                if (path.Length > 1 && !path.EndsWith('/') && !Path.HasExtension(path)
                    && IsPublic(path + ".html") && files.GetFileInfo(path + ".html").Exists)
                    context.Request.Path = path + ".html";
                return next(context);
            });

            return app.UseWhen(context => IsPublic(context.Request.Path), frontend =>
            {
                frontend.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
                frontend.UseStaticFiles(new StaticFileOptions
                {
                    FileProvider = files,
                    ContentTypeProvider = contentTypes,
                });
            });
        }

        private static bool IsPublic(PathString path) =>
            s_files.Contains(path.Value ?? "")
            || s_directories.Any(dir => path.StartsWithSegments(dir, StringComparison.OrdinalIgnoreCase));
    }
}
