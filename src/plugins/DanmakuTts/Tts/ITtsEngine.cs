using System.Threading;
using System.Threading.Tasks;

namespace DanmakuTts.Tts
{
    public sealed class TtsOptions
    {
        /// <summary>音色标识（各引擎自己解释）</summary>
        public string Voice { get; set; } = "";

        /// <summary>音量 0~100</summary>
        public int Volume { get; set; } = 100;

        /// <summary>语速，-50 ~ +50，0 为正常</summary>
        public int Speed { get; set; }

        /// <summary>语调，-50 ~ +50，0 为正常</summary>
        public int Pitch { get; set; }
    }

    public sealed class TtsVoice
    {
        public string Id { get; set; } = "";
        public string Display { get; set; } = "";
        public string Note { get; set; } = "";

        public override string ToString() => Display ?? Id ?? "";
    }

    /// <summary>
    /// 语音合成引擎。每个实现负责「文本 → 音频文件路径」。
    /// </summary>
    public interface ITtsEngine
    {
        /// <summary>引擎标识</summary>
        string Id { get; }

        /// <summary>显示名称</summary>
        string Name { get; }

        /// <summary>是否可用（缺依赖、缺密钥等返回 false）</summary>
        bool IsAvailable { get; }

        /// <summary>不可用原因</summary>
        string UnavailableReason { get; }

        /// <summary>该引擎支持的音色</summary>
        TtsVoice[] GetVoices();

        /// <summary>
        /// 合成语音，返回音频文件完整路径。
        /// 调用方负责删除文件。
        /// </summary>
        Task<string> SynthesizeAsync(string text, TtsOptions options,
            string outputDir, CancellationToken ct);
    }
}
