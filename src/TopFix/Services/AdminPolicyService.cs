using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;

namespace TopFix.Services;

/// <summary>
/// Reads the public admin policy, displays the state to users, and supplies request gates for
/// the explicitly listed service groups. If the policy endpoint is offline or invalid, the app
/// keeps the last known policy (or the permissive defaults on a fresh install).
/// </summary>
public sealed class AdminPolicyService : BackgroundService
{
    private const string PolicyUrl = "https://raw.githubusercontent.com/magi009/Top-Fix/main/admin/policy.json";
    private static readonly HttpClient PolicyHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly object _sync = new();
    private AdminPolicyDocument _current = new();

    public event Action? PolicyChanged;

    public AdminPolicyDocument Current
    {
        get { lock (_sync) return _current; }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            string json = await PolicyHttp.GetStringAsync(PolicyUrl, cancellationToken);
            var incoming = JsonSerializer.Deserialize<AdminPolicyDocument>(json);
            if (incoming is null || incoming.SchemaVersion != 1 || incoming.Services is null)
                return;

            bool changed;
            lock (_sync)
            {
                changed = JsonSerializer.Serialize(_current) != JsonSerializer.Serialize(incoming);
                _current = incoming;
            }
            if (changed) PolicyChanged?.Invoke();
        }
        catch
        {
            // Keep the last valid policy. A fetch failure must not silently disable app functionality.
        }
    }

    public string UserNotice
    {
        get
        {
            var policy = Current;
            if (IsBelowMinimumVersion(policy))
                return $"Para seguir utilizando Top-Fix debes actualizar a la versión {policy.MinimumVersion}. " +
                       "La actualización se está comprobando; intenta abrir Steam para completar el instalador.";

            var paused = new List<string>();
            if (!policy.Services.AccountAndLogin) paused.Add("inicio de sesión y cuenta");
            if (!policy.Services.ManifestDownloads) paused.Add("manifests y servicios de datos");
            if (!policy.Services.PluginUpdates) paused.Add("actualizaciones del plugin");
            if (!policy.Services.AppUpdates) paused.Add("actualizaciones de Top-Fix");

            if (paused.Count == 0) return policy.Notice;
            string status = $"Funciones temporalmente desactivadas: {string.Join(", ", paused)}.";
            return string.IsNullOrWhiteSpace(policy.Notice) ? status : $"{policy.Notice.Trim()} {status}";
        }
    }

    public bool IsBelowMinimumVersion(AdminPolicyDocument? policy = null)
    {
        policy ??= Current;
        if (!policy.RequireMinimumVersion || string.IsNullOrWhiteSpace(policy.MinimumVersion))
            return false;

        if (!Version.TryParse(policy.MinimumVersion.TrimStart('v', 'V'), out var minimum))
            return false;

        var currentText = typeof(AppConfig).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        if (!Version.TryParse(currentText, out var current)) return false;
        return current < minimum;
    }

    /// <summary>Return a visible reason when this URI belongs to a disabled service group.</summary>
    public string? GetBlockedReason(Uri? uri)
    {
        if (uri is null) return null;
        var policy = Current;

        if (IsBelowMinimumVersion(policy) && !IsAppUpdateUri(uri))
            return $"Top-Fix requiere la versión {policy.MinimumVersion}. Actualiza para continuar.";

        string host = uri.Host;
        string path = uri.AbsolutePath;

        if (!policy.Services.AccountAndLogin &&
            (host.Equals("db.lua.tools", StringComparison.OrdinalIgnoreCase) ||
             (host.Equals("lua.tools", StringComparison.OrdinalIgnoreCase) &&
              path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase))))
            return "Inicio de sesión y cuenta están temporalmente en mantenimiento. " + policy.Notice;

        if (!policy.Services.ManifestDownloads &&
            (host.Equals("hubcapmanifest.com", StringComparison.OrdinalIgnoreCase) ||
             host.Equals("167.235.229.108", StringComparison.OrdinalIgnoreCase) ||
             (host.Equals("lua.tools", StringComparison.OrdinalIgnoreCase) &&
              ((path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase))))))
            return "Los manifests y servicios de datos están temporalmente en mantenimiento. " + policy.Notice;

        if (!policy.Services.PluginUpdates && IsPluginUpdateUri(uri))
            return "Las actualizaciones del plugin están temporalmente en mantenimiento. " + policy.Notice;

        return null;
    }

    public bool AreAppUpdatesEnabled => Current.Services.AppUpdates;
    public bool ArePluginUpdatesEnabled => Current.Services.PluginUpdates;

    private static bool IsAppUpdateUri(Uri uri) =>
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Contains("ghproxy", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Contains("ghfast", StringComparison.OrdinalIgnoreCase);

    private static bool IsPluginUpdateUri(Uri uri) =>
        uri.AbsoluteUri.Contains("/madoiscool/LTSP", StringComparison.OrdinalIgnoreCase) ||
        uri.AbsoluteUri.Contains("LTSP/releases", StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RefreshAsync(stoppingToken);
    }
}

public sealed class AdminPolicyDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = 1;
    [JsonPropertyName("updatedAtUtc")] public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
    [JsonPropertyName("requireMinimumVersion")] public bool RequireMinimumVersion { get; set; }
    [JsonPropertyName("minimumVersion")] public string MinimumVersion { get; set; } = "";
    [JsonPropertyName("services")] public AdminServicePolicy Services { get; set; } = new();
}

public sealed class AdminServicePolicy
{
    [JsonPropertyName("accountAndLogin")] public bool AccountAndLogin { get; set; } = true;
    [JsonPropertyName("manifestDownloads")] public bool ManifestDownloads { get; set; } = true;
    [JsonPropertyName("pluginUpdates")] public bool PluginUpdates { get; set; } = true;
    [JsonPropertyName("appUpdates")] public bool AppUpdates { get; set; } = true;
}

internal sealed class AdminPolicyHttpHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? reason = AppHttp.PolicyProvider?.Invoke(request.RequestUri);
        if (!string.IsNullOrWhiteSpace(reason))
            throw new HttpRequestException(reason);
        return base.SendAsync(request, cancellationToken);
    }
}
