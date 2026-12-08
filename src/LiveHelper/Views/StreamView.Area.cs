using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 分区选择：搜索、展开、选中。
    ///
    /// 从 StreamView.xaml.cs 拆出来（那个文件 1700+ 行太长）。
    /// 用 partial class 分离，业务逻辑不变，只是物理上换个文件。
    /// 依赖的 XAML 控件（AreaSearchBox / AreaList / AreaPopup）由 XAML 生成。
    /// </summary>
    public partial class StreamView
    {
        private async Task LoadAreasAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            // 防止视图初始化和「一键开播」同时进来拉两次
            if (_loadingAreas) return;
            _loadingAreas = true;

            try
            {
                var areas = await mw.Session.Stream.GetAreasAsync();
                _areas = areas;

                // 分组显示
                var items = new List<AreaItem>();
                foreach (var g in areas.GroupBy(a => a.ParentName))
                {
                    items.Add(new AreaItem
                    {
                        Display = $"── {g.Key} ──",
                        Id = -1,
                        IsHeader = true,
                        SearchKey = g.Key.ToLowerInvariant()
                    });

                    foreach (var a in g)
                    {
                        items.Add(new AreaItem
                        {
                            Display = $"    {a.Name}   ({g.Key})",
                            Id = a.Id,
                            SearchKey = (a.Name + " " + g.Key).ToLowerInvariant()
                        });
                    }
                }

                _allAreaItems = items;

                if (mw.Session.Config.LastAreaId > 0)
                {
                    var hit = items.FirstOrDefault(i => i.Id == mw.Session.Config.LastAreaId);
                    if (hit != null) SelectArea(hit);
                }

                // 房间自己的分区优先（从房间信息拿到的）
                if (_pendingAreaId > 0)
                {
                    var mine = items.FirstOrDefault(i => i.Id == _pendingAreaId);
                    if (mine != null)
                    {
                        SelectArea(mine);
                        Log.Info("UI", $"按房间当前分区自动选中: {mine.Display.Trim()} (id={_pendingAreaId})");
                        _pendingAreaId = 0;
                    }
                    else
                    {
                        Log.Warn("UI", $"分区表里没有 id={_pendingAreaId}，请手动选择");
                    }
                }

                Log.Info("UI", $"分区列表已加载: {areas.Count} 个");
            }
            catch (Exception ex)
            {
                Log.Error("UI", "加载分区失败", ex);
                SetStatus("加载分区失败: " + ex.Message, true);
            }
            finally
            {
                _loadingAreas = false;
            }
        }

        public sealed class AreaItem
        {
            public string Display { get; set; }
            public int Id { get; set; }
            public bool IsHeader { get; set; }
            /// <summary>搜索用的小写关键词</summary>
            public string SearchKey { get; set; }

            public override string ToString() => Display ?? "";
        }

        // ── 分区搜索与选择 ──────────────────

        /// <summary>输入关键词过滤分区；空关键词时显示全部（分页限制）</summary>
        private void AreaSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            // 占位提示：有内容就藏起来
            bool hasText = !string.IsNullOrEmpty(AreaSearchBox.Text);
            AreaPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;

            // 程序自己填的（选中分区）—— 只更新占位提示，不当成搜索
            if (_suppressAreaSearch) return;

            string kw = AreaSearchBox.Text?.Trim() ?? "";

            if (_allAreaItems.Count == 0)
            {
                AreaPopup.IsOpen = false;
                return;
            }

            List<AreaItem> shown;

            if (kw.Length == 0)
            {
                // 空关键词：展开时显示全部分区（带分组标题）
                shown = _allAreaItems.Take(400).ToList();
                AreaHint.Text = $"共 {_allAreaItems.Count(a => !a.IsHeader)} 个分区，输入关键词可以快速找";
            }
            else
            {
                string lower = kw.ToLowerInvariant();

                shown = _allAreaItems
                    .Where(a => !a.IsHeader && a.SearchKey != null && a.SearchKey.Contains(lower))
                    .Take(80)
                    .ToList();

                if (shown.Count == 0)
                {
                    shown = _allAreaItems
                        .Where(a => !a.IsHeader && a.SearchKey != null &&
                                    a.SearchKey.IndexOf(lower, StringComparison.OrdinalIgnoreCase) >= 0)
                        .Take(80)
                        .ToList();
                }

                AreaHint.Text = shown.Count == 0
                    ? $"没找到「{kw}」相关的分区"
                    : $"找到 {shown.Count} 个匹配「{kw}」的分区";
            }

            AreaList.ItemsSource = shown;

            // 只有输入了内容才自动弹（避免点开时被 TextChanged 抢掉）
            if (kw.Length > 0)
                AreaPopup.IsOpen = shown.Count > 0;

            if (shown.Count > 0) AreaList.SelectedIndex = 0;

            Log.Info("UI", $"分区搜索: 关键词「{kw}」→ {shown.Count} 条，弹层={(AreaPopup.IsOpen ? "开" : "关")}");
        }

        /// <summary>「展开」按钮：显示全部分区</summary>
        private void AreaDrop_Click(object sender, RoutedEventArgs e)
        {
            if (_allAreaItems.Count == 0)
            {
                // 还没加载好，先拉一次
                _ = LoadAreasAsync();
                SetStatus("分区列表加载中，稍等一下…", false);
                return;
            }

            // 和倒三角走同一套逻辑，避免两处各写一份
            ShowAllAreas();
            AreaList.SelectedIndex = -1;
        }

        /// <summary>点进输入框就展开列表（像真正的下拉框）</summary>
        private void AreaSearch_GotFocus(object sender, RoutedEventArgs e)
        {
            if (_allAreaItems.Count == 0)
            {
                // 还没加载好，顺手拉一次
                _ = LoadAreasAsync();
                return;
            }

            // 框里已经有分区名（选中状态）：全选，直接打字就能替换，
            // 不用先手动删干净。但不自动弹列表 —— 想选别的点右边箭头。
            if (!string.IsNullOrWhiteSpace(AreaSearchBox.Text))
            {
                AreaSearchBox.SelectAll();
                return;
            }

            // 输入框为空时，聚焦即展开全部
            ShowAllAreas();
        }

        /// <summary>倒三角：点了就展开全部分区</summary>
        private void AreaArrow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;

            if (_allAreaItems.Count == 0)
            {
                _ = LoadAreasAsync();
                return;
            }

            ShowAllAreas();
        }

        /// <summary>展开全部分区列表（清掉搜索词，否则列表还是过滤后的）</summary>
        private void ShowAllAreas()
        {
            try
            {
                // 清掉输入框 —— 否则会走 TextChanged 的过滤分支，
                // 弹出的还是筛选后的结果。清空时用标记挡住，别触发搜索。
                _suppressAreaSearch = true;
                try { AreaSearchBox.Text = ""; }
                finally { _suppressAreaSearch = false; }

                AreaPlaceholder.Visibility = Visibility.Visible;

                AreaList.ItemsSource = _allAreaItems.Take(400).ToList();
                AreaHint.Text = $"共 {_allAreaItems.Count(a => !a.IsHeader)} 个分区，输入关键词可以快速找";

                AreaPopup.IsOpen = false;   // 先关再开，强制重新布局
                AreaPopup.IsOpen = true;
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "展开分区列表失败: " + ex.Message);
            }
        }

        /// <summary>选中某个分区</summary>
        private void SelectArea(AreaItem item)
        {
            if (item == null || item.IsHeader || item.Id <= 0) return;

            _selectedArea = item;

            string clean = item.Display.Trim().Replace("    ", "");

            // 分区名直接填进框里，占位提示随之消失
            _suppressAreaSearch = true;
            try
            {
                AreaSearchBox.Text = clean;
            }
            finally
            {
                _suppressAreaSearch = false;
            }

            AreaPlaceholder.Visibility = Visibility.Collapsed;

            // 名字已经在框里了，下面那行就不重复显示了
            AreaSelectedLabel.Text = "";
            AreaSelectedLabel.Visibility = Visibility.Collapsed;

            AreaPopup.IsOpen = false;

            Log.Info("UI", $"已选择分区: {clean} (id={item.Id})");
        }

        private void AreaList_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // 单击列表项就选中
            if (e.OriginalSource is FrameworkElement fe)
            {
                var container = FindAncestor<ListBoxItem>(fe);
                if (container?.DataContext is AreaItem item)
                {
                    SelectArea(item);
                    e.Handled = true;
                }
            }
        }

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && !(d is T))
                d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            return d as T;
        }

        private void AreaList_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter &&
                AreaList.SelectedItem is AreaItem item)
            {
                SelectArea(item);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                AreaPopup.IsOpen = false;
                e.Handled = true;
            }
        }

    }
}
