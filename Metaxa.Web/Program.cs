using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Metaxa.Web;
using Metaxa.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// the 3D view (wwwroot/js/scene.js); one per app
builder.Services.AddScoped<SceneInterop>();

await builder.Build().RunAsync();
