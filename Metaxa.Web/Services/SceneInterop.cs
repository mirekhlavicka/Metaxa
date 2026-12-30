using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Metaxa.Web.Services;

/// <summary>
/// The only place that calls wwwroot/js/scene.js. Every call catches <see cref="JSException"/> (the .NET 11 analyzer
/// BL0016 requires it): drawing calls return the error message (null = done), the others fall back quietly.
/// Calls before <see cref="InitAsync"/> succeeded do nothing.
/// </summary>
public sealed class SceneInterop(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    public bool Ready => _module is not null;

    /// <summary>
    /// scene.js with ?v= and a hash of the file made at build time (see AddSceneJsHash in the project file), so a
    /// browser loads the module again exactly when it changed.
    /// </summary>
    private static readonly string ModuleUrl = "./js/scene.js" + (
        typeof(SceneInterop).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "SceneJsHash")?.Value is { Length: >= 12 } hash
            ? "?v=" + hash[..12].ToLowerInvariant()
            : "");

    /// <summary>Loads the module and creates the 3D view in the host element; returns the error, or null.</summary>
    public async Task<string?> InitAsync(ElementReference host)
    {
        try
        {
            _module = await js.InvokeAsync<IJSObjectReference>("import", ModuleUrl);
            await _module.InvokeVoidAsync("init", host);
            return null;
        }
        catch (JSException ex)
        {
            _module = null;
            return ex.Message;
        }
    }

    /// <summary>Phone-sized screen (the panel becomes a bottom sheet).</summary>
    public async Task<bool> IsNarrowAsync()
    {
        if (_module is null) return false;
        try
        {
            return await _module.InvokeAsync<bool>("isNarrow");
        }
        catch (JSException)
        {
            return false;
        }
    }

    /// <summary>The box (min/max x, y, z); refit aims the camera again.</summary>
    public async Task<string?> SetBoxAsync(double[] box, bool refit)
    {
        if (_module is null) return null;
        try
        {
            await _module.InvokeVoidAsync("setBox", box, refit);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Non-indexed triangles: 9 floats of positions and 9 of colours per triangle; with <paramref name="values"/> (3 floats
    /// per triangle, a function normalised to 0..1, negative = undefined) they are drawn as levels of that function.
    /// </summary>
    public async Task<string?> SetTrianglesAsync(MeshView.Drawing d, bool quadratic = false, IsoBoundary boundary = IsoBoundary.Solid)
    {
        if (_module is null) return null;
        try
        {
            string b = boundary switch { IsoBoundary.Transparent => "transparent", IsoBoundary.Hidden => "hidden", _ => "solid" };
            await _module.InvokeVoidAsync("setTriangles", d.Positions, d.Colors, d.Values, quadratic, d.CutStart, d.Outline, d.Plane, d.IsoStart, b, d.Features, d.Normals);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>New values (and isosurfaces) for the triangles drawn last, see <see cref="MeshView.Recolour"/>.</summary>
    public async Task<string?> SetValuesAsync(MeshView.Recoloured r)
    {
        if (_module is null) return null;
        try
        {
            await _module.InvokeVoidAsync("setValues", r.Values, r.IsoPositions);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Hands a text to the browser as a file download; returns the error, or null.</summary>
    public Task<string?> DownloadTextAsync(string fileName, string text) => DownloadAsync("downloadText", fileName, text);

    /// <summary>The same for binary data.</summary>
    public Task<string?> DownloadBytesAsync(string fileName, byte[] data) => DownloadAsync("downloadBytes", fileName, data);

    private async Task<string?> DownloadAsync(string function, string fileName, object content)
    {
        if (_module is null) return "the page is not ready";
        try
        {
            await _module.InvokeVoidAsync(function, fileName, content);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    // ---- picking surfaces

    private DotNetObjectReference<PickHandler>? _pickRef;

    /// <summary>A drawn triangle was clicked (its index in the last drawn triangles).</summary>
    public event Action<int>? TrianglePicked;

    /// <summary>Clicks on the model report triangles (<see cref="TrianglePicked"/>), or not.</summary>
    public async Task SetPickingAsync(bool on)
    {
        if (_module is null) return;
        if (on) _pickRef ??= DotNetObjectReference.Create(new PickHandler(this));
        try
        {
            await _module.InvokeVoidAsync("setPicking", on ? _pickRef : null);
        }
        catch (JSException)
        {
        }
    }

    /// <summary>Highlights the drawn triangles with these indices (int32 bytes; empty = none).</summary>
    public async Task SetHighlightAsync(byte[] triangles)
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("setHighlight", triangles);
        }
        catch (JSException)
        {
        }
    }

    public async Task ScrollToElementAsync(string id)
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("scrollToElement", id);
        }
        catch (JSException)
        {
        }
    }

    public sealed class PickHandler(SceneInterop owner)
    {
        [JSInvokable]
        public void OnTrianglePicked(int index) => owner.TrianglePicked?.Invoke(index);
    }

    // ---- the probe (the value under the cursor)

    /// <summary>A point under the cursor: drawn triangle, barycentric coordinates in it, and the point itself.</summary>
    public readonly record struct ProbeHit(int Triangle, double W0, double W1, double W2, double X, double Y, double Z);

    private DotNetObjectReference<ProbeHandler>? _probeRef;

    /// <summary>The text the probe shows for a point (null: nothing).</summary>
    public Func<ProbeHit, string?>? ProbeText { get; set; }

    /// <summary>The probe on or off.</summary>
    public async Task SetProbeAsync(bool on)
    {
        if (_module is null) return;
        if (on) _probeRef ??= DotNetObjectReference.Create(new ProbeHandler(this));
        try
        {
            await _module.InvokeVoidAsync("setProbe", on ? _probeRef : null);
        }
        catch (JSException)
        {
        }
    }

    public sealed class ProbeHandler(SceneInterop owner)
    {
        [JSInvokable]
        public string? OnProbe(int triangle, double w0, double w1, double w2, double x, double y, double z)
            => owner.ProbeText?.Invoke(new(triangle, w0, w1, w2, x, y, z));
    }

    /// <summary>The gloss of smooth shading, 0 (matte) .. 1.</summary>
    public async Task SetGlossAsync(double gloss)
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("setGloss", gloss);
        }
        catch (JSException)
        {
        }
    }

    /// <summary>Continuous colours instead of the 16 levels.</summary>
    public async Task SetContinuousAsync(bool on)
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("setContinuous", on);
        }
        catch (JSException)
        {
        }
    }

    /// <summary>Contour lines between the levels of a function on or off.</summary>
    public async Task<string?> SetContoursAsync(bool visible)
    {
        if (_module is null) return null;
        try
        {
            await _module.InvokeVoidAsync("setContours", visible);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    public async Task<string?> SetWireframeAsync(bool visible)
    {
        if (_module is null) return null;
        try
        {
            await _module.InvokeVoidAsync("setWireframe", visible);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>The unit vector from the camera's target towards the camera, or null.</summary>
    public async Task<double[]?> GetViewDirectionAsync()
    {
        if (_module is null) return null;
        try
        {
            return await _module.InvokeAsync<double[]>("getViewDirection");
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async Task<string?> ResetViewAsync()
    {
        if (_module is null) return null;
        try
        {
            await _module.InvokeVoidAsync("resetView");
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>A query string parameter of the address, or null.</summary>
    public async Task<string?> GetQueryParamAsync(string name)
    {
        if (_module is null) return null;
        try
        {
            return await _module.InvokeAsync<string?>("getQueryParam", name);
        }
        catch (JSException)
        {
            return null;
        }
    }

    /// <summary>Sets a query string parameter (no reload, no history entry); empty removes it. Only the address bar: errors are ignored.</summary>
    public async Task SetQueryParamAsync(string name, string value)
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("setQueryParam", name, value);
        }
        catch (JSException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync("dispose");
            _pickRef?.Dispose();
            _probeRef?.Dispose();
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }
        _module = null;
    }
}
