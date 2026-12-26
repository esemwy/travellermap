using Maps.Database;
using Maps.HTTP;
using Maps.Search;
using Maps.Utilities;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Globalization;
using System.Text;

// Legacy sector files are served as Windows-1252
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();

string? connectionString = app.Configuration["ConnectionString"];
if (!string.IsNullOrEmpty(connectionString)) {
  string provider = app.Configuration["DatabaseProvider"] ?? "mariadb";
  DBUtil.Factory = provider.Equals("sqlserver", StringComparison.OrdinalIgnoreCase)
      ? new SqlServerConnectionFactory(connectionString)
      : new MariaDbConnectionFactory(connectionString);
}

app.UseCors();
app.UseFrontendFiles(ContentRoot.FullPath);
app.UseAdminKey(app.Configuration["AdminKey"]);
app.MapRoutes();
app.Run();
