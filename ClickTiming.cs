using System;

namespace RapidTap
{
    /// <summary>点击间隔输入框当前选中的时间单位。</summary>
    internal enum IntervalUnit
    {
        Milliseconds,
        Seconds
    }

    /// <summary>
    /// 连点的时序换算，全部是纯函数，不依赖窗体、线程和任何 Win32 调用，
    /// 因此可以被单元测试完整覆盖（见 tests/RapidTap.Tests/ClickTimingTests.cs）。
    /// </summary>
    internal static class ClickTiming
    {
        /// <summary>
        /// 间隔下限。界面上间隔与速度都按整数显示，1ms 就是整数能表达的最小一档；
        /// 再小下去 SendInput 本身的开销就成了瓶颈，调它也没有意义。
        /// </summary>
        public const decimal MinIntervalMs = 1m;

        /// <summary>
        /// 间隔上限，1 小时（3600 秒）一次。
        /// 换算成 0.1ms 整数后是 36,000,000，远小于 int.MaxValue。
        /// </summary>
        public const decimal MaxIntervalMs = 3_600_000m;

        public const decimal MsPerSecond = 1000m;

        public const decimal MinIntervalSeconds = 1m;

        public const decimal MaxIntervalSeconds = MaxIntervalMs / MsPerSecond;

        /// <summary>
        /// 界面上毫秒与速度数字框点一下上下箭头走的步数。1 这种步长要按半天才看得出差别，
        /// 5 一档正好：10ms 按一下就是 15ms。
        /// </summary>
        public const decimal AdjustStep = 5m;

        /// <summary>秒单位下上下箭头每次走 1 秒。</summary>
        public const decimal SecondsAdjustStep = 1m;

        /// <summary>
        /// 低于这个间隔就不能用 Thread.Sleep：即使开了 timeBeginPeriod(1)，
        /// 操作系统的调度粒度也只能到约 1ms，误差会把设定值整个淹没。
        /// </summary>
        public const double SpinWaitThresholdMs = 2.0;

        /// <summary>
        /// 速度输入框下限固定为 1 次/秒（对应 1000ms）。
        /// 间隔超过 1 秒时每秒点击次数不足 1 次，不能再按整数反算间隔（否则会除零）。
        /// </summary>
        public const decimal MinCps = 1m;

        public static decimal MaxCps => Math.Round(MsPerSecond / MinIntervalMs, 0, MidpointRounding.AwayFromZero);

        /// <summary>
        /// 间隔以 0.1ms 为单位存成整数在线程间传递。
        /// 用 int 是为了能安全地 volatile 读写——double 不支持 volatile，
        /// decimal 更是 16 字节、连原子读写都保证不了。
        /// </summary>
        public static int ToTenths(decimal intervalMs)
        {
            return (int)Math.Round(ClampInterval(intervalMs) * 10m, MidpointRounding.AwayFromZero);
        }

        public static decimal FromTenths(int tenths)
        {
            return tenths / 10m;
        }

        public static decimal ClampInterval(decimal intervalMs)
        {
            if (intervalMs < MinIntervalMs)
            {
                return MinIntervalMs;
            }

            return intervalMs > MaxIntervalMs ? MaxIntervalMs : intervalMs;
        }

        public static decimal ClampCps(decimal cps)
        {
            if (cps < MinCps)
            {
                return MinCps;
            }

            return cps > MaxCps ? MaxCps : cps;
        }

        /// <summary>
        /// 把任意来源的间隔（旧配置文件里可能存着 7.5）归整成界面能显示的整数毫秒。
        /// 凡是要写回输入框的值都先过这一道，否则控件显示的是四舍五入后的整数、
        /// 内部却还留着小数，存回配置时又原样写出去，对不上。
        /// </summary>
        public static decimal RoundInterval(decimal intervalMs)
        {
            return ClampInterval(Math.Round(intervalMs, 0, MidpointRounding.AwayFromZero));
        }

        /// <summary>同 <see cref="RoundInterval"/>，把速度归整成界面能显示的整数。</summary>
        public static decimal RoundCps(decimal cps)
        {
            return ClampCps(Math.Round(cps, 0, MidpointRounding.AwayFromZero));
        }

        /// <summary>间隔（毫秒）换算成每秒点击次数，取整到个位与界面输入框一致。</summary>
        public static decimal IntervalToCps(decimal intervalMs)
        {
            decimal clamped = ClampInterval(intervalMs);
            return ClampCps(Math.Round(1000m / clamped, 0, MidpointRounding.AwayFromZero));
        }

        /// <summary>每秒点击次数换算回间隔（毫秒），同样取整到个位。</summary>
        public static decimal CpsToInterval(decimal cps)
        {
            decimal clamped = ClampCps(cps);
            return ClampInterval(Math.Round(1000m / clamped, 0, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// 该用忙等还是 Thread.Sleep。抽成独立判断是为了能直接断言边界，
        /// 而不必真的去睡一觉再测量耗时（那种测试既慢又不稳定）。
        /// </summary>
        public static bool UsesSpinWait(double intervalMs)
        {
            return intervalMs > 0 && intervalMs < SpinWaitThresholdMs;
        }

        /// <summary>当前间隔是否还能对应至少 1 次/秒的整数速度。</summary>
        public static bool HasIntegerCps(decimal intervalMs)
        {
            return ClampInterval(intervalMs) <= MsPerSecond;
        }

        public static decimal ClampSeconds(decimal seconds)
        {
            if (seconds < MinIntervalSeconds)
            {
                return MinIntervalSeconds;
            }

            return seconds > MaxIntervalSeconds ? MaxIntervalSeconds : seconds;
        }

        /// <summary>按当前单位把输入框数值四舍五入为整数并夹回合法范围。</summary>
        public static decimal RoundIntervalForUnit(decimal value, IntervalUnit unit)
        {
            decimal rounded = Math.Round(value, 0, MidpointRounding.AwayFromZero);
            return unit == IntervalUnit.Seconds ? ClampSeconds(rounded) : ClampInterval(rounded);
        }

        /// <summary>把指定单位的界面数值换算成毫秒。</summary>
        public static decimal ToIntervalMs(decimal displayValue, IntervalUnit unit)
        {
            decimal rounded = RoundIntervalForUnit(displayValue, unit);
            return unit == IntervalUnit.Seconds
                ? RoundInterval(rounded * MsPerSecond)
                : rounded;
        }

        /// <summary>把毫秒间隔换算成指定单位下可显示的整数。</summary>
        public static decimal FromIntervalMs(decimal intervalMs, IntervalUnit unit)
        {
            decimal clamped = ClampInterval(intervalMs);
            return unit == IntervalUnit.Seconds
                ? ClampSeconds(Math.Round(clamped / MsPerSecond, 0, MidpointRounding.AwayFromZero))
                : RoundInterval(clamped);
        }

        /// <summary>
        /// 打开程序时为已保存的毫秒间隔挑选更直观的显示单位：
        /// 大于 1 秒且恰好是整秒时用“秒”，其余（如 15ms、1000ms、1500ms）保留“毫秒”避免丢失精度。
        /// </summary>
        public static IntervalUnit PreferredUnitFor(decimal intervalMs)
        {
            decimal rounded = RoundInterval(intervalMs);
            return rounded > MsPerSecond && rounded % MsPerSecond == 0m
                ? IntervalUnit.Seconds
                : IntervalUnit.Milliseconds;
        }

        /// <summary>格式化连点进行中的状态栏读数；慢速模式改显示累计次数以避免 0/5 抖动。</summary>
        public static string FormatRunningReadout(decimal intervalMs, double measuredCps, long totalClicks)
        {
            return HasIntegerCps(intervalMs)
                ? $"速度：{measuredCps:0} 次/秒"
                : $"已点：{totalClicks} 次";
        }

        /// <summary>格式化空闲/刚启动时的状态栏读数。</summary>
        public static string FormatIdleReadout(decimal intervalMs)
        {
            return HasIntegerCps(intervalMs) ? "速度：0 次/秒" : "已点：0 次";
        }

        /// <summary>由采样窗口内的点击增量算出每秒点击次数。</summary>
        public static double ComputeCps(long delta, double seconds)
        {
            if (seconds <= 0 || delta <= 0)
            {
                return 0;
            }

            return delta / seconds;
        }
    }
}
