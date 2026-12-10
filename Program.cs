using JobRadar.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);
var renderHost = builder.Configuration["RENDER_EXTERNAL_HOSTNAME"];
if (!string.IsNullOrEmpty(renderHost))
{
    builder.Configuration["AllowedHosts"] = $"{builder.Configuration["AllowedHosts"]};{renderHost}";
    builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        // Render terminates TLS before forwarding to the container's internal port.
        options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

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
if (!string.IsNullOrEmpty(renderHost))
{
    app.UseForwardedHeaders();
    app.UseHsts();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.MapGet("/healthz", () => Results.Text("ok"));
app.MapGet("/Job", () => Results.Redirect("/"));
app.MapRazorPages();
app.Run();
