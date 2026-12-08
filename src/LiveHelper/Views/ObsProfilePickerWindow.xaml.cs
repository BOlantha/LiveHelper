using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

using System;
using LiveHelper.Core;
namespace LiveHelper.Views
{
    /// <summary>OBS 有多个配置档时，让用户选写到哪一个</summary>
    public partial class ObsProfilePickerWindow : Window
    {
        public string SelectedProfile { get; private set; }

        public ObsProfilePickerWindow(IEnumerable<string> profiles)
        {
            InitializeComponent();

            foreach (var p in profiles)
                ProfileList.Items.Add(p);

            if (ProfileList.Items.Count > 0)
                ProfileList.SelectedIndex = 0;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (ProfileList.SelectedItem is string s)
            {
                SelectedProfile = s;
                DialogResult = true;
            }
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try { DragMove(); } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }
    }
}
