using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.PluginApi;

namespace Stats
{
    /// <summary>开播统计的设置页</summary>
    public sealed class StatsSettingsView : UserControl
    {
        private readonly StatsPlugin _plugin;
        private readonly PluginPalette _pal;

        private CheckBox _chkEnabled;
        private CheckBox _chkLog;
        private CheckBox _chkFile;

        public StatsSettingsView(StatsPlugin plugin)
        {
            _plugin = plugin;
            _pal = PluginPalette.FromHost(this);

            Build();
        }

        private void Build()
        {
            Background = Brushes.Transparent;

            var root = new StackPanel
            {
                Margin = PanelAppearance.PagePadding
            };

            // 卡片 1：统计开关
            var basicCard = new StackPanel();
            basicCard.Children.Add(PanelAppearance.CreateSectionHeader("开播统计", new Thickness(0, 0, 0, 6)));
            basicCard.Children.Add(Note(
                "记录每分钟的弹幕数、礼物金额、在线人数。下播后自动生成小结，" +
                "能看出哪个时段最活跃、谁贡献最多。"));

            basicCard.Children.Add(new Border { Height = 12 });

            _chkEnabled = new CheckBox
            {
                Content = "启用统计",
                IsChecked = _plugin.Config.Enabled,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = _pal.TextBrush
            };
            basicCard.Children.Add(_chkEnabled);

            _chkLog = new CheckBox
            {
                Content = "下播后把小结写进日志",
                IsChecked = _plugin.Config.LogSummary,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = _pal.TextBrush
            };
            basicCard.Children.Add(_chkLog);

            _chkFile = new CheckBox
            {
                Content = "把每场统计存成文件",
                IsChecked = _plugin.Config.SaveToFile,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = _pal.TextBrush
            };
            basicCard.Children.Add(_chkFile);

            basicCard.Children.Add(Note("文件存在插件数据目录的 sessions 文件夹里。"));
            root.Children.Add(PanelAppearance.CreateSettingsCard(basicCard));

            // 卡片 2：快捷操作
            var actionCard = new StackPanel();
            actionCard.Children.Add(PanelAppearance.CreateSectionHeader("数据与场次操作"));

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var openBtn = PanelAppearance.CreateGhostButton("打开统计文件夹", 34);
            openBtn.Margin = new Thickness(0, 0, 10, 0);
            openBtn.Click += (s, e) =>
            {
                try
                {
                    var dir = Path.Combine(_plugin.Context.DataDirectory, "sessions");
                    Directory.CreateDirectory(dir);
                    Process.Start("explorer.exe", dir);
                }
                catch (Exception ex)
                {
                    _plugin.Context?.LogError("打开统计目录失败", ex);
                }
            };
            btnRow.Children.Add(openBtn);

            var endBtn = PanelAppearance.CreateGhostButton("结束本场并生成小结", 34);
            endBtn.Click += (s, e) =>
            {
                try
                {
                    _plugin.EndSession();
                    MessageBox.Show("小结已生成（看日志或统计文件夹）", "开播统计");
                }
                catch (Exception ex)
                {
                    _plugin.Context?.LogError("结束场次失败", ex);
                }
            };
            btnRow.Children.Add(endBtn);
            actionCard.Children.Add(btnRow);
            root.Children.Add(PanelAppearance.CreateSettingsCard(actionCard));

            // 保存
            var saveBtn = PanelAppearance.CreatePrimaryButton("保存设置", 36);
            saveBtn.HorizontalAlignment = HorizontalAlignment.Left;
            saveBtn.Click += (s, e) => Save();
            root.Children.Add(saveBtn);

            Content = new ScrollViewer
            {
                Content = root,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        private TextBlock Head(string t) => new TextBlock
        {
            Text = t,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = _pal.TextBrush,
            Margin = new Thickness(0, 0, 0, 8)
        };

        private TextBlock Note(string t) => new TextBlock
        {
            Text = t,
            FontSize = 11,
            Foreground = _pal.SubTextBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        };

        private void Save()
        {
            try
            {
                var c = _plugin.Config;
                c.Enabled = _chkEnabled.IsChecked == true;
                c.LogSummary = _chkLog.IsChecked == true;
                c.SaveToFile = _chkFile.IsChecked == true;

                _plugin.Context.SaveConfig(c);

                var w = Window.GetWindow(this);
                if (w != null && w.Title != "LiveHelper") w.Close();
            }
            catch (Exception ex)
            {
                _plugin.Context?.LogError("保存统计设置失败", ex);
            }
        }
    }
}
