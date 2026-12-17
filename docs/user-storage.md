# GameHelper 用户配置与缓存

同一 Windows 用户下，支持此接口的不同安装目录共用 %AppData%\GameHelper。插件目录名决定存储位置，发布时应保持目录名稳定。

| 内容 | 相对路径 |
| --- | --- |
| 全局设置和插件开关 | configs/core_settings.json、configs/plugins.json |
| 插件设置、规则与历史记录 | Plugins/<插件名>/config/ |
| 可重新获取的价格、赛季和图标 | Plugins/<插件名>/cache/ |

## 插件用法

PCore 子类在 SetPluginDllLocation 完成后即可调用以下方法。两个方法都返回绝对路径并创建父目录。参数只接受单个文件名。插件自行处理序列化、缺失文件和默认值。

```csharp
var settings = get_plugin_config(); // settings.txt
var groups = get_plugin_config("mapgroups.json");
var prices = get_cache_file("prices.json");

if (File.Exists(settings))
    Settings = JsonConvert.DeserializeObject<MySettings>(File.ReadAllText(settings)) ?? new MySettings();

File.WriteAllText(settings, JsonConvert.SerializeObject(Settings, Formatting.Indented));
```

静态辅助类可以使用 GameHelper.Plugin.UserStorage.GetPluginConfig(pluginDirectory, file) 和 GetCacheFile(pluginDirectory, file)。本地化、字体、内置地图等安装资源继续从 DllDirectory 加载。

## 迁移

首次运行时从当前安装目录复制旧配置。已有目标文件优先，旧文件保留。每个插件迁移完成后写入 config/.imported-v1，避免下次启动重新导入已清空的历史或价格缓存。Radar 的三个标记文件和 PreloadAlert 的 preloads.txt 一并复制。图标目录会补齐缺失文件。

更换电脑时，退出程序后备份 configs 和各插件的 config 目录。cache 可以重新生成。旧版程序仍使用安装目录，修改不会双向同步。
