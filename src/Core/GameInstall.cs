using System;
using System.IO;

namespace NTEServerSwitch.Core
{
    /// <summary>
    /// 在安装目录里定位真正的「启动器目录」。
    /// 官服 / B服 是 NTELauncher，国际服是 NTEGlobalLauncher，台服是 NTETWLauncher；
    /// 四者的内部结构完全一样（Config/Config.ini + 一堆 exe），所以这里按目录里有没有
    /// Config/Config.ini 来判断，而不是只看文件夹名。
    /// </summary>
    public static class GameInstall
    {
        public const string ConfigFileName = "Config.ini";

        public const string ConfigRelativePath = "/Config/Config.ini";

        public static string ConfigPath(string launcherRoot)
        {
            return string.IsNullOrEmpty(launcherRoot)
                       ? string.Empty
                       : Path.Combine(launcherRoot, "Config", ConfigFileName);
        }

        public static bool IsLauncherRoot(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }
            try
            {
                return File.Exists(ConfigPath(directory));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>找不到返回 null。</summary>
        public static string FindLauncherRoot(string gameRoot)
        {
            if (string.IsNullOrEmpty(gameRoot))
            {
                return null;
            }
            string root = gameRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // 用户可能直接选到了 NTELauncher / NTEGlobalLauncher 这一层
            if (IsLauncherRoot(root))
            {
                return root;
            }

            foreach (ServerChannel channel in ServerChannel.All)
            {
                string candidate = Path.Combine(root, channel.LauncherFolderName);
                if (IsLauncherRoot(candidate))
                {
                    return candidate;
                }
            }

            try
            {
                if (!Directory.Exists(root))
                {
                    return null;
                }
                foreach (string directory in Directory.GetDirectories(root))
                {
                    if (IsLauncherRoot(directory))
                    {
                        return directory;
                    }
                }
            }
            catch (Exception)
            {
                // 没权限就当找不到。
            }
            return null;
        }

        /// <summary>按本地 Config.ini 判断当前装的是哪个区；认不出来返回 null。</summary>
        public static ServerChannel DetectChannel(string launcherRoot)
        {
            IniFile ini = ReadConfig(launcherRoot);
            if (ini == null)
            {
                return null;
            }
            ServerChannel channel = ServerChannel.FromBranch(ini.Get("UPDATE_CONFIG", "Branch"));
            if (channel != null)
            {
                return channel;
            }
            channel = ServerChannel.FromLauncherFolder(ini.Get("Gplauncher", "Name"));
            if (channel != null)
            {
                return channel;
            }
            return ServerChannel.FromLauncherFolder(ini.Get("General", "Launcher"));
        }

        public static IniFile ReadConfig(string launcherRoot)
        {
            string path = ConfigPath(launcherRoot);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }
            try
            {
                return IniFile.Parse(TextFile.Read(path).Text);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
