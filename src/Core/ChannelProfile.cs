using System;
using System.Collections.Generic;

namespace NTEServerSwitch.Core
{
    /// <summary>
    /// 缓存不可用时的兜底：按渠道把 Config.ini 里「跟区服绑定」的键改对。
    /// 取值全部照抄四个区各自的原版 Config.ini（.vs 里的样本）。
    /// 版本号（[VERSION] Version / Build）属于本地游戏状态，这里一律不动。
    /// </summary>
    internal static class ChannelProfile
    {
        private struct IniValue
        {
            public IniValue(string section, string key, string value)
            {
                Section = section;
                Key = key;
                Value = value;
            }

            public readonly string Section;

            public readonly string Key;

            public readonly string Value;
        }

        public static void Apply(IniFile ini, ServerChannel channel)
        {
            if (ini == null || channel == null)
            {
                return;
            }

            foreach (IniValue item in BuildValues(channel))
            {
                ini.Ensure(item.Section, item.Key, item.Value);
            }
            foreach (IniValue item in BuildRemovals(channel))
            {
                ini.Remove(item.Section, item.Key);
            }
            foreach (string section in BuildRemovedSections(channel))
            {
                ini.RemoveSection(section);
            }
        }

        private static List<IniValue> BuildValues(ServerChannel channel)
        {
            var values = new List<IniValue>
            {
                // 所有渠道都必须对上的
                new IniValue("VERSION", "VersionInfoFileURL", Endpoints.VersionIniUrl(channel)),
                new IniValue("VERSION", "serialNumber", channel.SerialNumberText),
                new IniValue("UPDATE_CONFIG", "BackupServer", channel.BackupCdn),
                new IniValue("UPDATE_CONFIG", "BackupVersionURL", Endpoints.BackupVersionIniUrl(channel)),
                new IniValue("UPDATE_CONFIG", "Branch", channel.Branch),
                new IniValue("Gplauncher", "Name", channel.LauncherFolderName)
            };

            switch (channel.Id)
            {
                case ChannelId.Bilibili:
                    AddMainland(values, "123");
                    break;

                case ChannelId.Official:
                    AddMainland(values, null);
                    break;

                case ChannelId.Global:
                    values.Add(new IniValue("General", "Launcher", "NTEGlobalLauncher.exe"));
                    values.Add(new IniValue("General", "Patcher", "NTEGlobalUpdate.exe"));
                    values.Add(new IniValue("General", "Client", "NTEGlobalGame.exe"));
                    values.Add(new IniValue("General", "Browser", "NTEGlobalBrowser.exe"));
                    values.Add(new IniValue("General", "BrowserBooster", "NTEGlobalWebBooster.exe"));
                    values.Add(new IniValue("General", "ErrRep", "NTEGlobalErrRep.exe"));
                    values.Add(new IniValue("General", "GameID", "3000001"));
                    values.Add(new IniValue("General", "changeLangDirectly", "1"));
                    values.Add(new IniValue("General", "Domain", "https://%s.pwsdk.com"));
                    values.Add(new IniValue("General", "Discord", "1"));
                    values.Add(new IniValue("Game", "Publisher", "N2E"));
                    values.Add(new IniValue("Game", "canQuickLoginAfterLogout", "0"));
                    values.Add(new IniValue("UPDATE_CONFIG", "ProductName", "4E0054004500"));
                    values.Add(new IniValue("UPDATE_CONFIG", "LaunchFilePath", "NTEGlobalGame.exe"));
                    values.Add(new IniValue("UPDATE_CONFIG", "Language", "system"));
                    values.Add(new IniValue("UPDATE_CONFIG", "SupportLanguages", "zh-cn;zh-tw;en;ja;ko;de;fr;ru;es;"));
                    values.Add(new IniValue("UPDATE_CONFIG", "UserCanSelectLang", "1"));
                    values.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-tw", "7075B074"));
                    values.Add(new IniValue("UPDATE_CONFIG", "ProductName_ko", "74C758D6"));
                    values.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-cn", "025FAF73"));
                    values.Add(new IniValue("UPDATE_CONFIG", "width0", "501"));
                    values.Add(new IniValue("UPDATE_CONFIG", "width1", "501"));
                    values.Add(new IniValue("Global", "reg", "NTEGlobal"));
                    break;

                case ChannelId.Taiwan:
                    values.Add(new IniValue("General", "Launcher", "NTETWLauncher.exe"));
                    values.Add(new IniValue("General", "Patcher", "NTETWUpdate.exe"));
                    values.Add(new IniValue("General", "Client", "NTETWGame.exe"));
                    values.Add(new IniValue("General", "Browser", "NTETWBrowser.exe"));
                    values.Add(new IniValue("General", "BrowserBooster", "NTETWWebBooster.exe"));
                    values.Add(new IniValue("General", "ErrRep", "NTETWErrRep.exe"));
                    values.Add(new IniValue("General", "GameID", "2000013"));
                    values.Add(new IniValue("General", "bgimages", "1"));
                    values.Add(new IniValue("General", "changeLangDirectly", "1"));
                    values.Add(new IniValue("General", "Domain", "https://%s.playcomb.com"));
                    values.Add(new IniValue("General", "Discord", "1"));
                    values.Add(new IniValue("Game", "Publisher", "Iwplay"));
                    values.Add(new IniValue("Game", "canQuickLoginAfterLogout", "0"));
                    values.Add(new IniValue("UPDATE_CONFIG", "ProductName", "7075B074"));
                    values.Add(new IniValue("UPDATE_CONFIG", "LaunchFilePath", "NTETWGame.exe"));
                    values.Add(new IniValue("UPDATE_CONFIG", "Language", "system"));
                    values.Add(new IniValue("UPDATE_CONFIG", "SupportLanguages", "zh-tw;"));
                    values.Add(new IniValue("UPDATE_CONFIG", "UserCanSelectLang", "1"));
                    values.Add(new IniValue("UPDATE_CONFIG", "width1", "501"));
                    values.Add(new IniValue("UPDATE_CONFIG", "DfgaDomain", "https://clientlog.playcomb.com"));
                    values.Add(new IniValue("UPDATE_CONFIG", "DfgaBackupDomains",
                                           "https://log1.playcomb.com;https://log2.playcomb.com"));
                    values.Add(new IniValue("Global", "reg", "NTETW"));
                    break;
            }

            return values;
        }

        /// <summary>官服 / B服 共用一套 NTELauncher 文件，只有 Partner 不同。</summary>
        private static void AddMainland(List<IniValue> values, string partner)
        {
            values.Add(new IniValue("General", "Launcher", "NTELauncher.exe"));
            values.Add(new IniValue("General", "Patcher", "NTEUpdate.exe"));
            values.Add(new IniValue("General", "Client", "NTEGame.exe"));
            values.Add(new IniValue("General", "Browser", "NTEBrowser.exe"));
            values.Add(new IniValue("General", "BrowserBooster", "NTEWebBooster.exe"));
            values.Add(new IniValue("General", "ErrRep", "NTEErrRep.exe"));
            values.Add(new IniValue("General", "GameID", "1289"));
            values.Add(new IniValue("General", "OneAppId", "1289"));
            values.Add(new IniValue("General", "PackageName", "com.hottagames.yh"));
            values.Add(new IniValue("General", "channelAppId", "10392"));
            values.Add(new IniValue("General", "channelId", "9"));
            values.Add(new IniValue("General", "bgimages", "1"));
            if (!string.IsNullOrEmpty(partner))
            {
                values.Add(new IniValue("General", "Partner", partner));
            }
            values.Add(new IniValue("Game", "Publisher", "wanmei"));
            values.Add(new IniValue("UPDATE_CONFIG", "ProductName", "025FAF732F54A8526856"));
            values.Add(new IniValue("UPDATE_CONFIG", "LaunchFilePath", "NTEGame.exe"));
            // 只有国服/B服的配置带冲突进程名单，从国际服/台服切回来时要补上。
            values.Add(new IniValue("Conflict", "RTSS", "2"));
            values.Add(new IniValue("Conflict", "astrill", "2"));
            values.Add(new IniValue("Conflict", "yodao", "2"));
        }

        /// <summary>渠道配置里根本没有的节，切过去时要整节删掉。</summary>
        private static List<string> BuildRemovedSections(ServerChannel channel)
        {
            var sections = new List<string>();
            if (channel.Id == ChannelId.Official || channel.Id == ChannelId.Bilibili)
            {
                sections.Add("Global");
            }
            else
            {
                sections.Add("Conflict");
            }
            return sections;
        }

        private static List<IniValue> BuildRemovals(ServerChannel channel)
        {
            var removals = new List<IniValue>();

            // 国服 / B服 的配置里没有的键，切回来时清掉，免得残留别的区服的设置
            if (channel.Id == ChannelId.Official || channel.Id == ChannelId.Bilibili)
            {
                removals.Add(new IniValue("General", "changeLangDirectly", null));
                removals.Add(new IniValue("General", "Domain", null));
                removals.Add(new IniValue("General", "Discord", null));
                removals.Add(new IniValue("Game", "canQuickLoginAfterLogout", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "Language", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "SupportLanguages", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "UserCanSelectLang", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-tw", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_ko", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-cn", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "width0", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "width1", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "DfgaDomain", null));
                removals.Add(new IniValue("UPDATE_CONFIG", "DfgaBackupDomains", null));
                if (channel.Id == ChannelId.Official)
                {
                    removals.Add(new IniValue("General", "Partner", null));
                }
            }
            else
            {
                removals.Add(new IniValue("General", "Partner", null));
                removals.Add(new IniValue("General", "OneAppId", null));
                removals.Add(new IniValue("General", "PackageName", null));
                removals.Add(new IniValue("General", "channelAppId", null));
                removals.Add(new IniValue("General", "channelId", null));
                if (channel.Id == ChannelId.Global)
                {
                    // 国际服的配置里没有背景图和打点域名，台服是有的。
                    removals.Add(new IniValue("General", "bgimages", null));
                    removals.Add(new IniValue("UPDATE_CONFIG", "DfgaDomain", null));
                    removals.Add(new IniValue("UPDATE_CONFIG", "DfgaBackupDomains", null));
                }
                else
                {
                    // 台服只保留单一产品名，没有多语言 ProductName_*。
                    removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-tw", null));
                    removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_ko", null));
                    removals.Add(new IniValue("UPDATE_CONFIG", "ProductName_zh-cn", null));
                    removals.Add(new IniValue("UPDATE_CONFIG", "width0", null));
                }
            }

            return removals;
        }
    }
}
