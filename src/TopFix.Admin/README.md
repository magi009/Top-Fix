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

The app verifies the signed-in GitHub account and repository permission before enabling writes. It uses GitHub CLI's credential store; no PAT or admin password is embedded or saved by Top-Fix Admin.

## Release workflow

1. Build and test a candidate locally.
2. Publish the app release to GitHub Releases only after it passes the test.
3. In Top-Fix Admin, enter the release version, choose whether it is mandatory, and publish the user-visible notice.
4. A mandatory version is accepted only when the matching GitHub release already exists.

The policy controls service availability for account/login, manifest downloads, plugin updates, and app updates. Any unavailable service must be announced in the user app. Client-side enforcement and the user-facing maintenance banner are part of the Top-Fix client integration and must be enabled before relying on those switches.
