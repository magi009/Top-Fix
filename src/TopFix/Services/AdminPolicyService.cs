using System.Net.Http;
using System.Text;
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
    private const string BackendConfigUrl = "https://raw.githubusercontent.com/magi009/Top-Fix/main/admin/backend.json";
    private static readonly HttpClient PolicyHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly object _sync = new();
    private AdminPolicyDocument _current = new();
    private ManagedUserPolicy _managed = new();
    private readonly AuthService _auth;
    private readonly CacheService _cache;

    public AdminPolicyService(AuthService auth, CacheService cache)
    {
        _auth = auth;
        _cache = cache;
        _auth.AuthStateChanged += () => _ = RefreshManagedUserAsync(CancellationToken.None);
    }

    private sealed class BackendConfig
    {
        [JsonPropertyName("enabled")] public bool Enabled { get; set; }
        [JsonPropertyName("supabaseUrl")] public string SupabaseUrl { get; set; } = "";
        [JsonPropertyName("anonKey")] public string AnonKey { get; set; } = "";
    }

    private sealed class HeartbeatResponse
    {
        [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
        [JsonPropertyName("notice")] public string Notice { get; set; } = "";
        [JsonPropertyName("services")] public AdminServicePolicy Services { get; set; } = new();
        [JsonPropertyName("profileRequired")] public bool ProfileRequired { get; set; }
        [JsonPropertyName("profile")] public UserProfileResponse Profile { get; set; } = new();
    }

    private sealed class UserProfileResponse
    {
        [JsonPropertyName("username")] public string Username { get; set; } = "";
        [JsonPropertyName("avatarId")] public string AvatarId { get; set; } = "";
        [JsonPropertyName("ipLoggingAccepted")] public bool IpLoggingAccepted { get; set; }
    }

    private sealed class ManagedUserPolicy
    {
        public bool Enabled { get; set; }
        public string Notice { get; set; } = "Tu cuenta necesita aprobación del administrador para activar Top-Fix.";
        public AdminServicePolicy Services { get; set; } = new();
        public bool ProfileRequired { get; set; }
    }

    public event Action? PolicyChanged;

    public AdminPolicyDocument Current
    {
        get { lock (_sync) return _current; }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await RefreshPublicPolicyAsync(cancellationToken);
        _ = await RefreshManagedUserAsync(cancellationToken);
    }

    private async Task RefreshPublicPolicyAsync(CancellationToken cancellationToken)
    {
        try
        {
            string json = await PolicyHttp.GetStringAsync(PolicyUrl, cancellationToken);
            var incoming = JsonSerializer.Deserialize<AdminPolicyDocument>(json);
            if (incoming is not null && incoming.SchemaVersion == 1 && incoming.Services is not null)
            {
                bool changed;
                lock (_sync)
                {
                    changed = JsonSerializer.Serialize(_current) != JsonSerializer.Serialize(incoming);
                    _current = incoming;
                }
                if (changed) PolicyChanged?.Invoke();
            }
        }
        catch
        {
            // Keep the last valid global policy if GitHub is temporarily unavailable.
        }

    }

    public bool IsUserProfileRequired
    {
        get { lock (_sync) return _managed.ProfileRequired || !_cache.UserProfileComplete; }
    }

    public async Task<string?> SaveUserProfileAsync(
        string username, string avatarId, bool ipLoggingAccepted,
        CancellationToken cancellationToken = default)
    {
        _cache.ProfileUsername = username.Trim();
        _cache.AvatarId = avatarId;
        _cache.IpLoggingAccepted = ipLoggingAccepted;
        string? error = await RefreshManagedUserAsync(cancellationToken);
        if (error is not null) return error;
        if (!_auth.IsSignedIn)
            return "Tu acceso está desactivado. Contacta al administrador para reactivarlo.";
        return IsUserProfileRequired ? "El servidor no confirmó el perfil. Vuelve a intentarlo." : null;
    }

    private async Task<string?> RefreshManagedUserAsync(CancellationToken cancellationToken)
    {
        if (!_auth.IsSignedIn) return "Inicia sesión con Discord para guardar tu perfil.";

        try
        {
            string configJson = await PolicyHttp.GetStringAsync(BackendConfigUrl, cancellationToken);
            var config = JsonSerializer.Deserialize<BackendConfig>(configJson);
            if (config is null || !config.Enabled ||
                !Uri.TryCreate(config.SupabaseUrl, UriKind.Absolute, out var baseUri) ||
                baseUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(config.AnonKey))
                return "El backend de administración aún no está configurado.";

            string accessToken = await _auth.GetValidAccessTokenAsync();
            using var request = new HttpRequestMessage(HttpMethod.Post,
                new Uri(baseUri, "/functions/v1/user-heartbeat"));
            request.Headers.TryAddWithoutValidation("apikey", config.AnonKey);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(JsonSerializer.Serialize(new
            {
                sessionId = _cache.GetInstallationId(),
                profileUsername = _cache.ProfileUsername,
                avatarId = _cache.AvatarId,
                ipLoggingAccepted = _cache.IpLoggingAccepted,
                clientVersion = typeof(AppConfig).Assembly.GetName().Version?.ToString() ?? "",
            }), Encoding.UTF8, "application/json");

            using var response = await PolicyHttp.SendAsync(request, cancellationToken);
            string responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string? code = null;
                try { code = JsonDocument.Parse(responseJson).RootElement.GetProperty("error").GetString(); }
                catch { /* use the status fallback below */ }
                return code switch
                {
                    "username_taken" => "Ese nombre de usuario ya está en uso. Elige otro.",
                    "invalid_username" => "Usa entre 3 y 24 letras, números o guiones bajos.",
                    "invalid_avatar" => "Selecciona uno de los avatares disponibles.",
                    "auth_source_not_configured" => "El backend de administración no terminó de configurarse.",
                    _ => $"No se pudo sincronizar el perfil (HTTP {(int)response.StatusCode}). Inténtalo otra vez.",
                };
            }
            var incoming = JsonSerializer.Deserialize<HeartbeatResponse>(responseJson);
            if (incoming is null || incoming.Services is null) return "Respuesta incompleta del servidor.";

            if (!string.IsNullOrWhiteSpace(incoming.Profile.Username))
                _cache.ProfileUsername = incoming.Profile.Username;
            if (!string.IsNullOrWhiteSpace(incoming.Profile.AvatarId))
                _cache.AvatarId = incoming.Profile.AvatarId;
            if (incoming.Profile.IpLoggingAccepted) _cache.IpLoggingAccepted = true;

            bool changed;
            lock (_sync)
            {
                var next = new ManagedUserPolicy
                {
                    Enabled = incoming.Enabled,
                    Notice = incoming.Notice ?? "",
                    Services = incoming.Services,
                    ProfileRequired = incoming.ProfileRequired,
                };
                changed = JsonSerializer.Serialize(_managed) != JsonSerializer.Serialize(next);
                _managed = next;
            }
            if (changed) PolicyChanged?.Invoke();

            // Keep Discord auth so a pending user can finish their profile and an approved user can
            // resume without a forced re-login. Managed service requests remain blocked meanwhile.
            return incoming.ProfileRequired ? "Completa tu perfil para continuar." : null;
        }
        catch
        {
            // Preserve the last known state on a temporary network failure.
            return "No se pudo conectar con el backend. Comprueba Internet e inténtalo de nuevo.";
        }
    }

    public string UserNotice
    {
        get
        {
            var policy = Current;
            ManagedUserPolicy managed;
            lock (_sync) managed = _managed;
            if (!managed.Enabled)
                return string.IsNullOrWhiteSpace(managed.Notice)
                    ? "Tu acceso a Top-Fix está temporalmente desactivado."
                    : managed.Notice;
            if (managed.ProfileRequired)
                return "Completa tu perfil de usuario para seguir utilizando Top-Fix.";
            if (IsBelowMinimumVersion(policy))
                return $"Para seguir utilizando Top-Fix debes actualizar a la versión {policy.MinimumVersion}. " +
                       "La actualización se está comprobando; intenta abrir Steam para completar el instalador.";

            var paused = new List<string>();
            if (!policy.Services.OnlineServices || !managed.Services.OnlineServices)
            {
                paused.Add("todos los servicios en línea");
            }
            else
            {
                if (!policy.Services.AccountAndLogin || !managed.Services.AccountAndLogin) paused.Add("inicio de sesión y cuenta");
                if (!policy.Services.ManifestDownloads || !managed.Services.ManifestDownloads) paused.Add("manifests y servicios de datos");
                if (!policy.Services.PluginUpdates || !managed.Services.PluginUpdates) paused.Add("actualizaciones del plugin");
                if (!policy.Services.AppUpdates || !managed.Services.AppUpdates) paused.Add("actualizaciones de Top-Fix");
            }

            string notice = string.Join(" ", new[] { policy.Notice.Trim(), managed.Notice.Trim() }.Where(x => x.Length > 0));
            if (paused.Count == 0) return notice;
            string status = $"Funciones temporalmente desactivadas: {string.Join(", ", paused)}.";
            return string.IsNullOrWhiteSpace(notice) ? status : $"{notice} {status}";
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
        ManagedUserPolicy managed;
        lock (_sync) managed = _managed;

        string host = uri.Host;
        string path = uri.AbsolutePath;
        bool isAccountAuth = host.Equals("db.lua.tools", StringComparison.OrdinalIgnoreCase) ||
            (host.Equals("lua.tools", StringComparison.OrdinalIgnoreCase) &&
             path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase));

        // Keep sign-in reachable so an account re-enabled by the admin can recover without restarting.
        // A disabled account is still blocked from all managed services and is denied again at heartbeat.
        if (!managed.Enabled && !isAccountAuth)
            return string.IsNullOrWhiteSpace(managed.Notice)
                ? "Tu acceso a Top-Fix está temporalmente desactivado."
                : managed.Notice;
        if (managed.ProfileRequired && !isAccountAuth)
            return "Completa tu perfil de usuario para seguir utilizando Top-Fix.";
        if (IsBelowMinimumVersion(policy))
            return $"Top-Fix requiere la versión {policy.MinimumVersion}. Actualiza para continuar.";

        if (!policy.Services.OnlineServices || !managed.Services.OnlineServices)
            return "Los servicios en línea de Top-Fix están temporalmente en mantenimiento. " + policy.Notice + " " + managed.Notice;

        if ((!policy.Services.AccountAndLogin || !managed.Services.AccountAndLogin) &&
            (host.Equals("db.lua.tools", StringComparison.OrdinalIgnoreCase) ||
             (host.Equals("lua.tools", StringComparison.OrdinalIgnoreCase) &&
              path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase))))
            return "Inicio de sesión y cuenta están temporalmente en mantenimiento. " + policy.Notice;

        if ((!policy.Services.ManifestDownloads || !managed.Services.ManifestDownloads) &&
            (host.Equals("hubcapmanifest.com", StringComparison.OrdinalIgnoreCase) ||
             host.Equals("167.235.229.108", StringComparison.OrdinalIgnoreCase) ||
             (host.Equals("lua.tools", StringComparison.OrdinalIgnoreCase) &&
              ((path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase))))))
            return "Los manifests y servicios de datos están temporalmente en mantenimiento. " + policy.Notice;

        if ((!policy.Services.PluginUpdates || !managed.Services.PluginUpdates) && IsPluginUpdateUri(uri))
            return "Las actualizaciones del plugin están temporalmente en mantenimiento. " + policy.Notice;

        return null;
    }

    public bool AreAppUpdatesEnabled
    {
        get
        {
            lock (_sync)
                return _current.Services.AppUpdates && _current.Services.OnlineServices &&
                       _managed.Enabled && _managed.Services.AppUpdates && _managed.Services.OnlineServices;
        }
    }

    public bool ArePluginUpdatesEnabled
    {
        get
        {
            lock (_sync)
                return _current.Services.PluginUpdates && _current.Services.OnlineServices &&
                       _managed.Enabled && _managed.Services.PluginUpdates && _managed.Services.OnlineServices;
        }
    }

    private static bool IsPluginUpdateUri(Uri uri) =>
        uri.AbsoluteUri.Contains("/madoiscool/LTSP", StringComparison.OrdinalIgnoreCase) ||
        uri.AbsoluteUri.Contains("LTSP/releases", StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        var lastPublicRefresh = DateTimeOffset.UtcNow;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            _ = await RefreshManagedUserAsync(stoppingToken);
            if (DateTimeOffset.UtcNow - lastPublicRefresh >= TimeSpan.FromMinutes(1))
            {
                await RefreshPublicPolicyAsync(stoppingToken);
                lastPublicRefresh = DateTimeOffset.UtcNow;
            }
        }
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
    [JsonPropertyName("onlineServices")] public bool OnlineServices { get; set; } = true;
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
