using System;
using System.IO;

using NAudio.Wave;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// 音频分析与静音检测的单元测试。
    /// 全部用例使用合成 WAV，不依赖声卡：这些路径本来就是纯数据运算，
    /// 24 位/32 位/8 位 PCM 与 WAVE_FORMAT_EXTENSIBLE 曾被误判为静音，
    /// 立体声主频率曾被算成一半，这里做回归保护。
    /// </summary>
    public class AudioAnalysisTests : IDisposable
    {
        private readonly string _testDir;

        /// <summary>
        /// 为每个用例准备独立的临时目录，避免文件互相覆盖。
        /// </summary>
        public AudioAnalysisTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Analysis_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
        }

        /// <summary>
        /// 清理本次测试产生的临时文件与目录。
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testDir)) Directory.Delete(_testDir,true);
            }
            catch
            {
                // 清理失败不抛异常
            }
        }

        private WavFile CreateTone(string formatKey,double seconds = 1.0,bool silent = false)
        {
            return WavFixture.Create(_testDir,formatKey,0.5,seconds,silent);
        }

        #region 静音检测

        /// <summary>
        /// 验证所有受支持的采样格式（含 24 位、32 位整数、8 位与 EXTENSIBLE）都能检测出有效音频，
        /// 不会被误判为静音。
        /// </summary>
        [Theory]
        [InlineData("pcm8-mono")]
        [InlineData("pcm16-mono")]
        [InlineData("pcm16-stereo")]
        [InlineData("pcm24-stereo")]
        [InlineData("pcm32-stereo")]
        [InlineData("float32-stereo")]
        [InlineData("extensible16-mono")]
        [InlineData("extensible16-stereo")]
        public void ContainsValidAudio_WithToneInSupportedFormat_ReturnsTrue(string formatKey)
        {
            WavFile file = CreateTone(formatKey);

            bool actual = AudioHelper.ContainsValidAudio(file.Path);

            Assert.True(actual,$"格式 {formatKey} 的有效音频不应被判为静音");
        }

        /// <summary>
        /// 验证全静音（幅度为 0）的 16 位 PCM 文件返回 false。
        /// </summary>
        [Fact]
        public void ContainsValidAudio_WithSilence_ReturnsFalse()
        {
            WavFile file = CreateTone("pcm16-mono",1.0,true);

            Assert.False(AudioHelper.ContainsValidAudio(file.Path),"静音文件不应判为有效音频");
        }

        /// <summary>
        /// 验证只有 0.2 秒的声音（短于默认 0.5 秒）返回 false。
        /// </summary>
        [Fact]
        public void ContainsValidAudio_WithToneShorterThanMinimumDuration_ReturnsFalse()
        {
            WavFile file = CreateTone("pcm16-mono",0.2);

            Assert.False(AudioHelper.ContainsValidAudio(file.Path),"短于最小时长的声音不应判为有效音频");
        }

        /// <summary>
        /// 验证静音阈值为负数时抛出 ArgumentOutOfRangeException。
        /// </summary>
        [Fact]
        public void ContainsValidAudio_WithNegativeThreshold_Throws()
        {
            WavFile file = CreateTone("pcm16-mono");

            Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.ContainsValidAudio(file.Path,-0.1f));
        }

        /// <summary>
        /// 验证最小时长为负数时抛出 ArgumentOutOfRangeException。
        /// </summary>
        [Fact]
        public void ContainsValidAudio_WithNegativeDuration_Throws()
        {
            WavFile file = CreateTone("pcm16-mono");

            Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.ContainsValidAudio(file.Path,0.0005f,-1.0));
        }

        #endregion

        #region 音频分析

        /// <summary>
        /// 验证各受支持格式的 1kHz 正弦都能分析成功，分贝值与主频率落在合理区间。
        /// </summary>
        [Theory]
        [InlineData("pcm8-mono")]
        [InlineData("pcm16-mono")]
        [InlineData("pcm16-stereo")]
        [InlineData("pcm24-stereo")]
        [InlineData("pcm32-stereo")]
        [InlineData("float32-stereo")]
        [InlineData("extensible16-mono")]
        [InlineData("extensible16-stereo")]
        public void AnalyzeAudioData_WithToneInSupportedFormat_ReportsLevelAndFrequency(string formatKey)
        {
            WavFile file = CreateTone(formatKey);

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioData(file.Payload,file.Format,out float decibel,out float frequency);

            Assert.True(success,$"格式 {formatKey} 应分析成功");
            Assert.InRange(decibel,-12f,-3f);
            Assert.InRange(frequency,0.9f,1.1f); // 1kHz 的过零率估算值
        }

        /// <summary>
        /// 验证立体声与单声道对同一个 1kHz 信号给出相同主频率（回归：立体声曾被算成 0.5kHz）。
        /// </summary>
        [Fact]
        public void AnalyzeAudioData_WithStereo_ReportsSameFrequencyAsMono()
        {
            WavFile mono = CreateTone("pcm16-mono");
            WavFile stereo = CreateTone("pcm16-stereo");

            AudioHelper.AudioAnalyzer.AnalyzeAudioData(mono.Payload,mono.Format,out _,out float monoFrequency);
            AudioHelper.AudioAnalyzer.AnalyzeAudioData(stereo.Payload,stereo.Format,out _,out float stereoFrequency);

            Assert.InRange(stereoFrequency / monoFrequency,0.95f,1.05f);
        }

        /// <summary>
        /// 验证 WAVE_FORMAT_EXTENSIBLE 的普通 PCM 文件能被 AnalyzeAudioFile 分析（回归：曾被 ACM 转换拒绝）。
        /// </summary>
        [Fact]
        public void AnalyzeAudioFile_WithExtensibleWav_ReturnsTrue()
        {
            WavFile file = CreateTone("extensible16-stereo");

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioFile(file.Path,out float decibel,out float frequency);

            Assert.True(success,"EXTENSIBLE 的普通 PCM 文件应能分析");
            Assert.InRange(decibel,-12f,-3f);
            Assert.InRange(frequency,0.9f,1.1f);
        }

        /// <summary>
        /// 验证 24 位 WAV 分析出真实电平，而不是“静音”哨兵值。
        /// </summary>
        [Fact]
        public void AnalyzeAudioFile_With24BitWav_ReportsLevelInsteadOfSilence()
        {
            WavFile file = CreateTone("pcm24-stereo");

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioFile(file.Path,out float decibel,out float frequency);

            Assert.True(success,"24 位 WAV 应分析成功");
            Assert.NotEqual(float.MinValue,decibel);
            Assert.InRange(decibel,-12f,-3f);
            Assert.InRange(frequency,0.9f,1.1f);
        }

        /// <summary>
        /// 验证不支持的采样位深返回 false，且两个 out 参数归零（回归：失败时曾残留分贝值）。
        /// </summary>
        [Fact]
        public void AnalyzeAudioData_WithUnsupportedFormat_ReturnsFalseAndZeroOutputs()
        {
            var unsupportedFormat = new WaveFormat(44100,12,2);
            byte[] payload = new byte[44100];

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioData(payload,unsupportedFormat,out float decibel,out float frequency);

            Assert.False(success);
            Assert.Equal(0f,decibel);
            Assert.Equal(0f,frequency);
        }

        /// <summary>
        /// 验证静音文件分析成功但分贝值为 float.MinValue、主频率为下限 0.02kHz（既有契约）。
        /// </summary>
        [Fact]
        public void AnalyzeAudioData_WithSilence_ReturnsMinValueAndFloorFrequency()
        {
            WavFile file = CreateTone("pcm16-mono",1.0,true);

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioData(file.Payload,file.Format,out float decibel,out float frequency);

            Assert.True(success);
            Assert.Equal(float.MinValue,decibel);
            Assert.Equal(0.02f,frequency);
        }

        /// <summary>
        /// 验证传入 null 音频数据时返回 false 且两个 out 参数归零，不抛异常。
        /// </summary>
        [Fact]
        public void AnalyzeAudioData_WithNullData_ReturnsFalseAndZeroOutputs()
        {
            WaveFormat format = WavFixture.CreateFormat("pcm16-mono");

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioData(null,format,out float decibel,out float frequency);

            Assert.False(success);
            Assert.Equal(0f,decibel);
            Assert.Equal(0f,frequency);
        }

        #endregion
    }
}
