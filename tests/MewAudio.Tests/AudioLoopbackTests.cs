using System;
using System.IO;
using System.Threading;

using NAudio.CoreAudioApi;
using NAudio.Wave;

using Xunit;

namespace MewAudio.Tests
{
    /// <summary>
    /// WASAPI 回环听测：程序播放 DTMF“123”，从默认渲染端点回采，再解码比对。
    /// 这层验证的是播放链路（PlayMusic → 系统混音 → 回环捕获 → 分析），
    /// 不能证明扬声器真的出声；物理出声由声学档验证。
    /// 默认不运行，设置 MEWAUDIO_LOOPBACK_TESTS=1 后启用；开启后缺少设备直接失败。
    /// </summary>
    [Collection("AudioHardware")]
    [Trait("Category","Hardware")]
    public class AudioLoopbackTests : IDisposable
    {
        private readonly string _testDir;

        /// <summary>
        /// 为每个用例准备独立的临时目录。
        /// </summary>
        public AudioLoopbackTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(),"MewAudio_Loopback_" + Guid.NewGuid().ToString("N"));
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
        /// 验证默认播放设备能播出“123”，回环捕获解码为 123、电平达标、双声道都有信号，
        /// 并且捕获文件能被库的 ContainsValidAudio / AnalyzeAudioFile 正常分析。
        /// </summary>
        [Fact]
        public void Loopback_PlayDtmf123_Decodes123AndAnalyzes()
        {
            if(AudioIntegrationTestGate.TrySkip(AudioIntegrationTestGate.LoopbackVariable,"WASAPI 回环听测"))
                return;

            WavFile marker = DtmfMarker.Create(_testDir,DtmfMarker.ExpectedDigits);
            CaptureResult captured = null;
            DtmfDecodeResult decoded = null;
            Role usedRole = Role.Console;
            Exception lastError = null;

            // SoundPlayer 走 legacy 路径，通常对应 Console 角色；多设备机器上再做一次 Multimedia 兜底
            Role[] roles = { Role.Console,Role.Multimedia };
            foreach(Role role in roles)
            {
                try
                {
                    captured = CaptureLoopback(role,marker.Path);
                    usedRole = role;
                    decoded = DtmfDecoder.Decode(captured.Bytes,captured.Format);
                    if(decoded.Digits == DtmfMarker.ExpectedDigits)
                        break;
                }
                catch(Exception ex)
                {
                    lastError = ex;
                }
            }

            Assert.True(captured != null,
                        $"无法采集 WASAPI 回环音频（最后错误：{lastError?.Message}）。"
                        + "请确认存在可用的默认播放设备，且当前是交互式桌面会话。");
            Assert.True(captured.Played,"PlayMusic 未能发起播放，标记音文件可能无效。");

            float peakDb = ToDecibel(decoded.Peak);
            Assert.True(decoded.Digits == DtmfMarker.ExpectedDigits,
                        $"回环应解码出 {DtmfMarker.ExpectedDigits}，实际 \"{decoded.Digits}\""
                        + $"（峰值 {peakDb:F1}dBFS，端点 {usedRole}）。"
                        + "若系统静音或音量为 0，请恢复后再试。");
            Assert.True(decoded.Peak > 0.01f,
                        $"回环捕获几乎无声（峰值 {decoded.Peak:F4}），请检查默认播放设备与音量。");

            if(captured.Format.Channels == 2 && decoded.ChannelRms.Length == 2)
            {
                float left = decoded.ChannelRms[0];
                float right = decoded.ChannelRms[1];
                Assert.True(left > 0.002f && right > 0.002f,
                            $"左右声道电平过低（{ToDecibel(left):F1}/{ToDecibel(right):F1}dBFS），可能存在丢声道。");
                Assert.InRange(right / left,0.5f,2.0f);
            }

            string capturedPath = Path.Combine(_testDir,"loopback.wav");
            WriteWaveFile(capturedPath,captured);
            Assert.True(AudioHelper.ContainsValidAudio(capturedPath),
                        "回环录到的标记音应被 ContainsValidAudio 判为有效音频。");

            bool analyzed = AudioHelper.AudioAnalyzer.AnalyzeAudioFile(capturedPath,out float decibel,out float _);
            Assert.True(analyzed,"回环录到的文件应能被 AnalyzeAudioFile 分析。");
            Assert.True(decibel > -60f,$"回环电平过低（{decibel:F1}dB），请检查播放音量。");
        }

        /// <summary>
        /// 在指定角色的默认渲染端点上采集一次回环音频，期间用 PlayMusic 播放标记音。
        /// </summary>
        private static CaptureResult CaptureLoopback(Role role,string markerPath)
        {
            using(var enumerator = new MMDeviceEnumerator())
            using(var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render,role))
            {
                var stream = new MemoryStream();
                try
                {
                    object sync = new object();
                    using(var capture = new WasapiLoopbackCapture(device))
                    {
                        capture.DataAvailable += (sender,e) =>
                        {
                            lock(sync)
                            {
                                stream.Write(e.Buffer,0,e.BytesRecorded);
                            }
                        };

                        capture.StartRecording();
                        bool played;
                        try
                        {
                            Thread.Sleep(200);
                            played = AudioHelper.PlayMusic(markerPath,1500);
                            Thread.Sleep(300);
                        }
                        finally
                        {
                            try { capture.StopRecording(); } catch(Exception) { }
                        }

                        byte[] bytes;
                        lock(sync)
                        {
                            bytes = stream.ToArray();
                        }

                        return new CaptureResult
                        {
                            Bytes = bytes,
                            Format = capture.WaveFormat,
                            Played = played
                        };
                    }
                }
                finally
                {
                    stream.Dispose();
                }
            }
        }

        private static void WriteWaveFile(string path,CaptureResult captured)
        {
            WaveFormat format = captured.Format;
            if(format.Encoding == WaveFormatEncoding.Extensible)
            {
                var extensible = format as WaveFormatExtensible;
                if(extensible != null)
                    format = extensible.ToStandardWaveFormat();
            }

            using(var writer = new WaveFileWriter(path,format))
            {
                writer.Write(captured.Bytes,0,captured.Bytes.Length);
            }
        }

        private static float ToDecibel(float amplitude)
        {
            return amplitude <= 0 ? -100f : 20f * (float)Math.Log10(amplitude);
        }

        private sealed class CaptureResult
        {
            public byte[] Bytes { get; set; }

            public WaveFormat Format { get; set; }

            public bool Played { get; set; }
        }
    }
}
