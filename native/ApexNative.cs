using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ApexOverflow.Native
{
    /// <summary>
    /// 暴露给 WebView2 页面的原生桥（AddHostObjectToScript）。
    /// 所有窗口操作均切回 UI 线程，避免跨线程访问 WinForms 控件。
    /// </summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDual)]
    public class ApexNative
    {
        private readonly MainForm _form;

        public ApexNative(MainForm form)
        {
            _form = form;
        }

        public void ToggleFullscreen()
        {
            _form.ToggleFullscreen();
        }

        public void ExitFullscreenIfActive()
        {
            _form.ExitFullscreenIfActive();
        }

        public void Minimize()
        {
            _form.MinimizeFromBridge();
        }

        public void Maximize()
        {
            _form.ToggleMaximizeFromBridge();
        }

        public void Close()
        {
            _form.CloseFromBridge();
        }

        public string GetVersion()
        {
            return NativeInfo.Version;
        }

        public string GetPlatform()
        {
            return "win32";
        }

        public string GetAgentStatusJson()
        {
            return AgentStatusReader.ReadJson();
        }

        public bool OpenExternal(string url)
        {
            return OpenExternalSafe(url);
        }

        public static bool OpenExternalSafe(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out uri)) return false;
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
                string host = uri.Host ?? string.Empty;
                if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return false;
                System.Net.IPAddress ip;
                if (System.Net.IPAddress.TryParse(host, out ip))
                {
                    byte[] b = ip.GetAddressBytes();
                    if (b.Length == 4 && (b[0] == 127 || b[0] == 10 || (b[0] == 192 && b[1] == 168)
                        || (b[0] == 172 && b[1] >= 16 && b[1] <= 31))) return false;
                    if (b.Length == 16 && ip.Equals(System.Net.IPAddress.IPv6Loopback)) return false;
                }
                NativeLog.Write("openExternal " + uri.AbsoluteUri);
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                NativeLog.Write("openExternal rejected: " + ex.Message);
                return false;
            }
        }
    }

    internal static class NativeInfo
    {
        public const string Version = "1.0.0-native";
    }
}
