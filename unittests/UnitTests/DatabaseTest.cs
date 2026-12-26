using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace UnitTests {
  /// <summary>
  /// Search and routes, against the database named by TEST_DATABASE. The connection applies to
  /// the whole process, so run these separately: --filter TestCategory=Database
  /// </summary>
  [TestClass]
  [TestCategory("Database")]
  public class DatabaseTest {
    private static WebApplicationFactory<Program>? s_site;
    private static HttpClient s_client = null!;

    [ClassInitialize]
    public static async Task Start(TestContext _) {
      string? connection = Environment.GetEnvironmentVariable("TEST_DATABASE");
      if (string.IsNullOrEmpty(connection))
        Assert.Inconclusive("TEST_DATABASE is not set.");

      s_site = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
          .UseSetting("AdminKey", "secret")
          .UseSetting("ConnectionString", connection)
          .UseSetting("DatabaseProvider", Environment.GetEnvironmentVariable("TEST_DATABASE_PROVIDER") ?? "mariadb"));
      s_client = s_site.CreateClient();
      await WaitForDatabase();

      string output = await s_client.GetStringAsync("/admin/reindex?key=secret");
      Assert.Contains("Complete!", output);
    }

    private static async Task WaitForDatabase() {
      var waited = Stopwatch.StartNew();
      while (true) {
        try {
          using var connection = Maps.Search.DBUtil.MakeConnection();
          return;
        } catch (System.Data.Common.DbException) when (waited.Elapsed < TimeSpan.FromMinutes(1)) {
          await Task.Delay(1000);
        }
      }
    }

    [ClassCleanup]
    public static void Stop() => s_site?.Dispose();

    // Results as "Sector Regina", "World Regina 1910" and so on.
    private static async Task<string[]> Search(string query) {
      JsonNode json = JsonNode.Parse(await s_client.GetStringAsync("/api/search?q=" + query))!;
      return json["Results"]!["Items"]!.AsArray().Select(item => {
        var (type, value) = item!.AsObject().Single();
        string text = $"{type} {value!["Name"]}";
        return type == "World" ? $"{text} {(int)value["HexX"]!:00}{(int)value["HexY"]!:00}" : text;
      }).ToArray();
    }

    [TestMethod]
    [DataRow("regina", "World Regina 1910")]
    [DataRow("regina", "Subsector Regina")]
    [DataRow("spinward", "Sector Spinward Marches")]
    [DataRow("Spinward Marches 1910", "World Regina 1910")]
    [DataRow("uwp:A788899-C", "World Regina 1910")]
    [DataRow("exact:regina", "World Regina 1910")]
    [DataRow("like:regena", "World Regina 1910")]
    [DataRow("re%25na", "World Regina 1910")]
    [DataRow("regina in:spinward ss:C", "World Regina 1910")]
    [DataRow("regina zone:G ix:4", "World Regina 1910")]
    public async Task Finds(string query, string expected) =>
        CollectionAssert.Contains(await Search(query), expected);

    [TestMethod]
    [DataRow("regina&types=subsectors", "Subsector")]
    [DataRow("regina&types=worlds", "World")]
    [DataRow("(random world)", "World")]
    public async Task FindsOnly(string query, string type) {
      string[] results = await Search(query);
      Assert.IsNotEmpty(results);
      Assert.IsTrue(results.All(r => r.StartsWith(type + " ")), string.Join(", ", results));
    }

    [TestMethod]
    [DataRow("nosuchworldanywhere")]
    [DataRow("regina&milieu=nosuch")]
    [DataRow("regina ss:A in:spinward")]
    public async Task FindsNothing(string query) => Assert.IsEmpty(await Search(query));

    [TestMethod]
    public async Task RouteByName() {
      JsonArray route = JsonNode.Parse(await s_client.GetStringAsync("/api/route?start=regina&end=efate&x=-110&y=-70&jump=2"))!.AsArray();
      Assert.AreEqual("Regina", (string?)route[0]!["Name"]);
      Assert.AreEqual("Efate", (string?)route[^1]!["Name"]);
    }

    [TestMethod]
    public async Task RouteFromUnknownWorld() {
      using var response = await s_client.GetAsync("/api/route?start=nosuchworld&end=regina");
      Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }
  }
}
