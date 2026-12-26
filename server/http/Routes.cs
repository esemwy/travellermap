#nullable enable
using Json;
using Maps.Admin;
using Maps.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using System;
using System.Text.RegularExpressions;

namespace Maps.HTTP {
  internal static class Routes {
    private const string QUADRANT = "{quadrant:regex(^(alpha|beta|gamma|delta)$)}";
    private const string SUBSECTOR_INDEX = "{subsector:regex(^[A-Pa-p]$)}";
    private const string HEX = "{hex:regex(^[0-9][0-9][0-9][0-9]$)}";

    public static void MapRoutes(this IEndpointRouteBuilder routes) {
      var DEFAULT_JSON = new { accept = JsonConstants.MediaType };

      // Navigation  --------------------------------------------------

      routes.Redirect("/go/{sector}", "/?sector={sector}");
      routes.Redirect($"/go/{{sector}}/{HEX}", "/?sector={sector}&hex={hex}");
      routes.Redirect("/go/{sector}/{subsector}", "/?sector={sector}&subsector={subsector}");

      routes.Redirect("/booklet/{sector}", "/print/booklet?sector={sector}");
      routes.Redirect($"/sheet/{{sector}}/{HEX}", "/print/world?sector={sector}&hex={hex}");

      // Administration -----------------------------------------------

      routes.Handle<AdminHandler>("/admin/admin");
      routes.Handle<AdminHandler>("/admin/flush", new { action = "flush" });
      routes.Handle<AdminHandler>("/admin/reindex", new { action = "reindex" });
      routes.Handle<AdminHandler>("/admin/profile", new { action = "profile" });
      routes.Handle<AdminHandler>("/admin/uptime", new { action = "uptime" });
      routes.Handle<CodesHandler>("/admin/codes");
      routes.Handle<RoutesHandler>("/admin/routes");
      routes.Handle<DumpHandler>("/admin/dump");
      routes.Handle<ErrorsHandler>("/admin/errors");
      routes.Handle<OverviewHandler>("/admin/overview");

      // Search -------------------------------------------------------

      routes.Handle<SearchHandler>("/api/search", DEFAULT_JSON);
      routes.Handle<API.RouteHandler>("/api/route", DEFAULT_JSON);

      // Rendering ----------------------------------------------------

      routes.Handle<JumpMapHandler>("/api/jumpmap");
      routes.Handle<PosterHandler>("/api/poster");
      routes.Handle<PosterHandler>("/api/poster/{sector}");
      routes.Handle<PosterHandler>($"/api/poster/{{sector}}/{QUADRANT}");
      routes.Handle<PosterHandler>("/api/poster/{sector}/{subsector}");
      routes.Handle<TileHandler>("/api/tile");

      // Location Queries ---------------------------------------------

      routes.Handle<CoordinatesHandler>("/api/coordinates", DEFAULT_JSON);
      routes.Handle<CreditsHandler>("/api/credits", DEFAULT_JSON);
      routes.Handle<JumpWorldsHandler>("/api/jumpworlds", DEFAULT_JSON);

      // Data Retrieval - API-centric ---------------------------------

      routes.Handle<UniverseHandler>("/api/universe", DEFAULT_JSON);
      routes.Handle<MilieuxCodesHandler>("/api/milieux", DEFAULT_JSON);
      routes.Handle<SECHandler>("/api/sec", new { type = "SecondSurvey" });
      routes.Handle<SECHandler>("/api/sec/{sector}", new { type = "SecondSurvey" });
      routes.Handle<SECHandler>($"/api/sec/{{sector}}/{QUADRANT}", new { type = "SecondSurvey", metadata = 0 });
      routes.Handle<SECHandler>("/api/sec/{sector}/{subsector}", new { type = "SecondSurvey", metadata = 0 });
      routes.Handle<SectorMetaDataHandler>("/api/metadata", DEFAULT_JSON);
      routes.Handle<SectorMetaDataHandler>("/api/metadata/{sector}", DEFAULT_JSON);
      routes.Handle<MSECHandler>("/api/msec");
      routes.Handle<MSECHandler>("/api/msec/{sector}");

      // Data Retrieval - RESTful -------------------------------------

      routes.Handle<UniverseHandler>("/data", DEFAULT_JSON);

      // Sector, e.g. /data/Spinward Marches
      routes.Handle<SECHandler>("/data/{sector}", new { type = "SecondSurvey" });
      routes.Handle<SECHandler>("/data/{sector}/sec");
      routes.Handle<SECHandler>("/data/{sector}/tab", new { type = "TabDelimited" });
      routes.Handle<CoordinatesHandler>("/data/{sector}/coordinates", DEFAULT_JSON);
      routes.Handle<CreditsHandler>("/data/{sector}/credits", DEFAULT_JSON);
      routes.Handle<SectorMetaDataHandler>("/data/{sector}/metadata"); // NOTE: XML by default
      routes.Handle<MSECHandler>("/data/{sector}/msec");
      routes.Handle<PosterHandler>("/data/{sector}/image");
      routes.Redirect("/data/{sector}/booklet", "/print/booklet?sector={sector}");

      // Quadrant, e.g. /data/Spinward Marches/Alpha
      // Subsector by Index, e.g. /data/Spinward Marches/C
      // Subsector by Name e.g. /data/Spinward Marches/Regina
      foreach (string area in new[] { QUADRANT, SUBSECTOR_INDEX, "{subsector}" }) {
        routes.Handle<SECHandler>($"/data/{{sector}}/{area}", new { type = "SecondSurvey", metadata = 0 });
        routes.Handle<SECHandler>($"/data/{{sector}}/{area}/sec", new { metadata = 0 });
        routes.Handle<SECHandler>($"/data/{{sector}}/{area}/tab", new { type = "TabDelimited", metadata = 0 });
        routes.Handle<PosterHandler>($"/data/{{sector}}/{area}/image");
      }

      // World e.g. /data/Spinward Marches/1910
      routes.Handle<JumpWorldsHandler>($"/data/{{sector}}/{HEX}", new { accept = JsonConstants.MediaType, jump = 0 });
      routes.Handle<CoordinatesHandler>($"/data/{{sector}}/{HEX}/coordinates", DEFAULT_JSON);
      routes.Handle<CreditsHandler>($"/data/{{sector}}/{HEX}/credits", DEFAULT_JSON);
      routes.Handle<JumpWorldsHandler>($"/data/{{sector}}/{HEX}/jump/{{jump:int}}", DEFAULT_JSON);
      routes.Handle<JumpMapHandler>($"/data/{{sector}}/{HEX}/image", new { jump = 0 });
      routes.Handle<JumpMapHandler>($"/data/{{sector}}/{HEX}/jump/{{jump:int}}/image");
      routes.Redirect($"/data/{{sector}}/{HEX}/sheet", "/print/world?sector={sector}&hex={hex}");

      // T5SS Stock Data -------------------------------------

      routes.Handle<AllegianceCodesHandler>("/t5ss/allegiances", DEFAULT_JSON);
      routes.Handle<SophontCodesHandler>("/t5ss/sophonts", DEFAULT_JSON);
    }

    private static void Handle<T>(this IEndpointRouteBuilder routes, string pattern, object? defaults = null) where T : HandlerBase, new() =>
        routes.Map(RoutePatternFactory.Parse(pattern, defaults, parameterPolicies: null),
            context => new T().ProcessRequestAsync(context));

    private static void Redirect(this IEndpointRouteBuilder routes, string pattern, string target) =>
        routes.Map(pattern, context => {
          string url = Regex.Replace(target, "{(.*?)}",
              m => Uri.EscapeDataString(context.Request.RouteValues[m.Groups[1].Value]!.ToString()!));
          if (context.Request.QueryString.HasValue)
            url += "&" + context.Request.QueryString.Value![1..];
          context.Response.Redirect(url);
          return System.Threading.Tasks.Task.CompletedTask;
        });
  }
}
