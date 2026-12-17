namespace Downloader
{
    using System;

    internal static class DownloaderLocalization
    {
        /// <summary>
        /// Simplified Chinese label for the localized downloader package.
        /// </summary>
        internal static string B(string english, string german)
        {
            if (english.StartsWith("Hash mismatch (got ", StringComparison.Ordinal))
            {
                return "文件哈希不匹配：" + english["Hash mismatch ".Length..];
            }

            if (english.StartsWith("Download finished with errors ", StringComparison.Ordinal))
            {
                return "下载完成，但出现错误 " + english["Download finished with errors ".Length..];
            }

            if (english.StartsWith("Installation incomplete. Missing: ", StringComparison.Ordinal))
            {
                return "安装不完整，缺少文件：" + english["Installation incomplete. Missing: ".Length..];
            }

            return english switch
            {
                "Missing value for --target" => "--target 缺少参数值",
                "Target folder" => "目标文件夹",
                "Error" => "错误",
                "Done. GameHelper is installed in:" => "完成。GameHelper 已安装到：",
                "Start with:" => "启动文件：",
                "Choose target folder for GameHelper" => "选择 GameHelper 的目标文件夹",
                "Usage:" => "用法：",
                "Without target folder: folder picker dialog, otherwise .\\GameHelper" => "未指定目标文件夹时会打开文件夹选择窗口；否则使用 .\\GameHelper",
                "Press Enter to exit ..." => "按 Enter 键退出...",
                "The target folder is not empty. Choose an empty folder or use --force." => "目标文件夹不为空。请选择空文件夹，或使用 --force。",
                "Loading manifest.json ..." => "正在加载 manifest.json...",
                "Manifest not reachable" => "无法访问清单",
                "Is a release published on GitHub?" => "请确认 GitHub 上已发布 Release。",
                "manifest.json is invalid or empty. Is a release published on GitHub?" => "manifest.json 无效或为空。请确认 GitHub 上已发布 Release。",
                "Version" => "版本",
                "Published" => "发布时间",
                "Package" => "安装包",
                "Downloading full package ..." => "正在下载完整安装包...",
                "Extracting package ..." => "正在解压安装包...",
                "Package download failed" => "安装包下载失败",
                "Files" => "文件数",
                "ERROR" => "错误",
                "skipped" => "已跳过",
                "Default plugins.json created." => "已创建默认 plugins.json。",
                _ => english,
            };
        }
    }
}
