using NAudio.Wave;
using System;

namespace MewAudio
{
    public static partial class AudioHelper
    {
        #region 采样格式解码

        // WAVE_FORMAT_EXTENSIBLE 里真正决定采样类型的是 SubFormat GUID
        private static readonly Guid PcmSubFormat = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid IeeeFloatSubFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        /// <summary>
        /// 把 WAVE_FORMAT_EXTENSIBLE 折算成标准 PCM/IEEE 格式，并确认位深可解码。
        /// 很多工具（包括 NAudio 的 WaveFileWriter）写出的 WAV 都是 EXTENSIBLE，
        /// 但其 SubFormat 就是普通 PCM，不能按“不支持的编码”处理。
        /// </summary>
        /// <param name="format">原始音频格式</param>
        /// <returns>可直接解码的标准格式；无法解码时返回 null</returns>
        internal static WaveFormat NormalizeSampleFormat(WaveFormat format)
        {
            if(format == null)
                return null;

            if(format.Encoding == WaveFormatEncoding.Extensible)
            {
                var extensible = format as WaveFormatExtensible;
                if(extensible != null)
                {
                    WaveFormat standard = extensible.ToStandardWaveFormat();
                    // 未知 SubFormat 时 ToStandardWaveFormat 会原样返回
                    if(standard is WaveFormatExtensible)
                        return null;
                    format = standard;
                } else
                {
                    // WaveFileReader 把 EXTENSIBLE 头读成 WaveFormatExtraData，
                    // SubFormat 只能从原始扩展字节里取
                    bool isFloat;
                    if(!TryReadExtensibleSubFormat(format,out isFloat))
                        return null;

                    format = isFloat
                        ? WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,format.Channels)
                        : WaveFormat.CreateCustomFormat(WaveFormatEncoding.Pcm,format.SampleRate,format.Channels,
                                                        format.AverageBytesPerSecond,format.BlockAlign,format.BitsPerSample);
                }
            }

            if(format.Encoding == WaveFormatEncoding.IeeeFloat)
            {
                return format.BitsPerSample == 32 ? format : null;
            }

            if(format.Encoding == WaveFormatEncoding.Pcm)
            {
                switch(format.BitsPerSample)
                {
                    case 8:
                    case 16:
                    case 24:
                    case 32:
                        return format;
                }
            }

            return null;
        }

        /// <summary>
        /// 从 EXTENSIBLE 的扩展字节里解析 SubFormat。
        /// 布局：validBits(2) + channelMask(4) + SubFormat GUID(16)。
        /// </summary>
        private static bool TryReadExtensibleSubFormat(WaveFormat format,out bool isFloat)
        {
            isFloat = false;
            var extraData = format as WaveFormatExtraData;
            byte[] data = extraData == null ? null : extraData.ExtraData;
            if(data == null || data.Length < 22)
                return false;

            var guidBytes = new byte[16];
            Buffer.BlockCopy(data,6,guidBytes,0,16);
            var subFormat = new Guid(guidBytes);

            if(subFormat == PcmSubFormat)
                return true;

            if(subFormat == IeeeFloatSubFormat)
            {
                isFloat = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 单个采样的字节数（不含声道）
        /// </summary>
        internal static int BytesPerSample(WaveFormat format)
        {
            return format.BitsPerSample / 8;
        }

        /// <summary>
        /// 把缓冲区中的一个采样解码为 -1..1 的浮点值
        /// </summary>
        /// <param name="buffer">采样缓冲区</param>
        /// <param name="offset">采样起始偏移</param>
        /// <param name="format">已归一化的音频格式</param>
        /// <returns>浮点采样值</returns>
        internal static float DecodeSample(byte[] buffer,int offset,WaveFormat format)
        {
            switch(format.BitsPerSample)
            {
                case 8:
                    // WAV 的 8 位 PCM 是无符号数，128 为静音中点
                    return (buffer[offset] - 128) / 128f;
                case 16:
                    return BitConverter.ToInt16(buffer,offset) / 32768f;
                case 24:
                    {
                        int value = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
                        // 24 位是补码，最高位为 1 时需要符号扩展到 32 位
                        if((value & 0x800000) != 0)
                            value |= unchecked((int)0xFF000000);
                        return value / 8388608f;
                    }
                case 32:
                    if(format.Encoding == WaveFormatEncoding.IeeeFloat)
                        return BitConverter.ToSingle(buffer,offset);
                    return BitConverter.ToInt32(buffer,offset) / 2147483648f;
                default:
                    return 0f;
            }
        }

        #endregion

        #region 流式音频统计

        /// <summary>
        /// 流式统计多声道采样：峰值、能量与过零率。
        /// 逐块累加而不缓存整段音频，避免长文件把内存撑爆。
        /// </summary>
        private sealed class AudioStatistics
        {
            private readonly WaveFormat _format;
            private readonly int _channels;
            private readonly int _bytesPerSample;
            private readonly double[] _peak;
            private readonly double[] _energy;
            private readonly double[] _mean;
            private readonly long[] _frames;
            private readonly long[] _crossings;
            private readonly int[] _lastSign;

            public AudioStatistics(WaveFormat format)
            {
                _format = format;
                _channels = format.Channels;
                _bytesPerSample = BytesPerSample(format);
                _peak = new double[_channels];
                _energy = new double[_channels];
                _mean = new double[_channels];
                _frames = new long[_channels];
                _crossings = new long[_channels];
                _lastSign = new int[_channels];
            }

            /// <summary>
            /// 已统计的帧数（每帧包含全部声道）
            /// </summary>
            public long TotalFrames { get; private set; }

            /// <summary>
            /// 累加一块采样数据
            /// </summary>
            public void Add(byte[] buffer,int bytesRead)
            {
                int blockAlign = _format.BlockAlign;
                if(blockAlign <= 0)
                    return;

                int frames = bytesRead / blockAlign;
                int offset = 0;
                for(int frame = 0 ; frame < frames ; frame++)
                {
                    for(int channel = 0 ; channel < _channels ; channel++)
                    {
                        Accumulate(channel,DecodeSample(buffer,offset,_format));
                        offset += _bytesPerSample;
                    }
                }
                TotalFrames += frames;
            }

            /// <summary>
            /// 返回峰值分贝：20*log10(最大幅度)；全静音返回 <see cref="float.MinValue"/>
            /// </summary>
            public float GetDecibel()
            {
                double max = 0;
                for(int channel = 0 ; channel < _channels ; channel++)
                {
                    if(_peak[channel] > max)
                        max = _peak[channel];
                }

                if(max == 0)
                    return float.MinValue;
                return 20 * (float)Math.Log10(max);
            }

            /// <summary>
            /// 返回主频率(Hz)：取能量最大的声道做去直流后的过零率估算，夹在 20~20000Hz
            /// </summary>
            public float GetDominantFrequency()
            {
                if(_channels == 0 || _format.SampleRate <= 0)
                    return 0f;

                int dominant = 0;
                for(int channel = 1 ; channel < _channels ; channel++)
                {
                    if(_energy[channel] > _energy[dominant])
                        dominant = channel;
                }

                if(_frames[dominant] == 0)
                    return 0f;

                double duration = (double)_frames[dominant] / _format.SampleRate;
                if(duration <= 0)
                    return 0f;

                double frequency = _crossings[dominant] / (2 * duration);
                return (float)Math.Max(20,Math.Min(20000,frequency));
            }

            private void Accumulate(int channel,float sample)
            {
                double value = sample;
                double absolute = Math.Abs(value);
                if(absolute > _peak[channel])
                    _peak[channel] = absolute;

                _energy[channel] += value * value;
                _frames[channel]++;

                // 用运行均值近似直流分量，去掉后过零率不受直流偏置影响
                _mean[channel] += (value - _mean[channel]) / _frames[channel];

                double centered = value - _mean[channel];
                int sign = centered > 0 ? 1 : (centered < 0 ? -1 : 0);
                // 0 采样不产生换向，避免把静音段算成高频
                if(sign == 0)
                    return;

                if(_lastSign[channel] != 0 && sign != _lastSign[channel])
                    _crossings[channel]++;
                _lastSign[channel] = sign;
            }
        }

        #endregion
    }
}
