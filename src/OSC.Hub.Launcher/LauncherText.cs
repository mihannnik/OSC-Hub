using System.Text;

namespace OSC.Hub.Launcher;

internal static class LauncherText
{
    public static bool IsRussian =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";

    public static string TrayTooltipRunning => IsRussian ? "OSC Hub — работает" : "OSC Hub — running";

    public static string TrayTooltipStarting => IsRussian ? "OSC Hub — запуск…" : "OSC Hub — starting…";

    public static string TrayTooltipStopped => IsRussian ? "OSC Hub — остановлен" : "OSC Hub — stopped";

    public static string TrayTooltipCrashed => IsRussian ? "OSC Hub — сбой хоста" : "OSC Hub — host crashed";

    public static string TrayTooltipExternal => IsRussian ? "OSC Hub — подключён к запущенному хосту" : "OSC Hub — connected to running host";

    public static string StatusRunning => IsRussian ? "Хост: работает" : "Host: running";

    public static string StatusStarting => IsRussian ? "Хост: запуск…" : "Host: starting…";

    public static string StatusStopped => IsRussian ? "Хост: остановлен" : "Host: stopped";

    public static string StatusCrashed => IsRussian ? "Хост: сбой" : "Host: crashed";

    public static string StatusExternal => IsRussian ? "Хост: внешний экземпляр" : "Host: external instance";

    public static string OpenHub => IsRussian ? "Открыть в браузере" : "Open in browser";

    public static string RestartHost => IsRussian ? "Перезапустить хост" : "Restart host";

    public static string Exit => IsRussian ? "Выход" : "Exit";

    public static string Ok => IsRussian ? "OK" : "OK";

    public static string Retry => IsRussian ? "Повторить" : "Retry";

    public static string DownloadDesktopRuntime => IsRussian
        ? "Установить Desktop Runtime (x64)"
        : "Install Desktop Runtime (x64)";

    public static string DownloadAspNetCoreRuntime => IsRussian
        ? "Установить ASP.NET Core Runtime (x64)"
        : "Install ASP.NET Core Runtime (x64)";

    public static string DotNetMissingTitle => IsRussian ? "OSC Hub — нужен .NET 9" : "OSC Hub — .NET 9 required";

    public static string DotNetSetupMessage(DotNetRuntimeStatus status)
    {
        var builder = new StringBuilder();
        if (IsRussian)
        {
            builder.AppendLine("Для работы OSC Hub нужны две среды исполнения .NET 9 (Windows x64):");
            builder.AppendLine();
            builder.AppendLine("1. .NET Desktop Runtime — лаунчер");
            builder.AppendLine("2. ASP.NET Core Runtime — хост");
            builder.AppendLine();
            builder.AppendLine("Что сделать:");
            builder.AppendLine("• Нажмите кнопки ниже — откроются установщики Windows x64");
            builder.AppendLine("• Установите оба компонента");
            builder.AppendLine("• После установки закройте и снова запустите OSC Hub");
            builder.AppendLine("• Если ошибка остаётся — перезагрузите Windows");
        }
        else
        {
            builder.AppendLine("OSC Hub requires two .NET 9 runtimes (Windows x64):");
            builder.AppendLine();
            builder.AppendLine("1. .NET Desktop Runtime — launcher");
            builder.AppendLine("2. ASP.NET Core Runtime — hub host");
            builder.AppendLine();
            builder.AppendLine("What to do:");
            builder.AppendLine("• Use the buttons below to open the Windows x64 installers");
            builder.AppendLine("• Install both components");
            builder.AppendLine("• After installation, close and start OSC Hub again");
            builder.AppendLine("• If the error persists, restart Windows");
        }

        var missing = GetMissingRuntimeLines(status);
        if (missing.Count > 0)
        {
            builder.AppendLine();
            builder.Append(IsRussian ? "Сейчас не обнаружено:" : "Currently missing:");
            builder.AppendLine();
            foreach (var line in missing)
                builder.AppendLine(line);
        }

        return builder.ToString().TrimEnd();
    }

    public static string DotNetHostRuntimeMissingMessage => DotNetSetupMessage(new DotNetRuntimeStatus(true, true, false));

    public static string HostMissingTitle => IsRussian ? "OSC Hub" : "OSC Hub";

    public static string HostMissingMessage => IsRussian
        ? "Не найден OSC.Hub.Host рядом с лаунчером."
        : "OSC.Hub.Host was not found next to the launcher.";

    public static string HostStartFailedTitle => IsRussian ? "OSC Hub" : "OSC Hub";

    public static string HostStartFailedMessage(string detail) => IsRussian
        ? $"Не удалось запустить хаб:\n{detail}"
        : $"Failed to start the hub:\n{detail}";

    public static string HostExitedImmediatelyMessage => IsRussian
        ? "OSC.Hub.Host завершился сразу после запуска."
        : "OSC.Hub.Host exited immediately after launch.";

    public static string PortInUseMessage(int port) => IsRussian
        ? $"Порт {port} уже занят другим экземпляром OSC Hub.\nЗакройте предыдущий процесс OSC.Hub.Host в диспетчере задач и попробуйте снова."
        : $"Port {port} is already in use by another OSC Hub instance.\nClose the existing OSC.Hub.Host process in Task Manager and try again.";

    public static string HostCrashedDetail(int? exitCode) => IsRussian
        ? exitCode is null
            ? "Хост неожиданно завершился."
            : $"Хост завершился с кодом {exitCode}."
        : exitCode is null
            ? "The host stopped unexpectedly."
            : $"The host exited with code {exitCode}.";

    public static string StatusText(HubHostStatus status) => status switch
    {
        HubHostStatus.Starting => StatusStarting,
        HubHostStatus.Running => StatusRunning,
        HubHostStatus.External => StatusExternal,
        HubHostStatus.Crashed => StatusCrashed,
        _ => StatusStopped
    };

    public static string TrayTooltip(HubHostStatus status) => status switch
    {
        HubHostStatus.Starting => TrayTooltipStarting,
        HubHostStatus.Running => TrayTooltipRunning,
        HubHostStatus.External => TrayTooltipExternal,
        HubHostStatus.Crashed => TrayTooltipCrashed,
        _ => TrayTooltipStopped
    };

    private static List<string> GetMissingRuntimeLines(DotNetRuntimeStatus status)
    {
        var lines = new List<string>();
        if (!status.DotNetCliFound)
        {
            lines.Add(IsRussian
                ? "• dotnet (среда не видна — перезагрузите Windows после установки)"
                : "• dotnet (runtime not visible — restart Windows after installation)");
        }

        if (OperatingSystem.IsWindows() && !status.DesktopRuntimeInstalled)
        {
            lines.Add(IsRussian
                ? "• .NET 9 Desktop Runtime"
                : "• .NET 9 Desktop Runtime");
        }

        if (!status.AspNetCoreRuntimeInstalled)
        {
            lines.Add(IsRussian
                ? "• .NET 9 ASP.NET Core Runtime"
                : "• .NET 9 ASP.NET Core Runtime");
        }

        return lines;
    }
}
