using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace ScreenLingoG.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ToolStripMenuItem toggleItem;
    private readonly Drawing.Icon? ownedIcon;
    private readonly Dispatcher dispatcher;
    private bool disposed;

    public TrayService(
        Dispatcher dispatcher,
        Action showMain,
        Action toggleScreen,
        Action openInput,
        Action startScreenshot,
        Action exit)
    {
        this.dispatcher = dispatcher;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) => Invoke(showMain));
        toggleItem = new Forms.ToolStripMenuItem("开始屏幕翻译", null, (_, _) => Invoke(toggleScreen));
        menu.Items.Add(toggleItem);
        menu.Items.Add("输入转化", null, (_, _) => Invoke(openInput));
        menu.Items.Add("截图翻译", null, (_, _) => Invoke(startScreenshot));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 ScreenLingoG", null, (_, _) => Invoke(exit));

        Drawing.Icon? iconImage = TryLoadIcon();
        ownedIcon = iconImage;
        icon = new Forms.NotifyIcon
        {
            Icon = iconImage ?? Drawing.SystemIcons.Application,
            Text = "ScreenLingoG",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => Invoke(showMain);
    }

    public void UpdateState(bool running)
    {
        void Action()
        {
            toggleItem.Text = running ? "停止屏幕翻译" : "开始屏幕翻译";
            icon.Text = running ? "ScreenLingoG · 屏幕翻译运行中" : "ScreenLingoG";
        }

        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.BeginInvoke(Action);
        }
    }

    private void Invoke(Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    private static Drawing.Icon? TryLoadIcon()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "screenlingog.ico");
            if (File.Exists(path))
            {
                return new Drawing.Icon(path);
            }

            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                return Drawing.Icon.ExtractAssociatedIcon(processPath);
            }
        }
        catch
        {
            // Fall back to the generic system icon.
        }

        return null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            icon.Visible = false;
            icon.Dispose();
        }
        catch
        {
            // The shell may already be shutting down.
        }

        ownedIcon?.Dispose();
    }
}
