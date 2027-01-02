using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using LiveHelper.Core;

namespace LiveHelper.Services
{
    /// <summary>
    /// 基于 Win32 RegisterHotKey 的轻量全局快捷键管理器（零全局钩子、不冲突反作弊）。
    ///   · Ctrl + Alt + S : 一键切换安全场景
    ///   · Ctrl + Alt + M : 跳过并清空弹幕朗读队列
    ///   · Ctrl + Alt + H : 开播统计高能切片打点
    /// </summary>
    public sealed class GlobalHotkeyService : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;

        public const int IdSafeScene = 9001;
        public const int IdSkipTts = 9002;
        public const int IdHighlight = 9003;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private IntPtr _hwnd;
        private HwndSource _source;
        private readonly Dictionary<int, Action> _actions = new();
        private bool _registered;

        public void Attach(Window window, Action onSafeScene, Action onSkipTts, Action onHighlight)
        {
            if (window == null) return;
            _hwnd = new WindowInteropHelper(window).Handle;
            if (_hwnd == IntPtr.Zero) return;

            _actions[IdSafeScene] = onSafeScene;
            _actions[IdSkipTts] = onSkipTts;
            _actions[IdHighlight] = onHighlight;

            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }

        public void SetEnabled(bool enabled)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (enabled == _registered) return;

            if (enabled)
            {
                bool s1 = RegisterHotKey(_hwnd, IdSafeScene, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x53); // S
                bool s2 = RegisterHotKey(_hwnd, IdSkipTts, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x4D);   // M
                bool s3 = RegisterHotKey(_hwnd, IdHighlight, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x48); // H
                _registered = true;
                Log.Info("Hotkey", $"全局快捷键已启用 (S={s1}, M={s2}, H={s3})");
            }
            else
            {
                UnregisterAll();
                Log.Info("Hotkey", "全局快捷键已停用");
            }
        }

        private void UnregisterAll()
        {
            if (_hwnd == IntPtr.Zero || !_registered) return;
            try { UnregisterHotKey(_hwnd, IdSafeScene); } catch { }
            try { UnregisterHotKey(_hwnd, IdSkipTts); } catch { }
            try { UnregisterHotKey(_hwnd, IdHighlight); } catch { }
            _registered = false;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_actions.TryGetValue(id, out var act) && act != null)
                {
                    handled = true;
                    try { act(); }
                    catch (Exception ex) { Log.Warn("Hotkey", $"快捷键 {id} 执行异常: " + ex.Message); }
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterAll();
            if (_source != null)
            {
                try { _source.RemoveHook(WndProc); } catch { }
                _source = null;
            }
        }
    }
}
