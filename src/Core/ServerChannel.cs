using System;
using System.Globalization;

namespace NTEServerSwitch.Core
{
    public enum ChannelId
    {
        Official = 0,
        Bilibili = 1,
        Global = 2,
        Taiwan = 3
    }

    /// <summary>
    /// 一个渠道（官服 / B服 / 国际服 / 台服）的全部静态特征。
    /// </summary>
    public sealed class ServerChannel
    {
        private ServerChannel(ChannelId id, string displayName, string cacheFolderName, string branch,
                              int serialNumber, string accentColor, string primaryCdn, string backupCdn,
                              string launcherFolderName)
        {
            Id = id;
            DisplayName = displayName;
            CacheFolderName = cacheFolderName;
            Branch = branch;
            SerialNumber = serialNumber;
            AccentColor = accentColor;
            PrimaryCdn = primaryCdn;
            BackupCdn = backupCdn;
            LauncherFolderName = launcherFolderName;
        }

        public ChannelId Id { get; private set; }

        public string DisplayName { get; private set; }

        /// <summary>sdkres 下的子目录名。</summary>
        public string CacheFolderName { get; private set; }

        /// <summary>CDN 上的分支目录名，同时对应 Config.ini 的 Branch= 取值。</summary>
        public string Branch { get; private set; }

        /// <summary>Config.ini 的 [VERSION] serialNumber，也决定清单目录后缀 _1 / _2。</summary>
        public int SerialNumber { get; private set; }

        /// <summary>界面强调色。</summary>
        public string AccentColor { get; private set; }

        /// <summary>主 CDN 根地址，例如 https://yhcdn1.wmupd.com。</summary>
        public string PrimaryCdn { get; private set; }

        /// <summary>备用 CDN 根地址，例如 https://yhcdn2.wmupd.com。</summary>
        public string BackupCdn { get; private set; }

        /// <summary>安装目录下的启动器文件夹名，等于配置里的 [Gplauncher] Name。</summary>
        public string LauncherFolderName { get; private set; }

        public string SerialNumberText
        {
            get { return SerialNumber.ToString(CultureInfo.InvariantCulture); }
        }

        public static ServerChannel Official { get; private set; }

        public static ServerChannel Bilibili { get; private set; }

        public static ServerChannel Global { get; private set; }

        public static ServerChannel Taiwan { get; private set; }

        static ServerChannel()
        {
            Official = new ServerChannel(ChannelId.Official, "官服", "official", "publish_ob", 1, "#2E9B4F",
                                         "https://yhcdn1.wmupd.com", "https://yhcdn2.wmupd.com", "NTELauncher");
            Bilibili = new ServerChannel(ChannelId.Bilibili, "B服", "bilibili", "publish_ob_B", 2, "#FF6597",
                                         "https://yhcdn1.wmupd.com", "https://yhcdn2.wmupd.com", "NTELauncher");
            Global = new ServerChannel(ChannelId.Global, "国际服", "global", "publish_PC", 1, "#2F7FD8",
                                       "https://ntecdn1.perfectworld.com", "https://ntecdn2.perfectworld.com",
                                       "NTEGlobalLauncher");
            Taiwan = new ServerChannel(ChannelId.Taiwan, "台服", "taiwan", "OBpublish_PC", 2, "#D2691E",
                                       "https://patchnte1.iwplay.com.tw", "https://patchnte2.iwplay.com.tw",
                                       "NTETWLauncher");
        }

        public static ServerChannel[] All
        {
            get { return new[] { Official, Bilibili, Global, Taiwan }; }
        }

        public static ServerChannel FromId(ChannelId id)
        {
            foreach (ServerChannel channel in All)
            {
                if (channel.Id == id)
                {
                    return channel;
                }
            }
            return Official;
        }

        public static ServerChannel FromCacheFolder(string folderName)
        {
            if (!string.IsNullOrEmpty(folderName))
            {
                foreach (ServerChannel channel in All)
                {
                    if (string.Equals(folderName, channel.CacheFolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        return channel;
                    }
                }
            }
            return Official;
        }

        /// <summary>按 Config.ini 里的 Branch= 认渠道；认不出来返回 null。</summary>
        public static ServerChannel FromBranch(string branch)
        {
            if (string.IsNullOrEmpty(branch))
            {
                return null;
            }
            string value = branch.Trim();
            foreach (ServerChannel channel in All)
            {
                if (string.Equals(value, channel.Branch, StringComparison.OrdinalIgnoreCase))
                {
                    return channel;
                }
            }
            // 兼容历史写法：publish_ob_B、其它带 _B 的分支名
            if (value.IndexOf("_B", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Bilibili;
            }
            return null;
        }

        /// <summary>按启动器文件夹名 / 启动器 exe 名认渠道；认不出来返回 null。</summary>
        public static ServerChannel FromLauncherFolder(string folderName)
        {
            if (string.IsNullOrEmpty(folderName))
            {
                return null;
            }
            string value = folderName.Trim();
            if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(0, value.Length - 4);
            }
            foreach (ServerChannel channel in All)
            {
                if (string.Equals(value, channel.LauncherFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    return channel;
                }
            }
            return null;
        }

        /// <summary>官服和 B 服用的是同一套 NTELauncher 文件，彼此切换不需要换启动器目录。</summary>
        public static bool SameLauncherFamily(ServerChannel a, ServerChannel b)
        {
            return a != null && b != null &&
                   string.Equals(a.LauncherFolderName, b.LauncherFolderName, StringComparison.OrdinalIgnoreCase);
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }
}
