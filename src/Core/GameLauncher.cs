using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace NTEServerSwitch.Core
{
    /// <summary>
    /// 找到并启动游戏启动器。三个区的启动器 exe 名字不同：
    ///   官服 / B服  NTELauncher.exe
    ///   国际服      NTEGlobalLauncher.exe
    ///   台服        NTETWLauncher.exe
    /// 它们可能直接躺在安装目录里，也可能在各自的启动器子目录里（个别版本还多套一层），
    /// 所以这里按「先认当前区服的 exe，再由浅入深」的顺序找。
    /// </summary>
    public static class GameLauncher
    {
        /// <summary>三个区各自的启动器 exe，顺序即认不出渠道时的兜底优先级。</summary>
        public static readonly string[] ExecutableNames =
        {
            "NTELauncher.exe",
            "NTEGlobalLauncher.exe",
            "NTETWLauncher.exe"
        };

        /// <summary>最多往下钻两层：安装目录 → 启动器目录 → 再一层。</summary>
        private const int MaxDepth = 2;

        /// <summary>最多检查这么多个目录，防止用户选到盘符根目录时卡住。</summary>
        private const int MaxDirectories = 400;

        /// <summary>找不到返回 null。</summary>
        public static string Find(string gameRoot, ServerChannel preferred)
        {
            if (string.IsNullOrEmpty(gameRoot))
            {
                return null;
            }

            List<string> roots = CollectRoots(gameRoot);
            if (roots.Count == 0)
            {
                return null;
            }

            // 先在所有目录里找当前区服的启动器，再按固定顺序找另外两个：
            // 同一个安装目录里可能同时躺着几个区的启动器，优先启动当前配置对应的那个。
            foreach (string name in OrderNames(preferred))
            {
                foreach (string root in roots)
                {
                    string candidate = Path.Combine(root, name);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
            }
            return null;
        }

        /// <summary>启动启动器。走 ShellExecute，需要管理员权限的启动器才能正常弹 UAC。</summary>
        public static Process Start(string executablePath)
        {
            if (string.IsNullOrEmpty(executablePath) || !File.Exists(executablePath))
            {
                throw new FileNotFoundException("启动器不存在：" + executablePath, executablePath);
            }

            var info = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? AppPaths.BaseDirectory,
                UseShellExecute = true
            };
            return Process.Start(info);
        }

        private static IEnumerable<string> OrderNames(ServerChannel preferred)
        {
            string wanted = preferred == null ? null : preferred.LauncherFolderName + ".exe";
            if (!string.IsNullOrEmpty(wanted))
            {
                yield return wanted;
            }
            foreach (string name in ExecutableNames)
            {
                if (!string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    yield return name;
                }
            }
        }

        /// <summary>安装目录、启动器目录，以及它们下面两层的子目录（去重、限数量）。</summary>
        private static List<string> CollectRoots(string gameRoot)
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddRoot(roots, seen, GameInstall.FindLauncherRoot(gameRoot));
            AddRoot(roots, seen, gameRoot);

            string start;
            try
            {
                start = Path.GetFullPath(gameRoot);
            }
            catch (Exception)
            {
                return roots;
            }

            var queue = new Queue<string>();
            queue.Enqueue(start);
            for (int depth = 0; depth < MaxDepth && queue.Count > 0 && roots.Count < MaxDirectories; depth++)
            {
                int levelCount = queue.Count;
                for (int i = 0; i < levelCount && roots.Count < MaxDirectories; i++)
                {
                    string directory = queue.Dequeue();
                    string[] children;
                    try
                    {
                        children = Directory.GetDirectories(directory);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    Array.Sort(children, StringComparer.OrdinalIgnoreCase);
                    foreach (string child in children)
                    {
                        if (roots.Count >= MaxDirectories)
                        {
                            break;
                        }
                        AddRoot(roots, seen, child);
                        queue.Enqueue(child);
                    }
                }
            }
            return roots;
        }

        private static void AddRoot(List<string> roots, HashSet<string> seen, string directory)
        {
            if (string.IsNullOrEmpty(directory) || roots.Count >= MaxDirectories)
            {
                return;
            }
            try
            {
                string full = Path.GetFullPath(directory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.IsNullOrEmpty(full) && seen.Add(full))
                {
                    roots.Add(full);
                }
            }
            catch (Exception)
            {
                // 路径无效就当没有这个目录。
            }
        }
    }
}
