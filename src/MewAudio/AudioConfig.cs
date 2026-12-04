using System;
using System.Windows.Forms;

namespace MewAudio
{
    /// <summary>
    /// NAudio 音频帮助库（配置与 UI 交互部分）。
    /// </summary>
    public static partial class AudioHelper
    {
        /// <summary>
        /// 默认弹框提示(确认/取消)
        /// </summary>
        /// <param name="describe">描述</param>
        /// <param name="title">标题</param>
        /// <returns>用户选择“是”返回 true，否则返回 false</returns>
        private static bool MesBox(string describe,string title)
        {
            try
            {
                var ret = MessageBox.Show(describe,@title,MessageBoxButtons.YesNo,MessageBoxIcon.Question);
                return ret == DialogResult.Yes;
            }
            catch(Exception ex)
            {
                _ = MessageBox.Show(ex.Message);
            }
            return false;
        }
    }
}
