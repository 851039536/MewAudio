# MewAudio

基于 [NAudio](https://github.com/naudio/NAudio) 2.2.1 封装的 **.NET Framework 4.8** 音频工具库，提供录音/播放、音量与静音控制、设备枚举、音频分析（分贝 + 主频率）与静音检测等能力。仅支持 Windows。

> 本仓库由 `MewTool` 解决方案中的 `MewTool.Audio` 子项目迁出，自 2026-12 起独立维护与发版。行为与迁出前保持一致，仅重命名了程序集、命名空间与入口类，见[从 MewTool.Audio 迁移](#从-mewtoolaudio-迁移)。

## 快速开始

```csharp
using MewAudio;

// 录音（控制台程序）
AudioHelper.StartRecording("output.wav");
Thread.Sleep(5000);              // 录制 5 秒
AudioHelper.StopRecording();

// 播放
AudioHelper.PlayMusic("music.wav");
AudioHelper.StopMusic();

// 音量与静音
AudioHelper.SetVolume(0.5f);     // 50%
AudioHelper.ToggleMute();

// 音频分析
AudioHelper.AudioAnalyzer.AnalyzeAudioFile("audio.wav", out float dB, out float freq);
Console.WriteLine($"分贝: {dB}, 主频率: {freq} kHz");

// 静音检测
bool hasSound = AudioHelper.ContainsValidAudio("audio.wav");
```

引用方式（项目引用或本地打包）：

```xml
<ProjectReference Include="..\MewAudio\src\MewAudio\MewAudio.csproj" />
```

## API 概览

入口为 `MewAudio.AudioHelper`（`static partial class`），全部为静态成员，无需实例化。

### 录音

| 方法 | 说明 |
|------|------|
| `StartRecording(string)` | 开始录音（同步等待异步启动完成），返回 `"True"` 或失败信息 |
| `StartRecordingAsync(string)` | 异步开始录音，返回 `Task<string>` |
| `StopRecording()` | 停止录音并释放写入器（可重复调用） |
| `PlayRecording(string)` | 弹窗循环播放录音并询问是否有声音，返回 `"True"` / `"False ..."` |
| `SecondsRecorded` | 已录制秒数（静态属性） |

> 录音使用 `WaveInEvent`，输出 WAV PCM，适用于控制台程序；不依赖 WinForms 消息循环。

### 播放

| 方法 | 说明 |
|------|------|
| `PlayMusic(string)` | 播放音频文件，返回是否成功发起播放 |
| `PlayMusic(string, int)` | 播放指定毫秒后自动停止 |
| `StopMusic()` | 停止播放 |

### 音量与静音

| 方法 | 说明 |
|------|------|
| `GetVolume()` / `SetVolume(float)` | 读写全局音量（0.0~1.0），越界抛 `ArgumentOutOfRangeException` |
| `GetMute()` / `SetMute(bool)` / `ToggleMute()` | 读写/翻转全局静音 |
| `SetAllRecordingVolume(float)` | 设置所有活动录音设备的音量（0.0~1.0） |

### 设备管理

| 方法 | 说明 |
|------|------|
| `GetDeviceName()` | 默认播放设备名称 |
| `GetDeviceState()` | 默认播放设备状态 |
| `GetAudioDeviceInfo()` | 默认录音设备的名称/友好名/状态/数据流/ID 列表 |
| `GetSpeakerDeviceNames()` | 所有活动扬声器的设备友好名（内部吞异常，失败返回空列表） |
| `GetDefaultPeakValue()` | 默认录音设备的峰值电平 |
| `GetAllMicrophones()` / `GetAllSpeakers()` | 所有活动录音/播放设备名称 |

### 音频分析与静音检测

| 方法 | 说明 |
|------|------|
| `AudioAnalyzer.AnalyzeAudioFile(string, out float, out float)` | 文件 → 分贝值 + 主频率（kHz） |
| `AudioAnalyzer.AnalyzeAudioData(byte[], WaveFormat, out float, out float)` | 字节数组 → 分贝值 + 主频率（kHz） |
| `ContainsValidAudio(string, float, double)` | 是否包含有效音频（默认阈值 0.0005 ≈ -66dB，最短 0.5 秒） |
| `DecibelToAmplitude(float)` | 分贝转幅度：`10^(dB/20)` |

- 分贝值：峰值幅度的 `20*log10(max)`；静音返回 `float.MinValue`。
- 主频率：过零率估算（简化实现，不是 FFT），结果限制在 20~20000Hz。

## 返回值格式（历史约定，勿擅自更改）

迁出前既有调用方依赖以下字符串格式，**不做“顺手统一”**：

| 场景 | 失败返回值 |
|------|-----------|
| `StartRecording` 启动失败 | `"[False]" + 异常信息` |
| `PlayRecording` 不支持编码 / 用户取消 / 异常 | `"False ..."` |
| `PlayMusic` 文件不存在或播放异常 | `false`（布尔） |
| `AudioAnalyzer.AnalyzeAudioFile` 失败 | `false`，两个 `out` 参数为 `0` |

## 架构设计

单入口 `static partial class AudioHelper`：

```
AudioHelper
├── 静态构造函数 → MMDeviceEnumerator 取默认播放设备 + AudioEndpointVolume
├── 录音（WaveInEvent + WaveFileWriter）
├── 音频分析（内嵌类 AudioAnalyzer）
├── 播放（SoundPlayer）
├── 设备信息 / 音量 / 静音
└── 静音检测（ContainsValidAudio + IsAudioActive）
```

文件拆分：

| 文件 | 内容 |
|------|------|
| `src/MewAudio/AudioHelper.cs` | 录音、播放、设备、音量、分析、静音检测 |
| `src/MewAudio/AudioConfig.cs` | `MesBox` 确认对话框（`partial class` 配置/UI 部分） |

## 从 MewTool.Audio 迁移

| 迁移前 | 迁移后 |
|--------|--------|
| 仓库 `MewTool` 的 `src/MewTool.Audio/` | 独立仓库 `MewAudio`（本仓库） |
| 命名空间 `MewTool.Audio` | `MewAudio` |
| 入口类 `MAudioHelper` | `AudioHelper` |
| 程序集 `MewTool.Audio.dll` | `MewAudio.dll` |
| NuGet 包 `NAudio`（由 `MewTool` 的 CPM 管理） | 本仓库 `Directory.Packages.props` 自管 |

迁移只做重命名，**未修改任何可观察行为**（包括上面的返回值格式与已知缺陷）。调用方升级步骤：

1. 移除对 `MewTool.Audio` 项目的引用，改为引用 `MewAudio`；
2. `using MewTool.Audio;` → `using MewAudio;`；
3. `MAudioHelper` → `AudioHelper`。

## 依赖

| 包 | 版本 | 用途 |
|---|------|------|
| NAudio | 2.2.1 | 音频核心（含 Core / Wasapi / WinMM / WinForms / Asio / Midi） |

框架引用：`System.Windows.Forms`（仅用于 `MessageBox` 确认框）。

## 构建与测试

```bash
dotnet build MewAudio.sln -c Debug     # 0 warning / 0 error
dotnet test  MewAudio.sln -c Debug     # 29 passed
```

也可以在 Visual Studio 2022 中打开 `MewAudio.sln` 构建与运行测试。

## 限制与注意事项

- **仅 Windows**：依赖 WASAPI 与 `System.Media.SoundPlayer`。
- **静态构造函数会初始化默认播放设备**：无播放设备（无声卡/远程会话）时，首次访问 `AudioHelper` 任意成员会抛异常；调用方需自行兜底。
- **`PlayRecording` 需要交互**：内部 `MessageBox` 会阻塞，务必在 UI 线程调用。
- **主频率为估算值**：过零率算法精度有限，生产环境建议自行接入 FFT。
- **测试依赖真实声卡**：`tests/MewAudio.Tests` 中设备/音量/静音用例需要本机音频设备，无声卡环境会提前返回（用例已按“允许环境降级”编写）。
