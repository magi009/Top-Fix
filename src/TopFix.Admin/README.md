# Top-Fix Admin

Standalone Windows administration app for the public policy manifest in this repository.

## Requirements

- Windows 10/11 and .NET 8 SDK.
- GitHub CLI (`gh`) installed and authenticated as `magi009`.
- Repository administration permission on `magi009/Top-Fix`.

Authenticate once from a terminal:

```powershell
gh auth login
```

Run the admin app:

```powershell
dotnet run --project src/TopFix.Admin
```

First click **Verificar GitHub CLI**. The service rows then show ACTIVO/DESACTIVADO with an **Activar/Desactivar** button; click **Aplicar cambios** in the fixed footer to publish your choices. The app verifies the signed-in GitHub account and repository permission before enabling controls. It uses GitHub CLI's credential store; no PAT or admin password is embedded or saved by Top-Fix Admin.

## Release workflow

1. Run `scripts/publicar.ps1 -Version X.Y.Z`. It runs the existing test suite and creates a GitHub draft release, which users cannot receive. The first release skips downloading a nonexistent previous feed.
2. Install and test the draft on the admin computer.
3. In Top-Fix Admin, enter that version and mark the test acknowledgement. The button publishes the draft and updates the user-visible policy.
4. A mandatory version is accepted only when the release exists; disabling app updates while requiring a minimum version is rejected.

The policy includes a master online-services switch plus separate controls for account/login, lua.tools data APIs, plugin updates, and app updates. The user app shows a persistent banner listing paused features. Policy fetch failures retain the last known policy and do not disable services.
