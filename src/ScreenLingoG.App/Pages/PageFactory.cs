using System.Windows;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private readonly AppServices services;
    private readonly MainWindow window;

    public PageFactory(AppServices services, MainWindow window)
    {
        this.services = services;
        this.window = window;
    }

    public FrameworkElement Create(string module, string branch)
    {
        return (module, branch) switch
        {
            ("屏幕翻译", "自动翻译") => AutoTranslatePage(),
            ("屏幕翻译", "截图翻译") => ScreenshotPage(),
            ("屏幕翻译", "语言与过滤") => LanguageFilterPage(),
            ("屏幕翻译", "覆盖与外观") => OverlayAppearancePage(),
            ("屏幕翻译", "性能") => ScreenPerformancePage(),
            ("输入转化", "快速输入") => InputQuickPage(),
            ("输入转化", "填入与剪贴板") => InputFillPage(),
            ("输入转化", "历史") => InputHistoryPage(),
            ("文本翻译", "手动翻译") => ManualTranslationPage(),
            ("文本翻译", "模型对比") => CompareModelsPage(),
            ("文本翻译", "测试集") => TestSetPage(),
            ("文本翻译", "历史") => TextHistoryPage(),
            ("模型", "已安装") => ModelsInstalledPage(),
            ("模型", "导入模型") => ModelsImportPage(),
            ("模型", "运行设置") => ModelRuntimePage(),
            ("术语表", "总览") => GlossaryPage(null, "术语表总览"),
            ("术语表", "编程") => GlossaryPage(GlossaryCategory.Programming, "编程术语"),
            ("术语表", "游戏") => GlossaryPage(GlossaryCategory.Game, "游戏术语"),
            ("术语表", "导入导出") => GlossaryImportExportPage(),
            ("设置", "快捷键") => ShortcutsPage(),
            ("设置", "界面") => InterfacePage(),
            ("设置", "启动与托盘") => StartupTrayPage(),
            ("设置", "远程兼容") => RemotePage(),
            ("设置", "诊断") => DiagnosticsPage(),
            ("设置", "关于") => AboutPage(),
            _ => Ui.Card("页面", Ui.Hint("该页面暂不可用。"))
        };
    }
}
