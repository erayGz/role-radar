using JobRadar.Services;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddSingleton<JobFeeds>();
builder.Services.AddHttpClient("JobFeeds", client =>
{
    client.Timeout = TimeSpan.FromSeconds(9);
    client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RoleRadar/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});

var directory = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
var keyDirectory = Directory.CreateDirectory(Path.Combine(directory, "keys"));
var dataProtection = builder.Services.AddDataProtection().PersistKeysToFileSystem(keyDirectory)
    .SetApplicationName("RoleRadar");
if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi();
}

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.MapGet("/Job", () => Results.Redirect("/"));
app.MapRazorPages();
app.Run();
