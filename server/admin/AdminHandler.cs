#nullable enable
using Dapper;
using Maps.Search;
using Maps.Utilities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace Maps.Admin {
  // Access is restricted by Maps.HTTP.AdminKey.
  internal abstract class AdminHandlerBase : HandlerBase {
    protected virtual string ContentType => ContentTypes.Text.Plain;

    public override async Task ProcessRequestAsync(HttpContext context) {
      // Handlers write progress synchronously while they work.
      context.Features.GetRequiredFeature<IHttpBodyControlFeature>().AllowSynchronousIO = true;

      context.Response.Headers.CacheControl = "no-cache";
      context.Response.ContentType = ContentType + "; charset=utf-8";
      await using var output = new StreamWriter(context.Response.Body, Util.UTF8_NO_BOM, leaveOpen: true);
      Process(context, ResourceManager.GetInstance(), output);
    }

    protected abstract void Process(HttpContext context, ResourceManager resourceManager, TextWriter output);

    // TODO: Dedupe w/ DataResponder
    protected static string? GetStringOption(HttpContext context, string name) {
      if (context.Request.Param(name) is string value)
        return value;
      var queryDefaults = Defaults(context);
      if (queryDefaults != null && queryDefaults.ContainsKey(name))
        return queryDefaults[name]?.ToString();
      return null;
    }

    protected static bool GetBoolOption(HttpContext context, string name, bool defaultValue = false) {
      // "?name" is the same as "?name=1"
      if (context.Request.Param(name) is string value)
        return value == "1" || value == "";
      var queryDefaults = Defaults(context);
      if (queryDefaults != null && queryDefaults.ContainsKey(name))
        return queryDefaults[name]?.ToString() == "1";
      return defaultValue;
    }
  }

  internal class AdminHandler : AdminHandlerBase {
    protected override string ContentType => ContentTypes.Text.Html;

    protected override void Process(HttpContext context, ResourceManager resourceManager, TextWriter output) {
      output.WriteLine("<!DOCTYPE html>");
      output.WriteLine("<title>Admin Page</title>");
      output.WriteLine("<style>");
      using (var reader = new StreamReader(ContentRoot.MapPath("~/site.css"), Encoding.UTF8)) {
        while (!reader.EndOfStream) {
          output.WriteLine(reader.ReadLine());
        }
      }
      output.WriteLine("</style>");
#if DEBUG
      output.WriteLine("<h1>Traveller Map - Administration [DEBUG]</h1>");
#else
      output.WriteLine("<h1>Traveller Map - Administration</h1>");
#endif
      output.Flush();

      string? action = GetStringOption(context, "action");
      switch (action) {
        case "reindex": Reindex(output); return;
        case "flush": Flush(output); return;
        case "profile": Profile(output); return;
        case "uptime": Uptime(output); return;
      }
      Write(output, "Unknown action: <pre>" + WebUtility.HtmlEncode(action) + "</pre>");
      Write(output, "<b>&Omega;</b>");
    }

    private static void Write(TextWriter output, string line) {
      output.Write("<div>");
      output.Write(line);
      output.Write("</div>\n");
      output.Flush();
    }

    private static void Flush(TextWriter output) {
      SectorMap.Flush();

      Write(output, "Sector map flushed.");
      Write(output, "<b>&Omega;</b>");
    }

    private static void WriteStat<T>(TextWriter output, string name, T value) where T : notnull {
      Write(output, name + ": " + value.ToString());
    }
    private static void Uptime(TextWriter output) {
      TimeSpan uptime = DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime;

      Write(output, $"Uptime: {uptime.Days}d {uptime.Hours}h {uptime.Minutes}m {uptime.Seconds}s<br>");
      Write(output, "<b>&Omega;</b>");
    }
    private static void Profile(TextWriter output) {
      var process = System.Diagnostics.Process.GetCurrentProcess();
      WriteStat(output, "Process.Id", process.Id);
      WriteStat(output, "Process.MinWorkingSet", process.MinWorkingSet);
      WriteStat(output, "Process.MaxWorkingSet", process.MaxWorkingSet);
      WriteStat(output, "Process.PeakWorkingSet64", process.PeakWorkingSet64);
      WriteStat(output, "Process.PagedMemorySize64", process.PagedMemorySize64);
      WriteStat(output, "Process.PeakPagedMemorySize64", process.PeakPagedMemorySize64);
      WriteStat(output, "Process.PrivateMemorySize64", process.PrivateMemorySize64);
      WriteStat(output, "Process.StartTime", process.StartTime);
      WriteStat(output, "Process.VirtualMemorySize64", process.VirtualMemorySize64);
      WriteStat(output, "Process.WorkingSet64", process.WorkingSet64);
      WriteStat(output, "Process.Threads.Count", process.Threads.Count);
      Write(output, "<b>&Omega;</b>");
    }

    private static void Reindex(TextWriter output) {
      Write(output, "Initializing resource manager...");
      ResourceManager resourceManager = ResourceManager.GetDedicatedInstance();

      SearchEngine.PopulateDatabase(resourceManager, s => Write(output, s));

      Write(output, "&nbsp;");
      Write(output, "Summary:");
      using (var connection = DBUtil.MakeConnection()) {
        foreach (string table in new string[] { "sectors", "subsectors", "worlds", "labels" }) {
          int count = connection.QueryFirst<int>($"SELECT COUNT(*) FROM {table}");
          Write(output, $"{table}: {count}");
        }

        Write(output, "&nbsp;");
        Write(output, "Worlds by Milieu:");
        foreach (var row in connection.Query("SELECT milieu, COUNT(*) AS cnt FROM worlds GROUP BY milieu ORDER BY milieu")) {
          Write(output, $"{row.milieu} &mdash; {row.cnt}");
        }
      }

      Write(output, "<b>&Omega;</b>");
    }
  }

}
