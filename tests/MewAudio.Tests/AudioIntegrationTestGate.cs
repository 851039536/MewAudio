using System;

namespace MewAudio.Tests
{
    /// <summary>
    /// 可选音频集成测试的门控。
    /// 这两类用例会真实播放声音、访问声卡，默认不运行；设置环境变量为 1 后，
    /// 缺少设备会直接失败（而不是静默跳过），避免“开了等于没开”。
    /// </summary>
    internal static class AudioIntegrationTestGate
    {
        /// <summary>WASAPI 回环听测的开关</summary>
        public const string LoopbackVariable = "MEWAUDIO_LOOPBACK_TESTS";

        /// <summary>扬声器到麦克风声学听测的开关</summary>
        public const string AcousticVariable = "MEWAUDIO_ACOUSTIC_TESTS";

        /// <summary>
        /// 未开启时打印原因并返回 true，调用方据此提前返回。
        /// </summary>
        /// <param name="variable">环境变量名</param>
        /// <param name="scenario">场景描述</param>
        /// <returns>是否应跳过</returns>
        public static bool TrySkip(string variable,string scenario)
        {
            if(string.Equals(Environment.GetEnvironmentVariable(variable),"1",StringComparison.Ordinal))
                return false;

            Console.WriteLine($"未设置 {variable}=1，跳过{scenario}。");
            return true;
        }
    }
}
