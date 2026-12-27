using System.Runtime.InteropServices;
using System.Windows.Automation;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed record InputTarget(IntPtr WindowHandle, string Title, string ProcessName)
{
    public bool IsValid => WindowHandle != IntPtr.Zero;
}

public sealed record FillResult(bool Success, bool UsedClipboard, string? Error)
{
    public static FillResult Ok(bool usedClipboard = false) => new(true, usedClipboard, null);
    public static FillResult Fail(string error) => new(false, false, error);
}

/// <summary>
/// Fills text into the target input controls using the user's preferred order: UI Automation,
/// clipboard + Ctrl+V, Unicode SendInput. Nothing is injected, hooked, or sent as Enter.
/// </summary>
public sealed class TextInjector
{
    public async Task<FillResult> TryFillAsync(
        InputTarget target,
        string text,
        FillMethodSettings settings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(text))
        {
            return FillResult.Fail("译文为空。");
        }

        if (!target.IsValid || !NativeMethods.IsWindow(target.WindowHandle))
        {
            return FillResult.Fail("目标窗口已关闭。");
        }

        if (NativeMethods.IsIconic(target.WindowHandle))
        {
            _ = NativeMethods.ShowWindow(target.WindowHandle, NativeMethods.SW_RESTORE);
        }

        bool foreground = NativeMethods.SetForegroundWindow(target.WindowHandle);
        await Task.Delay(90, cancellationToken).ConfigureAwait(true);
        foreground = foreground && NativeMethods.GetForegroundWindow() == target.WindowHandle;

        if (foreground && settings.UseUiAutomation)
        {
            if (TrySetWithUiAutomation(text, out bool verified))
            {
                if (verified)
                {
                    return FillResult.Ok();
                }

                // The pattern accepted the value but we could not confirm it. Continue with the
                // fallback chain rather than silently failing.
            }
        }

        if (foreground && settings.UseClipboardPaste)
        {
            FillResult clipboard = await TryClipboardPasteAsync(text, settings, cancellationToken).ConfigureAwait(true);
            if (clipboard.Success)
            {
                return clipboard;
            }
        }

        if (foreground && settings.UseUnicodeSendInput)
        {
            if (SendUnicode(text))
            {
                return FillResult.Ok();
            }
        }

        if (!foreground)
        {
            return FillResult.Fail("无法恢复目标窗口焦点；目标可能以管理员身份运行，请以相同权限启动 ScreenLingoG。");
        }

        return FillResult.Fail("目标输入框没有接受填入；译文已复制到剪贴板，请手动粘贴。");
    }

    private static bool TrySetWithUiAutomation(string text, out bool verified)
    {
        verified = false;
        try
        {
            AutomationElement focused = AutomationElement.FocusedElement;
            if (focused is null)
            {
                return false;
            }

            if (!focused.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObject) || patternObject is not ValuePattern pattern)
            {
                return false;
            }

            if (pattern.Current.IsReadOnly)
            {
                return false;
            }

            // Preserve text that was already in the target control. The previous implementation
            // called SetValue(text) directly, which silently replaced the user's draft. Insert at
            // the end instead so sharing a target input box does not lose existing content.
            string existing = pattern.Current.Value ?? string.Empty;
            string combined = existing + text;
            pattern.SetValue(combined);
            try
            {
                System.Threading.Thread.Sleep(40);
                string current = pattern.Current.Value ?? string.Empty;
                string expected = combined.Trim();
                verified = current.Contains(expected, StringComparison.Ordinal) ||
                           (!string.IsNullOrEmpty(expected) && current.Length > 0 && current.Contains(expected.Split('\n')[0].Trim(), StringComparison.Ordinal));
                if (verified && !string.IsNullOrWhiteSpace(existing))
                {
                    verified = current.Contains(existing.Trim(), StringComparison.Ordinal);
                }
            }
            catch
            {
                // If the control does not expose a readable value we cannot refute that SetValue
                // worked. Do not risk inserting the text twice through a fallback path.
                verified = true;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<FillResult> TryClipboardPasteAsync(string text, FillMethodSettings settings, CancellationToken cancellationToken)
    {
        string? oldText = null;
        if (settings.RestoreClipboard && System.Windows.Clipboard.ContainsText())
        {
            oldText = ClipboardService.GetTextOrEmpty();
        }

        if (!ClipboardService.TrySetText(text, out string? error))
        {
            return FillResult.Fail("无法写入剪贴板：" + error);
        }

        bool sent = SendCtrlV();
        if (!sent)
        {
            return FillResult.Fail("无法发送 Ctrl+V。");
        }

        await Task.Delay(140, cancellationToken).ConfigureAwait(true);

        // When the control exposes its value through UI Automation we can verify that the paste
        // actually landed. Otherwise Ctrl+V is the best available signal.
        bool? verified = TryReadFocusedValueContains(text);
        if (verified == false)
        {
            return FillResult.Fail("Ctrl+V 发送后目标输入框没有出现译文。");
        }

        if (oldText is not null)
        {
            _ = RestoreClipboardLaterAsync(oldText, text);
        }

        return FillResult.Ok(usedClipboard: true);
    }

    private static bool? TryReadFocusedValueContains(string text)
    {
        try
        {
            AutomationElement focused = AutomationElement.FocusedElement;
            if (focused is null)
            {
                return null;
            }

            if (!focused.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObject) || patternObject is not ValuePattern pattern)
            {
                return null;
            }

            string current = pattern.Current.Value ?? string.Empty;
            if (current.Length == 0)
            {
                return false;
            }

            string firstLine = text.Split('\n')[0].Trim();
            return current.Contains(text.Trim(), StringComparison.Ordinal) ||
                   (!string.IsNullOrEmpty(firstLine) && current.Contains(firstLine, StringComparison.Ordinal));
        }
        catch
        {
            return null;
        }
    }

    private static async Task RestoreClipboardLaterAsync(string oldText, string injectedText)
    {
        try
        {
            await Task.Delay(700).ConfigureAwait(true);
            if (ClipboardService.GetTextOrEmpty() == injectedText)
            {
                _ = ClipboardService.TrySetText(oldText, out _);
            }
        }
        catch
        {
            // Clipboard restoration is best-effort and must not affect filling.
        }
    }

    private static bool SendCtrlV()
    {
        try
        {
            var list = new NativeMethods.INPUT[4];
            list[0] = KeyInput((ushort)0x11, 0, 0); // Ctrl down
            list[1] = KeyInput((ushort)0x56, 0, 0); // V down
            list[2] = KeyInput((ushort)0x56, 0, NativeMethods.KEYEVENTF_KEYUP);
            list[3] = KeyInput((ushort)0x11, 0, NativeMethods.KEYEVENTF_KEYUP);
            uint sent = NativeMethods.SendInput((uint)list.Length, list, Marshal.SizeOf<NativeMethods.INPUT>());
            return sent == list.Length;
        }
        catch
        {
            return false;
        }
    }

    private static bool SendUnicode(string text)
    {
        // Game chat boxes often treat a Unicode newline as a real Enter. Flatten line breaks so the
        // feature can never accidentally send a message.
        string flattened = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

        try
        {
            foreach (string chunk in Chunk(flattened, 64))
            {
                var inputs = new NativeMethods.INPUT[chunk.Length * 2];
                for (int i = 0; i < chunk.Length; i++)
                {
                    inputs[i * 2] = KeyInput(0, chunk[i], NativeMethods.KEYEVENTF_UNICODE);
                    inputs[i * 2 + 1] = KeyInput(0, chunk[i], NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);
                }

                uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
                if (sent != inputs.Length)
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> Chunk(string text, int size)
    {
        for (int i = 0; i < text.Length; i += size)
        {
            yield return text.Substring(i, Math.Min(size, text.Length - i));
        }
    }

    private static NativeMethods.INPUT KeyInput(ushort virtualKey, ushort scanCode, uint flags)
    {
        return new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = virtualKey,
                    wScan = scanCode,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }
}
