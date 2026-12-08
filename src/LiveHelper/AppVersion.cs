using System;
using System.Reflection;
using LiveHelper.Core;

namespace LiveHelper
{
    /// <summary>
    /// 程序版本号。
    ///
    /// 唯一来源是 csproj 里的 &lt;Version&gt;，这里只是读出来方便界面显示。
    /// 改版本号请改 LiveHelper.csproj，不要改这里。
    /// </summary>
    public static class AppVersion
    {
        /// <summary>如 "0.1.1"</summary>
        public static string Number { get; } = Read();

        /// <summary>带前缀，如 "v0.1.1"</summary>
        public static string Display => "v" + Number;

        /// <summary>窗口标题用，如 "LiveHelper 0.1.1"</summary>
        public static string Title => "LiveHelper " + Number;

        private static string Read()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();

                // 优先用 InformationalVersion（会被 SDK 填成 csproj 里的 Version）
                var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                if (info != null && !string.IsNullOrWhiteSpace(info.InformationalVersion))
                {
                    // 有些构建会带 "+<git sha>" 后缀，截掉
                    string v = info.InformationalVersion;
                    int plus = v.IndexOf('+');
                    if (plus > 0) v = v.Substring(0, plus);
                    return v.Trim();
                }

                var ver = asm.GetName().Version;
                if (ver != null)
                    return $"{ver.Major}.{ver.Minor}.{ver.Build}";
            }
            catch (Exception ex) { Log.Ignore("AppVersion", "忽略的异常", ex); }

            return "0.0.0";
        }
    }
}
