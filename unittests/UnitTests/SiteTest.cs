using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;

[assembly: Parallelize(Workers = 0, Scope = ExecutionScope.MethodLevel)]

namespace UnitTests {
  /// <summary>
  /// Runs the browser tests in test/ against an in-memory copy of the site.
  /// </summary>
  [TestClass]
  public class SiteTest {
    private static readonly string s_root = FindRoot();
    private static WebApplicationFactory<Program> s_site = null!;
    private static HttpClient s_client = null!;

    [ClassInitialize]
    public static void Start(TestContext _) {
      s_site = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("AdminKey", "secret"));
      s_client = s_site.CreateClient();
    }

    [ClassCleanup]
    public static void Stop() {
      s_client.Dispose();
      s_site.Dispose();
    }

    private static string FindRoot() {
      string? dir = AppContext.BaseDirectory;
      while (dir != null && !File.Exists(Path.Combine(dir, "Maps.sln")))
        dir = Path.GetDirectoryName(dir);
      return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string Script(string name) =>
        Regex.Replace(File.ReadAllText(Path.Combine(s_root, "test", name)), @"/\*.*?\*/", "", RegexOptions.Singleline);

    private static byte[] Reference(string name) => File.ReadAllBytes(Path.Combine(s_root, "test", name));

    private static async Task<HttpResponseMessage> Get(string url, string? accept = null) {
      using var request = new HttpRequestMessage(HttpMethod.Get, url);
      if (accept != null)
        request.Headers.TryAddWithoutValidation("Accept", accept);
      return await s_client.SendAsync(request);
    }

    // ---- test/APITest.js: status and content type

    private static readonly Dictionary<string, string> s_params = new Dictionary<string, string> {
      { "$sector", "solo" }, { "$subsector", "A" }, { "$ssname", "Sol" }, { "$quadrant", "gamma" },
      { "$hex", "1827" }, { "$jump", "2" }, { "$query", "terra" },
    };

    public static IEnumerable<object[]> TypeTests() =>
        Regex.Matches(Script("APITest.js"), @"typeTest\(\s*'([^']+)',\s*'([^']+)'\)")
            .Select(m => new object[] {
              "/" + Regex.Replace(m.Groups[1].Value, @"\$[a-z]+", p => s_params[p.Value]), m.Groups[2].Value })
            .Where(test => !((string)test[0]).StartsWith("/api/search"));

    [TestMethod]
    [DynamicData(nameof(TypeTests))]
    public async Task ContentType(string url, string contentType) {
      using var response = await Get(url);
      Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, url);
      Assert.AreEqual(contentType, response.Content.Headers.ContentType?.ToString(), url);
    }

    // ---- test/ContentTest.js: text responses

    public static IEnumerable<object[]> ContentTests() =>
        Regex.Matches(Script("ContentTest.js"), @"check\(\s*'([^']+)',\s*'(refs/[^']+)',\s*SERVICE_BASE \+ '([^']+)'")
            .Select(m => new object[] { m.Groups[3].Value, m.Groups[1].Value, m.Groups[2].Value });

    [TestMethod]
    [DynamicData(nameof(ContentTests))]
    public async Task Content(string url, string contentType, string reference) {
      string mediaType = contentType.Split(';')[0];
      using var response = await Get(url, mediaType);
      Assert.AreEqual(contentType, response.Content.Headers.ContentType?.ToString());

      Encoding encoding = contentType.EndsWith("Windows-1252") ? Encoding.Latin1 : Encoding.UTF8;
      string expected = Normalize(encoding.GetString(Reference(reference)), mediaType);
      string actual = Normalize(encoding.GetString(await response.Content.ReadAsByteArrayAsync()), mediaType);
      if (url.StartsWith("/api/msec"))
        (expected, actual) = (SortLines(expected), SortLines(actual));
      Assert.AreEqual(expected, actual);
    }

    // Order within an MSEC allegiance group doesn't matter.
    private static string SortLines(string s) => string.Join("\n", s.Split('\n').Order());

    private static string Normalize(string s, string mediaType) {
      s = s.TrimStart('\uFEFF').Replace("\r\n", "\n");
      switch (mediaType) {
        case "application/json":
          return JsonNode.Parse(s)!.ToString();
        case "text/xml":
          XElement root = XElement.Parse(s);
          root.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
          return root.ToString();
        default:
          return Regex.Replace(s, @"# \d{4}-\d\d-\d\dT\d\d:\d\d:\d\d.*\n", "# <TIMESTAMP>").TrimEnd('\n');
      }
    }

    // ---- test/ImageTest.js: rendered images

    public static IEnumerable<object[]> ImageTests() =>
        Regex.Matches(Script("ImageTest.js"), @"check\(\s*'(refs/ref\d+[^']+)',\s*'([^']+)'")
            .Select(m => new object[] { m.Groups[2].Value, m.Groups[1].Value });

    [TestMethod]
    [DynamicData(nameof(ImageTests))]
    public async Task Image(string url, string reference) {
      using var response = await Get(url.StartsWith("/admin") ? url + "?key=secret" : url);
      byte[] body = await response.Content.ReadAsByteArrayAsync();
      Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
      Assert.AreEqual(reference.EndsWith(".jpg") ? "image/jpeg" : "image/png", response.Content.Headers.ContentType?.ToString());

      if (Environment.GetEnvironmentVariable("TEST_IMAGE_OUTPUT") is string output)
        await File.WriteAllBytesAsync(Path.Combine(output, Path.GetFileName(reference)), body);

      using var expected = SKBitmap.Decode(Reference(reference));
      using var actual = SKBitmap.Decode(body);
      Assert.AreEqual($"{expected.Width}x{expected.Height}", $"{actual.Width}x{actual.Height}");
      double difference = Difference(expected, actual);
      Console.WriteLine($"DIFF {reference} {difference:F1} {url}");
      Assert.IsLessThan(MaxDifference, difference);
    }

    // Text and antialiasing differ from the GDI+ references, so compare the average
    // colour (0-255) of coarse blocks instead of pixels.
    private const double MaxDifference = 12;

    private static double Difference(SKBitmap a, SKBitmap b) {
      const int Blocks = 16;
      double total = 0;
      for (int by = 0; by < Blocks; ++by) {
        for (int bx = 0; bx < Blocks; ++bx) {
          var x = Average(a, bx, by, Blocks);
          var y = Average(b, bx, by, Blocks);
          total += (Math.Abs(x.r - y.r) + Math.Abs(x.g - y.g) + Math.Abs(x.b - y.b)) / 3;
        }
      }
      return total / (Blocks * Blocks);
    }

    private static (double r, double g, double b) Average(SKBitmap bitmap, int bx, int by, int blocks) {
      double r = 0, g = 0, b = 0;
      int n = 0;
      for (int y = by * bitmap.Height / blocks; y < (by + 1) * bitmap.Height / blocks; ++y) {
        for (int x = bx * bitmap.Width / blocks; x < (bx + 1) * bitmap.Width / blocks; ++x) {
          SKColor c = bitmap.GetPixel(x, y);
          double alpha = c.Alpha / 255.0;
          r += c.Red * alpha;
          g += c.Green * alpha;
          b += c.Blue * alpha;
          ++n;
        }
      }
      return (r / n, g / n, b / n);
    }

    // ---- Behaviour the browser tests don't cover

    [TestMethod]
    [DataRow("/api/tile?x=0&y=0&style=nope", 400)]
    [DataRow("/api/sec/spin/nosuchplace", 404)]
    [DataRow("/api/sec?sector=nosuchsector", 404)]
    [DataRow("/api/sec", 400)]
    [DataRow("/api/poster/nosuchsector", 404)]
    [DataRow("/api/coordinates?sector=spin&jsonp=a.b", 400)]
    [DataRow("/api/search?q=regina", 503)]
    [DataRow("/api/route?start=regina&end=SPIN+1910", 503)]
    public async Task Errors(string url, int status) {
      using var response = await Get(url);
      Assert.AreEqual(status, (int)response.StatusCode);
      Assert.AreEqual("text/plain; charset=utf-8", response.Content.Headers.ContentType?.ToString());
    }

    [TestMethod]
    public async Task Jsonp() {
      using var response = await Get("/api/coordinates?sector=spin&hex=1910&jsonp=cb");
      Assert.AreEqual("cb({\"sx\":-4,\"sy\":-1,\"hx\":19,\"hy\":10,\"x\":-110,\"y\":-70});", await response.Content.ReadAsStringAsync());
    }

    [TestMethod]
    [DataRow("/go/spin", "/?sector=spin")]
    [DataRow("/go/Spinward%20Marches/1910?a=b", "/?sector=Spinward%20Marches&hex=1910&a=b")]
    [DataRow("/go/spin/Regina", "/?sector=spin&subsector=Regina")]
    [DataRow("/booklet/spin", "/print/booklet?sector=spin")]
    [DataRow("/data/spin/1910/sheet", "/print/world?sector=spin&hex=1910")]
    public async Task Redirects(string url, string location) {
      using var client = s_site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
      using var response = await client.GetAsync(url);
      Assert.AreEqual(HttpStatusCode.Found, response.StatusCode);
      Assert.AreEqual(location, response.Headers.Location?.OriginalString);
    }

    [TestMethod]
    public async Task PostedSecIsConverted() {
      using var response = await s_client.PostAsync("/api/sec", new StringContent(
          "B-Class Star       0101 ???????-?                    ??? Na B2 II\n"));
      string text = await response.Content.ReadAsStringAsync();
      Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, text);
      Assert.Contains("0101 B-Class Star         ???????-?", text);
    }

    [TestMethod]
    [DataRow("/api/poster")]
    [DataRow("/api/jumpmap?hex=1910")]
    public async Task PostedSectorIsRendered(string url) {
      using var form = new MultipartFormDataContent {
        { new ByteArrayContent(await s_client.GetByteArrayAsync("/api/sec?sector=spin")) { Headers = { ContentType = new("text/plain") } }, "file", "file" },
        { new ByteArrayContent(await s_client.GetByteArrayAsync("/api/metadata?sector=spin&accept=text/xml")), "metadata", "metadata" },
      };
      using var response = await s_client.PostAsync(url, form);
      Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
      Assert.AreEqual("image/png", response.Content.Headers.ContentType?.ToString());
    }

    [TestMethod]
    public async Task SubsectorPosterFileName() {
      using var response = await Get("/api/poster/spin/C");
      Assert.AreEqual("Spinward_Marches_Subsector_C.png", response.Content.Headers.ContentDisposition?.FileName);
    }

    [TestMethod]
    [DataRow("application/pdf", "%PDF")]
    [DataRow("image/svg+xml", "<?xml")]
    public async Task VectorPosters(string type, string signature) {
      foreach (string style in new[] { "poster", "mongoose", "candy" }) {
        using var response = await Get($"/api/poster/spin/C?style={style}&accept={type}");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(type, response.Content.Headers.ContentType?.ToString());
        Assert.StartsWith(signature, (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF'));
      }
    }

    [TestMethod]
    public async Task DataUri() =>
        Assert.StartsWith("data:image/png;base64,iVBOR", await s_client.GetStringAsync("/api/tile?x=0&y=0&scale=64&datauri=1"));

    [TestMethod]
    [DataRow("/admin/uptime", "Uptime:")]
    [DataRow("/admin/profile", "Process.Threads.Count")]
    [DataRow("/admin/admin?action=%3Cb%3E", "Unknown action: <pre>&lt;b&gt;</pre>")]
    public async Task AdminPages(string url, string expected) =>
        Assert.Contains(expected, await s_client.GetStringAsync(url + (url.Contains('?') ? "&" : "?") + "key=secret"));

#if !DEBUG
    [TestMethod]
    [DataRow("/api/tile?x=0&y=0&scale=64")]
    [DataRow("/api/coordinates?sector=spin")]
    public async Task ResponsesAreCacheable(string url) {
      using var response = await Get(url);
      Assert.AreEqual("public, max-age=3600", response.Headers.CacheControl?.ToString());
    }
#endif
  }
}
