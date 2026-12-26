#nullable enable
#define LEGACY_STYLES

using Json;
using Maps.Rendering;
using Maps.Utilities;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;

namespace Maps.API {
  public interface ITypeAccepter {
    IEnumerable<string> AcceptTypes(HttpContext context, bool ignoreHeaderFallbacks = false);
    bool Accepts(HttpContext context, string mediaType, bool ignoreHeaderFallbacks = false);
  }

  internal abstract class DataHandlerBase : HandlerBase {
    protected virtual bool Cacheable => true;

    public override async Task ProcessRequestAsync(HttpContext context) {
      HttpRequest request = context.Request;
      HttpResponse response = context.Response;

      // Read the whole request and hold back the response, since handlers run synchronously
      // and may fail after writing.
      if (request.HasFormContentType) {
        await request.ReadFormAsync(context.RequestAborted);
      } else if (request.IsPost()) {
        var posted = new MemoryStream();
        await request.Body.CopyToAsync(posted, context.RequestAborted);
        posted.Position = 0;
        request.Body = posted;
      }

      Stream output = response.Body;
      using var buffer = new MemoryStream();
      response.Body = buffer;
      try {
        Respond(context);
      } finally {
        response.Body = output;
      }

      response.ContentLength = buffer.Length;
      buffer.Position = 0;
      await buffer.CopyToAsync(output, context.RequestAborted);
    }

    private void Respond(HttpContext context) {
#if DEBUG
      bool cacheable = false;
#else
      bool cacheable = Cacheable && !context.Request.IsPost();
#endif
      context.Response.Headers.CacheControl = cacheable ? "public, max-age=3600" : "no-cache";
      context.Response.Headers.Vary = "Accept";

      try {
        GetResponder(context).Process(ResourceManager.GetInstance());
      } catch (HttpError error) {
        Fail(context.Response, error.Code, error.Message);
      } catch (Search.DatabaseNotConfiguredException ex) {
        Fail(context.Response, 503, ex.Message);
      }
#if !DEBUG
      catch (Exception ex) {
        Fail(context.Response, 400, ex.Message);
      }
#endif
    }

    private static void Fail(HttpResponse response, int code, string message) {
      response.Body.SetLength(0);
      response.Headers.ContentDisposition = default;
      response.Headers.CacheControl = "no-cache";
      SendError(response, code, message);
    }

    protected class HttpError : Exception {
      public int Code { get; }
      public string Description { get; }
      public HttpError(int code, string description, string message) : base(message) {
        Code = code;
        Description = description;
      }
    }


    protected abstract DataResponder GetResponder(HttpContext context);

    protected abstract class DataResponder : ITypeAccepter {
      public DataResponder(HttpContext context) {
        Context = context;
      }

      public abstract string DefaultContentType { get; }

      public HttpContext Context { get; }

      public abstract void Process(ResourceManager resourceManager);

      #region Response Methods
      protected void SendResult(object o, Encoding? encoding = null) {
        SendResult(this, o, encoding);
      }

      private static readonly Regex SIMPLE_JS_IDENTIFIER_REGEX = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
      public static bool IsSimpleJSIdentifier(string s) => SIMPLE_JS_IDENTIFIER_REGEX.IsMatch(s);

      public void SendResult(ITypeAccepter accepter, object o, Encoding? encoding = null) {
        if (Context.Request.Query.ContainsKey("jsonp")) {
          if (!IsSimpleJSIdentifier(Context.Request.Query["jsonp"].ToString()))
            throw new HttpError(400, "Bad Request", "The jsonp parameter must be a simple script identifier.");

          SendJson(o);
          return;
        }

        // Check in priority order, since JSON will always be a default.
        foreach (var type in accepter.AcceptTypes(Context)) {
          if (type == JsonConstants.MediaType) {
            SendJson(o);
            return;
          }
          if (type == ContentTypes.Text.Xml) {
            SendXml(o);
            return;
          }
        }
        SendText(o, encoding);
      }

      public void SendXml(object o) {
        Context.Response.ContentType = ContentTypes.Text.Xml;
        new XmlSerializer(o.GetType()).Serialize(Context.Response.Body, o);
      }

      public void SendText(object o, Encoding? encoding = null) {
        Context.Response.WriteText(ContentTypes.Text.Plain, o.ToString()!, encoding ?? Encoding.UTF8);
      }

      public void SendFile(string contentType, string filename) {
        Context.Response.ContentType = contentType;
        SendPreamble(contentType);
        using (var file = File.OpenRead(ContentRoot.MapPath(filename)))
          file.CopyTo(Context.Response.Body);
        SendPostamble(contentType);
      }

      public bool CheckFile(string filename) {
        return File.Exists(ContentRoot.MapPath(filename));
      }

      public void SendJson(object o) {
        Context.Response.ContentType = JsonConstants.MediaType;

        // TODO: Subclass this from a DataResponsePage
        SendPreamble(JsonConstants.MediaType);
        new JsonSerializer().Serialize(Context.Response.Body, o);
        SendPostamble(JsonConstants.MediaType);
      }

      private void SendPreamble(string contentType) {
        if (contentType == JsonConstants.MediaType && Context.Request.Query.ContainsKey("jsonp")) {
          if (!IsSimpleJSIdentifier(Context.Request.Query["jsonp"].ToString()))
            throw new HttpError(400, "Bad Request", "The jsonp parameter must be a simple script identifier.");

          Context.Response.Body.Write(Encoding.ASCII.GetBytes(Context.Request.Query["jsonp"] + "("));
        }
      }

      private void SendPostamble(string contentType) {
        if (contentType == JsonConstants.MediaType && Context.Request.Query.ContainsKey("jsonp")) {
          Context.Response.Body.Write(Encoding.ASCII.GetBytes(");"));
        }
      }
      #endregion

      #region Option Parsing
      protected bool HasOption(string name) => HasOption(name, Defaults(Context));

      public bool HasOption(string name, IDictionary<string, object?> queryDefaults)
          => Context.Request.Param(name) != null || (queryDefaults != null && queryDefaults.ContainsKey(name));

      protected string? GetStringOption(string name, string? defaultValue = null)
          => GetStringOption(name, Defaults(Context), defaultValue);

      public string? GetStringOption(string name, IDictionary<string, object?> queryDefaults, string? defaultValue = null) {
        if (Context.Request.Param(name) != null)
          return Context.Request.Param(name);
        if (queryDefaults != null && queryDefaults.ContainsKey(name))
          return queryDefaults[name]?.ToString();
        return defaultValue;
      }

      protected string[]? GetStringsOption(string name, string[]? defaultValue = null) {
        string? s = GetStringOption(name);
        if (string.IsNullOrWhiteSpace(s))
          return defaultValue;
        return s!.Split('|');
      }

      protected int GetIntOption(string name, int defaultValue) => GetIntOption(name, Defaults(Context), defaultValue);

      public int GetIntOption(string name, IDictionary<string, object?> queryDefaults, int defaultValue) {
        if (double.TryParse(GetStringOption(name, queryDefaults), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
          return (int)Math.Round(temp);
        return defaultValue;
      }

      protected double GetDoubleOption(string name, double defaultValue) => GetDoubleOption(name, Defaults(Context), defaultValue);

      public double GetDoubleOption(string name, IDictionary<string, object?> queryDefaults, double defaultValue) {
        if (double.TryParse(GetStringOption(name, queryDefaults), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
          return temp;
        return defaultValue;
      }

      protected bool GetBoolOption(string name, bool defaultValue) => GetBoolOption(name, Defaults(Context), defaultValue);

      public bool GetBoolOption(string name, IDictionary<string, object?> queryDefaults, bool defaultValue) {
        if (int.TryParse(GetStringOption(name, queryDefaults), NumberStyles.Integer, CultureInfo.InvariantCulture, out int temp))
          return temp != 0;
        return defaultValue;
      }

      public bool HasLocation() => (HasOption("sx") && HasOption("sy")) || (HasOption("x") && HasOption("y"));

      public Location GetLocation() {
        if (HasOption("sx") && HasOption("sy")) {
          return new Location(new Point(GetIntOption("sx", 0), GetIntOption("sy", 0)),
                              new Hex((byte)GetIntOption("hx", 0), (byte)GetIntOption("hy", 0)));
        }

        if (HasOption("x") && HasOption("y"))
          return Astrometrics.CoordinatesToLocation(GetIntOption("x", 0), GetIntOption("y", 0));

        throw new ArgumentException("Context is missing required parameters", nameof(Context));
      }

      protected void ParseOptions(ref MapOptions options, ref Style style) {
        ParseOptions(Context.Request, Defaults(Context), ref options, ref style);
      }

      private static ThreadLocal<IReadOnlyDictionary<string, Style>> s_nameToStyle = new ThreadLocal<IReadOnlyDictionary<string, Style>>(() =>
          new Dictionary<string, Style> {
                { "poster", Style.Poster },
                { "atlas" , Style.Atlas },
                { "print" , Style.Print },
                { "candy" , Style.Candy },
                { "draft" , Style.Draft },
                { "fasa"  , Style.FASA },
                { "terminal", Style.Terminal },
                { "mongoose", Style.Mongoose },
          });

      public void ParseOptions(HttpRequest request, IDictionary<string, object?> queryDefaults, ref MapOptions options, ref Style style) {
        options = (MapOptions)GetIntOption("options", queryDefaults, (int)options);

#if LEGACY_STYLES
        // Handle deprecated/legacy options bits for selecting style
        style =
        (options & MapOptions.StyleMaskDeprecated) == MapOptions.PrintStyleDeprecated ? Style.Atlas :
        (options & MapOptions.StyleMaskDeprecated) == MapOptions.CandyStyleDeprecated ? Style.Candy :
        Style.Poster;
#endif // LEGACY_STYLES

        if (HasOption("style", queryDefaults)) {
          string opt = GetStringOption("style", queryDefaults)!.ToLowerInvariant();
          if (!s_nameToStyle.Value.ContainsKey(opt))
            throw new HttpError(400, "Bad Request", $"Invalid style option: {opt}");
          style = s_nameToStyle.Value[opt];
        }
      }

      #endregion

      #region ITypeAccepter
      // ITypeAccepter
      public bool Accepts(HttpContext context, string mediaType, bool ignoreHeaderFallbacks = false)
          => AcceptTypes(context, ignoreHeaderFallbacks).Contains(mediaType);

      // ITypeAccepter
      public IEnumerable<string> AcceptTypes(HttpContext context, bool ignoreHeaderFallbacks = false) {
        IDictionary<string, object?> queryDefaults = Defaults(context);
        string? header = context.Request.Headers.Accept;

        if (context.Request.Param("accept") is string accept)
          yield return accept.Replace(' ', '+'); // Hack to allow "image/svg+xml" w/o escaping

        if (header != null)
          yield return header;

        if (queryDefaults.TryGetValue("accept", out object? defaultType))
          yield return defaultType!.ToString()!;

        if (!ignoreHeaderFallbacks && header != null) {
          foreach (var type in header.Split(','))
            yield return type.Trim();
        }

        yield return DefaultContentType;
      }
      #endregion
    }

  }
}