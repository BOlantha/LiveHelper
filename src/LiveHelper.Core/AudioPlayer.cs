using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LiveHelper.PluginApi;
using NAudio.Wave;

namespace LiveHelper.Core
{
    /// <summary>
    /// 音频播放器：队列播放，支持打断、清空、音量。
    ///
    /// 独立线程消费队列，避免阻塞 UI。
    /// </summary>
    public sealed class AudioPlayer : IPlayerService, IDisposable
    {
        private readonly object _lock = new object();
        private readonly Queue<string> _queue = new Queue<string>();
        private readonly Thread _worker;
        private volatile bool _stop;
        private volatile bool _skipCurrent;
        private IWavePlayer _output;
        private AudioFileReader _reader;
        private int _volume = 100;

        public AudioPlayer()
        {
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "AudioPlayer" };
            _worker.Start();
            Log.Info("Audio", "播放器已启动");
        }

        public int Volume
        {
            get => _volume;
            set
            {
                _volume = Math.Clamp(value, 0, 100);
                try { if (_reader != null) _reader.Volume = _volume / 100f; } catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            }
        }

        public int QueueCount { get { lock (_lock) return _queue.Count; } }

        public bool Enqueue(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                Log.Warn("Audio", "入队失败，文件不存在: " + filePath);
                return false;
            }
            lock (_lock) _queue.Enqueue(filePath);
            Log.Debug("Audio", $"入队: {Path.GetFileName(filePath)}，队列 {QueueCount}");
            return true;
        }

        public void PlayNow(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            StopAll();
            lock (_lock) _queue.Enqueue(filePath);
        }

        public void StopAll()
        {
            lock (_lock) _queue.Clear();
            _skipCurrent = true;
        }

        private void WorkerLoop()
        {
            while (!_stop)
            {
                string next = null;
                lock (_lock)
                {
                    if (_queue.Count > 0) next = _queue.Dequeue();
                }

                if (next == null)
                {
                    Thread.Sleep(60);
                    continue;
                }

                try { PlayFile(next); }
                catch (Exception ex) { Log.Error("Audio", "播放异常: " + Path.GetFileName(next), ex); }
                finally
                {
                    _skipCurrent = false;
                    try { if (File.Exists(next)) File.Delete(next); }
                    catch { /* 删不掉就算了，下次启动清理 */ }
                }
            }
        }

        private void PlayFile(string path)
        {
            _skipCurrent = false;

            _reader = new AudioFileReader(path) { Volume = _volume / 100f };
            _output = new WaveOutEvent();
            _output.Init(_reader);
            _output.Play();

            Log.Debug("Audio", "播放: " + Path.GetFileName(path));

            while (_output.PlaybackState == PlaybackState.Playing)
            {
                if (_skipCurrent || _stop)
                {
                    _output.Stop();
                    break;
                }
                Thread.Sleep(30);
            }

            try { _output.Dispose(); } catch { }
            try { _reader.Dispose(); } catch { }
            _output = null;
            _reader = null;
        }

        public void Dispose()
        {
            _stop = true;
            StopAll();
            try { _output?.Stop(); } catch { }
            try { _output?.Dispose(); } catch { }
            try { _reader?.Dispose(); } catch { }
            Log.Info("Audio", "播放器已停止");
        }
    }
}
