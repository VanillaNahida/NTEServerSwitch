using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace NTEServerSwitch.Core
{
    /// <summary>清单里的一条 <File>。</summary>
    public sealed class ManifestFileEntry
    {
        public string Path { get; set; }

        public string Checksum { get; set; }

        public long Size { get; set; }

        public string ZipChecksum { get; set; }

        public long ZipSize { get; set; }

        /// <summary>清单路径的文件名部分，zip 内的条目名。</summary>
        public string FileName
        {
            get
            {
                int slash = (Path ?? string.Empty).LastIndexOf('/');
                return slash >= 0 ? Path.Substring(slash + 1) : (Path ?? string.Empty);
            }
        }

        public override string ToString()
        {
            return Path + " (" + Size + ")";
        }
    }

    public static class ManifestPath
    {
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new FormatException("清单中的路径为空");
            }

            string path = raw.Trim().Replace('\\', '/');
            while (path.IndexOf("//", StringComparison.Ordinal) >= 0)
            {
                path = path.Replace("//", "/");
            }
            if (path[0] != '/')
            {
                path = "/" + path;
            }
            if (path.IndexOf(':') >= 0)
            {
                throw new FormatException("清单路径含有驱动器号：" + raw);
            }
            foreach (string segment in path.Split('/'))
            {
                if (segment == "..")
                {
                    throw new FormatException("清单路径含有上级引用：" + raw);
                }
            }
            return path;
        }
    }

    /// <summary>Version.ini</summary>
    public sealed class VersionInfo
    {
        public string Version { get; private set; }

        public string Build { get; private set; }

        public string FileListUrl { get; private set; }

        public string SourceUrl { get; private set; }

        public static VersionInfo Parse(string text, string sourceUrl)
        {
            IniFile ini = IniFile.Parse(text ?? string.Empty);
            string fileListUrl = ini.Get("VERSION", "FileListURL");
            if (string.IsNullOrEmpty(fileListUrl))
            {
                fileListUrl = ini.Get("VERSION", "FileListUrl");
            }
            if (string.IsNullOrWhiteSpace(fileListUrl))
            {
                throw new InvalidDataException("Version.ini 中没有 FileListURL");
            }

            fileListUrl = fileListUrl.Trim();
            if (fileListUrl.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                fileListUrl = Endpoints.CombineUrl(Endpoints.DirectoryUrl(sourceUrl), fileListUrl);
            }

            return new VersionInfo
            {
                Version = (ini.Get("VERSION", "Version") ?? string.Empty).Trim(),
                Build = (ini.Get("VERSION", "Build") ?? string.Empty).Trim(),
                FileListUrl = fileListUrl,
                SourceUrl = sourceUrl
            };
        }
    }

    /// <summary>AllFiles.xml</summary>
    public sealed class FileList
    {
        private readonly Dictionary<string, ManifestFileEntry> _byPath;

        private FileList()
        {
            _byPath = new Dictionary<string, ManifestFileEntry>(StringComparer.OrdinalIgnoreCase);
        }

        public string ProductVersion { get; private set; }

        public string BaseUrl { get; private set; }

        public string SourceUrl { get; private set; }

        public List<ManifestFileEntry> Files { get; private set; }

        public IReadOnlyDictionary<string, ManifestFileEntry> ByPath
        {
            get { return _byPath; }
        }

        public static FileList Parse(string xml, string sourceUrl)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                throw new InvalidDataException("文件清单为空");
            }

            XDocument document = XDocument.Parse(xml);
            XElement root = document.Root;
            if (root == null || !string.Equals(root.Name.LocalName, "All_Files", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("不是有效的 AllFiles.xml（根节点为 " +
                                               (root == null ? "null" : root.Name.LocalName) + "）");
            }

            var list = new FileList();
            var productVersionNode = root.Element("ProductVersion");
            list.ProductVersion = productVersionNode == null || productVersionNode.Attribute("Version") == null
                ? string.Empty
                : productVersionNode.Attribute("Version").Value;

            var urlNode = root.Element("Url");
            list.BaseUrl = urlNode == null || urlNode.Attribute("BaseUrl") == null
                ? Endpoints.DirectoryUrl(sourceUrl)
                : urlNode.Attribute("BaseUrl").Value;

            list.SourceUrl = sourceUrl;
            var entries = new List<ManifestFileEntry>();

            foreach (XElement node in root.Elements("File"))
            {
                string rawPath = node.Attribute("Path") == null ? null : node.Attribute("Path").Value;
                if (string.IsNullOrEmpty(rawPath))
                {
                    continue;
                }

                var entry = new ManifestFileEntry
                {
                    Path = ManifestPath.Normalize(rawPath),
                    Checksum = ReadString(node, "Checksum"),
                    Size = ReadLong(node, "Size"),
                    ZipChecksum = ReadString(node, "ZipChecksum"),
                    ZipSize = ReadLong(node, "ZipSize")
                };

                if (entry.Size > 0 && entry.Checksum.Length == 0)
                {
                    throw new InvalidDataException("清单条目缺少 Checksum：" + entry.Path);
                }

                entries.Add(entry);
                list._byPath[entry.Path] = entry;
            }

            if (entries.Count == 0)
            {
                throw new InvalidDataException("文件清单里没有任何文件");
            }

            list.Files = entries;
            return list;
        }

        private static string ReadString(XElement node, string name)
        {
            XAttribute attribute = node.Attribute(name);
            return attribute == null ? string.Empty : attribute.Value.Trim().ToLowerInvariant();
        }

        private static long ReadLong(XElement node, string name)
        {
            XAttribute attribute = node.Attribute(name);
            long value;
            if (attribute != null && long.TryParse(attribute.Value.Trim(), NumberStyles.Integer,
                                                   CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return 0;
        }

        public ManifestFileEntry Find(string path)
        {
            ManifestFileEntry entry;
            return path != null && _byPath.TryGetValue(path, out entry) ? entry : null;
        }
    }

    /// <summary>单个渠道的缓存计划：要缓存哪些文件、切到该渠道时要删掉哪些文件。</summary>
    public sealed class ChannelPlan
    {
        public ServerChannel Channel { get; set; }

        public List<ManifestFileEntry> Files { get; set; }

        public List<string> RemovePaths { get; set; }
    }

    /// <summary>
    /// 多份清单之间的差异集，是"缓存里到底放什么"的唯一依据。
    /// 对每个渠道 C：
    ///   Files        = C 里跟其它任何一份清单内容不同、或者别人根本没有的文件（切进 C 时必须写）；
    ///   RemovePaths  = 别的渠道有、C 没有的文件（切进 C 时必须删，避免残留别区专属资源）。
    /// 不足两份清单时无法比较，返回空结果（调用方会退化成"只改配置"）。
    /// </summary>
    public static class ManifestDiff
    {
        public static Dictionary<ChannelId, ChannelPlan> Compute(IDictionary<ServerChannel, FileList> lists)
        {
            var plans = new Dictionary<ChannelId, ChannelPlan>();
            if (lists == null || lists.Count < 2)
            {
                return plans;
            }

            var keys = new List<ServerChannel>(lists.Keys);
            foreach (ServerChannel channel in keys)
            {
                plans[channel.Id] = new ChannelPlan
                {
                    Channel = channel,
                    Files = new List<ManifestFileEntry>(),
                    RemovePaths = new List<string>()
                };
            }

            var paths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FileList list in lists.Values)
            {
                paths.UnionWith(list.ByPath.Keys);
            }

            foreach (string path in paths)
            {
                foreach (ServerChannel channel in keys)
                {
                    ManifestFileEntry entry;
                    if (!lists[channel].ByPath.TryGetValue(path, out entry))
                    {
                        continue;
                    }
                    foreach (ServerChannel other in keys)
                    {
                        if (ReferenceEquals(other, channel))
                        {
                            continue;
                        }
                        ManifestFileEntry otherEntry;
                        if (!lists[other].ByPath.TryGetValue(path, out otherEntry) ||
                            !HashUtil.Md5Equals(entry.Checksum, otherEntry.Checksum))
                        {
                            plans[channel.Id].Files.Add(entry);
                            break;
                        }
                    }
                }

                foreach (ServerChannel channel in keys)
                {
                    if (lists[channel].ByPath.ContainsKey(path))
                    {
                        continue;
                    }
                    foreach (ServerChannel other in keys)
                    {
                        if (!ReferenceEquals(other, channel) && lists[other].ByPath.ContainsKey(path))
                        {
                            plans[channel.Id].RemovePaths.Add(path);
                            break;
                        }
                    }
                }
            }

            return plans;
        }
    }
}
