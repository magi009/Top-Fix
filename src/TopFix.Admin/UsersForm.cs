using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TopFix.Admin;

internal sealed class UsersForm : Form
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TopFix", "Admin", "backend.dat");

    private readonly TextBox _url = new() { Width = 290, PlaceholderText = "https://<proyecto>.supabase.co" };
    private readonly TextBox _anonKey = new() { Width = 290, UseSystemPasswordChar = true, PlaceholderText = "Clave pública anon" };
    private readonly TextBox _adminKey = new() { Width = 290, UseSystemPasswordChar = true, PlaceholderText = "Clave privada de administrador" };
    private readonly Label _status = new() { AutoSize = true, Text = "Configura el backend para cargar usuarios." };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AutoGenerateColumns = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
        RowHeadersVisible = false,
    };
    private readonly BindingList<AdminUserRow> _rows = [];
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 10_000 };
    private bool _loading;

    public UsersForm()
    {
        Text = "Usuarios conectados · Top-Fix Admin";
        Width = 1120;
        Height = 620;
        MinimumSize = new Size(900, 480);
        StartPosition = FormStartPosition.CenterParent;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        fields.Controls.Add(new Label { Text = "URL Supabase", AutoSize = true, Margin = new Padding(4, 8, 4, 0) });
        fields.Controls.Add(_url);
        fields.Controls.Add(new Label { Text = "Anon key", AutoSize = true, Margin = new Padding(4, 8, 4, 0) });
        fields.Controls.Add(_anonKey);
        fields.Controls.Add(new Label { Text = "Clave admin", AutoSize = true, Margin = new Padding(4, 8, 4, 0) });
        fields.Controls.Add(_adminKey);
        var connect = new Button { Text = "Conectar / guardar", AutoSize = true };
        connect.Click += async (_, _) => { SaveSettings(); await RefreshUsersAsync(); };
        fields.Controls.Add(connect);
        var publish = new Button { Text = "Publicar configuración para la app de usuarios", AutoSize = true };
        publish.Click += async (_, _) => await PublishPublicConfigAsync();
        fields.Controls.Add(publish);
        root.Controls.Add(fields, 0, 0);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        var refresh = new Button { Text = "Actualizar lista", AutoSize = true };
        refresh.Click += async (_, _) => await RefreshUsersAsync();
        actions.Controls.Add(refresh);
        var accountToggle = new Button { Text = "Activar / desactivar usuario", AutoSize = true };
        accountToggle.Click += async (_, _) => await ToggleUserAsync();
        actions.Controls.Add(accountToggle);
        var services = new Button { Text = "Servicios y aviso…", AutoSize = true };
        services.Click += async (_, _) => await EditSelectedUserAsync();
        actions.Controls.Add(services);
        actions.Controls.Add(_status);
        root.Controls.Add(actions, 0, 1);

        AddColumn("Alias / avatar", nameof(AdminUserRow.Profile), 130);
        AddColumn("Usuario Discord", nameof(AdminUserRow.Discord), 160);
        AddColumn("Nombre visible", nameof(AdminUserRow.DisplayName), 160);
        AddColumn("ID de Discord", nameof(AdminUserRow.DiscordId), 160);
        AddColumn("Correo", nameof(AdminUserRow.Email), 190);
        AddColumn("Registrado", nameof(AdminUserRow.Registered), 140);
        AddColumn("Estado", nameof(AdminUserRow.State), 100);
        AddColumn("IP activa(s)", nameof(AdminUserRow.ActiveIps), 160);
        AddColumn("Sesiones", nameof(AdminUserRow.SessionCount), 75);
        AddColumn("Acceso", nameof(AdminUserRow.Access), 100);
        AddColumn("Última conexión", nameof(AdminUserRow.LastSeen), 150);
        _grid.DataSource = _rows;
        root.Controls.Add(_grid, 0, 2);

        LoadSettings();
        _refreshTimer.Tick += async (_, _) => await RefreshUsersAsync();
        Shown += async (_, _) =>
        {
            if (HasConfig) await RefreshUsersAsync();
        };
        FormClosed += (_, _) => _refreshTimer.Stop();
    }

    private bool HasConfig =>
        Uri.TryCreate(_url.Text.Trim(), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        !string.IsNullOrWhiteSpace(_anonKey.Text) &&
        !string.IsNullOrWhiteSpace(_adminKey.Text);

    private void AddColumn(string title, string property, int width)
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = title,
            DataPropertyName = property,
            MinimumWidth = width,
        });
    }

    private async Task RefreshUsersAsync()
    {
        if (_loading) return;
        if (!HasConfig)
        {
            _status.Text = "Falta URL HTTPS, anon key o clave admin.";
            return;
        }

        _loading = true;
        try
        {
            using var request = CreateRequest(HttpMethod.Get);
            using var response = await Http.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Backend respondió {(int)response.StatusCode}: {Limit(body)}");

            var result = JsonSerializer.Deserialize<UserListResponse>(body)
                ?? throw new InvalidOperationException("Respuesta vacía del backend.");
            _rows.RaiseListChangedEvents = false;
            _rows.Clear();
            foreach (var user in result.Users)
                _rows.Add(new AdminUserRow
                {
                    UserId = user.UserId,
                    Profile = string.IsNullOrWhiteSpace(user.ProfileUsername)
                        ? "Sin perfil"
                        : $"{AvatarEmoji(user.AvatarId)} {user.ProfileUsername}",
                    Discord = EmptyFallback(user.DiscordUsername, user.DisplayName, "Discord sin nombre"),
                    DisplayName = user.DisplayName,
                    DiscordId = user.DiscordUserId,
                    Email = user.Email,
                    State = user.Online ? "Conectado" : "Desconectado",
                    ActiveIps = string.Join(", ", (user.Sessions ?? []).Select(s => s.IpAddress)
                        .Where(ip => !string.IsNullOrWhiteSpace(ip)).Distinct()),
                    SessionCount = (user.Sessions ?? []).Count.ToString(),
                    Access = !user.AdminApproved ? "Pendiente" : user.Enabled ? "Activo" : "Desactivado",
                    Registered = DateTimeOffset.TryParse(user.FirstSeenAt, out var registered)
                        ? registered.ToLocalTime().ToString("g") : "—",
                    LastSeen = DateTimeOffset.TryParse(user.LastSeenAt, out var seen)
                        ? seen.ToLocalTime().ToString("g") : "—",
                    Enabled = user.AdminApproved && user.Enabled,
                    AdminApproved = user.AdminApproved,
                    Notice = user.Notice ?? "",
                    Services = user.Services ?? new Dictionary<string, bool>(),
                });
            _rows.RaiseListChangedEvents = true;
            _rows.ResetBindings();
            int online = _rows.Count(row => row.State == "Conectado");
            _status.Text = $"{online} conectados · {_rows.Count} cuentas · actualizado {DateTime.Now:t}";
            _refreshTimer.Start();
        }
        catch (Exception ex)
        {
            _status.Text = "Error: " + ex.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task ToggleUserAsync()
    {
        if (SelectedUser() is not { } user) { MessageBox.Show(this, "Selecciona un usuario."); return; }
        bool enabled = !user.Enabled;
        string message = enabled
            ? (user.AdminApproved ? $"¿Reactivar a {user.Discord}?" : $"¿Aprobar y activar a {user.Profile} ({user.Discord})?")
            : $"¿Desactivar a {user.Profile} ({user.Discord})? Los clientes conectados recibirán el bloqueo en un máximo aproximado de 10 segundos.";
        if (MessageBox.Show(this, message, "Confirmar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        await UpdateUserAsync(user, new { userId = user.UserId, enabled, notice = enabled ? "" : "Tu acceso a Top-Fix está temporalmente desactivado. Contacta al administrador si necesitas ayuda." });
    }

    private async Task EditSelectedUserAsync()
    {
        if (SelectedUser() is not { } user) { MessageBox.Show(this, "Selecciona un usuario."); return; }
        using var dialog = new UserServicesDialog(user);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await UpdateUserAsync(user, new
        {
            userId = user.UserId,
            services = dialog.Services,
            notice = dialog.Notice,
        });
    }

    private async Task UpdateUserAsync(AdminUserRow user, object update)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Post);
            request.Content = new StringContent(JsonSerializer.Serialize(update), Encoding.UTF8, "application/json");
            using var response = await Http.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Backend respondió {(int)response.StatusCode}: {Limit(body)}");
            await RefreshUsersAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se guardó el cambio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task PublishPublicConfigAsync()
    {
        if (!HasConfig)
        {
            MessageBox.Show(this, "Completa una URL HTTPS, la anon key y la clave admin.", "Configuración incompleta",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        const string repository = "magi009/Top-Fix";
        try
        {
            string login = (await RunGhAsync("api", "/user", "--jq", ".login")).Trim();
            if (!string.Equals(login, "magi009", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"GitHub CLI está conectado como '{login}', no como magi009.");

            string permission = (await RunGhAsync("api", $"/repos/{repository}", "--jq", ".permissions.admin")).Trim();
            if (!string.Equals(permission, "true", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La cuenta de GitHub CLI no tiene permiso de administración en Top-Fix.");

            string json = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                enabled = true,
                supabaseUrl = _url.Text.Trim().TrimEnd('/'),
                anonKey = _anonKey.Text.Trim(),
            }, new JsonSerializerOptions { WriteIndented = true });
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

            string sha = "";
            try
            {
                sha = (await RunGhAsync("api", $"/repos/{repository}/contents/admin/backend.json", "--jq", ".sha")).Trim();
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("404", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("Not Found", StringComparison.OrdinalIgnoreCase))
            {
                // First publication creates the public client configuration.
            }

            var args = new List<string>
            {
                "api", "--method", "PUT", $"/repos/{repository}/contents/admin/backend.json",
                "-f", "message=Configure Top-Fix public backend endpoint",
                "-f", $"content={encoded}",
            };
            if (!string.IsNullOrWhiteSpace(sha)) { args.Add("-f"); args.Add($"sha={sha}"); }
            await RunGhAsync(args.ToArray());

            SaveSettings();
            MessageBox.Show(this,
                "La URL y la anon key públicas se publicaron para la app de usuarios. La clave admin no se publica.",
                "Configuración publicada", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo publicar la configuración",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static async Task<string> RunGhAsync(params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)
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

    private HttpRequestMessage CreateRequest(HttpMethod method)
    {
        string endpoint = _url.Text.Trim().TrimEnd('/') + "/functions/v1/admin-users";
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.TryAddWithoutValidation("apikey", _anonKey.Text.Trim());
        request.Headers.TryAddWithoutValidation("x-topfix-admin-key", _adminKey.Text);
        return request;
    }

    private AdminUserRow? SelectedUser() => _grid.CurrentRow?.DataBoundItem as AdminUserRow;

    private void SaveSettings()
    {
        if (!HasConfig) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(new BackendSettings
            {
                Url = _url.Text.Trim().TrimEnd('/'),
                AnonKey = _anonKey.Text.Trim(),
                AdminKey = _adminKey.Text,
            });
            File.WriteAllBytes(SettingsPath, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
            _status.Text = "Configuración guardada localmente.";
        }
        catch (Exception ex) { _status.Text = "No se pudo guardar la configuración: " + ex.Message; }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(SettingsPath), null, DataProtectionScope.CurrentUser);
            var saved = JsonSerializer.Deserialize<BackendSettings>(plain);
            if (saved is null) return;
            _url.Text = saved.Url;
            _anonKey.Text = saved.AnonKey;
            _adminKey.Text = saved.AdminKey;
        }
        catch { /* Require re-entry if the Windows user profile changed or the file was damaged. */ }
    }

    private static string EmptyFallback(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";

    private static string AvatarEmoji(string? id) => id switch
    {
        "cat" => "🐱", "panda" => "🐼", "frog" => "🐸", "penguin" => "🐧",
        "owl" => "🦉", "robot" => "🤖", "star" => "⭐", _ => "🦊",
    };

    private static string Limit(string text) => text.Length <= 500 ? text : text[..500];

    private sealed class BackendSettings
    {
        public string Url { get; set; } = "";
        public string AnonKey { get; set; } = "";
        public string AdminKey { get; set; } = "";
    }

    private sealed class UserListResponse
    {
        [JsonPropertyName("users")] public List<UserDto> Users { get; set; } = [];
    }

    private sealed class UserDto
    {
        [JsonPropertyName("user_id")] public string UserId { get; set; } = "";
        [JsonPropertyName("email")] public string Email { get; set; } = "";
        [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
        [JsonPropertyName("discord_user_id")] public string DiscordUserId { get; set; } = "";
        [JsonPropertyName("discord_username")] public string DiscordUsername { get; set; } = "";
        [JsonPropertyName("profile_username")] public string ProfileUsername { get; set; } = "";
        [JsonPropertyName("avatar_id")] public string AvatarId { get; set; } = "";
        [JsonPropertyName("first_seen_at")] public string FirstSeenAt { get; set; } = "";
        [JsonPropertyName("last_seen_at")] public string LastSeenAt { get; set; } = "";
        [JsonPropertyName("enabled")] public bool Enabled { get; set; }
        [JsonPropertyName("admin_approved")] public bool AdminApproved { get; set; }
        [JsonPropertyName("online")] public bool Online { get; set; }
        [JsonPropertyName("notice")] public string Notice { get; set; } = "";
        [JsonPropertyName("services")] public Dictionary<string, bool>? Services { get; set; }
        [JsonPropertyName("sessions")] public List<SessionDto>? Sessions { get; set; }
    }

    private sealed class SessionDto
    {
        [JsonPropertyName("ip_address")] public string IpAddress { get; set; } = "";
        [JsonPropertyName("last_seen_at")] public string LastSeenAt { get; set; } = "";
        [JsonPropertyName("client_version")] public string ClientVersion { get; set; } = "";
    }
}

internal sealed class AdminUserRow
{
    public string UserId { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Discord { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string DiscordId { get; set; } = "";
    public string Email { get; set; } = "";
    public string State { get; set; } = "";
    public string ActiveIps { get; set; } = "";
    public string SessionCount { get; set; } = "0";
    public string Access { get; set; } = "";
    public string Registered { get; set; } = "";
    public string LastSeen { get; set; } = "";
    public bool Enabled { get; set; }
    public bool AdminApproved { get; set; }
    public string Notice { get; set; } = "";
    public Dictionary<string, bool> Services { get; set; } = new();
}

internal sealed class UserServicesDialog : Form
{
    private readonly TextBox _notice = new() { Multiline = true, Width = 420, Height = 80, ScrollBars = ScrollBars.Vertical };
    private readonly Dictionary<string, CheckBox> _checks = new();

    public string Notice => _notice.Text.Trim();

    public Dictionary<string, bool> Services => _checks.ToDictionary(pair => pair.Key, pair => pair.Value.Checked);

    public UserServicesDialog(AdminUserRow user)
    {
        Text = $"Servicios · {user.Discord}";
        Width = 490;
        Height = 390;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16) };
        Controls.Add(layout);
        AddService(layout, user, "onlineServices", "Todos los servicios en línea");
        AddService(layout, user, "accountAndLogin", "Inicio de sesión y cuenta");
        AddService(layout, user, "manifestDownloads", "Manifests y servicios de datos");
        AddService(layout, user, "pluginUpdates", "Actualizaciones del plugin");
        AddService(layout, user, "appUpdates", "Actualizaciones de Top-Fix");
        layout.Controls.Add(new Label { Text = "Aviso visible para este usuario", AutoSize = true });
        _notice.Text = user.Notice;
        layout.Controls.Add(_notice);
        var save = new Button { Text = "Guardar cambios", Width = 160, Height = 34 };
        save.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        layout.Controls.Add(save);
    }

    private void AddService(Control parent, AdminUserRow user, string key, string title)
    {
        bool enabled = !user.Services.TryGetValue(key, out var value) || value;
        var check = new CheckBox { Text = title, Checked = enabled, AutoSize = true };
        _checks[key] = check;
        parent.Controls.Add(check);
    }
}
