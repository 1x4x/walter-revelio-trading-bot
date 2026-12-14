using TurtleDesk.Components;
using TurtleDesk;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<MarketStore>();
builder.Services.AddSingleton<IgProfileVault>();
builder.Services.AddHttpClient("IG", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<IgTrading>();
builder.Services.AddHostedService(services => services.GetRequiredService<IgTrading>());
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.Configure<KeyManagementOptions>(options =>
        options.XmlRepository = new DevelopmentKeyRepository());
}

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

sealed class DevelopmentKeyRepository : IXmlRepository
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<XElement> keys = new();

    public IReadOnlyCollection<XElement> GetAllElements() => keys.Select(key => new XElement(key)).ToArray();

    public void StoreElement(XElement element, string friendlyName) => keys.Enqueue(new XElement(element));
}
