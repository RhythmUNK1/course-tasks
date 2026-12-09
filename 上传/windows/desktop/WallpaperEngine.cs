using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Media;
using Microsoft.Win32;

namespace CourseTaskPanel
{
    internal sealed class WallpaperEngine
    {
        private static readonly string[] Renderers = { "wallpaper64", "wallpaper32" };
        private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff" };
        private readonly Lazy<string> config = new Lazy<string>(FindConfig);
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        private readonly object cacheLock = new object();
        private string cachedConfig;
        private DateTime cachedWrite;
        private long cachedLength;
        private string cachedMonitor;
        private Color? cachedColor;

        internal Color? Read()
        {
            var file = config.Value;
            if (file == null || !IsRunning()) return null;
            var primary = Screen.PrimaryScreen;
            if (primary == null) return null;
            var index = Array.FindIndex(Screen.AllScreens, screen => screen.Primary);
            return ReadConfig(file, primary.DeviceName, index);
        }

        private static bool IsRunning()
        {
            int session;
            using (var current = Process.GetCurrentProcess()) session = current.SessionId;
            foreach (var name in Renderers)
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (var process in processes)
                    {
                        try { if (process.SessionId == session) return true; }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
                finally { foreach (var process in processes) process.Dispose(); }
            }
            return false;
        }

        private static string FindConfig()
        {
            foreach (var name in Renderers)
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (var process in processes)
                    {
                        var candidate = Path.Combine(Path.GetDirectoryName(process.MainModule.FileName), "config.json");
                        if (File.Exists(candidate)) return candidate;
                    }
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
                finally { foreach (var process in processes) process.Dispose(); }
            }

            var roots = new[]
            {
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
            }.Where(root => !String.IsNullOrWhiteSpace(root)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                foreach (var library in SteamLibraries(root))
                {
                    var candidate = Path.Combine(library, @"steamapps\common\wallpaper_engine\config.json");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        private static IEnumerable<string> SteamLibraries(string root)
        {
            yield return root;
            string contents;
            try { contents = File.ReadAllText(Path.Combine(root, @"steamapps\libraryfolders.vdf")); }
            catch (IOException) { yield break; }
            catch (UnauthorizedAccessException) { yield break; }
            foreach (Match entry in Regex.Matches(contents, @"(?m)^\s*""path""\s+""([^""]+)"""))
            {
                var path = entry.Groups[1].Value.Replace(@"\\", @"\");
                if (Path.IsPathRooted(path)) yield return path;
            }
        }

        internal Color? ReadConfig(string file, string display, int monitorIndex)
        {
            lock (cacheLock)
            {
                try
                {
                    var info = new FileInfo(file);
                    if (!info.Exists) return null;
                    var monitor = "Monitor" + monitorIndex;
                    var tag = display + ":" + monitor;
                    var length = info.Length;
                    var write = info.LastWriteTimeUtc;
                    if (cachedConfig == file && cachedWrite == write && cachedLength == length && cachedMonitor == tag)
                        return cachedColor;

                    var root = ReadMap(file);
                    var active = Selections(Field(root, Environment.UserName)) ?? Selections(root);
                    if (active == null)
                    {
                        var profiles = root.Values.Select(Selections).Where(item => item != null).Take(2).ToArray();
                        if (profiles.Length == 1) active = profiles[0];
                    }
                    var selected = Field(active, display) ?? (monitorIndex < 0 ? null : Field(active, monitor));
                    if (selected == null && active != null && active.Count == 1)
                        selected = active.Values.First();
                    var project = (selected as string) ?? (Field(selected, "file") as string);
                    var color = ReadProject(file, project);
                    cachedConfig = file;
                    cachedMonitor = tag;
                    cachedWrite = write;
                    cachedLength = length;
                    cachedColor = color;
                    return color;
                }
                catch (IOException) { return cachedConfig == file ? cachedColor : null; }
                catch (UnauthorizedAccessException) { return cachedConfig == file ? cachedColor : null; }
                catch (ArgumentException) { return cachedConfig == file ? cachedColor : null; }
                catch (InvalidOperationException) { return cachedConfig == file ? cachedColor : null; }
            }
        }

        private Color? ReadProject(string configFile, string selected)
        {
            if (String.IsNullOrWhiteSpace(selected)) return null;
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(configFile), selected));
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            if (ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                return Theme.WallpaperColor(path);

            var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            var projectFile = Path.Combine(folder, "project.json");
            if (!File.Exists(projectFile)) return null;
            var project = ReadMap(projectFile);
            var preview = Field(project, "preview") as string;
            if (!String.IsNullOrWhiteSpace(preview) && Path.GetFileName(preview) == preview &&
                ImageExtensions.Contains(Path.GetExtension(preview), StringComparer.OrdinalIgnoreCase))
            {
                var sampled = Theme.WallpaperColor(Path.Combine(folder, preview));
                if (sampled.HasValue) return sampled;
            }
            return SchemeColor(Field(Field(Field(Field(project, "general"), "properties"), "schemecolor"), "value") as string);
        }

        private static Color? SchemeColor(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            var parts = value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) return null;
            var rgb = new byte[3];
            for (int index = 0; index < rgb.Length; index++)
            {
                double component;
                if (!Double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out component) ||
                    !(component >= 0 && component <= 1)) return null;
                rgb[index] = (byte)Math.Round(255 * component, MidpointRounding.AwayFromZero);
            }
            return Color.FromRgb(rgb[0], rgb[1], rgb[2]);
        }

        private IDictionary<string, object> ReadMap(string file)
        {
            var map = json.DeserializeObject(File.ReadAllText(file)) as IDictionary<string, object>;
            if (map == null) throw new ArgumentException("Unreadable Wallpaper Engine project");
            return map;
        }

        private static IDictionary<string, object> Selections(object profile)
        {
            return Field(Field(Field(profile, "general"), "wallpaperconfig"), "selectedwallpapers") as IDictionary<string, object>;
        }

        private static object Field(object source, string key)
        {
            var map = source as IDictionary<string, object>;
            if (map == null || key == null) return null;
            object value;
            if (map.TryGetValue(key, out value)) return value;
            return map.FirstOrDefault(entry => String.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
        }
    }
}
