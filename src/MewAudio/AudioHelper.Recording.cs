using NAudio.Wave;
using System;
using System.Threading.Tasks;

namespace MewAudio
{
    public static partial class AudioHelper
    {
        #region 录音配置

        private static readonly object _recordingLock = new object();
        private static WaveInEvent _audioRecorder;
        private static WaveFileWriter _audioWriter;

        /// <summary>
        /// 已录制的秒数；每次开始录音时归零，停止后保留本次录音时长
        /// </summary>
        public static int SecondsRecorded { get; private set; }

        /// <summary>
        /// 录音数据可用时的回调处理
        /// </summary>
        /// <param name="sender">触发事件的对象</param>
        /// <param name="e">事件数据</param>
        private static void OnRecordingDataAvailable(object sender,WaveInEventArgs e)
        {
            lock(_recordingLock)
            {
                // 停止录音时先把写入器置空，回调拿到锁后直接丢弃尾块
                if(_audioWriter == null)
                    return;

                try
                {
                    _audioWriter.Write(e.Buffer,0,e.BytesRecorded);
                    SecondsRecorded = (int)(_audioWriter.Length / _audioWriter.WaveFormat.AverageBytesPerSecond);
                }
                catch(ObjectDisposedException)
                {
                    // 与 StopRecording 竞争时写入器可能已关闭，丢弃这一块数据即可
                }
            }
        }

        #endregion

        #region 开始录音，限控制台程序

        /// <summary>
        /// 开始录音，限控制台程序
        /// </summary>
        /// <param name="filePath">录音文件保存路径</param>
        /// <returns>录音启动结果，"True"表示成功，"False"加上错误信息表示失败</returns>
        public static string StartRecording(string filePath)
        {
            return StartRecordingAsync(filePath).GetAwaiter().GetResult();
        }

        /// <summary>
        /// 按指定采样率与声道数开始录音
        /// </summary>
        /// <param name="filePath">录音文件保存路径</param>
        /// <param name="sampleRate">采样率(Hz)</param>
        /// <param name="channels">声道数，只支持 1（单声道）或 2（立体声）</param>
        /// <returns>录音启动结果，"True"表示成功，"False"加上错误信息表示失败</returns>
        /// <exception cref="ArgumentOutOfRangeException">采样率或声道数不合法</exception>
        public static string StartRecording(string filePath,int sampleRate,int channels)
        {
            return StartRecordingAsync(filePath,sampleRate,channels).GetAwaiter().GetResult();
        }

        /// <summary>
        /// 异步开始录音，限控制台程序
        /// </summary>
        /// <param name="filePath">录音文件保存路径</param>
        /// <returns>录音启动结果，"True"表示成功，"False"加上错误信息表示失败</returns>
        public static async Task<string> StartRecordingAsync(string filePath)
        {
            // 采样率为 0 表示沿用设备默认格式（WaveInEvent 默认 8000Hz/16bit/单声道）
            return await StartRecordingCoreAsync(filePath,0,0).ConfigureAwait(false);
        }

        /// <summary>
        /// 按指定采样率与声道数异步开始录音
        /// </summary>
        /// <param name="filePath">录音文件保存路径</param>
        /// <param name="sampleRate">采样率(Hz)</param>
        /// <param name="channels">声道数，只支持 1（单声道）或 2（立体声）</param>
        /// <returns>录音启动结果，"True"表示成功，"False"加上错误信息表示失败</returns>
        /// <exception cref="ArgumentOutOfRangeException">采样率或声道数不合法</exception>
        public static async Task<string> StartRecordingAsync(string filePath,int sampleRate,int channels)
        {
            ValidateRecordingFormat(sampleRate,channels);
            return await StartRecordingCoreAsync(filePath,sampleRate,channels).ConfigureAwait(false);
        }

        private static void ValidateRecordingFormat(int sampleRate,int channels)
        {
            if(sampleRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(sampleRate),@"采样率必须大于 0");
            if(channels < 1 || channels > 2)
                throw new ArgumentOutOfRangeException(nameof(channels),@"声道数只能是 1 或 2");
        }

        private static async Task<string> StartRecordingCoreAsync(string filePath,int sampleRate,int channels)
        {
            try
            {
                // 使用Task.Run将录音操作放到线程池线程中执行
                return await Task.Run(() =>
                {
                    // 先停掉上一次录音，避免两个 WaveInEvent 同时写盘、旧写入器永不关闭
                    StopRecording();

                    lock(_recordingLock)
                    {
                        var recorder = new WaveInEvent();
                        if(sampleRate > 0 && channels > 0)
                        {
                            recorder.WaveFormat = new WaveFormat(sampleRate,16,channels);
                        }
                        // 设置录音数据可用时的回调
                        recorder.DataAvailable += OnRecordingDataAvailable;

                        WaveFileWriter writer = null;
                        try
                        {
                            // 初始化音频写入器
                            writer = new WaveFileWriter(filePath,recorder.WaveFormat);
                            _audioRecorder = recorder;
                            _audioWriter = writer;
                            SecondsRecorded = 0;
                            // 开始录音
                            recorder.StartRecording();
                            return "True";
                        }
                        catch
                        {
                            // 失败时把半成品全部释放，避免下一次 StartRecording 覆盖后泄漏
                            _audioRecorder = null;
                            _audioWriter = null;
                            if(writer != null)
                            {
                                try { writer.Close(); } catch(Exception) { }
                            }
                            try { recorder.Dispose(); } catch(Exception) { }
                            throw;
                        }
                    }
                }).ConfigureAwait(false);
            }
            catch(Exception ex)
            {
                return $"[False]{ex.Message}";
            }
        }

        #endregion

        #region 停止录音

        /// <summary>
        /// 停止录音并释放写入器；可重复调用，不抛异常
        /// </summary>
        public static void StopRecording()
        {
            WaveInEvent recorder;
            WaveFileWriter writer;
            lock(_recordingLock)
            {
                recorder = _audioRecorder;
                writer = _audioWriter;
                _audioRecorder = null;
                _audioWriter = null;
            }

            if(recorder != null)
            {
                try { recorder.StopRecording(); } catch(Exception) { }
                try { recorder.Dispose(); } catch(Exception) { }
            }

            if(writer != null)
            {
                // 回调写盘持有同一把锁，这里等它写完再关文件
                lock(_recordingLock)
                {
                    try { writer.Close(); } catch(Exception) { }
                }
            }
        }

        #endregion
    }
}
