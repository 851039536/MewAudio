using NAudio.CoreAudioApi;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;

namespace MewAudio
{
    /// <summary>
    /// NAudio 音频帮助库：录音/播放、音量与静音控制、设备管理、音频分析与静音检测。
    /// 全部能力通过静态成员暴露，无需实例化。
    /// </summary>
    public static partial class AudioHelper
    {
        #region 初始化音频设备

        private static readonly MMDevice device;
        private static readonly AudioEndpointVolume endpointVolume;

        /// <summary>
        /// 初始化音频设备
        /// </summary>
        static AudioHelper()
        {
            // 获取默认音频输出设备
            var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            // 获取音频设备的音量控制
            endpointVolume = device.AudioEndpointVolume;
        }

        #endregion

        #region 控制台录音播放

        #region 录音配置

        private static WaveInEvent _audioRecorder;
        private static WaveFileWriter _audioWriter;

        /// <summary>
        /// 记录已录制的秒数
        /// </summary>
        public static int SecondsRecorded { get; private set; }

        /// <summary>
        /// 录音数据可用时的回调处理
        /// </summary>
        /// <param name="sender">触发事件的对象</param>
        /// <param name="e">事件数据</param>
        private static void OnRecordingDataAvailable(object sender,WaveInEventArgs e)
        {
            // 写入录音数据
            _audioWriter.Write(e.Buffer,0,e.BytesRecorded);
            // 计算已录制的秒数
            SecondsRecorded = (int)_audioWriter.Length / _audioWriter.WaveFormat.AverageBytesPerSecond;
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
        /// 异步开始录音，限控制台程序
        /// </summary>
        /// <param name="filePath">录音文件保存路径</param>
        /// <returns>录音启动结果，"True"表示成功，"False"加上错误信息表示失败</returns>
        public static async Task<string> StartRecordingAsync(string filePath)
        {
            try
            {
                // 使用Task.Run将录音操作放到线程池线程中执行
                return await Task.Run(() =>
                {
                    // 初始化录音设备
                    _audioRecorder = new WaveInEvent();
                    // 设置录音数据可用时的回调
                    _audioRecorder.DataAvailable += OnRecordingDataAvailable;
                    // 初始化音频写入器
                    _audioWriter = new WaveFileWriter(filePath, _audioRecorder.WaveFormat);
                    // 开始录音
                    _audioRecorder.StartRecording();
                    return "True";
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return $"[False]{ex.Message}";
            }
        }
        #endregion

        #region 停止录音

        /// <summary>
        /// 停止录音
        /// </summary>
        public static void StopRecording()
        {
            _audioRecorder?.StopRecording();
            _audioRecorder?.Dispose();
            _audioWriter?.Close();
            _audioWriter = null;
        }

        #endregion

        #region 新增音频分析功能

        /// <summary>
        /// 音频分析工具类 (与录音功能完全分离)
        /// </summary>
        public static class AudioAnalyzer
        {
            /// <summary>
            /// 从音频文件分析分贝值和主频率
            /// </summary>
            /// <param name="audioFilePath">音频文件路径</param>
            /// <param name="decibel">输出的分贝值</param>
            /// <param name="dominantFrequency">输出的主频率(kHz)</param>
            /// <returns>是否分析成功</returns>
            public static bool AnalyzeAudioFile(string audioFilePath,out float decibel,out float dominantFrequency)
            {
                decibel = 0;
                dominantFrequency = 0;
                try
                {
                    using(var audioFile = new AudioFileReader(audioFilePath))
                    {
                        return AnalyzeWaveStream(audioFile,out decibel,out dominantFrequency);
                    }
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// 从字节数组分析分贝值和主频率
            /// </summary>
            /// <param name="audioData">音频数据</param>
            /// <param name="waveFormat">音频格式</param>
            /// <param name="decibel">输出的分贝值</param>
            /// <param name="dominantFrequency">输出的主频率(kHz)</param>
            /// <returns>是否分析成功</returns>
            public static bool AnalyzeAudioData(byte[] audioData,WaveFormat waveFormat,out float decibel,out float dominantFrequency)
            {
                decibel = 0;
                dominantFrequency = 0;
                try
                {
                    using(var memoryStream = new MemoryStream(audioData))
                        using(var waveStream = new RawSourceWaveStream(memoryStream,waveFormat))
                        {
                            return AnalyzeWaveStream(waveStream,out decibel,out dominantFrequency);
                        }
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// 从 Wave 流分析音频
            /// </summary>
            private static bool AnalyzeWaveStream(WaveStream waveStream,out float decibel,out float dominantFrequency)
            {
                decibel = 0;
                dominantFrequency = 0;
                try
                {
                    // 读取整个音频数据到缓冲区
                    byte[] buffer = new byte[waveStream.Length];
                    int bytesRead = waveStream.Read(buffer,0,buffer.Length);
                    if(bytesRead == 0)
                        return false;
                    // 计算分贝值
                    decibel = CalculateDecibelLevel(buffer,waveStream.WaveFormat);
                    // 计算主频率
                    dominantFrequency = CalculateDominantFrequency(buffer,waveStream.WaveFormat) / 1000f; // 转换为kHz
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// 计算分贝值
            /// </summary>
            /// <param name="audioData">音频数据</param>
            /// <param name="format">音频格式</param>
            /// <returns>分贝值，静音时返回 <see cref="float.MinValue"/></returns>
            private static float CalculateDecibelLevel(byte[] audioData,WaveFormat format)
            {
                float max = 0;
                if(format.BitsPerSample == 16)
                {
                    for(int i = 0 ; i < audioData.Length ; i += 2)
                    {
                        short sample = BitConverter.ToInt16(audioData,i);
                        float sample32 = sample / 32768f;
                        if(sample32 < 0) sample32 = -sample32;
                        if(sample32 > max) max = sample32;
                    }
                } else if(format.BitsPerSample == 32)
                {
                    for(int i = 0 ; i < audioData.Length ; i += 4)
                    {
                        float sample = BitConverter.ToSingle(audioData,i);
                        if(sample < 0) sample = -sample;
                        if(sample > max) max = sample;
                    }
                }

                if(max == 0)
                    return float.MinValue; // 静音
                return 20 * (float)Math.Log10(max);
            }

            /// <summary>
            /// 计算主频率(Hz)
            /// </summary>
            /// <param name="audioData">音频数据</param>
            /// <param name="format">音频格式</param>
            /// <returns>主频率，限制在 20~20000Hz</returns>
            private static float CalculateDominantFrequency(byte[] audioData,WaveFormat format)
            {
                // 转换为浮点样本
                float[] samples;
                if(format.BitsPerSample == 16)
                {
                    samples = new float[audioData.Length / 2];
                    for(int i = 0 ; i < audioData.Length ; i += 2)
                    {
                        short sample = BitConverter.ToInt16(audioData,i);
                        samples[i / 2] = sample / 32768f;
                    }
                } else if(format.BitsPerSample == 32)
                {
                    samples = new float[audioData.Length / 4];
                    for(int i = 0 ; i < audioData.Length ; i += 4)
                    {
                        samples[i / 4] = BitConverter.ToSingle(audioData,i);
                    }
                } else
                {
                    return 0;
                }

                // 简单的频率分析(实际应用中应使用FFT)
                // 这里简化为寻找过零率最高的频率范围
                int zeroCrossings = 0;
                for(int i = 1 ; i < samples.Length ; i++)
                {
                    if(Math.Sign(samples[i - 1]) != Math.Sign(samples[i]))
                    {
                        zeroCrossings++;
                    }
                }

                // 估算频率(Hz)
                float duration = (float)samples.Length / format.SampleRate;
                float estimatedFrequency = zeroCrossings / (2 * duration);
                // 限制在可听范围内
                return Math.Max(20,Math.Min(20000,estimatedFrequency));
            }
        }

        #endregion

        #region 播放录音文件

        /// <summary>
        /// 弹窗循环播放录音
        /// </summary>
        /// <param name="filePath">wav文件路径</param>
        /// <returns>播放结果，"True"表示有声音，"False"表示无声音或发生错误</returns>
        public static string PlayRecording(string filePath)
        {
            try
            {
                StopRecording();

                // 使用NAudio的WaveFileReader检查文件是否有效
                using(var reader = new WaveFileReader(filePath))
                {
                    if(reader.WaveFormat.Encoding != WaveFormatEncoding.Pcm && reader.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
                    {
                        return "False 不支持的音频编码格式";
                    }
                }

                using(var player = new SoundPlayer(filePath))
                {
                    player.PlayLooping();
                    if(!MesBox("测试录音回放，是否有声音输出？","录音检测"))
                    {
                        player.Stop();
                        return "False 播放取消";
                    }

                    player.Stop();
                    Thread.Sleep(300);
                    return "True";
                }
            }
            catch(Exception e)
            {
                return $"False {e.Message}";
            }
        }

        #endregion

        #endregion

        #region 音频功能

        #region 播放当前设备音乐

        /// <summary>
        /// 播放当前设备音乐
        /// </summary>
        /// <param name="filePath">音频文件路径</param>
        /// <returns>是否成功发起播放</returns>
        public static bool PlayMusic(string filePath)
        {
            try
            {
                using(var player = new SoundPlayer(filePath))
                {
                    player.Play();
                    return true;
                }
            }
            catch(Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 播放当前设备音乐，等待指定时长后停止
        /// </summary>
        /// <param name="filePath">文件路径</param>
        /// <param name="sel">等待时间（毫秒）</param>
        /// <returns>是否成功发起播放</returns>
        public static bool PlayMusic(string filePath,int sel)
        {
            bool ret = PlayMusic(filePath);
            Thread.Sleep(sel);
            StopMusic();
            return ret;
        }

        /// <summary>
        /// 停止音乐
        /// </summary>
        public static void StopMusic()
        {
            try
            {
                using(var player = new SoundPlayer())
                {
                    player.Stop();
                }
            }
            catch(Exception)
            {
                // ignored
            }
        }

        #endregion

        #region 获取当前音频设备名称

        /// <summary>
        /// 获取当前音频设备名称
        /// </summary>
        /// <returns>音频设备名称</returns>
        public static string GetDeviceName()
        {
            return device.FriendlyName;
        }

        #endregion

        #region 获取默认音频捕获设备的峰值电平

        /// <summary>
        /// 获取默认音频捕获设备的峰值电平
        /// </summary>
        /// <returns>峰值电平的字符串表示</returns>
        public static string GetDefaultPeakValue()
        {
            using(var enumerator = new MMDeviceEnumerator())
            {
                // 获取默认音频捕获设备
                var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console);
                // 获取音频设备的峰值电平信息
                var meterInfo = device.AudioMeterInformation;
                // 获取当前的峰值电平值
                float peakValue = meterInfo.MasterPeakValue;
                return $"{peakValue}";
            }
        }

        #endregion

        #region 读取音频设备信息

        /// <summary>
        /// 读取当前音频设备信息
        /// </summary>
        /// <returns>设备名、设备友好名、状态、数据流与设备 ID 组成的列表</returns>
        public static List<string> GetAudioDeviceInfo()
        {
            var name = new List<string>();
            var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console);
            name.Add(device.FriendlyName);
            name.Add(device.DeviceFriendlyName);
            name.Add(device.State.ToString());
            name.Add(device.DataFlow.ToString());
            name.Add(device.ID);
            return name;
        }

        #endregion

        #region 读取音频设备信息

        /// <summary>
        /// 获取系统中所有扬声器设备的名称
        /// </summary>
        /// <returns>扬声器设备名称的列表</returns>
        public static List<string> GetSpeakerDeviceNames()
        {
            var speakerNames = new List<string>();
            try
            {
                // 获取所有扬声器设备
                var deviceEnumerator = new MMDeviceEnumerator();
                var devices = deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active);

                // 遍历并添加每个扬声器的名称到列表中
                foreach(var device in devices)
                {
                    speakerNames.Add(device.DeviceFriendlyName);
                }
            }
            catch(Exception ex)
            {
                Console.WriteLine($@"获取扬声器设备名称时发生错误: {ex.Message}");
            }

            return speakerNames;
        }

        #endregion

        #endregion

        #region 音量设置

        #region 获取当前全局音量

        /// <summary>
        /// 获取当前全局音量
        /// </summary>
        /// <returns>当前音量值，范围为0.0到1.0</returns>
        public static float GetVolume()
        {
            return endpointVolume.MasterVolumeLevelScalar;
        }

        #endregion

        #region 获取当前静音状态

        /// <summary>
        /// 获取当前静音状态
        /// </summary>
        /// <returns>当前静音状态</returns>
        public static bool GetMute()
        {
            return endpointVolume.Mute;
        }

        #endregion

        #region 获取音频设备状态

        /// <summary>
        /// 获取音频设备状态
        /// </summary>
        /// <returns>音频设备状态</returns>
        public static string GetDeviceState()
        {
            return device.State.ToString();
        }

        #endregion

        #region 设置全局音量

        /// <summary>
        /// 设置全局音量
        /// </summary>
        /// <param name="volume">音量值，范围为0.0到1.0</param>
        public static void SetVolume(float volume)
        {
            if(volume < 0.0f || volume > 1.0f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume),@"音量值必须在0.0到1.0之间");
            }

            endpointVolume.MasterVolumeLevelScalar = volume;
            Console.WriteLine($@"音量已设置为 {volume * 100}%");
        }

        #endregion

        #region 设置全局静音状态

        /// <summary>
        /// 设置全局静音状态
        /// </summary>
        /// <param name="mute">是否静音</param>
        public static void SetMute(bool mute)
        {
            endpointVolume.Mute = mute;
            Console.WriteLine(mute ? "已静音" : "已取消静音");
        }

        #endregion

        #region 切换全局静音状态

        /// <summary>
        /// 切换全局静音状态
        /// </summary>
        public static void ToggleMute()
        {
            endpointVolume.Mute = !endpointVolume.Mute;
            Console.WriteLine(endpointVolume.Mute ? "已静音" : "已取消静音");
        }

        #endregion

        #endregion

        #region 录音功能

        #region 设置所有录音设备的音量

        /// <summary>
        /// 设置所有录音设备的音量
        /// </summary>
        /// <param name="volume">音量值，范围从0.0（静音）到1.0（最大音量）</param>
        public static void SetAllRecordingVolume(float volume)
        {
            if(volume < 0.0f || volume > 1.0f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume),@"False 音量值必须在0.0到1.0之间");
            }

            // 获取所有录音设备
            var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active);
            // 设置每个录音设备的音量
            foreach(var ret in devices)
            {
                ret.AudioEndpointVolume.MasterVolumeLevelScalar = volume;
                Console.WriteLine($@"设置设备 {ret.FriendlyName} 的音量为 {volume * 100}%");
            }
        }

        #endregion

        #region 获取所有录音装置

        /// <summary>
        /// 获取所有活动状态的录音装置
        /// </summary>
        /// <returns>录音设备名称列表</returns>
        public static List<string> GetAllMicrophones()
        {
            var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active);
            return devices.Select(ret => ret.FriendlyName).ToList();
        }

        /// <summary>
        /// 获取所有活动状态的播放装置
        /// </summary>
        /// <returns>播放设备名称列表</returns>
        public static List<string> GetAllSpeakers()
        {
            var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active);
            return devices.Select(ret => ret.FriendlyName).ToList();
        }

        #endregion

        #endregion

        #region 音频静音检测

        /// <summary>
        /// 分贝值转幅度值：10^(dB/20)。例如 -60dB → 0.001。
        /// </summary>
        /// <param name="dB">分贝值</param>
        /// <returns>幅度值</returns>
        public static float DecibelToAmplitude(float dB)
        {
            return (float)Math.Pow(10,dB / 20.0);
        }

        // 默认静音阈值（根据16位PCM音频标准化）
        private const float DefaultSilenceThreshold = 0.0005f; // 约-66dB

        /// <summary>
        /// 检测音频文件是否包含有效音频
        /// </summary>
        /// <param name="filePath">音频文件路径</param>
        /// <param name="silenceThreshold">静音阈值（0-1.0）</param>
        /// <param name="minDuration">有效音频最小持续时间（秒）</param>
        /// <returns>是否包含有效音频</returns>
        public static bool ContainsValidAudio(string filePath,
                                              float silenceThreshold = DefaultSilenceThreshold,
                                              double minDuration = 0.5)
        {
            using(var reader = new WaveFileReader(filePath))
            {
                // 验证音频格式
                if(reader.WaveFormat.Encoding != WaveFormatEncoding.Pcm &&
                   reader.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
                {
                    throw new NotSupportedException("仅支持PCM/IEEE浮点格式音频");
                }

                int bytesPerSample = reader.WaveFormat.BitsPerSample / 8;
                byte[] sampleBuffer = new byte[reader.WaveFormat.SampleRate * bytesPerSample]; // 1秒缓冲区
                int bytesRead;
                double validDuration = 0;

                while((bytesRead = reader.Read(sampleBuffer,0,sampleBuffer.Length)) > 0)
                {
                    if(IsAudioActive(sampleBuffer,bytesRead,reader.WaveFormat,silenceThreshold))
                    {
                        validDuration += (double)bytesRead / reader.WaveFormat.AverageBytesPerSecond;

                        if(validDuration >= minDuration)
                            return true;
                    } else
                    {
                        validDuration = 0; // 重置有效时长计数器
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// 检测音频缓冲区是否包含有效信号
        /// </summary>
        private static bool IsAudioActive(byte[] buffer,int bytesRead,WaveFormat format,float threshold)
        {
            float maxAmplitude = 0f;
            if(format.Encoding == WaveFormatEncoding.Pcm)
            {
                if(format.BitsPerSample == 16)
                {
                    // 16位PCM处理
                    for(int i = 0 ; i < bytesRead ; i += 2)
                    {
                        short sample = BitConverter.ToInt16(buffer,i);
                        float sampleAmplitude = Math.Abs(sample / 32768f);
                        maxAmplitude = Math.Max(maxAmplitude,sampleAmplitude);
                    }
                }
            } else if(format.Encoding == WaveFormatEncoding.IeeeFloat)
            {
                // 32位浮点处理
                for(int i = 0 ; i < bytesRead ; i += 4)
                {
                    float sample = BitConverter.ToSingle(buffer,i);
                    maxAmplitude = Math.Max(maxAmplitude,Math.Abs(sample));
                }
            }

            return maxAmplitude > threshold;
        }

        #endregion
    }
}
