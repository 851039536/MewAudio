using System;

using NAudio.Wave;

namespace MewAudio.Tests
{
    /// <summary>
    /// 合成 DTMF 标记音（测试专用）。
    /// 用标准双音“123”代替人声，播放后回录解码，就能在不依赖人耳的情况下判断链路是否正常。
    /// </summary>
    internal static class DtmfMarker
    {
        /// <summary>标记音采样率，与 StartRecording 默认值一致</summary>
        public const int SampleRate = 8000;

        /// <summary>标记音声道数</summary>
        public const int Channels = 1;

        /// <summary>每个单音幅度，双音叠加后峰值不超过 0.44</summary>
        public const double ToneAmplitude = 0.22;

        /// <summary>每个数字的发声时长(ms)</summary>
        public const int ToneMilliseconds = 200;

        /// <summary>数字之间的静音间隔(ms)</summary>
        public const int GapMilliseconds = 100;

        /// <summary>前导静音(ms)，让采集先稳定下来</summary>
        public const int LeadSilenceMilliseconds = 100;

        /// <summary>尾部静音(ms)</summary>
        public const int TailSilenceMilliseconds = 200;

        /// <summary>音头音尾淡入淡出(ms)，避免点击声泄漏到其他频率</summary>
        public const int FadeMilliseconds = 10;

        /// <summary>自动听测期望解码出的数字</summary>
        public const string ExpectedDigits = "123";

        /// <summary>
        /// 生成指定数字序列的 16bit PCM WAV，返回路径、格式与 data 段字节。
        /// </summary>
        /// <param name="directory">输出目录</param>
        /// <param name="digits">数字序列，如 "123"</param>
        /// <param name="sampleRate">采样率(Hz)</param>
        /// <param name="channels">声道数</param>
        /// <param name="toneAmplitude">每个单音的幅度（0-1）</param>
        /// <returns>生成的文件信息</returns>
        public static WavFile Create(string directory,string digits,
                                     int sampleRate = SampleRate,
                                     int channels = Channels,
                                     double toneAmplitude = ToneAmplitude)
        {
            if(string.IsNullOrEmpty(digits))
                throw new ArgumentException("标记音至少需要一个数字",nameof(digits));

            WaveFormat format = new WaveFormat(sampleRate,16,channels);
            byte[] payload = BuildPayload(digits,sampleRate,channels,toneAmplitude);
            string path = System.IO.Path.Combine(directory,$"dtmf-{digits}-{sampleRate}-{channels}.wav");

            using(var writer = new WaveFileWriter(path,format))
            {
                writer.Write(payload,0,payload.Length);
            }

            return new WavFile { Path = path,Format = format,Payload = payload };
        }

        private static byte[] BuildPayload(string digits,int sampleRate,int channels,double toneAmplitude)
        {
            int totalMilliseconds = LeadSilenceMilliseconds
                                    + digits.Length * (ToneMilliseconds + GapMilliseconds)
                                    - GapMilliseconds
                                    + TailSilenceMilliseconds;
            int totalFrames = (int)Math.Round(sampleRate * totalMilliseconds / 1000.0);
            int toneFrames = (int)Math.Round(sampleRate * ToneMilliseconds / 1000.0);
            int gapFrames = (int)Math.Round(sampleRate * GapMilliseconds / 1000.0);
            int fadeFrames = Math.Max(1,(int)Math.Round(sampleRate * FadeMilliseconds / 1000.0));
            int leadFrames = (int)Math.Round(sampleRate * LeadSilenceMilliseconds / 1000.0);

            double[] mono = new double[totalFrames];
            int cursor = leadFrames;
            foreach(char digit in digits)
            {
                if(!DtmfDecoder.TryGetTone(digit,out int lowIndex,out int highIndex))
                    throw new ArgumentException($"不支持的 DTMF 数字：{digit}",nameof(digits));

                double lowFrequency = DtmfDecoder.LowFrequencies[lowIndex];
                double highFrequency = DtmfDecoder.HighFrequencies[highIndex];

                for(int i = 0 ; i < toneFrames && cursor + i < totalFrames ; i++)
                {
                    double time = (double)i / sampleRate;
                    double envelope = GetEnvelope(i,toneFrames,fadeFrames);
                    mono[cursor + i] = toneAmplitude * envelope
                                       * (Math.Sin(2 * Math.PI * lowFrequency * time)
                                          + Math.Sin(2 * Math.PI * highFrequency * time));
                }

                cursor += toneFrames + gapFrames;
            }

            int bytesPerFrame = channels * 2;
            byte[] payload = new byte[totalFrames * bytesPerFrame];
            int offset = 0;
            for(int frame = 0 ; frame < totalFrames ; frame++)
            {
                short value = ToInt16(mono[frame]);
                for(int channel = 0 ; channel < channels ; channel++)
                {
                    payload[offset++] = (byte)(value & 0xFF);
                    payload[offset++] = (byte)((value >> 8) & 0xFF);
                }
            }

            return payload;
        }

        private static double GetEnvelope(int index,int total,int fadeFrames)
        {
            if(index < fadeFrames)
                return 0.5 - 0.5 * Math.Cos(Math.PI * index / fadeFrames);

            int tail = total - 1 - index;
            if(tail < fadeFrames)
                return 0.5 - 0.5 * Math.Cos(Math.PI * tail / fadeFrames);

            return 1;
        }

        private static short ToInt16(double value)
        {
            double scaled = Math.Round(value * short.MaxValue);
            if(scaled > short.MaxValue)
                scaled = short.MaxValue;
            if(scaled < short.MinValue)
                scaled = short.MinValue;
            return (short)scaled;
        }
    }
}
