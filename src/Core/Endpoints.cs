using System;

namespace NTEServerSwitch.Core
{
    /// <summary>
    /// 按渠道拼 CDN 地址。四个区各用各的 CDN：
    ///   官服    https://yhcdn1.wmupd.com/hd/publish_ob/launcher/Version.ini
    ///   B服     https://yhcdn1.wmupd.com/hd/publish_ob_B/launcher/Version.ini
    ///   国际服  https://ntecdn1.perfectworld.com/hd/publish_PC/launcher/Version.ini
    ///   台服    https://patchnte1.iwplay.com.tw/hd/OBpublish_PC/launcher/Version.ini
    /// Version.ini 里的 FileListURL 指向 {版本目录}/AllFiles.xml
    /// 单个文件下载 = AllFiles.xml 所在目录 + 文件路径 + ".zip"
    /// </summary>
    public static class Endpoints
    {
        /// <summary>主 CDN 上的 Version.ini。</summary>
        public static string VersionIniUrl(ServerChannel channel)
        {
            if (channel == null)
            {
                return string.Empty;
            }
            return channel.PrimaryCdn.TrimEnd('/') + "/hd/" + channel.Branch + "/launcher/Version.ini";
        }

        /// <summary>备用 CDN 上的 Version.ini。</summary>
        public static string BackupVersionIniUrl(ServerChannel channel)
        {
            if (channel == null)
            {
                return string.Empty;
            }
            return channel.BackupCdn.TrimEnd('/') + "/hd/" + channel.Branch + "/launcher/Version.ini";
        }

        /// <summary>取 URL 所在目录（去掉最后一段和查询串）。</summary>
        public static string DirectoryUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return string.Empty;
            }
            string clean = url;
            int query = clean.IndexOf('?');
            if (query >= 0)
            {
                clean = clean.Substring(0, query);
            }
            int slash = clean.LastIndexOf('/');
            return slash > 0 ? clean.Substring(0, slash) : clean;
        }

        /// <summary>拼成单个文件的 zip 下载地址。</summary>
        public static string FileZipUrl(string directoryUrl, string manifestPath)
        {
            if (string.IsNullOrEmpty(directoryUrl) || string.IsNullOrEmpty(manifestPath))
            {
                return string.Empty;
            }
            return directoryUrl.TrimEnd('/') + manifestPath + ".zip";
        }

        public static string CombineUrl(string baseUrl, string relative)
        {
            if (string.IsNullOrEmpty(relative))
            {
                return string.Empty;
            }
            if (relative.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return relative;
            }
            if (string.IsNullOrEmpty(baseUrl))
            {
                return relative;
            }
            return baseUrl.TrimEnd('/') + "/" + relative.TrimStart('/');
        }
    }
}
