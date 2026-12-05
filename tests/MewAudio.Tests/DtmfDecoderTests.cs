using System;
using System.IO;

using NAudio.Wave;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// DTMF 标记音与解码器的单元测试。
    /// 全部使用合成数据，不依赖声卡：这里保护“123 能被稳定解码”这一自动听测判据本身。
    /// </summary>
    public class DtmfDecoderTests : IDisposable
    {
        private readonly string _testDir;

        /// <summary>
        /// 为每个用例准备独立的临时目录。
        /// </summary>
        public DtmfDecoderTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Dtmf_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
        }

        /// <summary>
        /// 清理本次测试产生的临时文件与目录。
        /// </summary>
        public void Dispose()
        {
            try
            {
                if(Directory.Exists(_testDir)) Directory.Delete(_testDir,true);
            }
            catch
            {
                // 清理失败不抛异常
            }
        }

        /// <summary>
        /// 验证干净的“123”标记音被解码为 123，且峰值落在双音叠加的预期区间。
        /// </summary>
        [Fact]
        public void Decode_WithClean123Marker_Returns123()
        {
            WavFile file = DtmfMarker.Create(_testDir,DtmfMarker.ExpectedDigits);

            DtmfDecodeResult decoded = DtmfDecoder.Decode(file.Payload,file.Format);

            Assert.Equal("123",decoded.Digits);
            Assert.InRange(decoded.Peak,0.3f,0.5f);
        }

        /// <summary>
        /// 验证解码结果保持出现顺序：321 不会被“纠正”成 123。
        /// </summary>
        [Fact]
        public void Decode_WithReversed321_Returns321()
        {
            WavFile file = DtmfMarker.Create(_testDir,"321");

            DtmfDecodeResult decoded = DtmfDecoder.Decode(file.Payload,file.Format);

            Assert.Equal("321",decoded.Digits);
        }

        /// <summary>
        /// 验证全静音返回空序列且峰值为 0，避免把静音误判成有内容。
        /// </summary>
        [Fact]
        public void Decode_WithSilence_ReturnsEmpty()
        {
            var format = new WaveFormat(8000,16,1);
            byte[] payload = new byte[16000];

            DtmfDecodeResult decoded = DtmfDecoder.Decode(payload,format);

            Assert.Equal(string.Empty,decoded.Digits);
            Assert.Equal(0f,decoded.Peak);
        }

        /// <summary>
        /// 验证缺一个数字（12）不会被判定为 123，防止判定过宽。
        /// </summary>
        [Fact]
        public void Decode_WithMissingDigit_Returns12()
        {
            WavFile file = DtmfMarker.Create(_testDir,"12");

            DtmfDecodeResult decoded = DtmfDecoder.Decode(file.Payload,file.Format);

            Assert.Equal("12",decoded.Digits);
            Assert.NotEqual("123",decoded.Digits);
        }

        /// <summary>
        /// 验证第三个数字只出现不到一个完整音段时会被游程过滤丢弃，不会凑出 123。
        /// </summary>
        [Fact]
        public void Decode_WithTruncatedLastDigit_DropsPartialDigit()
        {
            WavFile file = DtmfMarker.Create(_testDir,"123");
            // 前导 100ms + 数字1 200ms + 间隔 100ms + 数字2 200ms + 间隔 100ms + 数字3 的 20ms
            const int cutFrames = 5760;
            byte[] truncated = new byte[cutFrames * 2];
            Array.Copy(file.Payload,truncated,truncated.Length);

            DtmfDecodeResult decoded = DtmfDecoder.Decode(truncated,file.Format);

            Assert.Equal("12",decoded.Digits);
        }

        /// <summary>
        /// 验证幅度很低的标记音仍能解码：判定基于相对能量，不依赖绝对音量。
        /// </summary>
        [Fact]
        public void Decode_WithLowAmplitude_Returns123()
        {
            WavFile file = DtmfMarker.Create(_testDir,"123",DtmfMarker.SampleRate,DtmfMarker.Channels,0.01);

            DtmfDecodeResult decoded = DtmfDecoder.Decode(file.Payload,file.Format);

            Assert.Equal("123",decoded.Digits);
        }

        /// <summary>
        /// 验证 48kHz 立体声（接近设备混音格式）也能解码，且两个声道都有电平。
        /// </summary>
        [Fact]
        public void Decode_With48kStereoMarker_Returns123()
        {
            WavFile file = DtmfMarker.Create(_testDir,"123",48000,2);

            DtmfDecodeResult decoded = DtmfDecoder.Decode(file.Payload,file.Format);

            Assert.Equal("123",decoded.Digits);
            Assert.Equal(2,decoded.ChannelRms.Length);
            Assert.True(decoded.ChannelRms[0] > 0.01f,"左声道电平不应为 0");
            Assert.True(decoded.ChannelRms[1] > 0.01f,"右声道电平不应为 0");
        }

        /// <summary>
        /// 验证纯噪声不会被解码出数字，避免把环境噪声当成内容。
        /// </summary>
        [Fact]
        public void Decode_WithSeededNoiseOnly_ReturnsEmpty()
        {
            var random = new Random(20261205);
            var format = new WaveFormat(8000,16,1);
            byte[] payload = new byte[16000];
            for(int offset = 0 ; offset < payload.Length ; offset += 2)
            {
                double value = (random.NextDouble() * 2 - 1) * 0.5;
                short sample = (short)Math.Round(value * short.MaxValue);
                payload[offset] = (byte)(sample & 0xFF);
                payload[offset + 1] = (byte)((sample >> 8) & 0xFF);
            }

            DtmfDecodeResult decoded = DtmfDecoder.Decode(payload,format);

            Assert.Equal(string.Empty,decoded.Digits);
        }

        /// <summary>
        /// 验证连续 1kHz 正弦不会被判为 123（非 DTMF 信号不产生目标序列）。
        /// </summary>
        [Fact]
        public void Decode_WithPure1kHzTone_DoesNotReturn123()
        {
            var format = new WaveFormat(8000,16,1);
            byte[] payload = new byte[16000];
            for(int frame = 0 ; frame < 8000 ; frame++)
            {
                double value = 0.5 * Math.Sin(2 * Math.PI * 1000 * frame / 8000.0);
                short sample = (short)Math.Round(value * short.MaxValue);
                payload[frame * 2] = (byte)(sample & 0xFF);
                payload[frame * 2 + 1] = (byte)((sample >> 8) & 0xFF);
            }

            DtmfDecodeResult decoded = DtmfDecoder.Decode(payload,format);

            Assert.NotEqual("123",decoded.Digits);
        }

        /// <summary>
        /// 验证标记音是 8000Hz/16bit/单声道 PCM，确保它落在 PlayRecording 允许的编码范围内。
        /// </summary>
        [Fact]
        public void Create_ProducesPlayable16BitMonoWav()
        {
            WavFile file = DtmfMarker.Create(_testDir,"123");

            using(var reader = new WaveFileReader(file.Path))
            {
                Assert.Equal(WaveFormatEncoding.Pcm,reader.WaveFormat.Encoding);
                Assert.Equal(16,reader.WaveFormat.BitsPerSample);
                Assert.Equal(1,reader.WaveFormat.Channels);
                Assert.Equal(8000,reader.WaveFormat.SampleRate);
            }

            Assert.True(file.Payload.Length > 1000,"标记音 data 段不应为空");
        }
    }
}
