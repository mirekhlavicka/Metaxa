using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace Metaxa.Web.Services;

/// <summary>A message for the user: signing in or a Drive call failed.</summary>
public sealed class DriveException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A file in the app's folder on the user's Drive.</summary>
public sealed record DriveFile
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public DateTimeOffset? ModifiedTime { get; init; }
    public string? Size { get; init; }                 // a number, sent as text
    public string? Sha256Checksum { get; init; }

    [JsonIgnore] public string Title => Path.GetFileNameWithoutExtension(Name);
    [JsonIgnore] public bool IsInputs => Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsMesh => Name.EndsWith(".stl", StringComparison.OrdinalIgnoreCase) || Name.EndsWith(".ply", StringComparison.OrdinalIgnoreCase);

    public bool HasContent(byte[] data) => Size == data.Length.ToString(CultureInfo.InvariantCulture)
        && string.Equals(Sha256Checksum, Convert.ToHexString(SHA256.HashData(data)), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The folder "Metaxa" on the user's Google Drive, called straight from the browser (there is no server). Signing in
/// gives an access token for about an hour, kept in memory only. The scope drive.file shows the app nothing but the
/// files it made. The client ID (wwwroot/appsettings.json) is public by design: Google gives tokens only to the
/// origins registered for it; there is no secret. Every method may throw <see cref="DriveException"/>.
/// </summary>
public sealed class GoogleDrive(IJSRuntime js, string? clientId)
{
    private const string Scope = "https://www.googleapis.com/auth/drive.file";
    private const string Api = "https://www.googleapis.com/drive/v3/files";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3/files";
    private const string FolderName = "Metaxa", FolderType = "application/vnd.google-apps.folder";
    private const string FileFields = "id,name,modifiedTime,size,sha256Checksum";
    private const int MultipartLimit = 5_000_000;      // larger files need a resumable upload

    private static readonly string ModuleUrl = "./js/drive.js" + (
        typeof(GoogleDrive).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "DriveJsHash")?.Value is { Length: >= 12 } hash ? "?v=" + hash[..12].ToLowerInvariant() : "");

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };     // large meshes; the user can cancel
    private IJSObjectReference? _module;
    private string? _token;
    private DateTimeOffset _expires;
    private bool _chooseAccount;

    /// <summary>Is a client ID configured? Otherwise the UI does not offer Drive.</summary>
    public bool Available => !string.IsNullOrWhiteSpace(clientId);

    /// <summary>Signed in (possibly with an expired token: the next call signs in again).</summary>
    public bool Connected { get; private set; }

    /// <summary>The account's e-mail address.</summary>
    public string? Account { get; private set; }

    /// <summary>The app's folder, once found or made.</summary>
    public string? FolderId { get; private set; }

    /// <summary>Signs in when there is no valid token. Opens a popup, so it must be the first thing after a click.</summary>
    public async Task ConnectAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _expires) return;
        _token = null;
        string?[] r;
        try
        {
            _module ??= await js.InvokeAsync<IJSObjectReference>("import", ModuleUrl);
            r = await _module.InvokeAsync<string?[]>("requestToken", ct, clientId, Scope, _chooseAccount);
        }
        catch (JSException ex)
        {
            throw new DriveException($"Signing in failed: {ex.Message}", ex);
        }
        if (r is not [{ } token, var seconds, _])
            throw new DriveException(r.ElementAtOrDefault(2) switch
            {
                "popup_closed" => "The sign-in window was closed.",
                "popup_failed_to_open" => "The browser blocked the sign-in window: click again, or allow popups for this page.",
                "access_denied" => "Access to Google Drive was not granted.",
                "offline" => "Google's sign-in could not be loaded (offline, or blocked by the browser).",
                var code => $"Signing in failed ({code}).",
            });
        _token = token;
        _expires = DateTimeOffset.UtcNow.AddSeconds((int.TryParse(seconds, CultureInfo.InvariantCulture, out int s) ? s : 3600) - 60);
        _chooseAccount = false;
        var about = await GetAsync("https://www.googleapis.com/drive/v3/about?fields=user(emailAddress)", DriveJson.Default.DriveAbout, ct);
        Account = about.User?.EmailAddress;
        Connected = true;
    }

    /// <summary>Forgets the token and the account; the next sign-in lets the user choose one.</summary>
    public void Disconnect()
    {
        (_token, Account, FolderId, Connected) = (null, null, null, false);
        _chooseAccount = true;
    }

    /// <summary>The files in the app's folder, the newest first; none when there is no folder yet.</summary>
    public async Task<List<DriveFile>> ListAsync(CancellationToken ct)
    {
        // looked up each time: the user may have deleted the folder; found by its mark, so it may be renamed and moved
        FolderId = (await QueryAsync($"mimeType = '{FolderType}' and appProperties has {{ key='metaxa' and value='folder' }} and trashed = false", ct))
            .FirstOrDefault()?.Id;
        return FolderId is null ? [] : await QueryAsync($"'{FolderId}' in parents and trashed = false", ct);
    }

    private async Task<List<DriveFile>> QueryAsync(string query, CancellationToken ct)
    {
        var files = new List<DriveFile>();
        string? page = null;
        do
        {
            var list = await GetAsync($"{Api}?q={Uri.EscapeDataString(query)}&orderBy={Uri.EscapeDataString("modifiedTime desc")}&pageSize=1000"
                + $"&fields={Uri.EscapeDataString($"nextPageToken,files({FileFields})")}" + (page is null ? "" : $"&pageToken={Uri.EscapeDataString(page)}"),
                DriveJson.Default.DriveList, ct);
            files.AddRange(list.Files);
            page = list.NextPageToken;
        } while (page is not null);
        return files;
    }

    /// <summary>A new file in the app's folder (made when missing; call <see cref="ListAsync"/> before).</summary>
    public async Task<DriveFile> CreateAsync(string name, string type, byte[] data, CancellationToken ct)
    {
        if (FolderId is null)
        {
            var folder = new DriveMetadata { Name = FolderName, MimeType = FolderType, AppProperties = new() { ["metaxa"] = "folder" } };
            FolderId = (await SendAsync(HttpMethod.Post, $"{Api}?fields=id", JsonContent.Create(folder, DriveJson.Default.DriveMetadata), DriveJson.Default.DriveFile, ct)).Id;
        }
        var metadata = JsonContent.Create(new DriveMetadata { Name = name, MimeType = type, Parents = [FolderId] }, DriveJson.Default.DriveMetadata);
        if (data.Length <= MultipartLimit)
            return await SendAsync(HttpMethod.Post, $"{UploadApi}?uploadType=multipart&fields={FileFields}",
                new MultipartContent("related") { metadata, Bytes(data, type) }, DriveJson.Default.DriveFile, ct);

        using var start = await SendAsync(HttpMethod.Post, $"{UploadApi}?uploadType=resumable&fields={FileFields}", metadata, ct);
        var session = start.Headers.Location ?? throw new DriveException("Google Drive did not accept the upload.");
        return await SendAsync(HttpMethod.Put, session.ToString(), Bytes(data, type), DriveJson.Default.DriveFile, ct);
    }

    /// <summary>New content of a file; Drive keeps the old one among its versions for a while.</summary>
    public Task<DriveFile> UpdateAsync(string id, string type, byte[] data, CancellationToken ct)
        => SendAsync(HttpMethod.Patch, $"{UploadApi}/{id}?uploadType=media&fields={FileFields}", Bytes(data, type), DriveJson.Default.DriveFile, ct);

    public async Task<byte[]> DownloadAsync(string id, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"{Api}/{id}?alt=media", null, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Moves a file to Drive's trash (not deleted for good: the user can restore it there).</summary>
    public async Task TrashAsync(string id, CancellationToken ct)
        => (await SendAsync(HttpMethod.Patch, $"{Api}/{id}?fields=id", JsonContent.Create(new DriveMetadata { Trashed = true }, DriveJson.Default.DriveMetadata), ct)).Dispose();

    // ---- requests

    private static ByteArrayContent Bytes(byte[] data, string type)
        => new(data) { Headers = { ContentType = new MediaTypeHeaderValue(type) } };

    private Task<T> GetAsync<T>(string url, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct)
        => SendAsync(HttpMethod.Get, url, null, type, ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, HttpContent? content, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct)
    {
        using var response = await SendAsync(method, url, content, ct);
        try
        {
            return await response.Content.ReadFromJsonAsync(type, ct) ?? throw new DriveException("Google Drive sent an empty answer.");
        }
        catch (JsonException ex)
        {
            throw new DriveException("Google Drive sent an answer that could not be read.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new DriveException("Google Drive could not be reached.", ex);
        }
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _token = null;
                throw new DriveException("The sign-in has expired: click again to renew it.");
            }
            if (response.StatusCode == HttpStatusCode.NotFound) throw new DriveException("The file is no longer in Google Drive.");
            string? message = null;
            try
            {
                message = (await response.Content.ReadFromJsonAsync(DriveJson.Default.DriveFailure, ct))?.Error?.Message;
            }
            catch (JsonException)
            {
            }
            throw new DriveException($"Google Drive refused: {message ?? $"error {(int)response.StatusCode}"}");
        }
    }
}

internal sealed record DriveMetadata
{
    public string? Name { get; init; }
    public string? MimeType { get; init; }
    public string[]? Parents { get; init; }
    public Dictionary<string, string>? AppProperties { get; init; }
    public bool? Trashed { get; init; }
}

internal sealed record DriveList(string? NextPageToken, DriveFile[] Files);
internal sealed record DriveAbout(DriveUser? User);
internal sealed record DriveUser(string? EmailAddress);
internal sealed record DriveFailure(DriveError? Error);
internal sealed record DriveError(string? Message);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DriveMetadata))]
[JsonSerializable(typeof(DriveFile))]
[JsonSerializable(typeof(DriveList))]
[JsonSerializable(typeof(DriveAbout))]
[JsonSerializable(typeof(DriveFailure))]
internal sealed partial class DriveJson : JsonSerializerContext;
