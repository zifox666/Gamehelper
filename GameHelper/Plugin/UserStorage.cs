using System;
using System.IO;

namespace GameHelper.Plugin;

/// <summary>Per-user settings and caches, independent of the application's install directory.</summary>
public static class UserStorage
{
    // GAMEHELPER_DATA_DIR lets a preview build run without touching the real settings.
    public static readonly string Root =
        Environment.GetEnvironmentVariable("GAMEHELPER_DATA_DIR") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
                "GameHelper");

    public static string GetPluginConfig(string pluginDirectory, string file = "settings.txt") =>
        PluginPath(pluginDirectory, "config", file);

    public static string GetCacheFile(string pluginDirectory, string file) =>
        PluginPath(pluginDirectory, "cache", file);

    private static string PluginPath(string pluginDirectory, string kind, string file)
    {
        var name = new DirectoryInfo(pluginDirectory).Name;
        if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file) ||
            file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file is "." or "..")
            throw new ArgumentException("Expected a single file name.", nameof(file));

        var directory = Path.Combine(Root, "Plugins", name, kind);
        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
        return Path.Combine(directory, file);
    }

    // Called before either settings file is loaded, including for disabled plugins.
    internal static string Initialize(string install)
    {
        var configs = Directory.CreateDirectory(Path.Combine(Root, "configs")).FullName;
        foreach (var file in new[] { "core_settings.json", "plugins.json" })
            Import(Path.Combine(install, "configs", file), Path.Combine(configs, file));

        var plugins = Path.Combine(install, "Plugins");
        if (Directory.Exists(plugins))
        {
            foreach (var plugin in Directory.EnumerateDirectories(plugins))
            {
                try { ImportPlugin(plugin); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Could not migrate {plugin}: {ex.Message}");
                }
            }
        }

        // Fresh installs only: existing users keep exactly what they have.
        if (!File.Exists(Path.Combine(configs, "core_settings.json")))
        {
            try { SeedDefaults(Path.Combine(install, "defaults"), configs); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Could not apply default settings: {ex.Message}");
            }
        }

        return configs;
    }

    private static void SeedDefaults(string defaults, string configs)
    {
        var plugins = Path.Combine(defaults, "Plugins");
        if (Directory.Exists(plugins))
        {
            foreach (var plugin in Directory.EnumerateDirectories(plugins))
            {
                foreach (var file in Directory.EnumerateFiles(plugin))
                    Import(file, GetPluginConfig(plugin, Path.GetFileName(file)));
            }
        }

        // Last, because the presence of core_settings.json marks the install as no longer fresh.
        foreach (var file in new[] { "plugins.json", "price_settings.json", "core_settings.json" })
            Import(Path.Combine(defaults, file), Path.Combine(configs, file));
    }

    private static void ImportPlugin(string plugin)
    {
        var marker = GetPluginConfig(plugin, ".imported-v1");
        var name = Path.GetFileName(plugin);
        if (name is "PlayerBuffBar" or "RitualHelper")
        {
            var folder = name == "PlayerBuffBar" ? "icons" : "Textures";
            var icons = Path.Combine(plugin, folder);
            if (Directory.Exists(icons))
            {
                foreach (var icon in Directory.EnumerateFiles(icons))
                    Import(icon, Path.Combine(GetCacheFile(plugin, folder), Path.GetFileName(icon)));
            }
        }

        if (File.Exists(marker)) return;

        var old = Path.Combine(plugin, "config");
        if (Directory.Exists(old))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            };
            foreach (var source in Directory.EnumerateFiles(old, "*", options))
            {
                var relative = Path.GetRelativePath(old, source);
                var destination = relative is "prices.json" or "leagues.json" or "price_cache.json"
                    ? GetCacheFile(plugin, relative)
                    : Path.Combine(Path.GetDirectoryName(marker)!, relative);
                Import(source, destination);
            }
        }

        Import(Path.Combine(plugin, "price_cache.json"), GetCacheFile(plugin, "price_cache.json"));
        foreach (var file in new[] { "important_tgt_files.txt", "boss_arena_tgt_files.txt", "stairs_tgt_files.txt", "preloads.txt" })
            Import(Path.Combine(plugin, file), GetPluginConfig(plugin, file));

        File.WriteAllText(marker, string.Empty);
    }

    private static void Import(string source, string destination)
    {
        if (File.Exists(destination) || !File.Exists(source)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temp);
            File.SetAttributes(temp, FileAttributes.Normal);
            File.Move(temp, destination);
        }
        catch (IOException) when (File.Exists(destination)) { }
        finally
        {
            File.Delete(temp);
        }
    }
}
