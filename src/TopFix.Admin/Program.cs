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

    private readonly Label _authStatus = new() { AutoSize = true, Text = "Sin verificar: ejecuta gh auth login y pulsa «Verificar GitHub CLI»." };
    private ServicePolicy _services = new();
    private readonly List<ServiceToggle> _serviceToggles = [];
    private readonly CheckBox _mandatory = new() { Text = "Exigir versión mínima (se avisa al usuario)", AutoSize = true };
    private readonly CheckBox _tested = new() { Text = "Probé esta versión candidata y funciona", AutoSize = true };
    private readonly TextBox _minimumVersion = new() { Width = 180, PlaceholderText = "Ej.: 1.2.0" };
    private readonly TextBox _notice = new() { Multiline = true, Width = 470, Height = 80, ScrollBars = ScrollBars.Vertical };
    private readonly Button _save = new() { Text = "Aplicar cambios", Width = 240, Height = 36, Enabled = false };
    private PolicyDocument _policy = new();

    public AdminForm()
    {
        Text = "Top-Fix Admin";
        Width = 560;
        Height = 490;
        MinimumSize = new Size(560, 490);
        StartPosition = FormStartPosition.CenterScreen;

        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0)
        };
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        Controls.Add(shell);

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(18)
        };
        shell.Controls.Add(layout, 0, 0);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(8, 6, 18, 6)
        };
        footer.Controls.Add(_save);
        shell.Controls.Add(footer, 0, 1);

        layout.Controls.Add(new Label
        {
            Text = "Administración transparente",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold)
        });
        layout.Controls.Add(new Label
        {
            Text = "Los avisos se muestran en Top-Fix. La clave admin se guarda cifrada en Windows; nunca se publica.",
            AutoSize = true,
            MaximumSize = new Size(490, 0)
        });
        layout.Controls.Add(_authStatus);

        var auth = new Button { Text = "Verificar GitHub CLI", AutoSize = true };
        auth.Click += async (_, _) => await VerifyAndLoadAsync();
        layout.Controls.Add(auth);

        var users = new Button { Text = "Usuarios conectados · Discord", AutoSize = true };
        users.Click += (_, _) => new UsersForm().ShowDialog(this);
        layout.Controls.Add(users);

        layout.Controls.Add(new Label { Text = "Servicios (pulsa Activar o Desactivar)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        _serviceToggles.Add(AddServiceToggle(layout, "Todos los servicios en línea",
            () => _services.OnlineServices, () => _services.OnlineServices = !_services.OnlineServices));
        _serviceToggles.Add(AddServiceToggle(layout, "Inicio de sesión y cuenta",
            () => _services.AccountAndLogin, () => _services.AccountAndLogin = !_services.AccountAndLogin));
        _serviceToggles.Add(AddServiceToggle(layout, "Manifests y servicios de datos",
            () => _services.ManifestDownloads, () => _services.ManifestDownloads = !_services.ManifestDownloads));
        _serviceToggles.Add(AddServiceToggle(layout, "Actualizaciones del plugin",
            () => _services.PluginUpdates, () => _services.PluginUpdates = !_services.PluginUpdates));
        _serviceToggles.Add(AddServiceToggle(layout, "Actualizaciones de Top-Fix",
            () => _services.AppUpdates, () => _services.AppUpdates = !_services.AppUpdates));
        layout.Controls.Add(_mandatory);
        layout.Controls.Add(_tested);
        layout.Controls.Add(new Label { Text = "Versión mínima", AutoSize = true });
        layout.Controls.Add(_minimumVersion);
        layout.Controls.Add(new Label { Text = "Aviso que verán los usuarios", AutoSize = true });
        layout.Controls.Add(_notice);

        _mandatory.CheckedChanged += (_, _) => _minimumVersion.Enabled = true;
        _save.Click += async (_, _) => await SaveAsync();
    }

    private ServiceToggle AddServiceToggle(FlowLayoutPanel parent, string name, Func<bool> isEnabled, Action toggle)
    {
        var row = new Panel { Width = 470, Height = 42, Margin = new Padding(0, 2, 0, 2) };
        var label = new Label
        {
            Text = name,
            AutoSize = true,
            MaximumSize = new Size(215, 0),
            Location = new Point(0, 10)
        };
        var status = new Label
        {
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Location = new Point(220, 10)
        };
        var button = new Button
        {
            Width = 105,
            Height = 30,
            Location = new Point(350, 4),
            Enabled = false
        };
        var item = new ServiceToggle(button, status, isEnabled, toggle);
        button.Click += (_, _) =>
        {
            item.Toggle();
            RefreshServiceToggle(item);
        };
        row.Controls.Add(label);
        row.Controls.Add(status);
        row.Controls.Add(button);
        parent.Controls.Add(row);
        RefreshServiceToggle(item);
        return item;
    }

    private static void RefreshServiceToggle(ServiceToggle item)
    {
        bool enabled = item.IsEnabled();
        item.Status.Text = enabled ? "ACTIVO" : "DESACTIVADO";
        item.Status.ForeColor = enabled ? Color.DarkGreen : Color.Firebrick;
        item.Button.Text = enabled ? "Desactivar" : "Activar";
        item.Button.AccessibleName = item.Button.Text;
    }

    private void SetServiceTogglesEnabled(bool enabled)
    {
        foreach (var item in _serviceToggles)
            item.Button.Enabled = enabled;
    }

    private sealed record ServiceToggle(Button Button, Label Status, Func<bool> IsEnabled, Action Toggle);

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

            using var policyResponse = await Http.GetAsync(PolicyUrl);
            if (policyResponse.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // First run: the policy file is introduced by this feature and may not exist on main yet.
                _policy = new PolicyDocument();
                _authStatus.Text = $"Sesión verificada: {login.Trim()} · política inicial";
            }
            else
            {
                policyResponse.EnsureSuccessStatusCode();
                var json = await policyResponse.Content.ReadAsStringAsync();
                _policy = JsonSerializer.Deserialize<PolicyDocument>(json) ?? new PolicyDocument();
                _authStatus.Text = $"Sesión verificada: {login.Trim()} · {Repository}";
            }
            LoadControls();
            _save.Enabled = true;
            SetServiceTogglesEnabled(true);
        }
        catch (Exception ex)
        {
            _save.Enabled = false;
            SetServiceTogglesEnabled(false);
            MessageBox.Show(this, ex.Message, "No se pudo verificar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadControls()
    {
        _services = _policy.Services ?? new ServicePolicy();
        foreach (var item in _serviceToggles)
            RefreshServiceToggle(item);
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
        if (_mandatory.Checked && !_services.AppUpdates)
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

            string sha;
            try
            {
                sha = await RunGhAsync("api", $"/repos/{Repository}/contents/{PolicyPath}", "--jq", ".sha");
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("404", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("Not Found", StringComparison.OrdinalIgnoreCase))
            {
                // The first save creates admin/policy.json on the repository's default branch.
                sha = "";
            }
            _policy = new PolicyDocument
            {
                SchemaVersion = 1,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Notice = _notice.Text.Trim(),
                RequireMinimumVersion = _mandatory.Checked,
                MinimumVersion = version,
                Services = new ServicePolicy
                {
                    OnlineServices = _services.OnlineServices,
                    AccountAndLogin = _services.AccountAndLogin,
                    ManifestDownloads = _services.ManifestDownloads,
                    PluginUpdates = _services.PluginUpdates,
                    AppUpdates = _services.AppUpdates,
                },
            };

            string json = JsonSerializer.Serialize(_policy, new JsonSerializerOptions { WriteIndented = true });
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            if (string.IsNullOrWhiteSpace(sha))
            {
                await RunGhAsync("api", "--method", "PUT", $"/repos/{Repository}/contents/{PolicyPath}",
                    "-f", "message=Create Top-Fix admin policy",
                    "-f", $"content={encoded}");
            }
            else
            {
                await RunGhAsync("api", "--method", "PUT", $"/repos/{Repository}/contents/{PolicyPath}",
                    "-f", "message=Update Top-Fix admin policy",
                    "-f", $"content={encoded}",
                    "-f", $"sha={sha.Trim()}");
            }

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
