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
                ShowLoggedIn(session.UserName);
                return;
            }

            if (!_busy && QrImage.Source == null)
                StartLogin();
        }

        private void ShowLoggedIn(string userName)
        {
            QrContainer.Visibility = Visibility.Collapsed;
            StatusText.Visibility = Visibility.Collapsed;
            LoggedInPanel.Visibility = Visibility.Visible;
            LoggedInUser.Text = userName;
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

                var result = await _loginService.WaitForLoginAsync(key,
                    r => Dispatcher.Invoke(() => UpdateStatus(r)), _cts.Token);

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

            mw.Session.ApplyLogin(r.SessData, r.BiliJct, r.UserName);
            Log.Info("Login", $"登录成功: {r.UserName}");

            ShowLoggedIn(r.UserName);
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
            QrContainer.Visibility = Visibility.Visible;
            StatusText.Visibility = Visibility.Visible;
            LoggedInPanel.Visibility = Visibility.Collapsed;
            QrImage.Source = null;
            mw.OnLoginLost();
            StartLogin();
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
