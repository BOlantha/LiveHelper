using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Viewers
{
public sealed class ViewerRow : INotifyPropertyChanged
{
    private string _name = "";

    private string _medalText = "";

    private string _scoreText = "";

    private string _rankText = "";

    private ImageSource _avatar;

    private string _faceUrl = "";

    private string _medal = "";

    private int _medalLevel;

    private int _guardLevel;

    /// <summary>财富等级（B 站用户等级），0 = 未知</summary>
    private int _wealthLevel;

    private int _medalColor;

    private int _medalColorStart;

    private int _medalColorEnd;

    private int _medalBorder;

    private static readonly Dictionary<string, ImageSource> AvatarCache = new Dictionary<string, ImageSource>();

    private static readonly HttpClient Http = CreateHttp();

    private Dispatcher _dispatcher;

    private Func<long, Task<string>> _faceResolver;

    private bool _faceRequested;

    public long Uid { get; set; }

    public string Name
    {
        get
        {
            return _name;
        }
        private set
        {
            _name = value;
            Raise("Name");
        }
    }

    public string MedalText
    {
        get
        {
            return _medalText;
        }
        private set
        {
            _medalText = value;
            Raise("MedalText");
        }
    }

    public string ScoreText
    {
        get
        {
            return _scoreText;
        }
        private set
        {
            _scoreText = value;
            Raise("ScoreText");
        }
    }

    public string RankText
    {
        get
        {
            return _rankText;
        }
        private set
        {
            _rankText = value;
            Raise("RankText");
        }
    }

    public ImageSource Avatar
    {
        get
        {
            return _avatar;
        }
        set
        {
            _avatar = value;
            Raise("Avatar");
            Raise("AvatarBrush");
        }
    }

    public long Score { get; private set; }

    public int Rank { get; private set; }

    public DateTime LastSeen { get; private set; } = DateTime.Now;


    public string FaceUrl => _faceUrl;

    public string MedalName => _medal;

    public int MedalLevel => _medalLevel;

    public int GuardLevel => _guardLevel;

    /// <summary>用户等级（B 站「财富等级」）</summary>
    public int WealthLevel => _wealthLevel;

    /// <summary>显示用的等级文本，0 级不显示</summary>
    public string LevelText => _wealthLevel > 0 ? $"Lv{_wealthLevel}" : "";

    /// <summary>等级文本是否可见（有等级才占位）</summary>
    public System.Windows.Visibility LevelVisibility
        => _wealthLevel > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public Brush MedalBackground
    {
        get
        {
            var (offset, topDelta) = MedalGradientColors();
            return new LinearGradientBrush(Color.FromRgb((byte)(offset >> 16), (byte)((uint)(offset >> 8) & 0xFFu), (byte)((uint)offset & 0xFFu)), Color.FromRgb((byte)(topDelta >> 16), (byte)((uint)(topDelta >> 8) & 0xFFu), (byte)((uint)topDelta & 0xFFu)), new Point(0.0, 0.0), new Point(1.0, 0.0));
        }
    }

    public Brush MedalBorder
    {
        get
        {
            int offset = _medalBorder;
            if (offset == 0)
            {
                offset = _medalColor;
            }
            if (offset == 0)
            {
                return Brushes.Transparent;
            }
            return new SolidColorBrush(Color.FromRgb((byte)(offset >> 16), (byte)((uint)(offset >> 8) & 0xFFu), (byte)((uint)offset & 0xFFu)));
        }
    }

    public string MedalBadgeText
    {
        get
        {
            if (!string.IsNullOrEmpty(_medal))
            {
                return $"{_medal} {_medalLevel}";
            }
            return "";
        }
    }

    public bool HasMedal
    {
        get
        {
            if (!string.IsNullOrEmpty(_medal))
            {
                return _medalLevel > 0;
            }
            return false;
        }
    }

    /// <summary>
    /// 粉丝牌是否可见（直接给 XAML 绑定用）。
    ///
    /// 用 Visibility 而不是 bool + 转换器，是因为模板现在由 XAML 字符串构造，
    /// 引用不到代码里的转换器实例 —— 与其往资源里塞对象，不如直接在模型上暴露。
    /// </summary>
    /// <summary>
    /// 头像画刷（给 Ellipse.Fill 用）。
    ///
    /// 为什么要这个而不是直接绑 Avatar：
    ///   Avatar 是 ImageSource，Ellipse.Fill 要的是 Brush。
    ///   以前用 AvatarToBrushConverter 转换，但模板改成 XAML 字符串后
    ///   引用不到代码里的转换器实例 —— 干脆在这里算好，模板直接绑。
    /// </summary>
    public System.Windows.Media.Brush AvatarBrush
    {
        get
        {
            var src = Avatar;
            if (src == null) return null;

            var brush = new System.Windows.Media.ImageBrush(src)
            {
                Stretch = System.Windows.Media.Stretch.UniformToFill
            };
            brush.Freeze();
            return brush;
        }
    }

    public System.Windows.Visibility MedalVisibility
        => HasMedal ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public event PropertyChangedEventHandler PropertyChanged;

    private (int start, int end) MedalGradientColors()
    {
        int offset = ((_medalColorStart != 0) ? _medalColorStart : _medalColor);
        int topDelta = ((_medalColorEnd != 0) ? _medalColorEnd : _medalColor);
        if (offset == 0)
        {
            offset = 8947882;
        }
        if (topDelta == 0)
        {
            topDelta = offset;
        }
        if (offset == topDelta)
        {
            topDelta = Lighten(offset, 0.25);
        }
        return (start: offset, end: topDelta);
    }

    private static int Lighten(int rgb, double amount)
    {
        int offset = (rgb >> 16) & 0xFF;
        int topDelta = (rgb >> 8) & 0xFF;
        int rectRight = rgb & 0xFF;
        offset = (int)Math.Min(255.0, (double)offset + (double)(255 - offset) * amount);
        topDelta = (int)Math.Min(255.0, (double)topDelta + (double)(255 - topDelta) * amount);
        rectRight = (int)Math.Min(255.0, (double)rectRight + (double)(255 - rectRight) * amount);
        return (offset << 16) | (topDelta << 8) | rectRight;
    }

    private void UpdateMedal(int color, int colorStart, int colorEnd, int border)
    {
        if (_medalColor != color || _medalColorStart != colorStart || _medalColorEnd != colorEnd || _medalBorder != border)
        {
            _medalColor = color;
            _medalColorStart = colorStart;
            _medalColorEnd = colorEnd;
            _medalBorder = border;
            Raise("MedalBackground");
            Raise("MedalBorder");
            Raise("MedalBadgeText");
            Raise("HasMedal");
            Raise("MedalVisibility");
        }
    }

    public void Apply(string name, string face, string medalName, int medalLevel, int guardLevel, long? score, int medalColor = 0, int medalColorStart = 0, int medalColorEnd = 0, int medalBorder = 0, int wealthLevel = 0)
    {
        LastSeen = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(name))
        {
            Name = name;
        }
        if (!string.IsNullOrWhiteSpace(medalName))
        {
            _medal = medalName;
            _medalLevel = medalLevel;
        }
        if (guardLevel >= 1 && guardLevel <= 3)
        {
            _guardLevel = guardLevel;
        }

        if (wealthLevel != _wealthLevel)
        {
            _wealthLevel = wealthLevel;
            Raise("WealthLevel");
            Raise("LevelText");
            Raise("LevelVisibility");
        }
        UpdateMedal(medalColor, medalColorStart, medalColorEnd, medalBorder);
        Score = score.GetValueOrDefault();
        ScoreText = Score.ToString("N0");
        UpdateMedal();
        UpdateRank();
        if (!string.IsNullOrEmpty(face) && face != _faceUrl)
        {
            _faceUrl = face;
            LoadAvatar(face);
        }
        else if (string.IsNullOrEmpty(_faceUrl))
        {
            RequestFaceByUid();
        }
    }

    public void Restore(string name, string face, string medal, int medalLevel, int guardLevel, long score, DateTime lastSeen)
    {
        _name = name ?? "";
        _faceUrl = face ?? "";
        _medal = medal ?? "";
        _medalLevel = medalLevel;
        _guardLevel = guardLevel;
        Score = score;
        ScoreText = Score.ToString("N0");
        LastSeen = lastSeen;
        UpdateMedal();
        UpdateRank();
        if (!string.IsNullOrEmpty(_faceUrl))
        {
            LoadAvatar(_faceUrl);
        }
        else
        {
            RequestFaceByUid();
        }
    }

    private void UpdateMedal()
    {
        List<string> list = new List<string>();
        if (_guardLevel > 0)
        {
            List<string> list2 = list;
            list2.Add(_guardLevel switch
            {
                1 => "总督", 
                2 => "提督", 
                3 => "舰长", 
                _ => "", 
            });
        }
        if (!string.IsNullOrEmpty(_medal))
        {
            list.Add($"{_medal} {_medalLevel}");
        }
        MedalText = string.Join("  ", list.Where((string p) => !string.IsNullOrEmpty(p)));
    }

    private void UpdateRank()
    {
    }

    public void SetRank(int rank)
    {
        Rank = rank;
        RankText = ((rank > 0) ? rank.ToString() : "-");
    }

    private void LoadAvatar(string url)
    {
        ImageSource cached = null;
        lock (AvatarCache)
        {
            AvatarCache.TryGetValue(url, out cached);
        }
        if (cached != null)
        {
            // 缓存命中也要回 UI 线程赋值：RequestFaceByUid 会在 Task.Run 里调这里
            Dispatcher d0 = _dispatcher;
            if (d0 != null && !d0.CheckAccess())
                d0.BeginInvoke(new Action(() => Avatar = cached));
            else
                Avatar = cached;
            return;
        }
        ViewerRow self = this;
        Task.Run(delegate
        {
            try
            {
                byte[] array = DownloadBytes(url);
                if (array != null && array.Length != 0)
                {
                    BitmapImage bmp = new BitmapImage();
                    using (MemoryStream streamSource = new MemoryStream(array))
                    {
                        bmp.BeginInit();
                        bmp.StreamSource = streamSource;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 56;
                        bmp.EndInit();
                    }
                    ((Freezable)bmp).Freeze();
                    lock (AvatarCache)
                    {
                        if (AvatarCache.Count > 400)
                        {
                            AvatarCache.Clear();
                        }
                        AvatarCache[url] = bmp;
                    }
                    Dispatcher dispatcher = self._dispatcher;
                    if (dispatcher != null)
                    {
                        dispatcher.Invoke<ImageSource>((Func<ImageSource>)(() => self.Avatar = bmp));
                    }
                }
            }
            catch
            {
            }
        });
    }

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            ConnectTimeout = TimeSpan.FromSeconds(5)
        };
        HttpClient httpClient = new HttpClient(handler);
        httpClient.Timeout = TimeSpan.FromSeconds(10.0);
        httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36");
        httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://live.bilibili.com/");
        return httpClient;
    }

    private static readonly string DiskCacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LiveHelper", "plugins", "Viewers", "avatar_cache");
    private static int _diskCacheWrites;

    private static string GetCachePath(string url)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url));
        return Path.Combine(DiskCacheDir, Convert.ToHexString(hash, 0, 8) + ".img");
    }

    private static void TrimDiskCacheIfNeeded()
    {
        if (System.Threading.Interlocked.Increment(ref _diskCacheWrites) % 30 != 0) return;
        try
        {
            if (!Directory.Exists(DiskCacheDir)) return;
            var files = new DirectoryInfo(DiskCacheDir).GetFiles("*.img");
            if (files.Length <= 300) return;
            Array.Sort(files, (a, b) => a.LastAccessTimeUtc.CompareTo(b.LastAccessTimeUtc));
            int remove = files.Length - 240;
            for (int i = 0; i < remove; i++)
                try { files[i].Delete(); } catch { }
        }
        catch { }
    }

    private static byte[] DownloadBytes(string url)
    {
        // 先查轻量本地磁盘缓存（上限 300 个文件，老观众秒出头像、不怕 CDN 抖动）
        string cachePath = null;
        try
        {
            cachePath = GetCachePath(url);
            if (File.Exists(cachePath))
            {
                var info = new FileInfo(cachePath);
                if (info.Length > 0 && (DateTime.UtcNow - info.LastWriteTimeUtc).TotalDays < 14)
                    return File.ReadAllBytes(cachePath);
            }
        }
        catch { }

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
                using HttpResponseMessage httpResponseMessage = Http.Send(request, HttpCompletionOption.ResponseHeadersRead);
                if (!httpResponseMessage.IsSuccessStatusCode)
                {
                    if (attempt < 3 && (int)httpResponseMessage.StatusCode >= 500)
                    {
                        System.Threading.Thread.Sleep(attempt * 350);
                        continue;
                    }
                    return null;
                }
                using Stream stream = httpResponseMessage.Content.ReadAsStream();
                using MemoryStream memoryStream = new MemoryStream();
                stream.CopyTo(memoryStream);
                byte[] bytes = memoryStream.ToArray();
                if (bytes.Length > 0 && bytes.Length < 512 * 1024 && cachePath != null)
                {
                    try
                    {
                        Directory.CreateDirectory(DiskCacheDir);
                        File.WriteAllBytes(cachePath, bytes);
                        TrimDiskCacheIfNeeded();
                    }
                    catch { }
                }
                return bytes;
            }
            catch
            {
                if (attempt < 3)
                {
                    System.Threading.Thread.Sleep(attempt * 350);
                    continue;
                }
                return null;
            }
        }
        return null;
    }

    internal void SetDispatcher(Dispatcher d)
    {
        _dispatcher = d;
    }

    internal void SetFaceResolver(Func<long, Task<string>> r)
    {
        _faceResolver = r;
    }

    private void RequestFaceByUid()
    {
        if (_faceRequested || _faceResolver == null)
        {
            return;
        }
        _faceRequested = true;
        ViewerRow self = this;
        Task.Run(async delegate
        {
            try
            {
                string text = await _faceResolver(self.Uid);
                if (!string.IsNullOrEmpty(text))
                {
                    Dispatcher d = self._dispatcher;
                    Action apply = () => { self._faceUrl = text; self.LoadAvatar(text); };
                    if (d != null) _ = d.BeginInvoke(apply);
                    else apply();
                }
            }
            catch
            {
            }
        });
    }

    private void Raise(string name)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public override string ToString()
    {
        if (!string.IsNullOrEmpty(Name))
        {
            return Name;
        }
        return Uid.ToString();
    }
}
}
