using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DanmakuTts.Tts
{
    /// <summary>
    /// Windows 本地语音包（SAPI）。
    ///
    /// ⚠ 用 COM 的 SAPI.SpVoice，不用 System.Speech。
    ///
    /// 原因：System.Speech 在插件自己的 AssemblyLoadContext 里初始化时
    /// 会报「Speech is not supported on this platform」——
    /// 它是靠运行时探测来判断平台的，插件是独立加载上下文，探测失败。
    /// 而 SAPI COM 接口是系统级的，任何进程都能用，不受加载上下文影响。
    ///
    /// 好处：
    ///   - 完全离线，不依赖任何网络接口
    ///   - 用户只要装了中文语音包就能用（Win10/11 自带「慧慧」）
    ///   - 不花第三方接口的额度，也不会因为接口挂掉而失效
    /// </summary>
    public sealed class SapiEngine : ITtsEngine
    {
        public string Id => "sapi";
        public string Name => "Windows 本地语音";

        private string _reason;
        private bool? _available;

        // ── COM 互操作 ────────────────────────

        [ComImport, Guid("6C44DF74-72B9-4992-A1EC-EF996E0422D4"),
         InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface ISpVoice
        {
            [DispId(1)] void SetOutput(object pUnkOutput, bool fAllowAudioVisualData);
            [DispId(2)] void SetVoice(ISpObjectToken pToken);
            [DispId(3)] void SetRate(int rateAdjust);
            [DispId(4)] void SetVolume(ushort usVolume);
            [DispId(9)] void WaitUntilDone(uint msTimeout);
            [DispId(10)] void Speak(string text, uint dwFlags, out uint pdwStreamNumber);
            [DispId(13)] void GetVoices(out ISpObjectTokenEnum pEnum);
        }

        [ComImport, Guid("14056581-E16C-11D2-BB90-00C04F8EE6C0"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpObjectToken
        {
            // 用 IDispatch 动态调用，这里不需要显式声明方法
        }

        [ComImport, Guid("06B64F9E-7FDA-11D2-B4F2-00C04F79EFBC"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpObjectTokenEnum
        {
            // 通过反射/动态方式调用
        }

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(
            ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private static readonly Guid CLSID_SpVoice =
            new Guid("96749377-3391-11D2-9EE3-00C04F79498E");

        /// <summary>
        /// 用动态方式创建 SAPI 语音对象（走 IDispatch，避免定义整套 COM 接口）。
        /// </summary>
        private static dynamic CreateVoice()
        {
            Type t = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (t == null) throw new InvalidOperationException("系统没有 SAPI 语音组件");
            return Activator.CreateInstance(t);
        }

        // ── 可用性 ────────────────────────────

        public bool IsAvailable
        {
            get
            {
                if (_available.HasValue) return _available.Value;

                try
                {
                    dynamic voice = CreateVoice();
                    var tokens = voice.GetVoices();

                    int count = tokens.Count;
                    if (count == 0)
                    {
                        _available = false;
                        _reason = "系统里没有安装任何语音包。\n\n" +
                                  "安装方法：设置 → 时间和语言 → 语言和区域 → " +
                                  "中文(简体) → 语言选项 → 语音 → 安装语音包";
                        return false;
                    }

                    // ⚠ 必须有中文语音。
                    //   只有英文语音时念中文弹幕会读不出来，
                    //   别人会以为是软件坏了 —— 所以直接判不可用并说清原因。
                    bool hasChinese = false;
                    for (int i = 0; i < count; i++)
                    {
                        string desc = SafeDescription(tokens.Item(i));
                        if (desc.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("中文", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("Huihui", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("Kangkang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("Yaoyao", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            hasChinese = true;
                            break;
                        }
                    }

                    if (!hasChinese)
                    {
                        _available = false;
                        _reason = "系统里没有中文语音包（只有英文的）。\n\n" +
                                  "中文弹幕用英文语音念不出来。\n" +
                                  "安装方法：设置 → 时间和语言 → 语言和区域 → " +
                                  "中文(简体) → 语言选项 → 语音 → 安装语音包\n\n" +
                                  "装好后回到这里点「刷新」即可。";
                        return false;
                    }

                    _available = true;
                }
                catch (Exception ex)
                {
                    _available = false;
                    _reason = "检测语音包失败：" + ex.Message;
                }

                return _available.Value;
            }
        }

        public string UnavailableReason => _reason ?? "";

        /// <summary>取语音描述（COM 调用，包一层防崩）</summary>
        private static string SafeDescription(dynamic token)
        {
            try { return (string)token.GetDescription(); }
            catch { return ""; }
        }

        // ── 音色列表 ──────────────────────────

        public TtsVoice[] GetVoices()
        {
            var list = new List<TtsVoice>();

            try
            {
                dynamic voice = CreateVoice();
                var tokens = voice.GetVoices();
                int count = tokens.Count;

                for (int i = 0; i < count; i++)
                {
                    dynamic tok = tokens.Item(i);
                    string desc = SafeDescription(tok);

                    // 描述形如：Microsoft Huihui Desktop - Chinese (Simplified)
                    bool zh = desc.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0
                           || desc.IndexOf("中文", StringComparison.Ordinal) >= 0
                           || desc.IndexOf("Huihui", StringComparison.OrdinalIgnoreCase) >= 0
                           || desc.IndexOf("Kangkang", StringComparison.OrdinalIgnoreCase) >= 0
                           || desc.IndexOf("Yaoyao", StringComparison.OrdinalIgnoreCase) >= 0;

                    list.Add(new TtsVoice
                    {
                        Id = desc,
                        Display = (zh ? "★ " : "") + desc,
                        Note = zh ? "离线 · 中文" : "离线 · 非中文"
                    });
                }
            }
            catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("DanmakuTts", "忽略的异常", ex); }

            // 中文的排前面
            return list.OrderByDescending(v => v.Display.StartsWith("★")).ToArray();
        }

        // ── 合成 ──────────────────────────────

        public Task<string> SynthesizeAsync(string text, TtsOptions options,
            string outputDir, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(outputDir);

                string file = Path.Combine(outputDir,
                    "sapi_" + Guid.NewGuid().ToString("N") + ".wav");

                dynamic voice = CreateVoice();

                // 选音色：用户指定的优先，否则挑中文的
                dynamic chosen = null;
                var tokens = voice.GetVoices();
                int count = tokens.Count;

                if (!string.IsNullOrEmpty(options.Voice))
                {
                    for (int i = 0; i < count; i++)
                    {
                        dynamic tok = tokens.Item(i);
                        if (SafeDescription(tok) == options.Voice) { chosen = tok; break; }
                    }
                }

                if (chosen == null)
                {
                    // 没指定 / 找不到 → 挑第一个中文语音
                    for (int i = 0; i < count; i++)
                    {
                        dynamic tok = tokens.Item(i);
                        string desc = SafeDescription(tok);
                        if (desc.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("中文", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("Huihui", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            chosen = tok;
                            break;
                        }
                    }
                }

                if (chosen == null && count > 0)
                    chosen = tokens.Item(0);

                if (chosen != null)
                {
                    try { voice.Voice = chosen; }
                    catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("Tts", "设置语音音色", ex); }
                }

                // 语速：SAPI 是 -10 ~ 10，我们传入 -50~50
                try { voice.Rate = Math.Clamp(options.Speed / 5, -10, 10); }
                catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("Tts", "设置语速", ex); }

                // 音量：SAPI 是 0~100
                try { voice.Volume = Math.Clamp(options.Volume, 0, 100); }
                catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("Tts", "设置音量", ex); }

                // 输出到文件而不是声卡
                dynamic stream = Activator.CreateInstance(
                    Type.GetTypeFromProgID("SAPI.SpFileStream"));

                // SSFMCreateForWrite = 3
                stream.Open(file, 3, false);
                voice.AudioOutputStream = stream;

                // SVSFlagsAsync = 1，这里要同步，所以用 0
                voice.Speak(text, 0);

                voice.WaitUntilDone(20000);

                try { stream.Close(); } catch { }

                if (!File.Exists(file) || new FileInfo(file).Length < 100)
                    throw new InvalidOperationException("语音合成没有产生有效文件");

                return file;
            }, ct);
        }
    }
}
