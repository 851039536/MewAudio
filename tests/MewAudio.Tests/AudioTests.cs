using System;
using System.Collections.Generic;
using System.IO;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// AudioHelper 音频帮助类的单元测试。
    /// 说明：设备、音量、录音相关用例依赖本机声卡；这些用例通过 Record.Exception 捕获环境异常后提前返回，
    /// 只断言与硬件无关的契约：
    /// 1) 参数校验（SetVolume / SetAllRecordingVolume 越界抛 ArgumentOutOfRangeException，且在访问设备前完成）；
    /// 2) 返回值契约（集合非 null、设备名称非空白、音量在 0..1、状态字符串非空白）；
    /// 3) 不抛未预期异常（Record.Exception + IsNotType）。
    /// 需要交互或依赖音频文件的用例一律不写入磁盘，使用临时目录并在 Dispose 中清理。
    /// 与录音用例共用 "AudioHardware" 集合，避免并行操作同一设备。
    /// </summary>
    [Collection("AudioHardware")]
    [Trait("Category","Hardware")]
    public class AudioTests : IDisposable
    {
        private readonly string _testDir;

        public AudioTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Tests_" + Guid.NewGuid().ToString("N"));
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

        #region 参数校验（与硬件无关）

        /// <summary>
        /// 验证 SetVolume 在音量值超出 0.0-1.0 范围或为 NaN 时抛出 ArgumentOutOfRangeException。
        /// </summary>
        [Theory]
        [InlineData(-0.1f)]
        [InlineData(1.1f)]
        [InlineData(2.0f)]
        [InlineData(-100f)]
        [InlineData(float.NaN)]
        public void SetVolume_WithOutOfRangeValue_ThrowsArgumentOutOfRange(float volume)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.SetVolume(volume));
        }

        /// <summary>
        /// 验证 SetVolume 越界时的异常消息提示了 0.0 到 1.0 的合法范围。
        /// </summary>
        [Fact]
        public void SetVolume_WithOutOfRangeValue_HasInformativeMessage()
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.SetVolume(5f));

            Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        }

        /// <summary>
        /// 验证 SetAllRecordingVolume 在音量值超出 0.0-1.0 范围时抛出 ArgumentOutOfRangeException。
        /// </summary>
        [Theory]
        [InlineData(-0.01f)]
        [InlineData(1.5f)]
        public void SetAllRecordingVolume_WithOutOfRangeValue_ThrowsArgumentOutOfRange(float volume)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.SetAllRecordingVolume(volume));
        }

        /// <summary>
        /// 验证 DecibelToAmplitude 按 10^(dB/20) 换算：0dB 为 1，-20dB 约 0.1，-60dB 约 0.001。
        /// </summary>
        [Theory]
        [InlineData(0f,1f)]
        [InlineData(-20f,0.1f)]
        [InlineData(-60f,0.001f)]
        public void DecibelToAmplitude_ConvertsUsingStandardFormula(float dB,float expected)
        {
            float actual = AudioHelper.DecibelToAmplitude(dB);

            Assert.Equal(expected,actual,3);
        }

        #endregion

        #region 返回值契约（无音频设备时允许抛异常，但不得是参数错误）

        /// <summary>
        /// 验证 GetAllMicrophones 成功时返回非 null 列表，元素为非空白设备名。
        /// </summary>
        [Fact]
        public void GetAllMicrophones_ReturnsNonNullDeviceNames()
        {
            List<string> ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetAllMicrophones());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.NotNull(ret);
            foreach (string name in ret)
            {
                Assert.False(string.IsNullOrWhiteSpace(name),"麦克风设备名不应为空");
            }
        }

        /// <summary>
        /// 验证 GetAllSpeakers 成功时返回非 null 列表，元素为非空白设备名。
        /// </summary>
        [Fact]
        public void GetAllSpeakers_ReturnsNonNullDeviceNames()
        {
            List<string> ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetAllSpeakers());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.NotNull(ret);
            foreach (string name in ret)
            {
                Assert.False(string.IsNullOrWhiteSpace(name),"扬声器设备名不应为空");
            }
        }

        /// <summary>
        /// 验证 GetSpeakerDeviceNames 成功时返回非 null 列表（内部已 try-catch，失败时返回空列表）。
        /// </summary>
        [Fact]
        public void GetSpeakerDeviceNames_ReturnsNonNullList()
        {
            List<string> speakerNames = null;

            Exception ex = Record.Exception(() => speakerNames = AudioHelper.GetSpeakerDeviceNames());

            Assert.Null(ex);
            Assert.NotNull(speakerNames);
        }

        /// <summary>
        /// 验证 GetDefaultPeakValue 成功时返回可解析为 float 的字符串，且峰值电平不小于 0。
        /// </summary>
        [Fact]
        public void GetDefaultPeakValue_ReturnsParsableNonNegativeValue()
        {
            string ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetDefaultPeakValue());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.False(string.IsNullOrWhiteSpace(ret));
            Assert.True(float.TryParse(ret,out float peakValue),$"峰值电平应为数字，实际: {ret}");
            Assert.True(peakValue >= 0f,"峰值电平不应为负数");
            Assert.True(float.TryParse(ret,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _),
                        $"峰值电平应使用区域无关格式，实际: {ret}");
        }

        /// <summary>
        /// 验证 GetAudioDeviceInfo 成功时返回包含设备名、状态、数据流与 ID 的非 null 列表。
        /// </summary>
        [Fact]
        public void GetAudioDeviceInfo_ReturnsNonNullInfoList()
        {
            List<string> ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetAudioDeviceInfo());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.NotNull(ret);
            Assert.NotEmpty(ret);
        }

        /// <summary>
        /// 验证 GetDeviceState 返回非空白的设备状态字符串。
        /// </summary>
        [Fact]
        public void GetDeviceState_ReturnsNonEmptyState()
        {
            string ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetDeviceState());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.False(string.IsNullOrWhiteSpace(ret));
        }

        /// <summary>
        /// 验证 GetDeviceName 返回非空白的音频设备名称。
        /// </summary>
        [Fact]
        public void GetDeviceName_ReturnsNonEmptyName()
        {
            string ret = null;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetDeviceName());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.False(string.IsNullOrWhiteSpace(ret));
        }

        /// <summary>
        /// 验证 GetVolume 返回的全局音量始终落在 0.0 到 1.0 的合法区间内。
        /// </summary>
        [Fact]
        public void GetVolume_ReturnsValueWithinValidRange()
        {
            float ret = 0f;

            Exception ex = Record.Exception(() => ret = AudioHelper.GetVolume());

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            Assert.InRange(ret,0.0f,1.0f);
        }

        #endregion

        #region 状态读写契约

        /// <summary>
        /// 验证 SetMute 与 GetMute 往返一致：写入静音状态后读回的即为该状态。
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetMute_ThenGetMute_ReturnsSameState(bool mute)
        {
            bool original = false;
            Exception setEx = Record.Exception(() =>
            {
                original = AudioHelper.GetMute();
                AudioHelper.SetMute(mute);
            });

            if (setEx != null)
            {
                Assert.IsNotType<ArgumentException>(setEx);
                return;
            }

            try
            {
                Assert.Equal(mute,AudioHelper.GetMute());
            }
            finally
            {
                AudioHelper.SetMute(original);
            }
        }

        /// <summary>
        /// 验证 SetVolume 与 GetVolume 往返一致：写入合法音量后读回的值与该音量一致。
        /// </summary>
        [Fact]
        public void SetVolume_ThenGetVolume_ReturnsSameValue()
        {
            float original = 0f;
            Exception setEx = Record.Exception(() =>
            {
                original = AudioHelper.GetVolume();
                AudioHelper.SetVolume(0.5f);
            });

            if (setEx != null)
            {
                Assert.IsNotType<ArgumentException>(setEx);
                return;
            }

            try
            {
                Assert.Equal(0.5f,AudioHelper.GetVolume(),3);
            }
            finally
            {
                AudioHelper.SetVolume(original);
            }
        }

        /// <summary>
        /// 验证 ToggleMute 每次调用都会翻转静音状态，且最终恢复为初始状态。
        /// </summary>
        [Fact]
        public void ToggleMute_FlipsMuteState()
        {
            bool original = false;
            Exception ex = Record.Exception(() =>
            {
                original = AudioHelper.GetMute();
                AudioHelper.ToggleMute();
            });

            if (ex != null)
            {
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            try
            {
                Assert.NotEqual(original,AudioHelper.GetMute());

                AudioHelper.ToggleMute();
                Assert.Equal(original,AudioHelper.GetMute());
            }
            finally
            {
                AudioHelper.SetMute(original);
            }
        }

        #endregion

        #region 录音与播放（依赖音频设备/文件，仅断言失败路径的返回值契约）

        /// <summary>
        /// 验证 StartRecording 对不存在的目录返回带 "[False]" 前缀的失败结果，而不抛异常。
        /// 说明：这是从 MewTool.Audio 平移过来的历史格式（与 PlayRecording 的 "False " 前缀不一致），
        /// 为兼容既有调用方暂不改动，见 README「返回值格式」。
        /// </summary>
        [Fact]
        public void StartRecording_WithInvalidDirectory_ReturnsFalseResult()
        {
            string invalidPath = Path.Combine(_testDir,"not_exist_dir","rec.wav");

            string ret = null;
            Exception ex = Record.Exception(() => ret = AudioHelper.StartRecording(invalidPath));

            Assert.Null(ex);
            Assert.NotNull(ret);
            Assert.StartsWith("[False]",ret);
        }

        /// <summary>
        /// 验证 StartRecording 成功后返回 "True"，并在结束时通过 StopRecording 释放资源。
        /// </summary>
        [Fact]
        public void StartRecording_WithValidPath_ReturnsTrueThenStops()
        {
            string aPath = Path.Combine(_testDir,"rec.wav");

            string ret = null;
            Exception ex = Record.Exception(() => ret = AudioHelper.StartRecording(aPath));

            if (ex != null)
            {
                // 无录音设备时 WaveInEvent 初始化失败，属于环境降级
                Assert.IsNotType<ArgumentException>(ex);
                return;
            }

            try
            {
                Assert.Equal("True",ret);
            }
            finally
            {
                Exception stopEx = Record.Exception(() => AudioHelper.StopRecording());
                Assert.Null(stopEx);
            }
        }

        /// <summary>
        /// 验证 PlayMusic 对不存在的音频文件返回 false（源码 catch 后返回 false）。
        /// </summary>
        [Fact]
        public void PlayMusic_WithMissingFile_ReturnsFalse()
        {
            string missing = Path.Combine(_testDir,"not_exist.wav");

            bool ret = true;
            Exception ex = Record.Exception(() => ret = AudioHelper.PlayMusic(missing));

            Assert.Null(ex);
            Assert.False(ret,"播放不存在的文件应返回 false");
        }

        /// <summary>
        /// 验证 StopMusic 在未播放任何音乐时调用不会抛出异常。
        /// </summary>
        [Fact]
        public void StopMusic_WithoutPlaying_DoesNotThrow()
        {
            Exception ex = Record.Exception(() => AudioHelper.StopMusic());

            Assert.Null(ex);
        }

        /// <summary>
        /// 验证 AudioAnalyzer.AnalyzeAudioFile 对不存在的文件返回 false，且不抛出异常。
        /// </summary>
        [Fact]
        public void AnalyzeAudioFile_WithMissingFile_ReturnsFalse()
        {
            string missing = Path.Combine(_testDir,"not_exist.wav");

            bool success = true;
            float decibel = 0f;
            float dominantFrequency = 0f;
            Exception ex = Record.Exception(() => success = AudioHelper.AudioAnalyzer.AnalyzeAudioFile(missing,out decibel,out dominantFrequency));

            Assert.Null(ex);
            Assert.False(success,"分析不存在的音频文件应返回 false");
            Assert.Equal(0f,decibel);
            Assert.Equal(0f,dominantFrequency);
        }

        /// <summary>
        /// 验证 AudioAnalyzer.AnalyzeAudioFile 失败时两个 out 参数均为 0。
        /// </summary>
        [Fact]
        public void AnalyzeAudioFile_WithMissingFile_OutputsAreZero()
        {
            string missing = Path.Combine(_testDir,"not_exist.wav");

            bool success = AudioHelper.AudioAnalyzer.AnalyzeAudioFile(missing,out float decibel,out float dominantFrequency);

            Assert.False(success);
            Assert.Equal(0f,decibel);
            Assert.Equal(0f,dominantFrequency);
        }

        /// <summary>
        /// 验证 ContainsValidAudio 对不存在的音频文件抛出异常（源码未捕获文件不存在的情况）。
        /// </summary>
        [Fact]
        public void ContainsValidAudio_WithMissingFile_Throws()
        {
            string missing = Path.Combine(_testDir,"not_exist.wav");

            Exception ex = Record.Exception(() => AudioHelper.ContainsValidAudio(missing));

            Assert.NotNull(ex);
        }

        #endregion
    }
}
