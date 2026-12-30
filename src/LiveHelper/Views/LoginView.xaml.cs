using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    public partial class LoginView : UserControl
    {
        private LoginService _loginService;
        private CancellationTokenSource _cts;
        private bool _busy;

        public LoginView()
        {
            InitializeComponent();
        }

        public void OnEnter()
        {
            var session = MainWindow.Instance?.Session;
            if (session == null) return;

            if (session.IsLoggedIn)
            {
                ShowLoggedIn(session.UserName, session.Uid);
                Services.UiMotion.StaggerIn(
                    new UIElement[] { BroadcasterPassCard, GridCol1, GridCol2, GridCol3 },
                    offsetY: 12, ms: 230, stepDelayMs: 45);
                return;
            }

            if (!_busy && QrImage.Source == null)
                StartLogin();
        }

        private void ShowLoggedIn(string userName, long uid = 0)
        {
            if (QrScroll != null) QrScroll.Visibility = Visibility.Collapsed;
            if (QrCard != null) QrCard.Visibility = Visibility.Collapsed;
            QrContainer.Visibility = Visibility.Collapsed;
            StatusText.Visibility = Visibility.Collapsed;
            LoggedInPanel.Visibility = Visibility.Visible;
            LoggedInUser.Text = userName;

            // 头像占位先显示昵称首字母，图片加载好再盖上去
            try
            {
                AvatarFallback.Text = string.IsNullOrEmpty(userName)
                    ? "?"
                    : userName.Substring(0, 1);
            }
            catch { AvatarFallback.Text = "?"; }

            // UID
            try
            {
                LoggedInUid.Text = uid > 0 ? $"UID {uid}" : "";
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 直播间号
            try
            {
                var room = MainWindow.Instance?.Session?.Config?.RoomId;
                LoggedInRoom.Text = string.IsNullOrWhiteSpace(room)
                    ? "直播间 —"
                    : $"直播间 {room}";
                if (RoomUrlText != null)
                    RoomUrlText.Text = string.IsNullOrWhiteSpace(room)
                        ? "https://live.bilibili.com/"
                        : $"https://live.bilibili.com/{room}";
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 异步加载头像（不阻塞界面）
            if (uid > 0) _ = LoadAvatarAsync(uid);
        }

        /// <summary>加载并显示头像（失败就保留首字母占位）</summary>
        private async System.Threading.Tasks.Task LoadAvatarAsync(long uid)
        {
            try
            {
                var url = await MainWindow.Instance.Session.Api.GetUserFaceAsync(uid);
                if (string.IsNullOrEmpty(url)) return;

                // ⚠ 先下载到内存再解码。
                //   直接用 UriSource 会走 WPF 的延迟加载，容易卡界面；
                //   下载成 byte[] 后从流解码最稳，也能 Freeze 复用。
                byte[] bytes;
                using (var handler = new System.Net.Http.SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
                using (var http = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) })
                {
                    bytes = await http.GetByteArrayAsync(url);
                }
                if (bytes == null || bytes.Length == 0) return;

                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                using (var ms = new System.IO.MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                }
                bmp.Freeze();   // 从内存解码的可以安全冻结

                AvatarBrush.ImageSource = bmp;

                // 图片有了就把首字母藏起来
                AvatarFallback.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "加载头像失败: " + ex.Message);
            }
        }

        private async void StartLogin()
        {
            if (_busy) return;
            _busy = true;

            try
            {
                QrOverlay.Visibility = Visibility.Visible;
                RefreshButton.Visibility = Visibility.Collapsed;
                OverlayIcon.Text = "⟳";
                OverlayText.Text = "正在生成二维码…";
                StatusText.Text = "";
                QrImage.Source = null;

                _cts?.Cancel();
                _cts = new CancellationTokenSource();

                _loginService = new LoginService();
                var (url, key) = await _loginService.GenerateQrAsync();

                QrImage.Source = RenderQr(url);
                QrOverlay.Visibility = Visibility.Collapsed;
                StatusText.Text = "等待扫码…";

                var thisCts = _cts;
                var result = await _loginService.WaitForLoginAsync(key,
                    r => Dispatcher.Invoke(() => UpdateStatus(r)), thisCts.Token);

                // 二维码这轮已经被取消/替换（比如后台复验失效、重新生成）→ 丢弃旧结果
                if (thisCts.IsCancellationRequested || !ReferenceEquals(_cts, thisCts)) return;

                if (result.State == QrLoginState.Success)
                {
                    CompleteLogin(result);
                }
                else
                {
                    QrOverlay.Visibility = Visibility.Visible;
                    OverlayIcon.Text = "✕";
                    OverlayText.Text = result.Message;
                    RefreshButton.Visibility = Visibility.Visible;
                    StatusText.Text = "";
                }
            }
            catch (Exception ex)
            {
                Log.Error("Login", "登录失败", ex);
                QrOverlay.Visibility = Visibility.Visible;
                OverlayIcon.Text = "!";
                OverlayText.Text = "生成失败";
                RefreshButton.Visibility = Visibility.Visible;
                StatusText.Text = ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        private void UpdateStatus(QrLoginResult r)
        {
            StatusText.Text = r.State switch
            {
                QrLoginState.Waiting => "等待扫码…",
                QrLoginState.Scanned => "已扫码，请在手机上确认登录",
                QrLoginState.Expired => "二维码已过期",
                _ => r.Message
            };

            if (r.State == QrLoginState.Scanned)
                StatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
        }

        private void CompleteLogin(QrLoginResult r)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            new LoginService().Save(new LoginService.SavedLogin
            {
                SessData = r.SessData,
                BiliJct = r.BiliJct,
                Uid = r.Uid,
                UserName = r.UserName
            });

            mw.Session.ApplyLogin(r.SessData, r.BiliJct, r.UserName, r.Uid);
            Log.Info("Login", $"登录成功: {r.UserName}");

            ShowLoggedIn(r.UserName, r.Uid);
            mw.OnLoginSuccess();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            StartLogin();
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            if (MessageBox.Show("确定退出登录吗？", "LiveHelper",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            mw.Session.Logout();
            ShowLoggedOut();
            mw.OnLoginLost();
            StartLogin();
        }

        private void OpenRoomWeb_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var room = MainWindow.Instance?.Session?.Config?.RoomId;
                string url = string.IsNullOrWhiteSpace(room)
                    ? "https://live.bilibili.com/"
                    : $"https://live.bilibili.com/{room}";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("UI", "打开直播间网页失败: " + ex.Message); }
        }

        private void CopyRoomUrl_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var room = MainWindow.Instance?.Session?.Config?.RoomId;
                string url = string.IsNullOrWhiteSpace(room)
                    ? "https://live.bilibili.com/"
                    : $"https://live.bilibili.com/{room}";
                Clipboard.SetText(url);
                if (CopyRoomUrlBtn != null)
                {
                    CopyRoomUrlBtn.Content = "已复制 ✓";
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
                    t.Tick += (_, _) => { t.Stop(); CopyRoomUrlBtn.Content = "复制直播间链接"; };
                    t.Start();
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "复制直播间链接", ex); }
        }

        private void GoStream_Click(object sender, RoutedEventArgs e)
            => MainWindow.Instance?.SwitchTab("stream");

        private void GoDanmaku_Click(object sender, RoutedEventArgs e)
            => MainWindow.Instance?.SwitchTab("danmaku");

        /// <summary>
        /// 把界面切回扫码区（清掉已登录界面和旧二维码）。
        /// 手动退出登录 / 后台复验确认登录失效时都会调用。
        /// </summary>
        public void ShowLoggedOut()
        {
            try { _cts?.Cancel(); } catch { }
            if (QrScroll != null) QrScroll.Visibility = Visibility.Visible;
            if (QrCard != null) QrCard.Visibility = Visibility.Visible;
            QrContainer.Visibility = Visibility.Visible;
            StatusText.Visibility = Visibility.Visible;
            QrOverlay.Visibility = Visibility.Visible;
            RefreshButton.Visibility = Visibility.Collapsed;
            LoggedInPanel.Visibility = Visibility.Collapsed;
            QrImage.Source = null;
        }

        /// <summary>把 URL 生成二维码位图（不依赖外部库，用 B 站自己的接口不方便，这里用简易占位）</summary>
        private BitmapSource RenderQr(string content)
        {
            // 用 B 站的二维码图片服务，避免引入 QRCoder 依赖
            try
            {
                string enc = Uri.EscapeDataString(content);
                string api = $"https://api.qrserver.com/v1/create-qr-code/?size=440x440&margin=0&data={enc}";

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(api, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                return bmp;
            }
            catch (Exception ex)
            {
                Log.Warn("Login", "二维码图片生成失败: " + ex.Message);
                return null;
            }
        }
    }
}
