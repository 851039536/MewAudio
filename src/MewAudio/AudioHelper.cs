using NAudio.CoreAudioApi;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;

namespace MewAudio
{
    /// <summary>
    /// NAudio 音频帮助库：录音/播放、音量与静音控制、设备管理、音频分析与静音检测。
    /// 全部能力通过静态成员暴露，无需实例化。
    /// </summary>
    public static partial class AudioHelper
    {
        #region 初始化音频设备

        private static readonly object _deviceLock = new object();
        private static MMDevice _device;
        private static AudioEndpointVolume _endpointVolume;

        /// <summary>
        /// 获取默认播放设备；首次访问时才解析，避免纯计算 API 也依赖声卡
        /// </summary>
        private static MMDevice GetDefaultRenderDevice()
        {
            lock(_deviceLock)
            {
                if(!IsDeviceUsable(_device))
                {
                    ResetDeviceCache();
                    // MMDevice 独立于枚举器存活，枚举器用完即可释放
                    using(var enumerator = new MMDeviceEnumerator())
                    {
                        _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
                    }
                    _endpointVolume = _device.AudioEndpointVolume;
                }

                return _device;
            }
        }

        /// <summary>
        /// 获取默认播放设备的音量控制接口
        /// </summary>
        private static AudioEndpointVolume GetEndpointVolume()
        {
            lock(_deviceLock)
            {
                GetDefaultRenderDevice();
                return _endpointVolume;
            }
        }

        /// <summary>
        /// 判断缓存的设备是否仍可用（被拔掉或停用后要重新解析）
        /// </summary>
        private static bool IsDeviceUsable(MMDevice device)
        {
            if(device == null)
                return false;

            try
            {
                return device.State == DeviceState.Active;
            }
            catch(COMException)
            {
                return false;
            }
        }

        /// <summary>
        /// 丢弃缓存的默认播放设备
        /// </summary>
        private static void ResetDeviceCache()
        {
            if(_device != null)
            {
                try { _device.Dispose(); } catch(COMException) { }
                _device = null;
            }

            _endpointVolume = null;
        }

        /// <summary>
        /// 丢弃缓存的默认播放设备，下次访问时重新解析。
        /// 系统切换了默认输出设备、或设备被拔插后调用；不调用时继续操作旧设备。
        /// </summary>
        public static void RefreshAudioDevice()
        {
            lock(_deviceLock)
            {
                ResetDeviceCache();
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
                    WaveFormat format = NormalizeSampleFormat(reader.WaveFormat);
                    // SoundPlayer 只能播 8/16 位 PCM：浮点或 24/32 位会“播放成功但没声音”
                    if(format == null ||
                       format.Encoding != WaveFormatEncoding.Pcm ||
                       (format.BitsPerSample != 8 && format.BitsPerSample != 16))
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

        #region 音频功能

        #region 播放当前设备音乐

        private static readonly object _playbackLock = new object();
        private static SoundPlayer _musicPlayer;

        /// <summary>
        /// 播放当前设备音乐
        /// </summary>
        /// <param name="filePath">音频文件路径（只支持 wav）</param>
        /// <returns>是否成功发起播放</returns>
        public static bool PlayMusic(string filePath)
        {
            try
            {
                var player = new SoundPlayer(filePath);
                lock(_playbackLock)
                {
                    // 先停掉上一次播放，避免两个 SoundPlayer 叠加
                    StopMusicCore();
                    _musicPlayer = player;
                }

                player.Play();
                return true;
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
        /// <exception cref="ArgumentOutOfRangeException">等待时间为负数</exception>
        public static bool PlayMusic(string filePath,int sel)
        {
            if(sel < 0)
                throw new ArgumentOutOfRangeException(nameof(sel),@"等待时间不能为负数");

            bool ret = PlayMusic(filePath);
            Thread.Sleep(sel);
            StopMusic();
            return ret;
        }

        /// <summary>
        /// 停止音乐；可重复调用，不抛异常
        /// </summary>
        public static void StopMusic()
        {
            try
            {
                lock(_playbackLock)
                {
                    StopMusicCore();
                }
            }
            catch(Exception)
            {
                // ignored
            }
        }

        /// <summary>
        /// 停止并释放当前播放器（调用方需持有 <see cref="_playbackLock"/>）
        /// </summary>
        private static void StopMusicCore()
        {
            SoundPlayer player = _musicPlayer;
            _musicPlayer = null;
            if(player == null)
                return;

            try
            {
                player.Stop();
            }
            finally
            {
                player.Dispose();
            }
        }

        #endregion

        #region 获取当前音频设备名称

        /// <summary>
        /// 获取当前音频设备名称（默认播放设备的端点名，如“扬声器 (Realtek(R) Audio)”）
        /// </summary>
        /// <returns>音频设备名称</returns>
        public static string GetDeviceName()
        {
            return GetDefaultRenderDevice().FriendlyName;
        }

        #endregion

        #region 获取默认音频捕获设备的峰值电平

        /// <summary>
        /// 获取默认音频捕获设备的峰值电平
        /// </summary>
        /// <returns>峰值电平的字符串表示（InvariantCulture，可直接解析）</returns>
        public static string GetDefaultPeakValue()
        {
            return GetDefaultPeakValueAsFloat().ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 获取默认音频捕获设备的峰值电平（数值形式）
        /// </summary>
        /// <returns>0.0 到 1.0 的峰值电平</returns>
        public static float GetDefaultPeakValueAsFloat()
        {
            using(var enumerator = new MMDeviceEnumerator())
            using(var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console))
            {
                // 获取音频设备的峰值电平信息
                return device.AudioMeterInformation.MasterPeakValue;
            }
        }

        #endregion

        #region 读取音频设备信息

        /// <summary>
        /// 读取默认录音设备信息（沿用迁出前的 Capture + Console 角色）
        /// </summary>
        /// <returns>设备名、设备友好名、状态、数据流与设备 ID 组成的列表</returns>
        public static List<string> GetAudioDeviceInfo()
        {
            var name = new List<string>();
            using(var enumerator = new MMDeviceEnumerator())
            using(var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console))
            {
                name.Add(device.FriendlyName);
                name.Add(device.DeviceFriendlyName);
                name.Add(device.State.ToString());
                name.Add(device.DataFlow.ToString());
                name.Add(device.ID);
            }

            return name;
        }

        #endregion

        #region 获取所有扬声器设备名称

        /// <summary>
        /// 获取系统中所有扬声器设备的名称。
        /// 注意：返回的是驱动层的设备名（DeviceFriendlyName），与 <see cref="GetAllSpeakers"/>
        /// 返回的端点名（FriendlyName）不是同一个字符串，沿用迁出前的行为。
        /// </summary>
        /// <returns>扬声器设备名称的列表</returns>
        public static List<string> GetSpeakerDeviceNames()
        {
            var speakerNames = new List<string>();
            try
            {
                // 获取所有扬声器设备
                using(var deviceEnumerator = new MMDeviceEnumerator())
                {
                    var devices = deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active);

                    // 遍历并添加每个扬声器的名称到列表中
                    foreach(var device in devices)
                    {
                        using(device)
                        {
                            speakerNames.Add(device.DeviceFriendlyName);
                        }
                    }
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
            return GetEndpointVolume().MasterVolumeLevelScalar;
        }

        #endregion

        #region 获取当前静音状态

        /// <summary>
        /// 获取当前静音状态
        /// </summary>
        /// <returns>当前静音状态</returns>
        public static bool GetMute()
        {
            return GetEndpointVolume().Mute;
        }

        #endregion

        #region 获取音频设备状态

        /// <summary>
        /// 获取音频设备状态
        /// </summary>
        /// <returns>音频设备状态</returns>
        public static string GetDeviceState()
        {
            return GetDefaultRenderDevice().State.ToString();
        }

        #endregion

        #region 设置全局音量

        /// <summary>
        /// 设置全局音量
        /// </summary>
        /// <param name="volume">音量值，范围为0.0到1.0</param>
        /// <exception cref="ArgumentOutOfRangeException">音量越界或为 NaN</exception>
        public static void SetVolume(float volume)
        {
            if(float.IsNaN(volume) || volume < 0.0f || volume > 1.0f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume),@"音量值必须在0.0到1.0之间");
            }

            GetEndpointVolume().MasterVolumeLevelScalar = volume;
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
            GetEndpointVolume().Mute = mute;
            Console.WriteLine(mute ? "已静音" : "已取消静音");
        }

        #endregion

        #region 切换全局静音状态

        /// <summary>
        /// 切换全局静音状态
        /// </summary>
        public static void ToggleMute()
        {
            AudioEndpointVolume volume = GetEndpointVolume();
            volume.Mute = !volume.Mute;
            Console.WriteLine(volume.Mute ? "已静音" : "已取消静音");
        }

        #endregion

        #endregion

        #region 录音功能

        #region 设置所有录音设备的音量

        /// <summary>
        /// 设置所有录音设备的音量
        /// </summary>
        /// <param name="volume">音量值，范围从0.0（静音）到1.0（最大音量）</param>
        /// <exception cref="ArgumentOutOfRangeException">音量越界或为 NaN</exception>
        public static void SetAllRecordingVolume(float volume)
        {
            if(float.IsNaN(volume) || volume < 0.0f || volume > 1.0f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume),@"False 音量值必须在0.0到1.0之间");
            }

            // 获取所有录音设备并逐个设置
            using(var enumerator = new MMDeviceEnumerator())
            {
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active);
                foreach(var device in devices)
                {
                    using(device)
                    {
                        device.AudioEndpointVolume.MasterVolumeLevelScalar = volume;
                        Console.WriteLine($@"设置设备 {device.FriendlyName} 的音量为 {volume * 100}%");
                    }
                }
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
            return GetActiveDeviceNames(DataFlow.Capture);
        }

        /// <summary>
        /// 获取所有活动状态的播放装置
        /// </summary>
        /// <returns>播放设备名称列表</returns>
        public static List<string> GetAllSpeakers()
        {
            return GetActiveDeviceNames(DataFlow.Render);
        }

        /// <summary>
        /// 枚举指定数据流的活动设备端点名（FriendlyName）
        /// </summary>
        private static List<string> GetActiveDeviceNames(DataFlow dataFlow)
        {
            var names = new List<string>();
            using(var enumerator = new MMDeviceEnumerator())
            {
                var devices = enumerator.EnumerateAudioEndPoints(dataFlow,DeviceState.Active);
                foreach(var device in devices)
                {
                    using(device)
                    {
                        names.Add(device.FriendlyName);
                    }
                }
            }

            return names;
        }

        #endregion

        #endregion
    }
}
