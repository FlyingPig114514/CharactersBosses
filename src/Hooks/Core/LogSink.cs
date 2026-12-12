using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace CharacterBosses.Core;

/// <summary>
/// **异步批量日志落盘**（v0.2.1215）。
///
/// ## 为什么要改
/// 原来是 <c>File.AppendAllText</c> —— **每写一行就开→写→关文件**，同步跑在调用线程上
/// （游戏主线程）。本机实测：对着一份 10.89 MB 的 <c>mod_log.txt</c>，单次 append **0.264 ms**。
/// 而实测日志峰值到过 **493 行/秒**（统计自真实 mod_log）⇒ 那一秒主线程被 I/O 吞掉约 **130 ms**，
/// 直接表现就是「出牌/回合切换时顿一下」，配置差的机器（机械盘 + 杀毒实时扫描）会放大到秒级。
/// 历史记录：一局 3h40m 写出 203,646 行 / 27.8 MB。
///
/// ## 现在的行为
/// · 调用方**只入队**（O(1)，不碰磁盘），行格式与时间戳仍在**调用时刻**生成 ⇒ 日志内容一字不差；
/// · 后台线程每 250 ms 把整批攒好的行**一次性写完**（一次 open→写→close），
///   开文件次数从「每行一次」降到「每秒最多 4 次」—— 这才是提速的来源；
/// · 句柄用完即关 ⇒ **游戏运行时日志文件仍可被任何工具读取/复制**（与旧实现一致）；
/// · 队列积压到 20000 行（说明磁盘卡住了）⇒ **调用线程当场排空**，宁可慢一下也不让内存/日志失控；
/// · 文件超过 5 MB 就轮转到 <c>mod_log.1.txt</c>（旧的直接覆盖），不再出现 32 MB 的巨型日志；
/// · 进程退出时补一次收尾；
/// · **任何异常都吞掉** —— 日志永远不许影响游戏。
///
/// ## 与旧实现的兼容性
/// · 路径与行格式完全不变（<c>[HH:mm:ss] 消息\n</c>、UTF-8 无 BOM），配置页的「一键导出日志」照样能读；
/// · 文件用 <c>FileShare.ReadWrite</c> 打开且**每次写完就关**，外部工具在游戏运行时读取不受影响。
/// </summary>
internal static class LogSink
{
    /// <summary>超过这个大小就轮转（5 MB）。</summary>
    private const long RotateBytes = 5L * 1024 * 1024;

    /// <summary>后台刷盘间隔（毫秒）。</summary>
    private const int FlushIntervalMs = 250;

    /// <summary>队列上限：到这个数就在调用线程里当场排空（兜住「磁盘卡死」）。</summary>
    private const int MaxQueued = 20000;

    private static readonly object QueueGate = new object();
    private static readonly object WriteGate = new object();
    private static readonly Queue<string> Queue = new Queue<string>(8192);

    private static Thread? _worker;
    private static string? _path;
    private static bool _exitHooked;

    /// <summary>日志文件路径（懒算，避免静态初始化期碰 IO）。</summary>
    internal static string LogPath
    {
        get
        {
            if (_path != null) return _path;
            try
            {
                _path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SlayTheSpire2", "logs", "mod_log.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            }
            catch
            {
                _path = string.Empty;
            }
            return _path;
        }
    }

    /// <summary>入队一行（调用方已经拼好时间戳前缀）。永不抛异常。</summary>
    internal static void Write(string line)
    {
        try
        {
            if (string.IsNullOrEmpty(LogPath)) return;

            EnsureWorker();

            bool overflow = false;
            lock (QueueGate)
            {
                Queue.Enqueue(line);
                if (Queue.Count >= MaxQueued) overflow = true;
            }

            // 积压过多（磁盘异常）⇒ 在调用线程里排空一次，避免无界增长
            if (overflow) DrainOnce();
        }
        catch
        {
            /* 日志绝不影响游戏 */
        }
    }

    /// <summary>把队列里的内容立刻写完（退出时用；外部一般不需要调）。</summary>
    internal static void FlushNow()
    {
        try { DrainOnce(); } catch { /* 忽略 */ }
    }

    private static void EnsureWorker()
    {
        if (_worker != null) return;

        lock (QueueGate)
        {
            if (_worker != null) return;

            if (!_exitHooked)
            {
                _exitHooked = true;
                try { AppDomain.CurrentDomain.ProcessExit += (_, _) => FlushNow(); } catch { /* 忽略 */ }
            }

            var t = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "CharBoss-LogSink",
            };
            _worker = t;
            try { t.Start(); } catch { _worker = null; }
        }
    }

    private static void WorkerLoop()
    {
        while (true)
        {
            try { Thread.Sleep(FlushIntervalMs); } catch { return; }
            DrainOnce();
        }
    }

    /// <summary>把队列搬空并整批写盘。可被多个线程同时调用（写盘段落串行化）。</summary>
    private static void DrainOnce()
    {
        string payload;
        lock (QueueGate)
        {
            if (Queue.Count == 0) return;
            var sb = new StringBuilder(Queue.Count * 96);
            while (Queue.Count > 0) sb.Append(Queue.Dequeue()).Append('\n');
            payload = sb.ToString();
        }

        lock (WriteGate)
        {
            var path = LogPath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(payload);
                // 一次 open→写→close：批量才是提速来源，句柄常驻反而会挡住外部工具读取
                using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write,
                                               FileShare.ReadWrite, 64 * 1024))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(false);
                }
                RotateIfNeeded(path);
            }
            catch
            {
                /* 写不进去就丢这一批，下次照常重试 */
            }
        }
    }

    private static void RotateIfNeeded(string path)
    {
        try
        {
            if (new FileInfo(path).Length < RotateBytes) return;

            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return;
            var old = Path.Combine(dir, "mod_log.1.txt");
            try { if (File.Exists(old)) File.Delete(old); } catch { /* 被占用就算了 */ }
            try { File.Move(path, old); } catch { /* 挪不动就继续追加 */ }
        }
        catch
        {
            /* 轮转失败不影响写日志 */
        }
    }
}
