using System;

namespace LiveHelper.PluginApi
{
    /// <summary>
    /// 轻量诊断：为 PluginApi 项目提供「记录被忽略的异常」的能力。
    ///
    /// 为什么不用 LiveHelper.Core.Log：
    ///   PluginApi 是被插件引用的独立项目，故意不依赖 Core
    ///   （插件只该依赖契约，不该依赖宿主实现）。
    ///
    /// 做法：这里只留一个回调，由主程序在启动时注入真正的写日志方法。
    ///   没注入时完全不做事 —— 零依赖、零开销。
    /// </summary>
    public static class ApiDiag
    {
        /// <summary>
        /// 日志回调，由宿主注入。
        /// 参数：(模块, 正在做什么, 异常)。
        /// </summary>
        public static Action<string, string, Exception> Sink { get; set; }

        /// <summary>
        /// 记录一个被忽略的异常。
        /// 宿主没注入回调时直接返回，不会影响插件运行。
        /// </summary>
        public static void Ignore(string module, string doing, Exception ex = null)
        {
            try
            {
                Sink?.Invoke(module, doing, ex);
            }
            catch
            {
                // 日志本身失败也不能影响业务
            }
        }
    }
}
