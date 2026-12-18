using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace NTEServerSwitch.Core
{
    /// <summary>一次「刷新快捷方式」的结果，给界面和日志用。</summary>
    public sealed class ShortcutRefreshReport
    {
        public ShortcutRefreshReport()
        {
            Paths = new List<string>();
        }

        /// <summary>被改写的快捷方式路径。</summary>
        public List<string> Paths { get; private set; }

        /// <summary>新的目标启动器；没有可用启动器时为 null。</summary>
        public string Target { get; set; }

        /// <summary>桌面原本没有快捷方式，新建了一个。</summary>
        public bool Created { get; set; }

        /// <summary>游戏根目录里实际存在的启动器（没有匹配到本渠道时用来告诉用户有什么）。</summary>
        public List<string> Available { get; private set; } = new List<string>();

        public string Describe()
        {
            if (string.IsNullOrEmpty(Target))
            {
                if (Available.Count > 0)
                {
                    return "游戏根目录里没有这个渠道的启动器（现有：" +
                           string.Join("、", Available.ConvertAll(Path.GetFileName).ToArray()) +
                           "），快捷方式未改动。";
                }
                return "游戏根目录里没有 NTELauncher.exe / NTEGlobalLauncher.exe / NTETWLauncher.exe，快捷方式未改动。";
            }

            string name = Path.GetFileName(Target);
            if (Paths.Count == 0)
            {
                return "没有找到指向本游戏的快捷方式，也没有新建（桌面可能不允许写入），目标应为 " + name + "。";
            }

            if (Created)
            {
                return "桌面原本没有《异环》的快捷方式，已新建一个，指向 " + name + "。";
            }
            return "已把 " + Paths.Count + " 个快捷方式指向 " + name + "。";
        }
    }

    /// <summary>
    /// 维护桌面 / 开始菜单里指向本游戏的快捷方式。
    /// 切服之后启动器 exe 会变（NTELauncher / NTEGlobalLauncher / NTETWLauncher），
    /// 旧快捷方式要么指向已经不存在的文件，要么还指着上一个渠道，这里统一改写成当前渠道的。
    /// 目标优先取游戏根目录下的那个 exe（例如 D:\Neverness To Everness\NTELauncher.exe），
    /// 根目录没有时才退回启动器子目录里的，起始位置一律设成游戏根目录。
    /// </summary>
    public static class ShortcutManager
    {
        /// <summary>这些明显不是游戏入口，别把「卸载」「更新」的快捷方式改成启动器。</summary>
        private static readonly string[] SkipFileNames = { "uninst.exe", "NTEUpdate.exe" };

        public static string[] DefaultDirectories()
        {
            var list = new List<string>();
            AddIfExists(list, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddIfExists(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            AddIfExists(list, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddIfExists(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            return list.ToArray();
        }

        /// <summary>
        /// 这个渠道该用哪个启动器：只看游戏根目录（例如 D:\Neverness To Everness），
        /// 根目录里没有对应那个 exe 就不动，绝不退到启动器子目录、也不拿别的渠道顶替。
        /// </summary>
        public static string ResolveTarget(string gameRoot, ServerChannel channel)
        {
            if (string.IsNullOrEmpty(gameRoot) || channel == null)
            {
                return null;
            }

            string atRoot = Path.Combine(Normalize(gameRoot), channel.LauncherFolderName + ".exe");
            return File.Exists(atRoot) ? atRoot : null;
        }

        /// <summary>游戏根目录（只看这一层）里实际存在的启动器，按固定顺序返回。</summary>
        public static string[] RootLaunchers(string gameRoot)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(gameRoot))
            {
                return found.ToArray();
            }

            string root = Normalize(gameRoot);
            try
            {
                if (!Directory.Exists(root))
                {
                    return found.ToArray();
                }

                // 先按已知的三个名字，再兜底收任何 *launcher*.exe，官方以后改名也还能认
                foreach (string name in GameLauncher.ExecutableNames)
                {
                    string candidate = Path.Combine(root, name);
                    if (File.Exists(candidate))
                    {
                        AddUnique(found, candidate);
                    }
                }
                foreach (string file in Directory.GetFiles(root, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(file);
                    if (name.IndexOf("launcher", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        AddUnique(found, file);
                    }
                }
            }
            catch (Exception)
            {
                // 目录读不了就当没有
            }
            return found.ToArray();
        }

        private static void AddUnique(List<string> list, string path)
        {
            foreach (string existing in list)
            {
                if (string.Equals(existing, path, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(path);
        }

        public static ShortcutRefreshReport Refresh(string gameRoot, ServerChannel channel)
        {
            return Refresh(gameRoot, channel, DefaultDirectories(), true);
        }

        /// <param name="directories">要扫描的目录（测试时可以换成临时目录）。</param>
        /// <param name="createIfMissing">一个都没找到时，是否在桌面新建一个。</param>
        public static ShortcutRefreshReport Refresh(string gameRoot, ServerChannel channel,
                                                    IEnumerable<string> directories, bool createIfMissing)
        {
            var report = new ShortcutRefreshReport();
            if (string.IsNullOrEmpty(gameRoot) || channel == null)
            {
                return report;
            }

            string root = Normalize(gameRoot);
            string target = ResolveTarget(root, channel);
            report.Target = target;
            if (string.IsNullOrEmpty(target))
            {
                foreach (string launcher in RootLaunchers(root))
                {
                    report.Available.Add(launcher);
                }
                return report;
            }

            object shell = null;
            try
            {
                shell = CreateShell();
                if (directories != null)
                {
                    foreach (string directory in directories)
                    {
                        foreach (string link in EnumerateLinks(directory))
                        {
                            try
                            {
                                if (UpdateLink(shell, link, root, target))
                                {
                                    report.Paths.Add(link);
                                }
                            }
                            catch (Exception)
                            {
                                // 单个快捷方式坏掉不该影响其它，跳过就好。
                            }
                        }
                    }
                }

                if (report.Paths.Count == 0 && createIfMissing)
                {
                    string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop))
                    {
                        string path = Path.Combine(desktop, "异环.lnk");
                        if (!File.Exists(path))
                        {
                            CreateLink(shell, path, root, target);
                            report.Created = true;
                            report.Paths.Add(path);
                        }
                    }
                }
            }
            finally
            {
                Release(shell);
            }

            return report;
        }

        private static void AddIfExists(List<string> list, string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }
            foreach (string existing in list)
            {
                if (string.Equals(existing, directory, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(directory);
        }

        private static string Normalize(string directory)
        {
            return (directory ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static IEnumerable<string> EnumerateLinks(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                yield break;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(directory, "*.lnk", SearchOption.AllDirectories);
            }
            catch (Exception)
            {
                yield break;
            }

            foreach (string file in files)
            {
                yield return file;
            }
        }

        /// <summary>这个快捷方式是不是指向本游戏的（断链也要算，正因为它错才要修）。</summary>
        private static bool IsCandidate(string linkTarget, string gameRoot)
        {
            if (string.IsNullOrEmpty(linkTarget))
            {
                return false;
            }

            string name = Path.GetFileName(linkTarget);
            foreach (string skip in SkipFileNames)
            {
                if (string.Equals(name, skip, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return IsUnder(linkTarget, gameRoot);
        }

        private static bool IsUnder(string path, string root)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string rootFull = Path.GetFullPath(root);
                if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                return full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool UpdateLink(object shell, string linkPath, string gameRoot, string target)
        {
            dynamic runtime = shell;
            dynamic link = runtime.CreateShortcut(linkPath);
            try
            {
                string current = link.TargetPath as string;
                if (!IsCandidate(current, gameRoot))
                {
                    return false;
                }

                link.TargetPath = target;
                link.WorkingDirectory = gameRoot;

                // 图标原来跟着启动器走的话一起换掉；用户自己挑过的图标就别动。
                string icon = link.IconLocation as string;
                if (string.IsNullOrEmpty(icon) || icon.StartsWith(",", StringComparison.Ordinal))
                {
                    link.IconLocation = target + ",0";
                }
                else
                {
                    string iconPath = icon;
                    int comma = icon.LastIndexOf(',');
                    if (comma > 0)
                    {
                        iconPath = icon.Substring(0, comma);
                    }
                    if (IsUnder(iconPath, gameRoot))
                    {
                        link.IconLocation = target + ",0";
                    }
                }

                link.Save();
                return true;
            }
            finally
            {
                Release(link);
            }
        }

        private static void CreateLink(object shell, string linkPath, string gameRoot, string target)
        {
            dynamic runtime = shell;
            dynamic link = runtime.CreateShortcut(linkPath);
            try
            {
                link.TargetPath = target;
                link.WorkingDirectory = gameRoot;
                link.IconLocation = target + ",0";
                link.Description = "《异环》启动器（" + Path.GetFileName(target) + "）";
                link.Save();
            }
            finally
            {
                Release(link);
            }
        }

        private static object CreateShell()
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null)
            {
                throw new InvalidOperationException("当前系统没有 WScript.Shell，无法读写快捷方式。");
            }
            return Activator.CreateInstance(type);
        }

        private static void Release(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
            {
                try
                {
                    Marshal.FinalReleaseComObject(comObject);
                }
                catch (Exception)
                {
                    // 释放失败无所谓，进程退出时会收拾。
                }
            }
        }
    }
}
