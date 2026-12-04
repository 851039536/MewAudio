using System;
using System.IO;
using System.Text;

using NAudio.Wave;

namespace MewAudio.Tests
{
    /// <summary>
    /// 合成 WAV 文件（测试专用）。
    /// 支持 8/16/24/32 位 PCM、32 位浮点与 WAVE_FORMAT_EXTENSIBLE —— 这些格式是
    /// 24 位录音、手机转储、NAudio 自身输出中最常见的几种，分析与静音检测曾在其上误判。
    /// </summary>
    internal sealed class WavFile
    {
        /// <summary>
        /// WAV 文件路径
        /// </summary>
        public string Path { get; set; }

        /// <summary>
        /// 文件使用的格式（EXTENSIBLE 时为 WaveFormatExtensible）
        /// </summary>
        public WaveFormat Format { get; set; }

        /// <summary>
        /// data 段的原始采样字节，可直接喂给 AnalyzeAudioData
        /// </summary>
        public byte[] Payload { get; set; }
    }

    /// <summary>
    /// 合成 WAV 的构建工具：只写调用方给的临时目录。
    /// </summary>
    internal static class WavFixture
    {
        private const int SampleRate = 44100;
        private const double ToneFrequency = 1000;

        /// <summary>
        /// 回归用例覆盖的全部格式键
        /// </summary>
        public static readonly string[] SupportedFormatKeys =
        {
            "pcm8-mono",
            "pcm16-mono",
            "pcm16-stereo",
            "pcm24-stereo",
            "pcm32-stereo",
            "float32-stereo",
            "extensible16-mono",
            "extensible16-stereo"
        };

        /// <summary>
        /// 按格式键创建 WaveFormat
        /// </summary>
        public static WaveFormat CreateFormat(string formatKey)
        {
            switch(formatKey)
            {
                case "pcm8-mono":
                    return new WaveFormat(SampleRate,8,1);
                case "pcm16-mono":
                    return new WaveFormat(SampleRate,16,1);
                case "pcm16-stereo":
                    return new WaveFormat(SampleRate,16,2);
                case "pcm24-stereo":
                    return new WaveFormat(SampleRate,24,2);
                case "pcm32-stereo":
                    return new WaveFormat(SampleRate,32,2);
                case "float32-stereo":
                    return WaveFormat.CreateIeeeFloatWaveFormat(SampleRate,2);
                case "extensible16-mono":
                    return new WaveFormatExtensible(SampleRate,16,1);
                case "extensible16-stereo":
                    return new WaveFormatExtensible(SampleRate,16,2);
                default:
                    throw new ArgumentOutOfRangeException(nameof(formatKey),formatKey,"未知的测试音频格式");
            }
        }

        /// <summary>
        /// 按格式键在指定目录写出一个 1kHz 正弦（或静音）WAV
        /// </summary>
        /// <param name="directory">输出目录</param>
        /// <param name="formatKey">格式键，见 <see cref="SupportedFormatKeys"/></param>
        /// <param name="amplitude">幅度（0-1）</param>
        /// <param name="seconds">时长（秒）</param>
        /// <param name="silent">是否写静音</param>
        public static WavFile Create(string directory,string formatKey,double amplitude = 0.5,double seconds = 1.0,bool silent = false)
        {
            WaveFormat format = CreateFormat(formatKey);
            byte[] payload = BuildPayload(format,amplitude,seconds,silent);
            bool extensible = format is WaveFormatExtensible;
            string path = System.IO.Path.Combine(directory,formatKey + ".wav");

            using(var stream = new FileStream(path,FileMode.Create,FileAccess.Write))
            using(var writer = new BinaryWriter(stream))
            {
                WriteHeader(writer,format,payload.Length,extensible);
                writer.Write(payload);
            }

            return new WavFile {Path = path,Format = format,Payload = payload};
        }

        private static void WriteHeader(BinaryWriter writer,WaveFormat format,int dataLength,bool extensible)
        {
            int formatChunkSize = extensible ? 40 : 16;
            short formatTag = (short)format.Encoding;
            if(extensible)
                formatTag = unchecked((short)0xFFFE);

            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(4 + (8 + formatChunkSize) + (8 + dataLength));
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(formatChunkSize);
            writer.Write(formatTag);
            writer.Write((short)format.Channels);
            writer.Write(format.SampleRate);
            writer.Write(format.AverageBytesPerSecond);
            writer.Write((short)format.BlockAlign);
            writer.Write((short)format.BitsPerSample);

            if(extensible)
            {
                writer.Write((short)22);
                writer.Write((short)format.BitsPerSample);
                writer.Write(format.Channels == 2 ? 3 : 4);
                // KSDATAFORMAT_SUBTYPE_PCM：00000001-0000-0010-8000-00AA00389B71
                writer.Write(new byte[] { 0x01,0x00,0x00,0x00,0x00,0x00,0x10,0x00,0x80,0x00,0x00,0xAA,0x00,0x38,0x9B,0x71 });
            }

            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataLength);
        }

        private static byte[] BuildPayload(WaveFormat format,double amplitude,double seconds,bool silent)
        {
            int frames = (int)Math.Round(format.SampleRate * seconds);
            int bytesPerSample = format.BitsPerSample / 8;
            byte[] buffer = new byte[frames * format.Channels * bytesPerSample];
            int offset = 0;

            for(int frame = 0 ; frame < frames ; frame++)
            {
                double value = silent ? 0 : amplitude * Math.Sin(2 * Math.PI * ToneFrequency * frame / format.SampleRate);
                for(int channel = 0 ; channel < format.Channels ; channel++)
                {
                    WriteSample(buffer,ref offset,format,value);
                }
            }

            return buffer;
        }

        private static void WriteSample(byte[] buffer,ref int offset,WaveFormat format,double value)
        {
            switch(format.BitsPerSample)
            {
                case 8:
                    buffer[offset++] = (byte)Math.Round(128 + value * 127);
                    break;
                case 16:
                    WriteBytes(buffer,ref offset,BitConverter.GetBytes((short)Math.Round(value * 32767)));
                    break;
                case 24:
                    {
                        int sample = (int)Math.Round(value * 8388607);
                        buffer[offset++] = (byte)sample;
                        buffer[offset++] = (byte)(sample >> 8);
                        buffer[offset++] = (byte)(sample >> 16);
                        break;
                    }
                case 32:
                    if(format.Encoding == WaveFormatEncoding.IeeeFloat)
                        WriteBytes(buffer,ref offset,BitConverter.GetBytes((float)value));
                    else
                        WriteBytes(buffer,ref offset,BitConverter.GetBytes((int)Math.Round(value * 2147483647.0)));
                    break;
                default:
                    throw new NotSupportedException("不支持的测试位深：" + format.BitsPerSample);
            }
        }

        private static void WriteBytes(byte[] buffer,ref int offset,byte[] source)
        {
            Buffer.BlockCopy(source,0,buffer,offset,source.Length);
            offset += source.Length;
        }
    }
}
