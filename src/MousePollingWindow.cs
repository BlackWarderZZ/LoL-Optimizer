using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class MousePollingWindow : Form
{
    private const int InputMessage = 0xff;
    private const int RawMouseSize = 24;
    private const int RawMouseXOffset = 12;
    private const int RawMouseYOffset = 16;
    private const int SampleSeconds = 5;
    private const string Instructions = "点开始后，连续快速画圈约 6 秒。只移动要测的鼠标。";
    private readonly Label result;
    private readonly Button start;
    private readonly Timer timer;
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Dictionary<IntPtr, int> counts = new Dictionary<IntPtr, int>();
    private readonly Dictionary<IntPtr, int> movement = new Dictionary<IntPtr, int>();
    private readonly byte[] buffer = new byte[24 + RawMouseSize];
    private bool registered;

    [StructLayout(LayoutKind.Sequential)]
    private struct Registration
    {
        internal ushort Page, Usage;
        internal uint Flags;
        internal IntPtr Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref Registration registration, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, [Out] byte[] data, ref uint size, uint headerSize);

    private readonly string language;

    private string TextFor(string zh, string hant, string ja, string en)
    {
        switch(language)
        {
            case "zh-Hant": return hant;
            case "ja": return ja;
            case "en": return en;
            default: return zh;
        }
    }

    internal MousePollingWindow(string language)
    {
        this.language=language;
        Text = TextFor("鼠标轮询率 · 本地测量","滑鼠輪詢率 · 本機量測","マウスのポーリングレート測定","Mouse polling rate");
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(510, 186);

        result = new Label { Text = TextFor(Instructions,"點選開始後快速畫圈約 6 秒，只移動要測量的滑鼠。","開始後、測定するマウスだけを約 6 秒間すばやく円を描くように動かします。","Start, then move only the target mouse in fast circles for 6 seconds."), Location = new Point(20, 18), Size = new Size(470, 86) };
        var note = new Label
        {
            Text = TextFor("显示 Windows 实收事件频率。持续移动可减小低估，固件档位请以厂商软件为准。","顯示 Windows 實收事件頻率。韌體設定請以廠商軟體為準。","Windows の受信レートを表示します。設定値はメーカーのソフトで確認してください。","Shows the rate Windows receives. Check the vendor app for the configured hardware rate."),
            Location = new Point(20, 103), Size = new Size(470, 38)
        };
        start = new Button { Text = TextFor("开始测量","開始量測","測定開始","Start"), Location = new Point(20, 145), Size = new Size(100, 27) };
        var close = new Button { Text = TextFor("关闭","關閉","閉じる","Close"), DialogResult = DialogResult.Cancel, Location = new Point(390, 145), Size = new Size(100, 27) };
        CancelButton = close;
        Controls.AddRange(new Control[] { result, note, start, close });
        timer = new Timer { Interval = 200 };
        timer.Tick += delegate
        {
            double elapsed = clock.Elapsed.TotalSeconds;
            if (elapsed >= SampleSeconds + 1)
                StopMeasurement(Measurement());
            else
                result.Text = String.Format(TextFor("连续快速画圈 · 剩余 {0} 秒","連續快速畫圈 · 剩餘 {0} 秒","すばやく円を描き続けてください · 残り {0} 秒","Keep moving in circles · {0} s left"),Math.Ceiling(SampleSeconds + 1 - elapsed));
        };
        start.Click += delegate { BeginMeasurement(); };
        Deactivate += delegate { if (registered) StopMeasurement(TextFor("窗口已失去焦点。点开始重新测量。","視窗失去焦點，請重新量測。","ウィンドウが非アクティブになりました。測定をやり直してください。","Focus lost. Start again to measure.")); };
    }

    internal static double Rate(int count, double seconds) { return count / seconds; }

    private bool Register(bool enable)
    {
        var registration = new Registration { Page = 1, Usage = 2, Flags = enable ? 0u : 1u, Target = enable ? Handle : IntPtr.Zero };
        return RegisterRawInputDevices(ref registration, 1, (uint)Marshal.SizeOf(typeof(Registration)));
    }

    private void BeginMeasurement()
    {
        if (!Register(true))
        {
            result.Text = "无法读取鼠标事件：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return;
        }
        registered = true;
        counts.Clear();
        movement.Clear();
        clock.Restart();
        start.Enabled = false;
        result.Text = TextFor("开始移动鼠标，第一秒用于准备。","開始移動滑鼠，第一秒用於準備。","マウスを動かしてください。最初の 1 秒は準備時間です。","Start moving the mouse. The first second is a warm-up.");
        timer.Start();
    }

    private string Measurement()
    {
        var active=movement.Where(device=>device.Value>=50).OrderByDescending(device=>device.Value).ToArray();
        if(active.Length==0) return TextFor("有效移动样本不足，请持续移动后重测。","有效移動樣本不足，請持續移動後重新量測。","移動サンプルが不足しました。動かし続けて再測定してください。","Too few movement samples. Keep moving and measure again.");
        int events=counts[active[0].Key];
        string report=String.Format(TextFor("约 {0:0} Hz（{1} 条报告）","約 {0:0} Hz（{1} 筆報告）","約 {0:0} Hz（{1} レポート）","About {0:0} Hz ({1} reports)"),Rate(events,SampleSeconds),events);
        if(active.Length>1)report+="\r\n"+TextFor("只移动目标鼠标后重测。","僅移動目標滑鼠後重測。","対象のマウスだけ動かして再測定してください。","Move only the target mouse and measure again.");
        return report;
    }

    private void StopMeasurement(string message)
    {
        timer.Stop();
        clock.Stop();
        if (registered) Register(false);
        registered = false;
        start.Enabled = true;
        result.Text = message;
    }

    protected override void WndProc(ref Message msg)
    {
        if (msg.Msg == InputMessage && registered && msg.WParam == IntPtr.Zero)
        {
            double elapsed = clock.Elapsed.TotalSeconds;
            if (elapsed >= 1 && elapsed < SampleSeconds + 1)
            {
                uint header = (uint)(8 + 2 * IntPtr.Size);
                uint length = (uint)buffer.Length;
                uint read = GetRawInputData(msg.LParam, 0x10000003, buffer, ref length, header);
                if (read == header + RawMouseSize && BitConverter.ToUInt32(buffer, 0) == 0)
                {
                    var device = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(buffer, 8)) : new IntPtr(BitConverter.ToInt32(buffer, 8));
                    int count;
                    counts.TryGetValue(device, out count);
                    counts[device] = count + 1;
                    if (BitConverter.ToInt32(buffer,(int)header+RawMouseXOffset)!=0 || BitConverter.ToInt32(buffer,(int)header+RawMouseYOffset)!=0)
                    {
                        movement.TryGetValue(device,out count);
                        movement[device]=count+1;
                    }
                }
            }
        }
        base.WndProc(ref msg);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && timer != null)
        {
            if (registered) StopMeasurement("");
            timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
