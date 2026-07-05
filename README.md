# OSC Hub

Modular OSC hub for VRChat.

## Install

Get the latest release from [Releases](https://github.com/OSC-Hub-Modules/OSC_Hub/releases), unpack, run `OSC.Hub.Launcher.exe`.

- **framework-dependent** — smaller download; requires [.NET 9 Desktop + ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)
- **self-contained** — includes .NET runtime; no extra install

Modules are installed separately from the [catalog](https://osc-hub-modules.github.io/catalog/).

## Development

**Requirements:** .NET 9 SDK, Node.js

`src/OSC.Hub.Abstractions/` is not in this repo — add it locally or install Platform SDK from releases before building.

```powershell
dotnet build OSC.Hub.slnx
dotnet run --project src/OSC.Hub.Launcher
```

```powershell
cd web
npm install
npm run build:shell
```

---

# OSC Hub (RU)

Модульный OSC-хаб для VRChat.

## Установка

Скачайте релиз, распакуйте, запустите `OSC.Hub.Launcher.exe`.

- **framework-dependent** — меньший архив; нужен [.NET 9 Desktop + ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)
- **self-contained** — runtime .NET уже внутри

Модули ставятся отдельно из [каталога](https://osc-hub-modules.github.io/catalog/).

## Разработка

**Нужно:** .NET 9 SDK, Node.js

`src/OSC.Hub.Abstractions/` в репозитории нет — добавьте локально или установите Platform SDK из релизов.

```powershell
dotnet build OSC.Hub.slnx
dotnet run --project src/OSC.Hub.Launcher
```

```powershell
cd web
npm install
npm run build:shell
```
