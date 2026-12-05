using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using NAudio.Wave;

namespace MewAudio.Tests
{
    /// <summary>
    /// DTMF 解码结果。
    /// </summary>
    internal sealed class DtmfDecodeResult
    {
        /// <summary>
        /// 解码出的数字序列（按出现顺序）；未识别到数字时为空字符串。
        /// </summary>
        public string Digits { get; set; }

        /// <summary>
        /// 归一化前的全局峰值（0-1），用于判断“有没有声音”。
        /// </summary>
        public float Peak { get; set; }

        /// <summary>
        /// 各声道归一化前的 RMS，用于检查是否丢声道。
        /// </summary>
        public float[] ChannelRms { get; set; }

        /// <summary>
        /// 被保留下来的数字里最强的双音幅度（归一化后），用于失败时参考。
        /// </summary>
        public float Confidence { get; set; }
    }

    /// <summary>
    /// 测试专用的 DTMF 解码器。
    /// 用标准双音频率识别“123”，替代人耳判断“播放出来的是不是 123”；
    /// 不做语音识别，因此不依赖系统语音包。
    /// </summary>
    internal static class DtmfDecoder
    {
        /// <summary>低频组（Hz），对应键盘的 1/4/7/* 行</summary>
        public static readonly int[] LowFrequencies = { 697,770,852,941 };

        /// <summary>高频组（Hz），对应键盘的 1/2/3 列；不检测 1633Hz 的 A-D 列，减少误判</summary>
        public static readonly int[] HighFrequencies = { 1209,1336,1477 };

        private static readonly char[,] DigitTable =
        {
            { '1','2','3' },
            { '4','5','6' },
            { '7','8','9' },
            { '*','0','#' }
        };

        private const double MinFrameRms = 0.01;
        private const double MinToneAmplitude = 0.06;
        private const double MinToneSum = 0.25;
        private const int MinRunFrames = 3;
        private const int WindowMilliseconds = 40;
        private const int HopMilliseconds = 20;
        private const double SilencePeak = 1e-4;

        /// <summary>
        /// 取某个数字对应的低频/高频索引。
        /// </summary>
        /// <param name="digit">DTMF 数字</param>
        /// <param name="lowIndex">低频索引</param>
        /// <param name="highIndex">高频索引</param>
        /// <returns>数字是否受支持</returns>
        public static bool TryGetTone(char digit,out int lowIndex,out int highIndex)
        {
            for(int low = 0 ; low < LowFrequencies.Length ; low++)
            {
                for(int high = 0 ; high < HighFrequencies.Length ; high++)
                {
                    if(DigitTable[low,high] == digit)
                    {
                        lowIndex = low;
                        highIndex = high;
                        return true;
                    }
                }
            }

            lowIndex = -1;
            highIndex = -1;
            return false;
        }

        /// <summary>
        /// 从 WAV 的采样字节解码数字序列。
        /// </summary>
        /// <param name="payload">WAV data 段的原始字节</param>
        /// <param name="format">音频格式（支持 PCM 8/16/24/32、IEEE float 32 与 EXTENSIBLE）</param>
        /// <returns>解码结果；无法解码时返回空结果</returns>
        public static DtmfDecodeResult Decode(byte[] payload,WaveFormat format)
        {
            DtmfDecodeResult empty = CreateEmpty();
            if(payload == null || payload.Length == 0 || format == null)
                return empty;

            WaveFormat normalized = NormalizeFormat(format);
            if(normalized == null || normalized.Channels <= 0)
                return empty;

            try
            {
                using(var stream = new MemoryStream(payload,false))
                using(var raw = new RawSourceWaveStream(stream,normalized))
                {
                    ISampleProvider provider = raw.ToSampleProvider();
                    int channels = normalized.Channels;
                    var mono = new List<double>(payload.Length / 2);
                    var sumSquares = new double[channels];
                    long frames = 0;
                    float peak = 0f;
                    var buffer = new float[channels * 1024];

                    int read;
                    while((read = provider.Read(buffer,0,buffer.Length)) > 0)
                    {
                        // 某些解码器可能返回非整帧数据，按整帧处理，避免越界
                        int usable = read - read % channels;
                        for(int offset = 0 ; offset < usable ; offset += channels)
                        {
                            double sum = 0;
                            for(int channel = 0 ; channel < channels ; channel++)
                            {
                                float sample = buffer[offset + channel];
                                float absolute = Math.Abs(sample);
                                if(absolute > peak)
                                    peak = absolute;
                                sumSquares[channel] += (double)sample * sample;
                                sum += sample;
                            }
                            mono.Add(sum / channels);
                            frames++;
                        }
                    }

                    DtmfDecodeResult result = DecodeSamples(mono.ToArray(),normalized.SampleRate);
                    result.Peak = peak;
                    if(frames > 0)
                    {
                        var channelRms = new float[channels];
                        for(int channel = 0 ; channel < channels ; channel++)
                            channelRms[channel] = (float)Math.Sqrt(sumSquares[channel] / frames);
                        result.ChannelRms = channelRms;
                    }

                    return result;
                }
            }
            catch(Exception)
            {
                // 捕获数据可能是设备私有格式；解不出来按“没有识别到”处理，由调用方断言
                return empty;
            }
        }

        /// <summary>
        /// 从单声道浮点采样解码数字序列（单元测试可直接调用）。
        /// </summary>
        /// <param name="samples">单声道采样，-1..1；方法内部会去直流并归一化，调用方无需预处理</param>
        /// <param name="sampleRate">采样率(Hz)</param>
        /// <returns>解码结果</returns>
        public static DtmfDecodeResult DecodeSamples(double[] samples,int sampleRate)
        {
            DtmfDecodeResult result = CreateEmpty();
            if(samples == null || samples.Length == 0 || sampleRate <= 0)
                return result;

            int windowLength = Math.Max(1,sampleRate * WindowMilliseconds / 1000);
            int hopLength = Math.Max(1,sampleRate * HopMilliseconds / 1000);
            if(samples.Length < windowLength)
                return result;

            // 去直流后再按全局峰值归一化，避免录音增益、系统音量影响判定
            double mean = 0;
            for(int i = 0 ; i < samples.Length ; i++)
                mean += samples[i];
            mean /= samples.Length;

            double peak = 0;
            for(int i = 0 ; i < samples.Length ; i++)
            {
                samples[i] -= mean;
                double absolute = Math.Abs(samples[i]);
                if(absolute > peak)
                    peak = absolute;
            }

            result.Peak = (float)peak;
            if(peak < SilencePeak)
                return result;

            double scale = 1.0 / peak;
            double[] window = CreateHannWindow(windowLength);
            var frame = new double[windowLength];
            var frameDigits = new List<char>();
            var frameStrengths = new List<double>();

            for(int start = 0 ; start + windowLength <= samples.Length ; start += hopLength)
            {
                double sumSquares = 0;
                for(int i = 0 ; i < windowLength ; i++)
                {
                    frame[i] = samples[start + i] * scale;
                    sumSquares += frame[i] * frame[i];
                }

                if(Math.Sqrt(sumSquares / windowLength) < MinFrameRms)
                {
                    frameDigits.Add('\0');
                    frameStrengths.Add(0);
                    continue;
                }

                int strongestLow = -1;
                int strongestHigh = -1;
                double strongestLowAmplitude = 0;
                double strongestHighAmplitude = 0;

                for(int low = 0 ; low < LowFrequencies.Length ; low++)
                {
                    double amplitude = GoertzelAmplitude(frame,window,sampleRate,LowFrequencies[low]);
                    if(amplitude > strongestLowAmplitude)
                    {
                        strongestLowAmplitude = amplitude;
                        strongestLow = low;
                    }
                }

                for(int high = 0 ; high < HighFrequencies.Length ; high++)
                {
                    double amplitude = GoertzelAmplitude(frame,window,sampleRate,HighFrequencies[high]);
                    if(amplitude > strongestHighAmplitude)
                    {
                        strongestHighAmplitude = amplitude;
                        strongestHigh = high;
                    }
                }

                bool isDigit = strongestLow >= 0 && strongestHigh >= 0
                               && strongestLowAmplitude >= MinToneAmplitude
                               && strongestHighAmplitude >= MinToneAmplitude
                               && strongestLowAmplitude + strongestHighAmplitude >= MinToneSum;

                if(isDigit)
                {
                    frameDigits.Add(DigitTable[strongestLow,strongestHigh]);
                    frameStrengths.Add((strongestLowAmplitude + strongestHighAmplitude) / 2);
                } else
                {
                    frameDigits.Add('\0');
                    frameStrengths.Add(0);
                }
            }

            var digits = new StringBuilder();
            char current = '\0';
            int runLength = 0;
            double runStrength = 0;
            double bestStrength = 0;

            for(int i = 0 ; i < frameDigits.Count ; i++)
            {
                char digit = frameDigits[i];
                if(digit == current && digit != '\0')
                {
                    runLength++;
                    if(frameStrengths[i] > runStrength)
                        runStrength = frameStrengths[i];
                } else
                {
                    AppendRun(digits,current,runLength,runStrength,ref bestStrength);
                    current = digit;
                    runLength = digit == '\0' ? 0 : 1;
                    runStrength = digit == '\0' ? 0 : frameStrengths[i];
                }
            }

            AppendRun(digits,current,runLength,runStrength,ref bestStrength);

            result.Digits = digits.ToString();
            result.Confidence = (float)bestStrength;
            return result;
        }

        private static void AppendRun(StringBuilder digits,char digit,int runLength,double strength,ref double bestStrength)
        {
            if(digit == '\0' || runLength < MinRunFrames)
                return;

            digits.Append(digit);
            if(strength > bestStrength)
                bestStrength = strength;
        }

        private static double GoertzelAmplitude(double[] samples,double[] window,int sampleRate,double frequency)
        {
            double omega = 2 * Math.PI * frequency / sampleRate;
            double coefficient = 2 * Math.Cos(omega);
            double previous = 0;
            double previousPrevious = 0;

            for(int i = 0 ; i < samples.Length ; i++)
            {
                double current = samples[i] * window[i] + coefficient * previous - previousPrevious;
                previousPrevious = previous;
                previous = current;
            }

            double power = previous * previous + previousPrevious * previousPrevious
                           - coefficient * previous * previousPrevious;
            return 4 * Math.Sqrt(Math.Max(0,power)) / samples.Length;
        }

        private static double[] CreateHannWindow(int length)
        {
            var window = new double[length];
            if(length == 1)
            {
                window[0] = 1;
                return window;
            }

            for(int i = 0 ; i < length ; i++)
                window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (length - 1));
            return window;
        }

        private static WaveFormat NormalizeFormat(WaveFormat format)
        {
            if(format.Encoding == WaveFormatEncoding.Extensible)
            {
                var extensible = format as WaveFormatExtensible;
                if(extensible == null)
                    return null;
                format = extensible.ToStandardWaveFormat();
                // 未知 SubFormat 时 NAudio 会原样返回 EXTENSIBLE
                if(format is WaveFormatExtensible)
                    return null;
            }

            return format.SampleRate > 0 ? format : null;
        }

        private static DtmfDecodeResult CreateEmpty()
        {
            return new DtmfDecodeResult { Digits = string.Empty, ChannelRms = new float[0] };
        }
    }
}
