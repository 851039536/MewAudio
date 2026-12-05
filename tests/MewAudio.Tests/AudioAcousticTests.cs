using System;
using System.IO;
using System.Threading;

using NAudio.Wave;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// 声学听测：程序播放 DTMF“123”，麦克风录音回采，再解码比对。
    /// 这是“录音代替人工说 123”的完整链路，能证明扬声器和麦克风物理连通；
    /// 但受环境噪声、摆位、麦克风 AGC 影响，默认不运行。
    /// 设置 MEWAUDIO_ACOUSTIC_TESTS=1 后启用；开启后缺少设备或录不到数据直接失败。
    /// </summary>
    [Collection("AudioHardware")]
    [Trait("Category","Hardware")]
    public class AudioAcousticTests : IDisposable
    {
        private readonly string _testDir;

        /// <summary>
        /// 为每个用例准备独立的临时目录。
        /// </summary>
        public AudioAcousticTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Acoustic_" + Guid.NewGuid().ToString("N"));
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
        /// 验证扬声器播放的“123”能被默认麦克风录到，并从录音文件解码为 123。
        /// 不修改系统音量与静音，避免留下持久副作用。
        /// </summary>
        [Fact]
        public void Acoustic_PlayDtmf123_RecordedFileDecodes123()
        {
            if(AudioIntegrationTestGate.TrySkip(AudioIntegrationTestGate.AcousticVariable,"扬声器到麦克风声学听测"))
                return;

            WavFile marker = DtmfMarker.Create(_testDir,DtmfMarker.ExpectedDigits);
            string recordPath = Path.Combine(_testDir,"acoustic.wav");

            string started = AudioHelper.StartRecording(recordPath,DtmfMarker.SampleRate,1);
            Assert.True(started == "True",$"无法启动录音：{started}。请确认存在可用的默认录音设备。");

            try
            {
                Thread.Sleep(300);
                bool played = AudioHelper.PlayMusic(marker.Path,1500);
                Assert.True(played,"PlayMusic 未能发起播放，标记音文件可能无效。");
                Thread.Sleep(500);
            }
            finally
            {
                AudioHelper.StopRecording();
            }

            Assert.True(new FileInfo(recordPath).Length > 44,
                        "录音文件只有文件头，说明麦克风没有采到数据（可能是系统麦克风权限被关闭）。");

            ReadWaveFile(recordPath,out byte[] payload,out WaveFormat format);
            DtmfDecodeResult decoded = DtmfDecoder.Decode(payload,format);

            float peakDb = decoded.Peak <= 0 ? -100f : 20f * (float)Math.Log10(decoded.Peak);
            Assert.True(decoded.Digits == DtmfMarker.ExpectedDigits,
                        $"声学回路应解码出 {DtmfMarker.ExpectedDigits}，实际 \"{decoded.Digits}\""
                        + $"（峰值 {peakDb:F1}dBFS，已录 {AudioHelper.SecondsRecorded}s）。"
                        + "请检查扬声器/麦克风是否连通、系统是否静音。");
            Assert.True(decoded.Peak > 0.005f,
                        $"录到的信号过弱（峰值 {decoded.Peak:F4}），请调高播放音量或让麦克风靠近扬声器。");
        }

        /// <summary>
        /// 读取 WAV 的格式与 data 段字节。
        /// </summary>
        private static void ReadWaveFile(string path,out byte[] payload,out WaveFormat format)
        {
            using(var reader = new WaveFileReader(path))
            {
                format = reader.WaveFormat;
                payload = new byte[(int)reader.Length];
                int totalRead = 0;
                while(totalRead < payload.Length)
                {
                    int read = reader.Read(payload,totalRead,payload.Length - totalRead);
                    if(read <= 0)
                        break;
                    totalRead += read;
                }

                if(totalRead < payload.Length)
                    Array.Resize(ref payload,totalRead);
            }
        }
    }
}
