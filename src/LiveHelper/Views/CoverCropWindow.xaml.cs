using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 封面裁剪窗口。
    ///
    /// 用户选的原图可能很大（手机照片经常 4000×3000、10MB+），
    /// 直接上传会超 B 站 5MB 限制。这里让用户选一块区域，
    /// 我们按 1146×717 裁出来并压缩成 JPEG。
    ///
    /// 选框比例固定 1146:717（B 站推荐比例），拖拽时保持这个比例，
    /// 避免裁出奇怪的长宽比被 B 站二次裁切。
    /// </summary>
    public partial class CoverCropWindow : Window
    {
        /// <summary>B 站推荐的封面尺寸</summary>
        private const int TargetW = 1146;
        private const int TargetH = 717;

        /// <summary>输出文件上限（留点余量，B 站限制 5MB）</summary>
        private const long MaxBytes = 4L * 1024 * 1024;

        private BitmapSource _source;

        // 图片在 Stage 里的实际显示矩形（Uniform 缩放后）
        private Rect _imageRect;

        // 选框（相对 Stage 的坐标）
        private Rect _crop;

        // 拖拽状态
        private bool _dragging;
        private Point _dragStart;
        private Rect _dragCropStart;
        private int _dragHandle;   // 0=整体, 1..4=四角

        /// <summary>裁剪结果（JPEG 字节）</summary>
        public byte[] ResultBytes { get; private set; }

        public CoverCropWindow(string imagePath)
        {
            InitializeComponent();

            Loaded += (s, e) =>
            {
                LoadImage(imagePath);
                ResetCrop();
                Redraw();
            };
            Stage.SizeChanged += (s, e) =>
            {
                if (_source == null || _imageRect.IsEmpty || _imageRect.Width <= 0) return;
                var old = _imageRect;
                var next = ComputeImageRect();
                if (next.IsEmpty) return;
                // 保持选框在图片内的相对位置/比例，窗口缩放后不会错位
                _crop = new Rect(
                    next.X + (_crop.X - old.X) / old.Width * next.Width,
                    next.Y + (_crop.Y - old.Y) / old.Height * next.Height,
                    _crop.Width / old.Width * next.Width,
                    _crop.Height / old.Height * next.Height);
                _imageRect = next;
                Redraw();
            };
        }

        // ── 加载 ──────────────────────────────

        private void LoadImage(string path)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.EndInit();
                bmp.Freeze();

                _source = bmp;
                Preview.Source = bmp;
            }
            catch (Exception ex)
            {
                MessageBox.Show("图片打不开：" + ex.Message, "裁剪封面");
                Close();
            }
        }

        /// <summary>图片在 Stage 里按 Uniform 缩放后的实际矩形</summary>
        private Rect ComputeImageRect()
        {
            if (_source == null) return Rect.Empty;

            double sw = Stage.ActualWidth;
            double sh = Stage.ActualHeight;
            if (sw <= 0 || sh <= 0) return Rect.Empty;

            double scale = Math.Min(sw / _source.PixelWidth, sh / _source.PixelHeight);
            double w = _source.PixelWidth * scale;
            double h = _source.PixelHeight * scale;

            return new Rect((sw - w) / 2, (sh - h) / 2, w, h);
        }

        /// <summary>重置选框为图片区域里最大的 1146:717 框</summary>
        private void ResetCrop()
        {
            _imageRect = ComputeImageRect();
            if (_imageRect.IsEmpty) return;

            double ratio = (double)TargetW / TargetH;

            double w = _imageRect.Width;
            double h = w / ratio;

            // 图片比目标比例还高 → 按高度算
            if (h > _imageRect.Height)
            {
                h = _imageRect.Height;
                w = h * ratio;
            }

            _crop = new Rect(
                _imageRect.X + (_imageRect.Width - w) / 2,
                _imageRect.Y + (_imageRect.Height - h) / 2,
                w, h);

            SizeHint.Text = $"原图 {_source.PixelWidth}×{_source.PixelHeight} → " +
                            $"将输出 {TargetW}×{TargetH}";
        }

        // ── 绘制 ──────────────────────────────

        private void Redraw()
        {
            if (_crop.IsEmpty) return;

            double sw = Stage.ActualWidth;
            double sh = Stage.ActualHeight;

            // 四个遮罩矩形围出选框
            ShadeTop.Width = sw;
            ShadeTop.Height = _crop.Top;
            Canvas.SetLeft(ShadeTop, 0);
            Canvas.SetTop(ShadeTop, 0);

            ShadeBottom.Width = sw;
            ShadeBottom.Height = Math.Max(0, sh - _crop.Bottom);
            Canvas.SetLeft(ShadeBottom, 0);
            Canvas.SetTop(ShadeBottom, _crop.Bottom);

            ShadeLeft.Width = _crop.Left;
            ShadeLeft.Height = _crop.Height;
            Canvas.SetLeft(ShadeLeft, 0);
            Canvas.SetTop(ShadeLeft, _crop.Top);

            ShadeRight.Width = Math.Max(0, sw - _crop.Right);
            ShadeRight.Height = _crop.Height;
            Canvas.SetLeft(ShadeRight, _crop.Right);
            Canvas.SetTop(ShadeRight, _crop.Top);

            // 选框边框
            CropBorder.Width = _crop.Width;
            CropBorder.Height = _crop.Height;
            Canvas.SetLeft(CropBorder, _crop.Left);
            Canvas.SetTop(CropBorder, _crop.Top);

            // 四角把手
            PlaceHandle(H1, _crop.Left, _crop.Top);
            PlaceHandle(H2, _crop.Right, _crop.Top);
            PlaceHandle(H3, _crop.Left, _crop.Bottom);
            PlaceHandle(H4, _crop.Right, _crop.Bottom);

            // 信息
            if (!_imageRect.IsEmpty && _imageRect.Width > 0)
            {
                double scale = _source.PixelWidth / _imageRect.Width;
                int px = (int)Math.Round(_crop.Width * scale);
                int py = (int)Math.Round(_crop.Height * scale);

                InfoText.Text = $"选取区域 {px}×{py} 像素";
            }
        }

        private static void PlaceHandle(System.Windows.Shapes.Rectangle r, double x, double y)
        {
            Canvas.SetLeft(r, x - r.Width / 2);
            Canvas.SetTop(r, y - r.Height / 2);
        }

        // ── 鼠标交互 ──────────────────────────

        private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(Stage);

            // 判断抓的是哪个角还是整体
            int handle = HitHandle(p);
            if (handle == 0 && !_crop.Contains(p)) return;

            _dragging = true;
            _dragStart = p;
            _dragCropStart = _crop;
            _dragHandle = handle;

            Stage.CaptureMouse();
            e.Handled = true;
        }

        private void Stage_MouseMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(Stage);

            if (!_dragging)
            {
                // 光标提示
                int h = HitHandle(p);
                Stage.Cursor = h switch
                {
                    1 => Cursors.SizeNWSE,
                    2 => Cursors.SizeNESW,
                    3 => Cursors.SizeNESW,
                    4 => Cursors.SizeNWSE,
                    _ => _crop.Contains(p) ? Cursors.SizeAll : Cursors.Arrow
                };
                return;
            }

            double dx = p.X - _dragStart.X;
            double dy = p.Y - _dragStart.Y;

            double ratio = (double)TargetW / TargetH;

            if (_dragHandle == 0)
            {
                // 整体移动，不能超出图片
                double nx = Math.Clamp(_dragCropStart.X + dx,
                    _imageRect.Left, _imageRect.Right - _crop.Width);
                double ny = Math.Clamp(_dragCropStart.Y + dy,
                    _imageRect.Top, _imageRect.Bottom - _crop.Height);

                _crop = new Rect(nx, ny, _crop.Width, _crop.Height);
            }
            else
            {
                // 拖角：按主方向算，另一个方向按比例跟随
                double w = _dragCropStart.Width + (_dragHandle == 1 || _dragHandle == 3 ? -dx : dx);
                w = Math.Max(60, w);
                double hh = w / ratio;

                double x = _dragCropStart.X;
                double y = _dragCropStart.Y;

                if (_dragHandle == 1) { x = _dragCropStart.Right - w; y = _dragCropStart.Bottom - hh; }
                if (_dragHandle == 2) { y = _dragCropStart.Bottom - hh; }
                if (_dragHandle == 3) { x = _dragCropStart.Right - w; }
                if (_dragHandle == 4) { }

                // 限制在图片范围内
                var r = new Rect(x, y, w, hh);
                r.Intersect(_imageRect);
                if (r.Width > 20 && r.Height > 20)
                {
                    // 重新按比例修正（Intersect 会破坏比例）
                    double cw = Math.Min(r.Width, r.Height * ratio);
                    _crop = new Rect(r.X, r.Y, cw, cw / ratio);
                }
            }

            Redraw();
        }

        private void Stage_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            Stage.ReleaseMouseCapture();
        }

        /// <summary>判断点在哪个把手上（0=不是把手）</summary>
        private int HitHandle(Point p)
        {
            const double pad = 12;

            if (Near(p, _crop.Left, _crop.Top, pad)) return 1;
            if (Near(p, _crop.Right, _crop.Top, pad)) return 2;
            if (Near(p, _crop.Left, _crop.Bottom, pad)) return 3;
            if (Near(p, _crop.Right, _crop.Bottom, pad)) return 4;

            return 0;
        }

        private static bool Near(Point p, double x, double y, double pad)
            => Math.Abs(p.X - x) <= pad && Math.Abs(p.Y - y) <= pad;

        // ── 按钮 ──────────────────────────────

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            ResetCrop();
            Redraw();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ResultBytes = RenderCrop();
                if (ResultBytes == null || ResultBytes.Length == 0)
                {
                    MessageBox.Show("裁剪失败，请重试", "裁剪封面");
                    return;
                }

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("裁剪失败：" + ex.Message, "裁剪封面");
            }
        }

        // ── 输出 ──────────────────────────────

        /// <summary>
        /// 按选框裁出 1146×717 的 JPEG。
        ///
        /// 会按质量从高到低试几次，保证最终小于 4MB ——
        /// 直接传原图容易超 B 站 5MB 限制。
        /// </summary>
        private byte[] RenderCrop()
        {
            if (_source == null || _imageRect.IsEmpty || _crop.IsEmpty)
                return null;

            // 选框坐标 → 原图坐标
            double scale = _source.PixelWidth / _imageRect.Width;

            int sx = (int)Math.Round((_crop.X - _imageRect.X) * scale);
            int sy = (int)Math.Round((_crop.Y - _imageRect.Y) * scale);
            int sw = (int)Math.Round(_crop.Width * scale);
            int sh = (int)Math.Round(_crop.Height * scale);

            // 夹到图片范围内
            sx = Math.Max(0, Math.Min(sx, _source.PixelWidth - 1));
            sy = Math.Max(0, Math.Min(sy, _source.PixelHeight - 1));
            sw = Math.Max(1, Math.Min(sw, _source.PixelWidth - sx));
            sh = Math.Max(1, Math.Min(sh, _source.PixelHeight - sy));

            var cropped = new CroppedBitmap(_source, new Int32Rect(sx, sy, sw, sh));

            // 缩放到目标尺寸
            var scaled = new TransformedBitmap(cropped,
                new ScaleTransform((double)TargetW / sw, (double)TargetH / sh));

            // 依次降质量，直到体积够小
            foreach (int q in new[] { 92, 85, 78, 70, 60, 50 })
            {
                var enc = new JpegBitmapEncoder { QualityLevel = q };
                enc.Frames.Add(BitmapFrame.Create(scaled));

                using var ms = new MemoryStream();
                enc.Save(ms);

                if (ms.Length <= MaxBytes)
                {
                    Log.Info("UI", $"封面裁剪完成：{TargetW}×{TargetH} " +
                                   $"质量 {q}%，{ms.Length / 1024} KB");
                    return ms.ToArray();
                }
            }

            // 还是太大（极少见）→ 用最低质量
            var last = new JpegBitmapEncoder { QualityLevel = 40 };
            last.Frames.Add(BitmapFrame.Create(scaled));

            using var lastMs = new MemoryStream();
            last.Save(lastMs);

            Log.Warn("UI", $"封面压到最低质量仍有 {lastMs.Length / 1024} KB");
            return lastMs.ToArray();
        }
    }
}
