using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ApexOverflow.Native
{
    internal static class Program
    {
        private const int SwRestore = 9;

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [STAThread]
        private static int Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\ApexOverflow.Native.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();
                    NativeLog.Write("single-instance: existing window activated, exiting");
                    return 0;
                }

                NativeLog.Reset();
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                    NativeLog.Write("UNHANDLED " + e.ExceptionObject);
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) =>
                {
                    NativeLog.Write("UI EXCEPTION " + e.Exception);
                    MessageBox.Show(
                        "APEX OVERFLOW 遇到未处理错误：\n" + e.Exception.Message,
                        "APEX OVERFLOW",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                };

                string track = null;
                foreach (string arg in args)
                {
                    if (arg != null && arg.StartsWith("--track=", StringComparison.OrdinalIgnoreCase))
                    {
                        track = arg.Substring("--track=".Length).Trim();
                    }
                }

                NativeLog.Write("native host starting | version=" + NativeInfo.Version + " | args=" + string.Join(" ", args));
                try
                {
                    Application.Run(new MainForm(track));
                    return 0;
                }
                catch (Exception ex)
                {
                    NativeLog.Write("FATAL " + ex);
                    MessageBox.Show(
                        "APEX OVERFLOW 原生宿主启动失败：\n" + ex.Message + "\n\n日志：" + NativeLog.LogPath,
                        "APEX OVERFLOW",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return 1;
                }
            }
        }

        private static void ActivateExisting()
        {
            try
            {
                foreach (Process process in Process.GetProcessesByName("ApexOverflow"))
                {
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindowAsync(process.MainWindowHandle, SwRestore);
                        SetForegroundWindow(process.MainWindowHandle);
                        break;
                    }
                }
            }
            catch
            {
            }
        }
    }
}
