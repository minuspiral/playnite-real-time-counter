using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// リモートストリーミング (Moonlight/Sunshine, Parsec, NVIDIA GameStream, Steam Link 等) が
    /// 動作中かを既知のプロセス名で判定する。動作中であればホストの GetLastInputInfo が
    /// リモート入力を拾わない問題を回避するため、本プラグインのアイドル判定をバイパスする。
    ///
    /// 5 秒キャッシュ。タイマー (1 秒毎) でも軽量。
    /// </summary>
    public static class StreamingDetector
    {
        /// <summary>大文字小文字を無視。.exe は付けない。</summary>
        public static readonly string[] DefaultProcessNames = new[]
        {
            "sunshine",        // Sunshine (Moonlight サーバー)
            "nvstreamer",      // NVIDIA GameStream
            "nvstreamsvc",     // NVIDIA Streamer Service
            "parsecd",         // Parsec ホスト
            "RemotePlayHost",  // Sony Remote Play (PS Remote Play)
            "streamer_remote", // Apollo (Sunshine fork)
            "apollo"           // Apollo
        };

        private static readonly object _lock = new object();
        private static DateTime _lastCheckUtc = DateTime.MinValue;
        private static bool _cachedResult;
        private const int CacheSeconds = 5;

        public static bool IsStreaming(IEnumerable<string> extraProcessNames = null)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastCheckUtc).TotalSeconds < CacheSeconds) return _cachedResult;
                _lastCheckUtc = now;

                var set = new HashSet<string>(DefaultProcessNames, StringComparer.OrdinalIgnoreCase);
                if (extraProcessNames != null)
                {
                    foreach (var n in extraProcessNames)
                    {
                        if (!string.IsNullOrWhiteSpace(n)) set.Add(n.Trim());
                    }
                }

                foreach (var name in set)
                {
                    try
                    {
                        if (Process.GetProcessesByName(name).Length > 0)
                        {
                            _cachedResult = true;
                            return true;
                        }
                    }
                    catch
                    {
                        // 個々のプロセス名で失敗しても続行
                    }
                }
                _cachedResult = false;
                return false;
            }
        }

        public static IEnumerable<string> ParseExtras(string commaSeparated)
        {
            if (string.IsNullOrWhiteSpace(commaSeparated)) return Enumerable.Empty<string>();
            return commaSeparated.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0);
        }
    }
}
