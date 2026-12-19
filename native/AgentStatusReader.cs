using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ApexOverflow.Native
{
    /// <summary>
    /// 读取并行子智能体状态：优先 .collab/status/*.json（实时），
    /// 其次 exe 同级 agent-status.json 或内嵌资源，最终返回合法空负载。
    /// </summary>
    internal static class AgentStatusReader
    {
        private static readonly object Gate = new object();
        private static string _cached = null;
        private static long _cachedAtTicks = 0;
        private const long CacheMs = 650;

        public static string ReadJson()
        {
            lock (Gate)
            {
                long now = Environment.TickCount64;
                if (_cached != null && now - _cachedAtTicks < CacheMs) return _cached;
                _cached = BuildJson();
                _cachedAtTicks = now;
                return _cached;
            }
        }

        private static string BuildJson()
        {
            try
            {
                string dir = FindStatusDirectory();
                if (dir != null)
                {
                    var items = new List<StatusItem>();
                    foreach (string file in Directory.GetFiles(dir, "*.json"))
                    {
                        try
                        {
                            string raw = File.ReadAllText(file, Encoding.UTF8);
                            using (JsonDocument doc = JsonDocument.Parse(raw))
                            {
                                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                                JsonElement nameEl;
                                string name = doc.RootElement.TryGetProperty("name", out nameEl) && nameEl.ValueKind == JsonValueKind.String
                                    ? nameEl.GetString()
                                    : Path.GetFileNameWithoutExtension(file);
                                items.Add(new StatusItem { Order = OrderOf(name), Name = name, Raw = raw.Trim() });
                            }
                        }
                        catch (Exception ex)
                        {
                            // 子智能体可能正在原子替换文件；跳过本轮，下次重试。
                            Debug.WriteLine("status file skipped: " + file + " " + ex.Message);
                        }
                    }
                    if (items.Count > 0)
                    {
                        items.Sort((a, b) =>
                        {
                            int c = a.Order.CompareTo(b.Order);
                            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
                        });
                        var sb = new StringBuilder();
                        sb.Append("{\"generatedAt\":\"")
                            .Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"))
                            .Append("\",\"source\":\"apex-native-host\",\"agents\":[");
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            sb.Append(items[i].Raw);
                        }
                        sb.Append("]}");
                        return sb.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                NativeLog.Write("GetAgentStatus(dir) failed: " + ex.Message);
            }

            // 回退 1：exe 同级/上层的合并文件 agent-status.json
            foreach (string candidate in EnumerateBaseDirs())
            {
                try
                {
                    string file = Path.Combine(candidate, "agent-status.json");
                    if (!File.Exists(file)) continue;
                    string raw = File.ReadAllText(file, Encoding.UTF8);
                    using (JsonDocument doc = JsonDocument.Parse(raw))
                    {
                        if (doc.RootElement.ValueKind == JsonValueKind.Object
                            && doc.RootElement.TryGetProperty("agents", out JsonElement agents)
                            && agents.ValueKind == JsonValueKind.Array)
                        {
                            return raw;
                        }
                    }
                }
                catch
                {
                }
            }

            // 回退 2：内嵌资源 agent-status.json
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string resource = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("agent-status.json", StringComparison.OrdinalIgnoreCase));
                if (resource != null)
                {
                    using (Stream stream = asm.GetManifestResourceStream(resource))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string raw = reader.ReadToEnd();
                        using (JsonDocument doc = JsonDocument.Parse(raw))
                        {
                            if (doc.RootElement.ValueKind == JsonValueKind.Object) return raw;
                        }
                    }
                }
            }
            catch
            {
            }

            return "{\"generatedAt\":\"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ")
                + "\",\"source\":\"apex-native-host\",\"agents\":[]}";
        }

        private static int OrderOf(string name)
        {
            switch ((name ?? string.Empty).ToLowerInvariant())
            {
                case "root": return 0;
                case "tracks": return 1;
                case "physics": return 2;
                case "desktop": return 3;
                case "stack": return 4;
                case "oss": return 5;
                case "supervisor": return 6;
                default: return 20;
            }
        }

        private static IEnumerable<string> EnumerateBaseDirs()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                if (seen.Add(dir.FullName)) yield return dir.FullName;
            }
        }

        private static string FindStatusDirectory()
        {
            string env = Environment.GetEnvironmentVariable("APEX_STATUS_DIR");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
            foreach (string baseDir in EnumerateBaseDirs())
            {
                string candidate = Path.Combine(baseDir, ".collab", "status");
                if (Directory.Exists(candidate)) return candidate;
            }
            return null;
        }

        private sealed class StatusItem
        {
            public int Order;
            public string Name;
            public string Raw;
        }
    }
}
