using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Metaxa.Web;
using Metaxa.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// the 3D view (wwwroot/js/scene.js); one per app
builder.Services.AddScoped<SceneInterop>();

// the meshes for sdf(name), fetched from wwwroot/meshes
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<MeshLibrary>();

// saving inputs to the user's Google Drive (the public client ID is in wwwroot/appsettings.json; without it: not offered)
builder.Services.AddScoped(s => new GoogleDrive(s.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(), builder.Configuration["Google:ClientId"]));

// the list of meshes and the examples are data (wwwroot/meshes, wwwroot/examples): read before the first render, which
// uses them; the meshes first, because the examples' mesh names are checked against them
using (var http = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) })
{
    await MeshLibrary.LoadAsync(http);
    await Examples.LoadAsync(http);
}

await builder.Build().RunAsync();
