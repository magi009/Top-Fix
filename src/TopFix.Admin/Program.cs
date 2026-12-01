using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TopFix.Admin;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new AdminForm());
    }
}

internal sealed class AdminForm : Form
{
    private const string Repository = "magi009/Top-Fix";
    private const string PolicyPath = "admin/policy.json";
    private const string PolicyUrl = "https://raw.githubusercontent.com/magi009/Top-Fix/main/admin/policy.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    private readonly Label _authStatus = new() { AutoSize = true, Text = "No se ha verificado la sesión de GitHub." };
    private readonly CheckBox _onlineServices = new() { Text = "Todos los servicios en línea", AutoSize = true };
    private readonly CheckBox _account = new() { Text = "Inicio de sesión y cuenta", AutoSize = true };
    private readonly CheckBox _manifests = new() { Text = "Manifests y servicios de datos", AutoSize = true };
    private readonly CheckBox _pluginUpdates = new() { Text = "Actualizaciones del plugin", AutoSize = true };
    private readonly CheckBox _appUpdates = new() { Text = "Actualizaciones de Top-Fix", AutoSize = true };
    private readonly CheckBox _mandatory = new() { Text = "Exigir versión mínima (se avisa al usuario)", AutoSize = true };
    private readonly CheckBox _tested = new() { Text = "Probé esta versión candidata y funciona", AutoSize = true };
    private readonly TextBox _minimumVersion = new() { Width = 180, PlaceholderText = "Ej.: 1.2.0" };
    private readonly TextBox _notice = new() { Multiline = true, Width = 470, Height = 80, ScrollBars = ScrollBars.Vertical };
    private readonly Button _save = new() { Text = "Guardar aviso/servicios y publicar versión probada", AutoSize = true, Enabled = false };
    private PolicyDocument _policy = new();

    public AdminForm()
    {
        Text = "Top-Fix Admin";
        Width = 560;
        Height = 490;
        MinimumSize = new Size(560, 490);
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(18)
        };
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = "Administración transparente",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold)
        });
        layout.Controls.Add(new Label
        {
            Text = "Los cambios se muestran en Top-Fix. No guardamos tokens ni claves en esta app.",
            AutoSize = true,
            MaximumSize = new Size(490, 0)
        });
        layout.Controls.Add(_authStatus);

        var auth = new Button { Text = "Verificar GitHub CLI", AutoSize = true };
        auth.Click += async (_, _) => await VerifyAndLoadAsync();
        layout.Controls.Add(auth);

        layout.Controls.Add(new Label { Text = "Funciones disponibles", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        layout.Controls.Add(_onlineServices);
        layout.Controls.Add(_account);
        layout.Controls.Add(_manifests);
        layout.Controls.Add(_pluginUpdates);
        layout.Controls.Add(_appUpdates);
        layout.Controls.Add(_mandatory);
        layout.Controls.Add(_tested);
        layout.Controls.Add(new Label { Text = "Versión mínima", AutoSize = true });
        layout.Controls.Add(_minimumVersion);
        layout.Controls.Add(new Label { Text = "Aviso que verán los usuarios", AutoSize = true });
        layout.Controls.Add(_notice);
        layout.Controls.Add(_save);

        _mandatory.CheckedChanged += (_, _) => _minimumVersion.Enabled = true;
        _save.Click += async (_, _) => await SaveAsync();
    }

    private async Task VerifyAndLoadAsync()
    {
        try
        {
            string login = await RunGhAsync("api", "/user", "--jq", ".login");
            if (!string.Equals(login.Trim(), "magi009", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"La sesión pertenece a '{login.Trim()}'. Inicia sesión en GitHub como magi009.");

            string permission = await RunGhAsync("api", $"/repos/{Repository}", "--jq", ".permissions.admin");
            if (!string.Equals(permission.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La cuenta no tiene permiso de administración en el repositorio.");

            var json = await Http.GetStringAsync(PolicyUrl);
            _policy = JsonSerializer.Deserialize<PolicyDocument>(json) ?? new PolicyDocument();
            LoadControls();
            _authStatus.Text = $"Sesión verificada: {login.Trim()} · {Repository}";
            _save.Enabled = true;
        }
        catch (Exception ex)
        {
            _save.Enabled = false;
            MessageBox.Show(this, ex.Message, "No se pudo verificar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadControls()
    {
        _onlineServices.Checked = _policy.Services.OnlineServices;
        _account.Checked = _policy.Services.AccountAndLogin;
        _manifests.Checked = _policy.Services.ManifestDownloads;
        _pluginUpdates.Checked = _policy.Services.PluginUpdates;
        _appUpdates.Checked = _policy.Services.AppUpdates;
        _mandatory.Checked = _policy.RequireMinimumVersion;
        _minimumVersion.Text = _policy.MinimumVersion;
        _minimumVersion.Enabled = true;
        _notice.Text = _policy.Notice;
    }

    private async Task SaveAsync()
    {
        bool publishingVersion = !string.IsNullOrWhiteSpace(_minimumVersion.Text);
        if (_mandatory.Checked && !publishingVersion)
        {
            MessageBox.Show(this, "Escribe la versión mínima antes de publicarla.", "Falta la versión",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_mandatory.Checked && !_appUpdates.Checked)
        {
            MessageBox.Show(this, "Activa las actualizaciones de Top-Fix para exigir una versión nueva.", "Configuración incompatible",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (publishingVersion && !_tested.Checked)
        {
            MessageBox.Show(this, "Instala y prueba el borrador antes de publicarlo para los usuarios.", "Falta la prueba",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _save.Enabled = false;
        try
        {
            string version = _minimumVersion.Text.Trim().TrimStart('v', 'V');
            if (publishingVersion)
            {
                string tag = "v" + version;
                string isDraft = await RunGhAsync("release", "view", tag, "--repo", Repository, "--json", "isDraft", "--jq", ".isDraft");
                if (string.Equals(isDraft.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    await RunGhAsync("release", "edit", tag, "--repo", Repository, "--draft=false");
            }

            string sha = await RunGhAsync("api", $"/repos/{Repository}/contents/{PolicyPath}", "--jq", ".sha");
            _policy = new PolicyDocument
            {
                SchemaVersion = 1,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Notice = _notice.Text.Trim(),
                RequireMinimumVersion = _mandatory.Checked,
                MinimumVersion = version,
                Services = new ServicePolicy
                {
                    OnlineServices = _onlineServices.Checked,
                    AccountAndLogin = _account.Checked,
                    ManifestDownloads = _manifests.Checked,
                    PluginUpdates = _pluginUpdates.Checked,
                    AppUpdates = _appUpdates.Checked,
                },
            };

            string json = JsonSerializer.Serialize(_policy, new JsonSerializerOptions { WriteIndented = true });
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            await RunGhAsync("api", "--method", "PUT", $"/repos/{Repository}/contents/{PolicyPath}",
                "-f", "message=Update Top-Fix admin policy",
                "-f", $"content={encoded}",
                "-f", $"sha={sha.Trim()}");

            MessageBox.Show(this, publishingVersion
                    ? "La versión probada se publicó y la política se envió a los usuarios."
                    : "La política de aviso y servicios se envió a los usuarios.",
                "Cambios publicados", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo publicar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _save.Enabled = true;
        }
    }

    private static async Task<string> RunGhAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("No se pudo iniciar GitHub CLI. Instala gh y ejecuta gh auth login.");
        string stdout = await process.StandardOutput.ReadToEndAsync();
        string stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                ? $"GitHub CLI terminó con código {process.ExitCode}."
                : stderr.Trim());
        return stdout;
    }
}

internal sealed class PolicyDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = 1;
    [JsonPropertyName("updatedAtUtc")] public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
    [JsonPropertyName("requireMinimumVersion")] public bool RequireMinimumVersion { get; set; }
    [JsonPropertyName("minimumVersion")] public string MinimumVersion { get; set; } = "";
    [JsonPropertyName("services")] public ServicePolicy Services { get; set; } = new();
}

internal sealed class ServicePolicy
{
    [JsonPropertyName("onlineServices")] public bool OnlineServices { get; set; } = true;
    [JsonPropertyName("accountAndLogin")] public bool AccountAndLogin { get; set; } = true;
    [JsonPropertyName("manifestDownloads")] public bool ManifestDownloads { get; set; } = true;
    [JsonPropertyName("pluginUpdates")] public bool PluginUpdates { get; set; } = true;
    [JsonPropertyName("appUpdates")] public bool AppUpdates { get; set; } = true;
}
