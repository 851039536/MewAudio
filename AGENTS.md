# AGENTS.md — MewAudio 开发代理规则

独立 .NET Framework 4.8 音频类库，由 `MewTool` 解决方案的 `MewTool.Audio` 迁出（2026-12），
对外命名空间 `MewAudio`，入口类 `AudioHelper`。**不依赖 MewTool 任何项目**。

> 命名来源：遵循 MewTool 的「迁出模块的命名约定」——仓库/程序集/命名空间取 `Mew` + 功能名，
> 入口类去掉 `M_` 前缀（`MAudioHelper` → `AudioHelper`）。后续迁出模块沿用同一规则，不要改成 `AudioCore` 之类的名字。

## 项目结构

| 项目 | 职责 |
|------|------|
| `src/MewAudio` | 类库：录音/播放、音量与静音、设备枚举、音频分析、静音检测 |
| `tests/MewAudio.Tests` | xUnit 单元测试（net48） |

- 全部项目 **net48、`LangVersion` 8.0**（`Directory.Build.props` 集中定义）：禁止 C# 9+ 语法
  （`record`、`init`、顶层语句、文件级 namespace、target-typed `new` 等）。
- 保持 **AnyCPU**，不要 pin x86/x64：消费方自己决定位数。
- 唯一第三方依赖 **NAudio 2.2.1**（CPM 登记在 `Directory.Packages.props`）；框架引用仅
  `System.Windows.Forms`（`MessageBox` 确认框）。不要引入 WPF、WinUI、系统级音频驱动包。
- `nuget.config` 先查本地 `..\MewTool\packages` 再走 nuget.org（离线可用），**不要删除或清空本地源**。
- 公开 API 是 `static partial class AudioHelper` 的静态成员；不要改成实例类或 DI 形态。

## 构建与测试

```bash
dotnet build MewAudio.sln -c Debug    # 0 warning / 0 error
dotnet test  MewAudio.sln -c Debug    # 当前 76 passed
```

- 交付前至少跑通 build + test；测试失败不得声称完成。
- 本机默认 SDK 是预览版（11.0 rc），出现 `NETSDK1057` 属正常提示。
- 测试用例大多依赖真实声卡；**未在有声卡的机器上跑过就必须说明“未做真机验证”**，
  不要写“设备/音量控制正常”。

## 行为契约（不要“顺手修正”）

以下语义是从 `MewTool.Audio` 平移过来的既有行为，已有调用方依赖；确需变更必须同批改测试 + README。

| 位置 | 约定 |
|------|------|
| `StartRecording` 失败返回值 | `"[False]" + 异常信息`（注意是中括号前缀） |
| `PlayRecording` 失败返回值 | `"False ..."`（无中括号）；用户取消返回 `"False 播放取消"`；只接受 8/16bit PCM |
| `PlayMusic` / `AnalyzeAudioFile` 失败 | 返回 `false`；分析失败时两个 `out` 为 `0` |
| `StartRecording` | 先 `StopRecording()` 再启动，同步方法内部 `StartRecordingAsync(...).GetAwaiter().GetResult()`，捕获所有异常；采样率/声道非法在启动前抛 `ArgumentOutOfRangeException` |
| `StopRecording` / `StopMusic` | 可重复调用，不抛异常 |
| 默认播放设备 | 首次访问设备相关成员时懒加载；设备缺失时抛 `COMException`，不加兜底；`RefreshAudioDevice()` 可刷新；纯计算成员（`DecibelToAmplitude`、`ContainsValidAudio`）不触发设备解析 |
| `SetVolume` / `SetAllRecordingVolume` | 入参超 `0..1` 或为 `NaN` 抛 `ArgumentOutOfRangeException`；`SetAllRecordingVolume` 的消息带 `"False "` 前缀 |
| `GetSpeakerDeviceNames` | 内部 try-catch，失败时返回空列表并写 `Console`；返回 `DeviceFriendlyName`（`GetAllSpeakers` 返回 `FriendlyName`，两者不同，勿统一） |
| `AnalyzeAudioFile` / `AnalyzeAudioData` | `decibel` 为各声道峰值 `20*log10(max)`；静音返回 `float.MinValue`；主频率按声道去直流后用过零率估算、取能量最大声道，夹在 20~20000Hz，除以 1000 以 kHz 输出；支持 8/16/24/32 位 PCM、32 位浮点与 `WAVE_FORMAT_EXTENSIBLE`；分块流式读取 |
| `ContainsValidAudio` | 默认阈值 `0.0005f`（≈-66dB）、最短 0.5s；连续有效段被打断即清零；无法解码的编码才抛 `NotSupportedException`；文件不存在直接抛 |
| `PlayRecording` | 先 `StopRecording()`，用 `WaveFileReader` 校验编码后 `SoundPlayer.PlayLooping()` + `MessageBox` 确认 |

## 代码风格（跟随现有代码）

- Allman 大括号、4 空格缩进；**逗号后不留空格**（如 `Read(buffer,offset,count)`）；
  单行 `if` 可省略花括号（`csharp_preserve_single_line_blocks`）。
- 公开成员写中文 `/// <summary>`；注释说明“为什么”，不复述代码。
- 私有字段 `_camelCase`；固定值（阈值、采样率）用 `const`。
- 字符串插值优先 `$"..."`；与 `Console` 交互的输出保持中文文案不变。
- 拆分：单文件硬上限 1000 行；`AudioHelper.cs` 已拆到 ~500 行，录音/分析/采样解码分别在
  `AudioHelper.Recording.cs` / `AudioHelper.Analysis.cs` / `AudioHelper.Samples.cs`，
  新增音频能力优先新建 `partial` 文件，不要继续堆在单文件里。

## 测试约定

- xUnit；命名 `被测方法_场景_预期`；断言失败消息用中文。
- 测试方法必须有中文 `/// <summary>`，且必须有真实 `Assert`；不得写恒真断言。
- 依赖设备的用例沿用现有写法：先 `Record.Exception`，捕获到环境异常就 `return`（环境降级），
  只断言与硬件无关的契约（参数校验、集合非 null、音量区间、返回值前缀）；类上标
  `[Trait("Category","Hardware")]` 并加入 `"AudioHardware"` 集合，避免并行抢占设备。
- 音频分析与静音检测必须用 `WavFixture` 合成 WAV（8/16/24/32 位、浮点、EXTENSIBLE），
  这些用例不允许依赖声卡；新增格式支持时同步扩 `WavFixture.SupportedFormatKeys`。
- 临时文件一律 `Path.GetTempPath()` + GUID，`Dispose` 中清理；禁止写死本机路径。
- 不要写会改变用户音量/静音的“持久副作用”用例；现有往返用例都在 `finally` 中恢复原值，
  新增用例照此办理。
- 可选集成听测用环境变量门控：`MEWAUDIO_LOOPBACK_TESTS=1`（WASAPI 回环）与
  `MEWAUDIO_ACOUSTIC_TESTS=1`（扬声器→麦克风）。默认不得发声；开启后前置条件缺失应失败并给出
  可操作信息；不得修改用户音量/静音。DTMF 标记音与解码阈值集中在 `DtmfMarker` / `DtmfDecoder`。

## 文档与提交

- `README.md` 是唯一对外说明：API 表、“返回值格式”、迁移映射、限制，改动可观察行为时同步更新。
- 提交信息 `<type>: <中文摘要>`，`type` ∈ `feat` / `fix` / `docs` / `chore` / `refactor` / `test`；
  摘要写“为什么”，不复述文件清单。
- 除非用户明确要求，不要自动 `commit` / `push`。

## 绝对不要做

- 不要重新引用 `MewTool` / `MewTool.Audio` 项目或复制其源码回来；两边已解耦。
- 不要升级 TFM、`LangVersion` 或 NAudio 版本“顺手现代化”；消费方的 net48 兼容性是前提。
- 不要删除或改造 `MesBox` 的 WinForms 依赖（`PlayRecording` 的交互语义依赖它）。
- 不要用脚本批量改写 `.cs`（`Set-Content` / `Out-File` / `sed -i` / `>` 重定向）：中文注释会按 ANSI
  写坏。用编辑工具逐文件改，保持 **UTF-8 无 BOM + LF**。
