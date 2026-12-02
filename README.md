# Top-Fix

Cliente de escritorio para Windows que gestiona configuraciones de manifest/lua de Steam, hecho con WPF sobre .NET 8.

Top-Fix es una versión renombrada de [LuaTools](https://github.com/madoiscool/LuaTools) (licencia MIT), con otra apariencia y sin enlaces a Discord.

## Requisitos

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) para compilar

## Compilar y probar

```powershell
dotnet build TopFix.sln -c Release
dotnet run --project src/TopFix
```

Para generar un ejecutable independiente:

```powershell
dotnet publish src/TopFix -c Release -r win-x64 --self-contained true -o publish
```

El ejecutable queda en `publish\TopFix.exe`.

## Notas

- Cada push a `main` se compila en GitHub Actions (pestaña **Actions** → **Build**); la compilación lista para usar se descarga como artefacto `TopFix-win-x64`.
- Las actualizaciones leen las releases de este repositorio. `.\scripts\publicar.ps1 -Version 1.1.4` ejecuta las pruebas y crea una release borrador; instala y prueba el candidato, luego publícalo desde Top-Fix Admin. Solo se actualizan las instalaciones hechas con `TopFix-win-Setup.exe`.
- El programa sigue usando los servicios de lua.tools (inicio de sesión, API y fuentes de manifests) y el plugin de Steam del proyecto original (`madoiscool/LTSP`).

## App de administración

El panel separado se ejecuta con:

```powershell
gh auth login
dotnet run --project src/TopFix.Admin
```

El admin prepara releases como borradores, para probarlas antes de publicarlas. El panel verifica que la sesión de GitHub sea del propietario del repositorio y muestra los estados de mantenimiento en el cliente.

## Licencia

MIT. Se conserva el aviso de copyright original en [LICENSE](LICENSE).
