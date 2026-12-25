using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace NTEServerSwitch.Core
{
    /// <summary>进度上报。Fraction &lt; 0 表示"不确定进度"。</summary>
    public sealed class SyncProgress
    {
        public string Stage { get; set; }

        public string Detail { get; set; }

        public double Fraction { get; set; }

        /// <summary>当前下载速度（字节/秒）；不是下载阶段时为 0。</summary>
        public double BytesPerSecond { get; set; }

        /// <summary>是否把速度常驻显示在进度行上（下载阶段为 true，其余阶段为 false）。</summary>
        public bool ShowSpeed { get; set; }

        public static SyncProgress Create(string stage, string detail, double fraction, double bytesPerSecond = 0,
                                          bool showSpeed = false)
        {
            return new SyncProgress
            {
                Stage = stage,
                Detail = detail ?? string.Empty,
                Fraction = fraction,
                BytesPerSecond = bytesPerSecond,
                ShowSpeed = showSpeed
            };
        }
    }

    public sealed class ChannelCacheReport
    {
        /// <summary>该区服是否在设置里勾选了缓存资源；没勾选的永远不算就绪。</summary>
        public bool Enabled { get; set; }

        public bool Ready { get; set; }

        public bool DownloadFailed { get; set; }

        public string Version { get; set; }

        public string ProductVersion { get; set; }

        public int FileCount { get; set; }

        public int MissingCount { get; set; }

        public long TotalBytes { get; set; }

        public long ReadyBytes { get; set; }

        public string Message { get; set; }
    }

    public sealed class SyncReport
    {
        public SyncReport()
        {
            Channels = new Dictionary<ChannelId, ChannelCacheReport>();
            DownloadFailed = new HashSet<ChannelId>();
        }

        public bool Success { get; set; }

        public bool NetworkAvailable { get; set; }

        public string Message { get; set; }

        public string LocalVersion { get; set; }

        public bool VersionMatches { get; set; }

        /// <summary>本地 Config.ini 认出来的当前区服，认不出来为 null。</summary>
        public ServerChannel LocalChannel { get; set; }

        /// <summary>界面上拿来做版本提示的线上版本（优先本地那个区服）。</summary>
        public string ReferenceVersion { get; set; }

        public Dictionary<ChannelId, ChannelCacheReport> Channels { get; private set; }

        public HashSet<ChannelId> DownloadFailed { get; private set; }

        public CacheState State { get; set; }

        public string OfficialVersion
        {
            get { return VersionOf(ServerChannel.Official); }
        }

        public string BilibiliVersion
        {
            get { return VersionOf(ServerChannel.Bilibili); }
        }

        public string VersionOf(ServerChannel channel)
        {
            ChannelCacheReport info;
            return channel != null && Channels.TryGetValue(channel.Id, out info) ? info.Version : null;
        }

        public ChannelCacheReport ForChannel(ServerChannel channel)
        {
            ChannelCacheReport info;
            if (channel != null && Channels.TryGetValue(channel.Id, out info))
            {
                return info;
            }
            return new ChannelCacheReport { Message = "尚未建立缓存" };
        }
    }

    /// <summary>
    /// 检查线上清单 → 重算差异集 → 下载进 sdkres。
    /// 设计原则：任何失败都不能让切服功能变差，最差也要退回"只改配置文件"；
    /// 某个区的 CDN 挂了也不影响其它区，只是这个区没缓存、只能改配置。
    /// </summary>
    public sealed class ResourceSyncer : IDisposable
    {
        private readonly ResourceCache _cache;
        private readonly UpdateClient _client;
        private readonly LogService _log = LogService.Instance;

        public ResourceSyncer(ResourceCache cache)
        {
            if (cache == null)
            {
                throw new ArgumentNullException("cache");
            }
            _cache = cache;
            _client = new UpdateClient();
        }

        public async Task<SyncReport> SyncAsync(string gameRoot, bool forceRefresh,
                                               IList<ServerChannel> enabledChannels,
                                               IProgress<SyncProgress> progress, CancellationToken token)
        {
            var report = new SyncReport { VersionMatches = true };
            CacheState state = _cache.LoadState();
            report.State = state;

            List<ServerChannel> channels = NormalizeChannels(enabledChannels);
            DropDisabledChannels(state, channels);

            // 差异文件是两份清单比对出来的，少于两个区服就什么都算不出来。
            if (channels.Count < 2)
            {
                report.Success = false;
                report.Message = "至少要在设置里勾选两个区服的资源缓存，本次只修改配置文件。";
                _log.Warn(report.Message);
                Describe(report, state, channels);
                return report;
            }

            string launcherRoot = GameInstall.FindLauncherRoot(gameRoot);
            IniFile localIni = null;
            if (!string.IsNullOrEmpty(gameRoot))
            {
                if (GameInstall.IsLauncherRoot(launcherRoot))
                {
                    localIni = GameInstall.ReadConfig(launcherRoot);
                    if (localIni != null)
                    {
                        string version = localIni.Get("VERSION", "Version");
                        report.LocalVersion = version == null ? string.Empty : version.Trim();
                        report.LocalChannel = ServerChannel.FromBranch(localIni.Get("UPDATE_CONFIG", "Branch"))
                                              ?? ServerChannel.FromLauncherFolder(localIni.Get("Gplauncher", "Name"));
                    }
                    else
                    {
                        _log.Warn("读取本地 Config.ini 失败：" + GameInstall.ConfigPath(launcherRoot));
                    }
                }
                else
                {
                    _log.Warn("没有找到本地 Config.ini：" + GameInstall.ConfigPath(launcherRoot));
                }
            }

            Report(progress, "检查更新", "正在获取版本信息…", -1);
            Dictionary<ChannelId, VersionInfo> versions = await GetVersionInfosAsync(channels, token).ConfigureAwait(false);
            if (versions.Count == 0)
            {
                report.Success = false;
                report.NetworkAvailable = false;
                report.Message = "无法连接更新服务器，本次只修改配置文件。";
                _log.Error(report.Message);
                Describe(report, state, channels);
                return report;
            }

            report.NetworkAvailable = true;
            if (versions.Count < channels.Count)
            {
                _log.Warn("有 " + (channels.Count - versions.Count) + " 个区的清单没拿到，这些区本次只能改配置。");
            }

            VersionInfo reference;
            if (report.LocalChannel != null && versions.TryGetValue(report.LocalChannel.Id, out reference))
            {
                report.ReferenceVersion = reference.Version;
            }
            else
            {
                VersionInfo official;
                reference = versions.TryGetValue(ChannelId.Official, out official) ? official : FirstValue(versions);
                report.ReferenceVersion = reference == null ? null : reference.Version;
            }

            report.VersionMatches = string.IsNullOrEmpty(report.LocalVersion) || MatchesAnyVersion(versions, report.LocalVersion);
            if (!report.VersionMatches)
            {
                _log.Warn("本地版本 " + report.LocalVersion + " 与线上 " + (report.ReferenceVersion ?? "?") +
                          " 不一致，资源缓存可能不生效；请先让启动器完成一次更新。");
            }

            bool needRefresh = forceRefresh;
            foreach (ServerChannel channel in channels)
            {
                VersionInfo remote;
                if (versions.TryGetValue(channel.Id, out remote) && !StateMatches(state, channel, remote))
                {
                    needRefresh = true;
                }
            }
            if (!needRefresh && CacheIncomplete(state, channels))
            {
                needRefresh = true;
            }
            if (versions.Count < 2)
            {
                // 差异集至少要两份清单才有意义，只有一个区时不做缓存。
                needRefresh = false;
            }

            if (needRefresh)
            {
                try
                {
                    await RefreshAsync(launcherRoot, state, versions, report, progress, channels, token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    report.Success = false;
                    report.Message = "更新资源缓存失败，本次只修改配置文件。（" + ex.Message + "）";
                    _log.Error(report.Message);
                    _log.Exception("资源缓存更新异常：", ex);
                    Describe(report, state, channels);
                    return report;
                }
            }
            else
            {
                _log.Success("资源缓存已是最新（" + (report.ReferenceVersion ?? "?") + "）。");
            }

            Describe(report, state, channels);
            report.Success = report.DownloadFailed.Count == 0;
            if (!report.Success)
            {
                report.Message = "部分资源下载失败，切服时会跳过缺失的文件。";
            }
            return report;
        }

        private static VersionInfo FirstValue(Dictionary<ChannelId, VersionInfo> versions)
        {
            foreach (VersionInfo info in versions.Values)
            {
                return info;
            }
            return null;
        }

        private static bool MatchesAnyVersion(Dictionary<ChannelId, VersionInfo> versions, string localVersion)
        {
            foreach (VersionInfo info in versions.Values)
            {
                if (string.Equals(localVersion, info.Version, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>把设置里勾选的区服按界面顺序理一遍；传空就退回默认的官服 + B服。</summary>
        private static List<ServerChannel> NormalizeChannels(IList<ServerChannel> enabledChannels)
        {
            var result = new List<ServerChannel>();
            if (enabledChannels != null)
            {
                foreach (ServerChannel channel in ServerChannel.All)
                {
                    if (enabledChannels.Contains(channel))
                    {
                        result.Add(channel);
                    }
                }
            }
            if (result.Count == 0)
            {
                result.Add(ServerChannel.Official);
                result.Add(ServerChannel.Bilibili);
            }
            return result;
        }

        /// <summary>
        /// 没勾选缓存的区服，连缓存目录带 state 里的那份计划一起清掉。
        /// 留着只会白占硬盘，而且清单会慢慢过期，反倒让界面以为它还能用。
        /// </summary>
        private void DropDisabledChannels(CacheState state, IList<ServerChannel> channels)
        {
            var dropped = new List<ServerChannel>();
            foreach (ServerChannel channel in ServerChannel.All)
            {
                if (channels.Contains(channel))
                {
                    continue;
                }
                bool hadState = state.Channels != null && state.Channels.Remove(channel.CacheFolderName);
                if (hadState || Directory.Exists(AppPaths.ChannelDirectory(channel)))
                {
                    dropped.Add(channel);
                }
                _cache.ClearChannel(channel);
            }

            if (dropped.Count == 0)
            {
                return;
            }

            _cache.SaveState(state);
            var names = new List<string>();
            foreach (ServerChannel channel in dropped)
            {
                names.Add(channel.DisplayName);
            }
            _log.Info("已停用 " + string.Join("、", names) + " 的资源缓存，对应的缓存文件已清理。");
        }

        /// <summary>按设置勾选的区服并发取 Version.ini；主 CDN 失败的再用备用 CDN 试一次。</summary>
        private async Task<Dictionary<ChannelId, VersionInfo>> GetVersionInfosAsync(IList<ServerChannel> channels,
                                                                                  CancellationToken token)
        {
            var versions = new Dictionary<ChannelId, VersionInfo>();

            var first = new List<Task>();
            foreach (ServerChannel channel in channels)
            {
                string url = Endpoints.VersionIniUrl(channel);
                _log.Info(channel.DisplayName + " 版本地址：" + url);
                first.Add(FetchVersionAsync(channel, url, versions, token));
            }
            await Task.WhenAll(first).ConfigureAwait(false);

            var retry = new List<Task>();
            foreach (ServerChannel channel in channels)
            {
                if (versions.ContainsKey(channel.Id))
                {
                    continue;
                }
                string url = Endpoints.BackupVersionIniUrl(channel);
                _log.Warn(channel.DisplayName + " 主 CDN 不可用，改用备用地址：" + url);
                retry.Add(FetchVersionAsync(channel, url, versions, token));
            }
            if (retry.Count > 0)
            {
                await Task.WhenAll(retry).ConfigureAwait(false);
            }
            return versions;
        }

        private async Task FetchVersionAsync(ServerChannel channel, string url,
                                             Dictionary<ChannelId, VersionInfo> versions, CancellationToken token)
        {
            try
            {
                string text = await _client.GetStringAsync(url, token).ConfigureAwait(false);
                VersionInfo info = VersionInfo.Parse(text, url);
                lock (versions)
                {
                    versions[channel.Id] = info;
                }
                _log.Info(channel.DisplayName + " 线上版本：" + info.Version + "（" + info.FileListUrl + "）");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Warn(channel.DisplayName + " 获取版本信息失败：" + ex.Message);
            }
        }

        /// <summary>缓存里少了文件（被手动删掉/上次下载失败）也要重建。只看勾选了缓存的区服。</summary>
        private bool CacheIncomplete(CacheState state, IList<ServerChannel> channels)
        {
            foreach (ServerChannel channel in channels)
            {
                ChannelCacheState cached = state.GetChannel(channel);
                if (cached == null || !cached.HasFiles)
                {
                    return true;
                }
                if (_cache.CountMissing(channel, cached) > 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool StateMatches(CacheState state, ServerChannel channel, VersionInfo remote)
        {
            ChannelCacheState cached = state.GetChannel(channel);
            if (cached == null || !cached.HasFiles)
            {
                return false;
            }
            if (!string.Equals(cached.Version ?? string.Empty, remote.Version ?? string.Empty,
                               StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return string.Equals(cached.FileListUrl ?? string.Empty, remote.FileListUrl ?? string.Empty,
                                 StringComparison.OrdinalIgnoreCase);
        }

        private async Task RefreshAsync(string launcherRoot, CacheState state,
                                        Dictionary<ChannelId, VersionInfo> versions, SyncReport report,
                                        IProgress<SyncProgress> progress, IList<ServerChannel> channels,
                                        CancellationToken token)
        {
            Report(progress, "检查更新", "正在下载文件清单…", -1);

            var lists = new Dictionary<ServerChannel, FileList>();
            foreach (ServerChannel channel in channels)
            {
                VersionInfo version;
                if (!versions.TryGetValue(channel.Id, out version))
                {
                    continue;
                }
                try
                {
                    string xml = await _client.GetStringAsync(version.FileListUrl, token).ConfigureAwait(false);
                    lists[channel] = FileList.Parse(xml, version.FileListUrl);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Warn(channel.DisplayName + " 清单下载失败：" + ex.Message);
                }
            }

            if (lists.Count < 2)
            {
                throw new InvalidDataException("可用文件清单不足两份，无法计算差异集。");
            }

            foreach (KeyValuePair<ServerChannel, FileList> pair in lists)
            {
                _log.Info("文件清单：" + pair.Key.DisplayName + " " + pair.Value.Files.Count + " 个文件。");
            }

            Dictionary<ChannelId, ChannelPlan> plans = ManifestDiff.Compute(lists);
            var newState = new CacheState();
            foreach (KeyValuePair<ServerChannel, FileList> pair in lists)
            {
                ChannelPlan plan;
                if (!plans.TryGetValue(pair.Key.Id, out plan))
                {
                    continue;
                }
                _log.Info("差异集：" + pair.Key.DisplayName + " 需缓存 " + plan.Files.Count +
                          " 个文件、切换时删除 " + plan.RemovePaths.Count + " 个。");
                newState.SetChannel(pair.Key,
                                    BuildChannelState(versions[pair.Key.Id], pair.Value, plan.Files, plan.RemovePaths));
            }

            Report(progress, "检查缓存", "正在核对本地已有文件…", -1);
            int seeded = SeedFromLocal(launcherRoot, newState);

            var pending = new List<DownloadItem>();
            foreach (ServerChannel channel in channels)
            {
                ChannelCacheState cached = newState.GetChannel(channel);
                if (cached == null)
                {
                    continue;
                }
                string directoryUrl = Endpoints.DirectoryUrl(versions[channel.Id].FileListUrl);
                foreach (CacheFileEntry entry in cached.Files)
                {
                    // 待下载判定用完整哈希：宁可多算一次 MD5，也不要拿错文件去覆盖游戏。
                    if (!_cache.IsValid(channel, entry, true))
                    {
                        pending.Add(new DownloadItem
                        {
                            Channel = channel,
                            Entry = entry,
                            DirectoryUrl = directoryUrl
                        });
                    }
                }
            }

            long totalZip = 0;
            foreach (DownloadItem item in pending)
            {
                totalZip += item.Entry.ZipSize > 0 ? item.Entry.ZipSize : item.Entry.Size;
            }
            _log.Info("待下载 " + pending.Count + " 个文件，约 " + PathUtil.FormatBytes(totalZip) + "。");

            AppPaths.EnsureDirectory(_cache.TempDirectory);
            // 整段下载共用一个计量器：界面上显示的是这一轮所有文件加起来的实际吞吐，
            // 换文件时不会清零，也就不会出现"速度一闪就没"的情况。
            var meter = new DownloadMeter();
            long done = 0;
            foreach (DownloadItem item in pending)
            {
                token.ThrowIfCancellationRequested();
                long itemBytes = item.Entry.ZipSize > 0 ? item.Entry.ZipSize : item.Entry.Size;
                double fraction = totalZip > 0 ? Math.Min(0.99, (double)done / totalZip) : -1;
                double itemSpan = totalZip > 0 ? (double)itemBytes / totalZip : 0;
                Report(progress, "下载资源",
                       item.Channel.DisplayName + "：" + item.Entry.Path, fraction,
                       meter.BytesPerSecond, true);
                try
                {
                    long received = await DownloadOneAsync(item, progress, fraction, itemSpan, meter, done, token)
                        .ConfigureAwait(false);
                    // 小文件可能整个下载过程都没到 250ms 的采样点，这里补一次，
                    // 保证下一行进度里的速度是刚算出来的真实值而不是 0。
                    meter.Sample(done + received);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    SetDownloadFailed(report, item.Channel);
                    _log.Error("下载失败 " + item.Channel.DisplayName + " " + item.Entry.Path + "：" + ex.Message);
                }
                done += itemBytes;
            }

            Report(progress, "检查缓存", "正在清理过期文件…", -1);
            foreach (ServerChannel channel in channels)
            {
                ChannelCacheState cached = newState.GetChannel(channel);
                if (cached == null || cached.Files == null)
                {
                    continue;
                }
                var keep = new List<string>();
                foreach (CacheFileEntry entry in cached.Files)
                {
                    keep.Add(entry.Path);
                }
                _cache.PruneChannelFiles(channel, keep);
            }

            TryDeleteDirectory(_cache.TempDirectory);

            state.Channels = newState.Channels;
            _cache.SaveState(state);
            if (seeded > 0)
            {
                _log.Success("已从本地复用 " + seeded + " 个文件，免去重复下载。");
            }
            _log.Success("资源缓存已更新完成。");
        }

        private static ChannelCacheState BuildChannelState(VersionInfo version, FileList list,
                                                           List<ManifestFileEntry> files, List<string> removePaths)
        {
            var state = new ChannelCacheState
            {
                Version = version.Version,
                ProductVersion = string.IsNullOrEmpty(list.ProductVersion) ? version.Version : list.ProductVersion,
                FileListUrl = version.FileListUrl,
                BaseUrl = Endpoints.DirectoryUrl(version.FileListUrl),
                CheckedAtUtc = DateTime.UtcNow.ToString("o"),
                RemovePaths = new List<string>(removePaths)
            };
            foreach (ManifestFileEntry entry in files)
            {
                state.Files.Add(new CacheFileEntry
                {
                    Path = entry.Path,
                    Md5 = entry.Checksum,
                    Size = entry.Size,
                    ZipMd5 = entry.ZipChecksum,
                    ZipSize = entry.ZipSize
                });
            }
            return state;
        }

        /// <summary>本地已经有内容一致的文件就直接拷进缓存，省一次下载。</summary>
        private int SeedFromLocal(string launcherRoot, CacheState state)
        {
            if (string.IsNullOrEmpty(launcherRoot) || !Directory.Exists(launcherRoot))
            {
                return 0;
            }

            int seeded = 0;
            foreach (ServerChannel channel in ServerChannel.All)
            {
                ChannelCacheState cached = state.GetChannel(channel);
                if (cached == null || cached.Files == null)
                {
                    continue;
                }
                foreach (CacheFileEntry entry in cached.Files)
                {
                    if (_cache.IsValid(channel, entry, false))
                    {
                        continue;
                    }
                    string source = PathUtil.SafeCombine(launcherRoot, entry.Path);
                    if (source == null || !File.Exists(source))
                    {
                        continue;
                    }
                    string target = _cache.CachedPath(channel, entry);
                    if (target == null)
                    {
                        continue;
                    }
                    if (!HashUtil.Matches(source, entry.Size, entry.Md5))
                    {
                        continue;
                    }
                    try
                    {
                        AppPaths.EnsureDirectory(Path.GetDirectoryName(target));
                        File.Copy(source, target, true);
                        seeded++;
                    }
                    catch (Exception ex)
                    {
                        _log.Warn("本地复用失败：" + entry.Path + " - " + ex.Message);
                    }
                }
            }
            return seeded;
        }

        private async Task<long> DownloadOneAsync(DownloadItem item, IProgress<SyncProgress> progress,
                                                  double fractionBase, double fractionSpan, DownloadMeter meter,
                                                  long completedBytes, CancellationToken token)
        {
            string destination = _cache.CachedPath(item.Channel, item.Entry);
            if (destination == null)
            {
                throw new InvalidDataException("清单路径越界：" + item.Entry.Path);
            }

            string zipPath = Path.Combine(_cache.TempDirectory, Guid.NewGuid().ToString("N") + ".zip");
            string url = Endpoints.FileZipUrl(item.DirectoryUrl, item.Entry.Path);

            // 把"这个文件下载了多少"折算进整体进度，并把速度透传给界面
            var itemProgress = progress == null
                                   ? null
                                   : new Progress<DownloadProgress>(p =>
                                   {
                                       double span = fractionSpan > 0 && p.Total > 0
                                                         ? fractionSpan * Math.Min(1.0, (double)p.Received / p.Total)
                                                         : 0;
                                       double value = fractionBase < 0
                                                          ? -1
                                                          : Math.Min(0.99, fractionBase + span);
                                       Report(progress, "下载资源",
                                              item.Channel.DisplayName + "：" + item.Entry.Path,
                                              value, meter.Sample(completedBytes + p.Received), true);
                                   });
            try
            {
                long received = await _client.DownloadAsync(url, zipPath, itemProgress, token).ConfigureAwait(false);

                if (!string.IsNullOrEmpty(item.Entry.ZipMd5))
                {
                    string actualZip = HashUtil.Md5File(zipPath);
                    if (!HashUtil.Md5Equals(actualZip, item.Entry.ZipMd5))
                    {
                        throw new InvalidDataException("压缩包校验失败");
                    }
                }

                AppPaths.EnsureDirectory(Path.GetDirectoryName(destination));
                ExtractSingleFile(zipPath, item.Entry.FileName, destination);

                if (!HashUtil.Matches(destination, item.Entry.Size, item.Entry.Md5))
                {
                    throw new InvalidDataException("文件校验失败");
                }

                _log.Info("已缓存 " + item.Channel.DisplayName + " " + item.Entry.Path +
                          "（" + PathUtil.FormatBytes(item.Entry.Size) + "）");
                return received;
            }
            catch
            {
                TryDeleteFile(destination);
                throw;
            }
            finally
            {
                TryDeleteFile(zipPath);
            }
        }

        /// <summary>
        /// 一轮下载的总吞吐计量器：把「已完成文件的字节数 + 当前文件已接收字节数」合起来算，
        /// 每来一次下载回调做一次指数平滑，得到的是整体下载速度而不是单个文件的速度。
        /// </summary>
        private sealed class DownloadMeter
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private double _smoothed;
            private long _lastBytes;
            private double _lastSeconds;

            public double BytesPerSecond
            {
                get { return _smoothed; }
            }

            public double Sample(long totalBytes)
            {
                double elapsed = _clock.Elapsed.TotalSeconds;
                double delta = elapsed - _lastSeconds;
                if (delta < 0.2)
                {
                    return _smoothed;
                }
                long gained = totalBytes - _lastBytes;
                double instant = gained > 0 ? gained / delta : 0;
                _smoothed = _smoothed <= 0 ? instant : _smoothed * 0.7 + instant * 0.3;
                _lastBytes = totalBytes;
                _lastSeconds = elapsed;
                return _smoothed;
            }
        }

        private static void ExtractSingleFile(string zipPath, string fileName, string destination)
        {
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry chosen = null;
                foreach (ZipArchiveEntry candidate in archive.Entries)
                {
                    if (string.IsNullOrEmpty(candidate.Name))
                    {
                        continue;
                    }
                    if (chosen == null)
                    {
                        chosen = candidate;
                    }
                    if (string.Equals(candidate.Name, fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = candidate;
                        break;
                    }
                }
                if (chosen == null)
                {
                    throw new InvalidDataException("压缩包里没有文件");
                }

                string temp = destination + ".nswtmp";
                chosen.ExtractToFile(temp, true);
                File.Move(temp, destination, true);
            }
        }

        private void Describe(SyncReport report, CacheState state, IList<ServerChannel> channels)
        {
            report.Channels.Clear();
            foreach (ServerChannel channel in ServerChannel.All)
            {
                bool enabled = channels.Contains(channel);
                report.Channels[channel.Id] = DescribeChannel(report, state, channel, enabled);
            }
            report.State = state;
        }

        private ChannelCacheReport DescribeChannel(SyncReport report, CacheState state, ServerChannel channel,
                                                   bool enabled)
        {
            var info = new ChannelCacheReport { Enabled = enabled };
            if (!enabled)
            {
                info.Message = "未启用缓存";
                return info;
            }

            ChannelCacheState cached = state.GetChannel(channel);
            if (cached == null || !cached.HasFiles)
            {
                info.Message = "尚未建立缓存";
                return info;
            }

            int missing;
            long ready = _cache.MeasureReadyBytes(channel, cached, out missing);
            long total = 0;
            foreach (CacheFileEntry entry in cached.Files)
            {
                total += entry.Size;
            }

            info.Version = cached.Version;
            info.ProductVersion = cached.ProductVersion;
            info.FileCount = cached.Files.Count;
            info.MissingCount = missing;
            info.TotalBytes = total;
            info.ReadyBytes = ready;
            info.Ready = missing == 0;
            info.DownloadFailed = report.DownloadFailed.Contains(channel.Id);
            info.Message = info.Ready
                ? cached.Files.Count + " 个文件 / " + PathUtil.FormatBytes(total)
                : "缺 " + missing + " 个文件";
            return info;
        }

        private static void SetDownloadFailed(SyncReport report, ServerChannel channel)
        {
            report.DownloadFailed.Add(channel.Id);
        }

        private static void Report(IProgress<SyncProgress> progress, string stage, string detail, double fraction,
                                   double bytesPerSecond = 0, bool showSpeed = false)
        {
            if (progress != null)
            {
                progress.Report(SyncProgress.Create(stage, detail, fraction, bytesPerSecond, showSpeed));
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 临时文件删不掉不影响结果。
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
                // 忽略。
            }
        }

        private sealed class DownloadItem
        {
            public ServerChannel Channel { get; set; }

            public CacheFileEntry Entry { get; set; }

            public string DirectoryUrl { get; set; }
        }

        public void Dispose()
        {
            _client.Dispose();
        }
    }
}
