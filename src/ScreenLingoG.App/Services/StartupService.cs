using Microsoft.Win32;

namespace ScreenLingoG.App.Services;

public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ScreenLingoG";
    private const string LegacyValueName = "ScreenLingo";

    public static bool SetEnabled(bool enabled, out string? error)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                error = "无法打开当前用户的启动项注册表。";
                return false;
            }

            if (enabled)
            {
                string? executable = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(executable) || executable.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                {
                    error = "当前不是独立可执行文件，无法设置开机自启。请使用发布后的 ScreenLingoG.exe。";
                    return false;
                }

                key.SetValue(ValueName, "\"" + executable + "\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            // The pre-rebrand ScreenLingo version used a value with the old name. Never leave two
            // auto-start entries behind, whichever state the user just chose.
            key.DeleteValue(LegacyValueName, throwOnMissingValue: false);

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
