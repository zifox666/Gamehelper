namespace Launcher
{
    internal enum LauncherLanguage
    {
        ChineseSimplified,
        English,
        German,
    }

    internal static class LauncherLocalization
    {
        private static LauncherLanguage language = LauncherLanguage.ChineseSimplified;

        internal static LauncherLanguage Language
        {
            get => language;
            set => language = value;
        }

        internal static void ToggleLanguage()
        {
            language = language switch
            {
                LauncherLanguage.ChineseSimplified => LauncherLanguage.English,
                LauncherLanguage.English => LauncherLanguage.German,
                _ => LauncherLanguage.ChineseSimplified,
            };
        }

        internal static string LanguageToggleLabel =>
            language switch
            {
                LauncherLanguage.ChineseSimplified => "English",
                LauncherLanguage.English => "Deutsch",
                _ => "简体中文",
            };

        internal static string L(string english, string german, string? chinese = null) =>
            language switch
            {
                LauncherLanguage.German => german,
                LauncherLanguage.ChineseSimplified => chinese ?? TranslateChinese(english),
                _ => english,
            };

        private static string TranslateChinese(string english) => english switch
        {
            "Yes" => "是",
            "No" => "否",
            "Cancel" => "取消",
            "Continue" => "继续",
            "Exit" => "退出",
            "Later" => "稍后",
            "Please wait..." => "请稍候...",
            "Checking for updates..." => "正在检查更新...",
            "Checking for updates on GitHub..." => "正在 GitHub 上检查更新...",
            "Downloading update" => "正在下载更新",
            "Download in progress..." => "正在下载...",
            "Download complete." => "下载完成。",
            "Download cancelled." => "下载已取消。",
            "Update ready" => "更新已就绪",
            "Update unavailable" => "无法更新",
            "Release notes:" => "更新说明：",
            "Details:" => "详情：",
            "This update" => "本次更新",
            "All releases" => "全部版本",
            "Open download page" => "打开下载页面",
            "Start without update" => "不更新并启动",
            "Restart and install" => "重启并安装",
            "No release history available yet." => "暂无版本历史。",
            "  • Improvements and bug fixes." => "  • 改进与错误修复。",
            "Improvements and bug fixes." => "改进与错误修复。",
            "No downloaded update is ready to install." => "没有已下载且可安装的更新。",
            "Could not start the update installer." => "无法启动更新安装程序。",
            "Downloaded files are missing. Please run the update again." => "下载的文件缺失，请重新执行更新。",
            "Installing update and restarting..." => "正在安装更新并重启...",
            _ => english,
        };
    }
}
