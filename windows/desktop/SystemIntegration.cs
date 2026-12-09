using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CourseTaskPanel
{
    internal static class LocalFiles
    {
        internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        internal static readonly string Data = Environment.GetEnvironmentVariable("COURSETASKS_HOME") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CourseTaskPanel");
        internal static readonly string Executable = System.Reflection.Assembly.GetExecutingAssembly().Location;

        internal static void Write(string path, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, contents, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    internal static class Startup
    {
        internal static string ShortcutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "CourseTaskPanel.Sidebar.lnk"); }
        }

        private static dynamic Shell()
        {
            return Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        }

        internal static bool Enabled
        {
            get
            {
                if (!File.Exists(ShortcutPath)) return false;
                try
                {
                    var shortcut = Shell().CreateShortcut(ShortcutPath);
                    return String.Equals((string)shortcut.TargetPath, LocalFiles.Executable, StringComparison.OrdinalIgnoreCase)
                        && (string)shortcut.Arguments == "--startup";
                }
                catch { return false; }
            }
        }

        internal static void Set(bool enabled)
        {
            if (!enabled)
            {
                if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath));
            var shortcut = Shell().CreateShortcut(ShortcutPath);
            shortcut.TargetPath = LocalFiles.Executable;
            shortcut.Arguments = "--startup";
            shortcut.WorkingDirectory = LocalFiles.Root;
            shortcut.Description = "课程任务面板";
            shortcut.IconLocation = LocalFiles.Executable + ",0";
            shortcut.Save();
            if (!Enabled) throw new IOException("Windows 未能保存开机启动快捷方式。");
        }
    }

    internal sealed class WorkerResult
    {
        internal int ExitCode;
        internal string Status;
    }

    public sealed class SyncProgress
    {
        public string platform { get; set; }
        public int completed { get; set; }
        public int total { get; set; }
    }

    internal static class Worker
    {
        internal static readonly Lazy<string> Node = new Lazy<string>(FindNode);

        private static IEnumerable<string> Candidates()
        {
            var configured = Environment.GetEnvironmentVariable("COURSETASKS_NODE");
            if (!String.IsNullOrWhiteSpace(configured)) yield return configured.Trim('"');
            yield return Path.Combine(LocalFiles.Root, "runtime", "node.exe");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (!String.IsNullOrWhiteSpace(folder))
                    yield return Path.Combine(folder.Trim().Trim('"'), "node.exe");
            }
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dsh", "dsh-runtimes", "dsh-primary-runtime", "dependencies", "node", "bin", "node.exe");
        }

        private static string FindNode()
        {
            foreach (var candidate in Candidates().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Path.IsPathRooted(candidate) || !File.Exists(candidate)) continue;
                try
                {
                    using (var process = Process.Start(Info(candidate, "--version")))
                    {
                        if (!process.WaitForExit(2500))
                        {
                            process.Kill();
                            continue;
                        }
                        var match = Regex.Match(process.StandardOutput.ReadToEnd(), @"^v(\d+)\.");
                        int major;
                        if (match.Success && Int32.TryParse(match.Groups[1].Value, out major) && major >= 22)
                            return candidate;
                    }
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (IOException) { }
            }
            return null;
        }

        private static ProcessStartInfo Info(string exe, string arguments)
        {
            var info = new ProcessStartInfo(exe, arguments)
            {
                WorkingDirectory = LocalFiles.Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["COURSETASKS_HOME"] = LocalFiles.Data;
            return info;
        }

        private static string Quote(string argument)
        {
            return "\"" + Regex.Replace(argument, @"(\\*)""|(\\+)$", match =>
                match.Groups[1].Success ? match.Groups[1].Value + match.Groups[1].Value + "\\\"" : match.Value + match.Value) + "\"";
        }

        internal static Task<WorkerResult> Run(string action, Action<string> report, string argument,
            Action<SyncProgress> progress = null)
        {
            return Task.Run(delegate
            {
                if (Node.Value == null)
                    return new WorkerResult { ExitCode = 1, Status = "找不到 Node.js。请安装 Node.js 24 并重开面板。" };
                var script = Path.Combine(LocalFiles.Root, "src", "panel.mjs");
                var args = Quote(script) + " " + action + (argument == null ? "" : " " + Quote(argument));
                using (var process = new Process { StartInfo = Info(Node.Value, args) })
                {
                    string last = null;
                    var parser = new JavaScriptSerializer();
                    process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        if (progress != null && e.Data.StartsWith("@progress ", StringComparison.Ordinal))
                        {
                            SyncProgress state;
                            try { state = parser.Deserialize<SyncProgress>(e.Data.Substring(10)); }
                            catch (ArgumentException) { return; }
                            catch (InvalidOperationException) { return; }
                            if (state != null) progress(state);
                            return;
                        }
                        if (!e.Data.StartsWith("@status ", StringComparison.Ordinal)) return;
                        last = e.Data.Substring(8);
                        if (report != null) report(last);
                    };
                    process.ErrorDataReceived += delegate { };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    return new WorkerResult { ExitCode = process.ExitCode, Status = last ?? "任务流程未能完成，请重试。" };
                }
            });
        }
    }
}
