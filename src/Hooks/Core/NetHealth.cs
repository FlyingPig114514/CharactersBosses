using System;
using System.Collections.Generic;

namespace CharacterBosses.Core;

/// <summary>
/// **联机网络健康**的轻量记录（用户 2026-12-01 第二次不同步报告）。
///
/// 为什么需要：这两份报告里的「不同步」其实跟着**掉线**走 ——
/// 房主 trace 在 21:22:55 / 21:23:21 各出现一次
/// `InvalidOperationException: Could not find connection for peer P#79ae15!`
/// （`SteamHost.SendMessageTo`），而两端在 21:24:01/02 才报不同步。
/// 也就是说：某个玩家的连接先没了，房主还在往前推，两端血量/牌堆就对不上了。
///
/// 这种不同步**不是规则 bug**，但报告里看不出来 ⇒ 这里把「peer 连接丢失」记一笔，
/// 并让 `DivergenceStateProbe` 把它打进不同步摘要里。以后再收到报告，
/// 一眼就能分清「我们算错了」还是「有人掉线了」。
/// </summary>
internal static class NetHealth
{
    private sealed class Note
    {
        public int Count;
        public string LastAt = string.Empty;
    }

    private static readonly Dictionary<string, Note> Peers = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    /// <summary>
    /// 从一条异常/日志文本里认出「某个 peer 的连接丢失了」，记一笔。
    /// 认得的是原版那条：`Could not find connection for peer P#xxxxxx!`。
    /// </summary>
    internal static void Observe(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            const string marker = "connection for peer ";
            int at = text.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return;

            int start = at + marker.Length;
            int end = text.IndexOf('!', start);
            if (end <= start) end = Math.Min(text.Length, start + 16);
            string peer = text.Substring(start, end - start).Trim();
            if (peer.Length == 0) return;

            lock (Gate)
            {
                if (!Peers.TryGetValue(peer, out var note))
                {
                    note = new Note();
                    Peers[peer] = note;
                }
                note.Count++;
                note.LastAt = DateTime.Now.ToString("HH:mm:ss");
            }
        }
        catch { /* 诊断绝不影响游戏 */ }
    }

    /// <summary>给不同步摘要用的一行（没有记录就返回 null）。</summary>
    internal static string? Describe()
    {
        try
        {
            lock (Gate)
            {
                if (Peers.Count == 0) return null;
                var parts = new List<string>();
                foreach (var kv in Peers)
                    parts.Add($"{kv.Key}×{kv.Value.Count}(最近 {kv.Value.LastAt})");
                return "网络：观察到 peer 连接丢失 —— " + string.Join("，", parts) +
                       "（若这行非空，本次不同步大概率是**掉线**造成的，不是规则分叉）";
            }
        }
        catch { return null; }
    }
}
