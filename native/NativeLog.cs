using System;
using System.IO;
using System.Text;

namespace ApexOverflow.Native
{
    internal static class NativeLog
    {
        private static readonly object Gate = new object();
        private static string _overridePath;

        public static string LogPath
        {
            get
            {
                if (!string.IsNullOrEmpty(_overridePath)) return _overridePath;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ApexOverflow", "native.log");
            }
        }

        public static void Reset()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("APEX_NATIVE_LOG");
                _overridePath = string.IsNullOrWhiteSpace(env) ? null : env;
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.WriteAllText(LogPath, string.Empty, Encoding.UTF8);
            }
            catch
            {
            }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                    File.AppendAllText(
                        LogPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch
            {
            }
        }
    }
}
