# MewAudio

基于 [NAudio](https://github.com/naudio/NAudio) 2.2.1 封装的 **.NET Framework 4.8** 音频工具库，提供录音/播放、音量与静音控制、设备枚举、音频分析（分贝 + 主频率）与静音检测等能力。仅支持 Windows。

> 本仓库由 `MewTool` 解决方案中的 `MewTool.Audio` 子项目迁出，自 2026-12 起独立维护与发版。迁出时只做了重命名（程序集、命名空间、入口类），后续修复批次的行为变化见[从 MewTool.Audio 迁移](#从-mewtoolaudio-迁移)。

## 快速开始

```csharp
using MewAudio;

// 录音（控制台程序）
AudioHelper.StartRecording("output.wav");   // 默认 8000Hz/16bit/单声道
Thread.Sleep(5000);                          // 录制 5 秒
AudioHelper.StopRecording();

// 需要更高音质时指定采样率与声道数
AudioHelper.StartRecording("output-hi.wav",44100,1);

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
| `StartRecording(string)` | 开始录音（同步等待异步启动完成），返回 `"True"` 或 `"[False]..."` |
| `StartRecording(string,int,int)` | 指定采样率(Hz)与声道数（1/2）开始录音，16bit PCM |
| `StartRecordingAsync(string)` / `(string,int,int)` | 异步版本，返回 `Task<string>` |
| `StopRecording()` | 停止录音并释放写入器（可重复调用）；会先停掉上一次录音 |
| `SecondsRecorded` | 已录制秒数：开始录音时归零，停止后保留本次时长 |

> 默认沿用 `WaveInEvent` 的 **8000Hz / 16bit / 单声道**，只使用系统默认录音设备；需要其它采样率或立体声时用带采样率的重载。

### 播放

| 方法 | 说明 |
|------|------|
| `PlayMusic(string)` | 播放 wav（`SoundPlayer`），返回是否成功发起播放 |
| `PlayMusic(string, int)` | 播放指定毫秒后自动停止（`sel` 为负抛异常） |
| `StopMusic()` | 停止当前播放（可重复调用） |
| `PlayRecording(string)` | 弹窗循环播放录音并询问是否有声音，返回 `"True"` / `"False ..."` |

### 音量与静音

| 方法 | 说明 |
|------|------|
| `GetVolume()` / `SetVolume(float)` | 读写全局音量（0.0~1.0），越界或 `NaN` 抛 `ArgumentOutOfRangeException` |
| `GetMute()` / `SetMute(bool)` / `ToggleMute()` | 读写/翻转全局静音 |
| `SetAllRecordingVolume(float)` | 设置所有活动录音设备的音量（0.0~1.0） |

### 设备管理

| 方法 | 说明 |
|------|------|
| `GetDeviceName()` | 默认播放设备端点名（如“扬声器 (Realtek(R) Audio)”） |
| `GetDeviceState()` | 默认播放设备状态 |
| `GetAudioDeviceInfo()` | 默认录音设备（Capture + Console 角色）的名称/友好名/状态/数据流/ID 列表 |
| `GetSpeakerDeviceNames()` | 所有活动扬声器的**驱动设备名**（`DeviceFriendlyName`，内部吞异常，失败返回空列表） |
| `GetAllMicrophones()` / `GetAllSpeakers()` | 所有活动录音/播放设备的**端点名**（`FriendlyName`） |
| `GetDefaultPeakValue()` | 默认录音设备的峰值电平（`InvariantCulture` 字符串，可直接解析） |
| `GetDefaultPeakValueAsFloat()` | 同上，数值形式 |
| `RefreshAudioDevice()` | 丢弃缓存的默认播放设备，下次访问重新解析 |

> `GetSpeakerDeviceNames` 与 `GetAllSpeakers` 返回的不是同一个字符串（驱动名 vs 端点名），这是迁出前既有行为，未做统一。

### 音频分析与静音检测

| 方法 | 说明 |
|------|------|
| `AudioAnalyzer.AnalyzeAudioFile(string, out float, out float)` | 文件 → 分贝值 + 主频率（kHz） |
| `AudioAnalyzer.AnalyzeAudioData(byte[], WaveFormat, out float, out float)` | 字节数组 → 分贝值 + 主频率（kHz） |
| `ContainsValidAudio(string, float, double)` | 是否包含有效音频（默认阈值 0.0005 ≈ -66dB，最短 0.5 秒） |
| `DecibelToAmplitude(float)` | 分贝转幅度：`10^(dB/20)` |

- 分贝值：各声道峰值幅度的 `20*log10(max)`；全静音返回 `float.MinValue`。
- 主频率：按声道去直流后统计过零率，取能量最大的声道，结果夹在 20~20000Hz 后除以 1000 以 kHz 输出（**估算值，不是 FFT**）。
- 分析按 1 秒分块流式读取，不会把整个文件载入内存；分析失败时两个 `out` 均为 `0`。
- `AnalyzeAudioFile` 优先用 `AudioFileReader`（可解码压缩格式），失败时退回 `WaveFileReader` 读取原始采样。

### 支持的音频格式

| 格式 | 分析 / 静音检测 | `PlayRecording` |
|------|----------------|-----------------|
| 8-bit PCM | 支持 | 支持 |
| 16-bit PCM | 支持 | 支持 |
| 24-bit PCM | 支持 | 不支持（`"False 不支持的音频编码格式"`） |
| 32-bit int PCM | 支持 | 不支持 |
| 32-bit float | 支持 | 不支持 |
| `WAVE_FORMAT_EXTENSIBLE`（SubFormat 为 PCM/float） | 支持（自动归一化） | 仅 16-bit PCM |
| MP3 等压缩格式 | 仅 `AnalyzeAudioFile`（依赖 `AudioFileReader`），`ContainsValidAudio` 不支持 | 不支持 |

无法识别的采样位深/编码：`AnalyzeAudio*` 返回 `false` 且 `out` 归零，`ContainsValidAudio` 抛 `NotSupportedException`。

## 返回值格式（历史约定，勿擅自更改）

迁出前既有调用方依赖以下字符串格式，**不做“顺手统一”**：

| 场景 | 失败返回值 |
|------|-----------|
| `StartRecording` 启动失败 | `"[False]" + 异常信息` |
| `PlayRecording` 不支持编码 / 用户取消 / 异常 | `"False ..."` |
| `PlayMusic` 文件不存在或播放异常 | `false`（布尔） |
| `AudioAnalyzer.AnalyzeAudioFile` 失败 | `false`，两个 `out` 参数为 `0` |

参数校验（音量越界/`NaN`、采样率或声道非法、静音阈值或最短时长为负）用 `ArgumentOutOfRangeException`，且在访问音频设备之前完成，因此无声卡环境下这些校验同样有效。

## 架构设计

单入口 `static partial class AudioHelper`：

```
AudioHelper
├── 设备解析（懒加载默认播放设备 + RefreshAudioDevice）
├── 录音（WaveInEvent + WaveFileWriter，锁保护的状态机）
├── 音频分析（内嵌类 AudioAnalyzer，分块流式）
├── 播放（SoundPlayer，保留当前实例以便 StopMusic 真正停止）
├── 设备信息 / 音量 / 静音
└── 静音检测（ContainsValidAudio + IsAudioActive）
```

文件拆分：

| 文件 | 内容 |
|------|------|
| `src/MewAudio/AudioHelper.cs` | 设备解析、播放、音量/静音、设备枚举 |
| `src/MewAudio/AudioHelper.Recording.cs` | 录音状态机（启动/停止/已录秒数） |
| `src/MewAudio/AudioHelper.Analysis.cs` | 音频分析、静音检测 |
| `src/MewAudio/AudioHelper.Samples.cs` | 采样格式归一化与解码（8/16/24/32 位、EXTENSIBLE）、流式统计 |
| `src/MewAudio/AudioConfig.cs` | `MesBox` 确认对话框（`partial class` 配置/UI 部分） |

## 从 MewTool.Audio 迁移

| 迁移前 | 迁移后 |
|--------|--------|
| 仓库 `MewTool` 的 `src/MewTool.Audio/` | 独立仓库 `MewAudio`（本仓库） |
| 命名空间 `MewTool.Audio` | `MewAudio` |
| 入口类 `MAudioHelper` | `AudioHelper` |
| 程序集 `MewTool.Audio.dll` | `MewAudio.dll` |
| NuGet 包 `NAudio`（由 `MewTool` 的 CPM 管理） | 本仓库 `Directory.Packages.props` 自管 |

迁出时只做重命名。此后的修复批次修正了以下可观察行为（调用方如需旧值请自行兼容）：

1. **分析/静音检测**：支持 8/16/24/32 位 PCM、32 位浮点与 `WAVE_FORMAT_EXTENSIBLE`；此前 24 位、32 位整数、8 位与 EXTENSIBLE 会被误判为静音或直接抛 `NotSupportedException`。
2. **立体声主频率**：按声道独立计算，不再把交织采样当成单声道导致频率减半。
3. **失败时 out 归零**：`AnalyzeAudioData` 失败不再残留分贝值。
4. **重复录音**：第二次 `StartRecording` 会先停掉上一次，第一次已录数据不再丢失。
5. **`SetVolume(NaN)`**：由“静默把音量设到 100%”改为抛 `ArgumentOutOfRangeException`。
6. **`SecondsRecorded`**：开始录音时归零；停止后保留本次时长（此前会残留旧值）。
7. **默认播放设备**：改为首次使用时解析，纯计算 API（如 `DecibelToAmplitude`、`ContainsValidAudio`）不再依赖声卡；设备被拔掉后自动重新解析。

## 依赖

| 包 | 版本 | 用途 |
|---|------|------|
| NAudio | 2.2.1 | 音频核心（含 Core / Wasapi / WinMM / WinForms / Asio / Midi） |

框架引用：`System.Windows.Forms`（仅用于 `MessageBox` 确认框）。

## 构建与测试

```bash
dotnet build MewAudio.sln -c Debug     # 0 warning / 0 error
dotnet test  MewAudio.sln -c Debug     # 76 passed
```

- 音频分析/静音检测的用例使用**合成 WAV**（`tests/MewAudio.Tests/WavFixture.cs`），不需要声卡。
- 设备、音量、录音用例在无声卡环境下通过 `Record.Exception` 提前返回（环境降级），只断言与硬件无关的契约。
- 只跑非硬件用例：`dotnet test --filter "Category!=Hardware"`。
- 也可以在 Visual Studio 2022 中打开 `MewAudio.sln` 构建与运行测试。

### 自动化听测（替代人工听测）

`PlayRecording` 的“是否有声音输出”原本依赖人耳确认。测试工程提供两层可选集成测试：
程序合成标准 DTMF `123` 双音代替人声，播放/录制后按频率能量解码，不依赖语音识别或系统语音包。

| 档位 | 开关 | 验证内容 | 前置条件 |
|------|------|----------|----------|
| WASAPI 回环 | `MEWAUDIO_LOOPBACK_TESTS=1` | `PlayMusic` → 系统混音 → `WasapiLoopbackCapture` → 解码；并用 `ContainsValidAudio` / `AnalyzeAudioFile` 分析真实捕获 | 默认播放设备可用、交互式桌面会话 |
| 声学回路 | `MEWAUDIO_ACOUSTIC_TESTS=1` | 扬声器播放 `123` → 麦克风 `StartRecording` 录回 → 解码，验证物理出声 | 扬声器与麦克风实际连通 |

```powershell
$env:MEWAUDIO_LOOPBACK_TESTS=1; dotnet test MewAudio.sln -c Debug --filter "FullyQualifiedName~AudioLoopbackTests"
$env:MEWAUDIO_ACOUSTIC_TESTS=1; dotnet test MewAudio.sln -c Debug --filter "FullyQualifiedName~AudioAcousticTests"
```

- 标记音为 8000Hz/16bit/单声道 WAV，数字 1/2/3 对应 DTMF 频率 697+1209、697+1336、697+1477Hz。
- 默认 `dotnet test` **不发声**；未设置开关时两档打印跳过原因并通过。
- 开启后缺少设备/端点会直接失败，错误信息包含峰值、端点角色与解码结果，便于定位。
- 回环只能证明数字链路有信号（系统音量为 0 时回环是否受影响取决于驱动），**不能证明扬声器物理出声**；
  要验证后者必须用声学档。
- 不修改系统音量/静音；声学档受环境噪声、摆位、麦克风 AGC 影响，建议安静环境单独运行。
- 覆盖：有没有声音、内容是否为 `123`、双声道是否都有信号、电平是否达标；
  **不覆盖**主观音质（闷/刺/底噪）与失真度，后者需要 PESQ/POLQA 或人耳。

## 限制与注意事项

- **仅 Windows**：依赖 WASAPI 与 `System.Media.SoundPlayer`。
- **默认播放设备懒加载**：首次访问设备相关成员时解析默认播放设备，无声卡时会抛 `COMException`；纯计算成员不受影响。默认设备被切换后调用 `RefreshAudioDevice()` 生效（设备被拔掉会自动重新解析）。
- **录音格式固定为 16bit PCM**：默认 8000Hz/单声道（`WaveInEvent` 默认值），可用带采样率的重载改成 44100Hz 等；暂不支持选择录音设备。
- **`PlayMusic`/`PlayRecording` 只支持 wav**：`SoundPlayer` 底层是 WinMM `PlaySound`，不能解码 mp3 等格式。
- **`PlayRecording` 需要交互**：内部 `MessageBox` 会阻塞，务必在 UI 线程调用；自动化听测覆盖的是其底层
  `SoundPlayer` 播放路径，不会自动点击弹窗。
- **回环不等于物理出声**：WASAPI 回环采的是系统混音，扬声器、线材、硬件静音是否正常仍需声学档或人耳确认。
- **主频率为估算值**：过零率算法精度有限，生产环境建议自行接入 FFT。
