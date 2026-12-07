using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 人脸认证窗口。
    ///
    /// 为什么是一个二维码：
    ///   startLive 返回 60024 时，B 站要求完成一次活体人脸认证。
    ///   这种认证必须要摄像头，只能在 B 站手机 App 里做，桌面端无法完成
    ///   （web-hime 在线直播已于 2025-06-03 停运，官方也不再提供网页认证）。
    ///   接口返回的 data.qr 是「本次开播被拒」对应的认证入口，
    ///   所以这里把它渲染成二维码，用户拿 B 站 App 扫一下就能在手机上刷脸。
    /// </summary>
    public partial class FaceAuthWindow : Window
    {
        private readonly string _qrContent;
        private readonly Func<Task<bool>> _onRetry;
        private CancellationTokenSource _cts;
        private bool _checking;

        /// <param name="qrContent">data.qr 里的认证地址</param>
        /// <param name="onRetry">用户点「我已认证完成」后重新尝试开播，返回是否成功</param>
        public FaceAuthWindow(string qrContent, Func<Task<bool>> onRetry = null)
        {
            InitializeComponent();

            _qrContent = string.IsNullOrWhiteSpace(qrContent)
                ? "https://www.bilibili.com/blackboard/live/face-auth-middle.html?source_event=400"
                : qrContent;
            _onRetry = onRetry;

            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                QrImage.Source = RenderQr(_qrContent);
                QrUrlBox.Text = _qrContent;

                if (QrImage.Source == null)
                {
                    StatusText.Text = "二维码生成失败，请点「复制链接」后在手机浏览器打开";
                    return;
                }

                StatusText.Text = "请用 B 站手机 App 扫码，在手机上完成人脸认证";
                Log.Info("FaceAuth", "已显示人脸认证二维码");
            }
            catch (Exception ex)
            {
                StatusText.Text = "加载失败：" + ex.Message;
                Log.Error("FaceAuth", "显示认证二维码失败", ex);
            }
        }

        /// <summary>本地生成二维码（不依赖外部图片服务，断网也能用）</summary>
        private BitmapSource RenderQr(string content)
        {
            try
            {
                using var gen = new QRCoder.QRCodeGenerator();
                using var data = gen.CreateQrCode(content, QRCoder.QRCodeGenerator.ECCLevel.M);
                using var png = new QRCoder.PngByteQRCode(data);

                byte[] bytes = png.GetGraphic(12);   // 12 px / module，清晰度够

                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.StreamSource = ms;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                }
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex)
            {
                Log.Error("FaceAuth", "二维码生成失败", ex);
                return null;
            }
        }

        /// <summary>用户点「我已认证完成」：重新尝试开播</summary>
        private async void Done_Click(object sender, RoutedEventArgs e)
        {
            if (_checking) return;

            if (_onRetry == null)
            {
                DialogResult = true;
                Close();
                return;
            }

            _checking = true;
            DoneBtn.IsEnabled = false;
            StatusText.Text = "正在重新尝试开播…";

            try
            {
                bool ok = await _onRetry();

                if (ok)
                {
                    StatusText.Text = "认证成功，已经可以开播了";
                    Log.Info("FaceAuth", "认证后重新开播成功");
                    DialogResult = true;
                    Close();
                }
                else
                {
                    StatusText.Text = "还没通过认证。请在手机上完成刷脸后，再点一次「我已认证完成」";
                    Log.Warn("FaceAuth", "认证后重新开播仍失败");
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "重试失败：" + ex.Message;
                Log.Error("FaceAuth", "认证后重试异常", ex);
            }
            finally
            {
                _checking = false;
                DoneBtn.IsEnabled = true;
            }
        }

        /// <summary>复制认证链接（二维码扫不了时的兜底）</summary>
        private void CopyLink_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(_qrContent);
                StatusText.Text = "链接已复制，可在手机浏览器打开完成认证";
            }
            catch (Exception ex)
            {
                StatusText.Text = "复制失败：" + ex.Message;
            }
        }

        /// <summary>在电脑浏览器打开（多数情况只能看到引导页面）</summary>
        private void OpenBrowser_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = _qrContent,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                StatusText.Text = "打开浏览器失败：" + ex.Message;
            }
        }

        private void OnClosed(object sender, EventArgs e)
        {
            try { _cts?.Cancel(); } catch { }
        }
    }
}
