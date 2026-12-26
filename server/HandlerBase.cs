#nullable enable
using Maps.Utilities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Text;
using System.Threading.Tasks;

namespace Maps {
  internal abstract class HandlerBase {
    // TODO: Enforce verbs (i.e. GET or POST)

    public abstract Task ProcessRequestAsync(HttpContext context);

    public static void SendError(HttpResponse response, int code, string message) {
      response.StatusCode = code;
      response.WriteText(ContentTypes.Text.Plain, message + "\n", Encoding.UTF8);
    }

    // Values from the URL path, plus any defaults declared with the route.
    public static RouteValueDictionary Defaults(HttpContext context) => context.Request.RouteValues;
  }

  internal static class HttpExtensions {
    /// <summary>Looks up a parameter in the query string, then in posted form data.</summary>
    public static string? Param(this HttpRequest request, string name) {
      if (request.Query.TryGetValue(name, out var value))
        return value.ToString();
      if (request.HasFormContentType && request.Form.TryGetValue(name, out value))
        return value.ToString();
      return null;
    }

    public static bool IsPost(this HttpRequest request) => HttpMethods.IsPost(request.Method);

    /// <summary>Media type without parameters, or null if absent.</summary>
    public static string? MediaType(this HttpRequest request) =>
        string.IsNullOrEmpty(request.ContentType) ? null : new ContentType(request.ContentType).MediaType;

    public static Encoding ContentEncoding(this HttpRequest request) =>
        !string.IsNullOrEmpty(request.ContentType) && new ContentType(request.ContentType).CharSet is string charset
            ? Encoding.GetEncoding(charset) : Encoding.UTF8;

    public static void WriteText(this HttpResponse response, string mediaType, string text, Encoding encoding) {
      // Windows-1252 is capitalized for compatibility with existing clients
      string charset = encoding.CodePage == 1252 ? "Windows-1252" : encoding.WebName;
      response.ContentType = $"{mediaType}; charset={charset}";
      response.Body.Write(encoding.GetBytes(text));
    }
  }
}
