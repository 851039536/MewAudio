using NAudio.Wave;
using System;
using System.IO;

namespace MewAudio
{
    public static partial class AudioHelper
    {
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
                    using(var waveStream = OpenWaveStream(audioFilePath))
                    {
                        return AnalyzeWaveStream(waveStream,out decibel,out dominantFrequency);
                    }
                }
                catch
                {
                    decibel = 0;
                    dominantFrequency = 0;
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
            /// <returns>是否分析成功；失败时两个 out 参数均为 0</returns>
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
                    decibel = 0;
                    dominantFrequency = 0;
                    return false;
                }
            }

            /// <summary>
            /// 打开可分析的音频流。
            /// AudioFileReader 走 ACM 转换，遇到 WAVE_FORMAT_EXTENSIBLE 会抛 MmException，
            /// 此时退回 WaveFileReader 直接读原始采样。
            /// </summary>
            private static WaveStream OpenWaveStream(string audioFilePath)
            {
                try
                {
                    return new AudioFileReader(audioFilePath);
                }
                catch(Exception)
                {
                    return new WaveFileReader(audioFilePath);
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
                    WaveFormat format = NormalizeSampleFormat(waveStream.WaveFormat);
                    if(format == null || format.Channels <= 0 || format.BlockAlign <= 0)
                        return false;

                    // 按 1 秒一块流式读取，避免把长文件整体载入内存
                    int chunkSize = format.SampleRate * format.BlockAlign;
                    if(chunkSize <= 0)
                        chunkSize = format.BlockAlign * 1024;

                    byte[] buffer = new byte[chunkSize];
                    var statistics = new AudioStatistics(format);
                    int bytesRead;
                    while((bytesRead = waveStream.Read(buffer,0,buffer.Length)) > 0)
                    {
                        statistics.Add(buffer,bytesRead);
                    }

                    if(statistics.TotalFrames == 0)
                        return false;

                    decibel = statistics.GetDecibel();
                    dominantFrequency = statistics.GetDominantFrequency() / 1000f; // 转换为kHz
                    return true;
                }
                catch
                {
                    // 失败时两个 out 必须归零，调用方据此判断结果是否可用
                    decibel = 0;
                    dominantFrequency = 0;
                    return false;
                }
            }
        }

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
        /// <exception cref="NotSupportedException">音频编码不在支持范围内</exception>
        /// <exception cref="ArgumentOutOfRangeException">阈值或最短时长小于 0</exception>
        public static bool ContainsValidAudio(string filePath,
                                              float silenceThreshold = DefaultSilenceThreshold,
                                              double minDuration = 0.5)
        {
            if(silenceThreshold < 0)
                throw new ArgumentOutOfRangeException(nameof(silenceThreshold),@"静音阈值不能为负数");
            if(minDuration < 0)
                throw new ArgumentOutOfRangeException(nameof(minDuration),@"有效音频最短时长不能为负数");

            using(var reader = new WaveFileReader(filePath))
            {
                // EXTENSIBLE 的 SubFormat 就是普通 PCM，先归一化再判断
                WaveFormat format = NormalizeSampleFormat(reader.WaveFormat);
                if(format == null)
                {
                    throw new NotSupportedException("仅支持PCM/IEEE浮点格式音频");
                }

                byte[] sampleBuffer = new byte[format.SampleRate * format.BlockAlign]; // 1秒缓冲区
                int bytesRead;
                double validDuration = 0;

                while((bytesRead = reader.Read(sampleBuffer,0,sampleBuffer.Length)) > 0)
                {
                    if(IsAudioActive(sampleBuffer,bytesRead,format,silenceThreshold))
                    {
                        validDuration += (double)bytesRead / format.AverageBytesPerSecond;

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
            int blockAlign = format.BlockAlign;
            if(blockAlign <= 0)
                return false;

            int bytesPerSample = BytesPerSample(format);
            int frames = bytesRead / blockAlign;
            int offset = 0;
            float maxAmplitude = 0f;

            for(int frame = 0 ; frame < frames ; frame++)
            {
                for(int channel = 0 ; channel < format.Channels ; channel++)
                {
                    float amplitude = Math.Abs(DecodeSample(buffer,offset,format));
                    if(amplitude > maxAmplitude)
                        maxAmplitude = amplitude;
                    offset += bytesPerSample;
                }
            }

            return maxAmplitude > threshold;
        }

        #endregion
    }
}
