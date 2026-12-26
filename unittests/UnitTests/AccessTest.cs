using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Net;
using System.Threading.Tasks;

namespace UnitTests
{
    [TestClass]
    public class AccessTest
    {
        private static async Task<HttpStatusCode> Get(string url, string adminKey = "")
        {
            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(host => host.UseSetting("AdminKey", adminKey));
            using var client = factory.CreateClient();
            using var response = await client.GetAsync(url);
            return response.StatusCode;
        }

        [TestMethod]
        [DataRow("/admin/uptime", "")]
        [DataRow("/admin/uptime?key=", "")]
        [DataRow("/admin/uptime", "secret")]
        [DataRow("/admin/uptime?key=wrong", "secret")]
        [DataRow("/ADMIN/uptime", "secret")]
        [DataRow("/admin/reindex", "")]
        [DataRow("/admin/flush", "")]
        public async Task AdminRefusedWithoutKey(string url, string adminKey) =>
            Assert.AreEqual(HttpStatusCode.Forbidden, await Get(url, adminKey));

        [TestMethod]
        public async Task AdminAllowedWithKey() =>
            Assert.AreEqual(HttpStatusCode.OK, await Get("/admin/uptime?key=secret", "secret"));

        [TestMethod]
        [DataRow("/appsettings.json")]
        [DataRow("/res/../appsettings.json")]
        [DataRow("/res/%2e%2e/appsettings.json")]
        [DataRow("/res/..%2fappsettings.json")]
        [DataRow("/Maps.csproj")]
        [DataRow("/package.json")]
        [DataRow("/server/World.cs")]
        [DataRow("/bin/Debug/net10.0/Maps.deps.json")]
        public async Task ApplicationFilesNotServed(string url) =>
            Assert.AreEqual(HttpStatusCode.NotFound, await Get(url));

        [TestMethod]
        [DataRow("/")]
        [DataRow("/index.html")]
        [DataRow("/map.js")]
        [DataRow("/world_util.js")]
        [DataRow("/doc/about")]
        [DataRow("/make/booklet")]
        [DataRow("/print/world")]
        [DataRow("/res/styles/otu.css")]
        [DataRow("/res/Sectors/M1105/Spinward%20Marches.tab")]
        public async Task FrontendServed(string url) =>
            Assert.AreEqual(HttpStatusCode.OK, await Get(url));
    }
}
