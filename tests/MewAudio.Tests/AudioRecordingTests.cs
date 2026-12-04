using System;
using System.IO;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// 录音生命周期测试：重复启动、幂等停止、录制时长与参数校验。
    /// 需要真实录音设备：无声卡环境下用例在启动失败时提前返回（环境降级），
    /// 只断言与硬件无关的契约。
    /// 与 <see cref="AudioTests"/> 共用 "AudioHardware" 集合，避免并行访问同一录音设备。
    /// </summary>
    [Collection("AudioHardware")]
    [Trait("Category","Hardware")]
    public class AudioRecordingTests : IDisposable
    {
        private readonly string _testDir;

        /// <summary>
        /// 为每个用例准备独立的临时目录。
        /// </summary>
        public AudioRecordingTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Recording_" + Guid.NewGuid().ToString("N"));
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

        /// <summary>
        /// 验证录制中的第二次 StartRecording 会先停掉第一次录音，
        /// 第一次已经录到的数据仍完整落在文件里（回归：旧实现会丢掉第一个文件的数据）。
        /// </summary>
        [Fact]
        public void StartRecording_CalledTwiceWithoutStop_KeepsFirstFileData()
        {
            string firstPath = Path.Combine(_testDir,"first.wav");
            string secondPath = Path.Combine(_testDir,"second.wav");

            string firstResult = AudioHelper.StartRecording(firstPath);
            if (firstResult != "True")
            {
                // 无录音设备：环境降级
                Assert.StartsWith("[False]",firstResult);
                return;
            }

            try
            {
                System.Threading.Thread.Sleep(800);
                Assert.Equal("True",AudioHelper.StartRecording(secondPath));
                System.Threading.Thread.Sleep(400);
            }
            finally
            {
                AudioHelper.StopRecording();
            }

            Assert.True(new FileInfo(firstPath).Length > 44,"第二次启动录音不应丢掉第一次已录到的数据");
            Assert.True(new FileInfo(secondPath).Length > 44,"第二次录音也应写出采样数据");
        }

        /// <summary>
        /// 验证未录音时调用 StopRecording 不会抛异常（可重复调用契约）。
        /// </summary>
        [Fact]
        public void StopRecording_WhenNotRecording_DoesNotThrow()
        {
            Exception ex = Record.Exception(() => AudioHelper.StopRecording());

            Assert.Null(ex);
        }

        /// <summary>
        /// 验证停止录音后 SecondsRecorded 保留本次录音时长（约 1 秒），不会被清零或残留旧值。
        /// </summary>
        [Fact]
        public void StopRecording_AfterRecording_KeepsRecordedSeconds()
        {
            string path = Path.Combine(_testDir,"seconds.wav");

            string result = AudioHelper.StartRecording(path);
            if (result != "True")
            {
                // 无录音设备：环境降级
                Assert.StartsWith("[False]",result);
                return;
            }

            try
            {
                System.Threading.Thread.Sleep(1200);
            }
            finally
            {
                AudioHelper.StopRecording();
            }

            Assert.True(AudioHelper.SecondsRecorded >= 1,$"应记录至少 1 秒，实际 {AudioHelper.SecondsRecorded}");
        }

        /// <summary>
        /// 验证采样率或声道数非法时 StartRecording 抛出 ArgumentOutOfRangeException，且不产生文件。
        /// </summary>
        [Theory]
        [InlineData(0,1)]
        [InlineData(-8000,1)]
        [InlineData(8000,0)]
        [InlineData(8000,3)]
        public void StartRecording_WithInvalidFormat_Throws(int sampleRate,int channels)
        {
            string path = Path.Combine(_testDir,"invalid.wav");

            Assert.Throws<ArgumentOutOfRangeException>(() => AudioHelper.StartRecording(path,sampleRate,channels));
            Assert.False(File.Exists(path),"参数校验失败时不应创建录音文件");
        }

        /// <summary>
        /// 验证异步启动遇到不存在的目录时返回 "[False]" 前缀结果，不抛异常。
        /// </summary>
        [Fact]
        public async System.Threading.Tasks.Task StartRecordingAsync_WithInvalidDirectory_ReturnsFalseResult()
        {
            string invalidPath = Path.Combine(_testDir,"not_exist_dir","rec.wav");

            string ret = await AudioHelper.StartRecordingAsync(invalidPath);

            Assert.StartsWith("[False]",ret);
        }
    }
}
