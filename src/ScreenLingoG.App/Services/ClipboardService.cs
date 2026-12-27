using System.Runtime.InteropServices;
using System.Windows;

namespace ScreenLingoG.App.Services;

public static class ClipboardService
{
    public static void SetText(string text)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(text ?? string.Empty, copy: true);
                return;
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                last = ex;
                System.Threading.Thread.Sleep(40);
            }
        }

        throw new InvalidOperationException("剪贴板暂时被其他程序占用，请稍后重试。", last);
    }

    public static bool TrySetText(string text, out string? error)
    {
        try
        {
            SetText(text);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string GetTextOrEmpty()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : string.Empty;
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                System.Threading.Thread.Sleep(40);
            }
        }

        return string.Empty;
    }
}
