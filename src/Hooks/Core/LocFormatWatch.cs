using System;
using System.Collections.Generic;
using System.Threading;
using MegaCrit.Sts2.Core.Localization;

namespace CharacterBosses.Core;

/// <summary>
/// **本地化格式化看门狗**（v0.2.1013，2026-11-30）。
///
/// 背景：2026-11-30 三次「卡死」（缩小甲虫 / 旧日雕像）现场用 `dotnet-stack` 抓到同一幕 ——
/// 主线程在 <c>NCard.UpdateVisuals → CardModel.GetDescriptionForPile → LocString.GetFormattedText
/// → LocManager.SmartFormat → SmartFormatter.Format → Parser.ParseFormat</c> 里**无限转**，
/// 同时我们自己的停摆看门狗也卡在同一处（写报告时要读本地化的名字），于是三次都没落下报告。
///
/// 这条看门狗只做一件事：在 <see cref="LocManager.SmartFormat"/> 的**前缀**里记下
/// 「刚刚在格式化哪个 LocString」（**只存对象引用，不做任何字符串操作**，所以对这条超热路径
/// 的额外开销是一次 Interlocked 递增 + 一次数组写）。
/// 卡死时主线程停在那条调用里 ⇒ 环形缓冲区里最新的一条（或最新几条重复）就是元凶。
/// 真正的字符串拼装在 <see cref="Describe"/> 里做，只有「写停摆报告」那一刻才会发生。
/// </summary>
internal static class LocFormatWatch
{
    private const int Capacity = 8;

    private static readonly object?[] Ring = new object?[Capacity];
    private static long _calls;
    private static int _slot;

    /// <summary>记录一次「正在格式化」。**必须保持廉价**：直接存引用，不拼字符串。</summary>
    internal static void Note(object? locString)
    {
        if (locString == null) return;
        try
        {
            Interlocked.Increment(ref _calls);
            int i = Interlocked.Increment(ref _slot);
            Ring[(uint)i % Capacity] = locString;
        }
        catch { /* 绝不影响原版格式化 */ }
    }

    /// <summary>给停摆报告用：把这些条目渲染成几行文字。</summary>
    internal static List<string> Describe()
    {
        var lines = new List<string>();
        long calls = -1;
        try { calls = Interlocked.Read(ref _calls); } catch { /* 忽略 */ }

        lines.Add($"SmartFormat 累计 {calls} 次；下面是环形缓冲区里的 {Capacity} 条（**卡死时最后一条最可疑**）");

        for (int k = 0; k < Capacity; k++)
        {
            object? o;
            try { o = Ring[k]; } catch { o = null; }
            if (o == null) continue;

            string text;
            try
            {
                if (o is LocString ls)
                    text = Safe(() => ls.LocTable) + ":" + Safe(() => ls.LocEntryKey);
                else
                    text = o.GetType().Name;
            }
            catch { text = "?"; }

            lines.Add($"#{k} {text}");
        }
        return lines;
    }

    private static string Safe(Func<string?> f)
    {
        try { return f() ?? "?"; } catch { return "?"; }
    }
}
