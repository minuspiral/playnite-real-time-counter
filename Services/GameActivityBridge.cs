using Playnite.SDK;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// GameActivity プラグイン (by Lacro59, id: afbb1a0d-04a1-4d0c-9afa-c6e42ca855b4) の
    /// セッションデータ JSON を実プレイ時間で書き換えるブリッジ。
    ///
    /// GameActivity 自体のソースには触れず、生成された JSON ファイルの ElapsedSeconds のみを
    /// 書き換える "post-write patcher" として動作する。これにより GameActivity の UI と統計が
    /// 自然に実プレイ時間ベースに切り替わる。
    ///
    /// GameActivity の Items[].ElapsedSeconds は秒単位 (int)。
    /// </summary>
    public static class GameActivityBridge
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        public const string GameActivityPluginId = "afbb1a0d-04a1-4d0c-9afa-c6e42ca855b4";

        /// <summary>GameActivity セッションファイルが置かれているフォルダを推測する。</summary>
        public static string ResolveDataFolder(string ownPluginDataPath)
        {
            // 自プラグインのデータパス: ...\ExtensionsData\<self-id>\
            // GameActivity:           ...\ExtensionsData\afbb1a0d-...\GameActivity\
            var extensionsDataRoot = Path.GetDirectoryName(ownPluginDataPath);
            if (string.IsNullOrEmpty(extensionsDataRoot)) return null;
            return Path.Combine(extensionsDataRoot, GameActivityPluginId, "GameActivity");
        }

        /// <summary>
        /// 指定ゲームのセッション JSON を開き、tracker のセッション開始時刻に
        /// 一番近い Items[] エントリの ElapsedSeconds を activeSeconds に書き換える。
        /// </summary>
        public static async Task PatchSessionAsync(
            string ownPluginDataPath,
            Guid gameId,
            DateTime sessionStartedUtc,
            ulong activeSeconds,
            ulong sessionSeconds,
            TimeSpan delay)
        {
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);

                var folder = ResolveDataFolder(ownPluginDataPath);
                if (folder == null || !Directory.Exists(folder))
                {
                    Logger.Info($"[RTC] GameActivity folder not found: {folder}");
                    return;
                }

                var file = Path.Combine(folder, gameId.ToString("D") + ".json");
                if (!File.Exists(file))
                {
                    Logger.Info($"[RTC] GameActivity file not found: {file}");
                    return;
                }

                // 簡易リトライ (GameActivity が書き込み中の可能性)
                string json = null;
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        json = File.ReadAllText(file, Encoding.UTF8);
                        break;
                    }
                    catch (IOException)
                    {
                        await Task.Delay(500).ConfigureAwait(false);
                    }
                }
                if (json == null)
                {
                    Logger.Warn($"[RTC] Could not read GameActivity file (locked): {file}");
                    return;
                }

                var patched = PatchJson(json, sessionStartedUtc, activeSeconds, sessionSeconds, out var report);
                if (patched == null)
                {
                    Logger.Info($"[RTC] No matching session entry to patch for {gameId} ({report})");
                    return;
                }

                // 書き換える前の状態を残す
                BackupService.BackupGameActivityFile(ownPluginDataPath, file, gameId);

                // 書き込みもリトライ
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        File.WriteAllText(file, patched, new UTF8Encoding(false));
                        Logger.Info($"[RTC] Patched GameActivity session for {gameId}: {report}");
                        return;
                    }
                    catch (IOException)
                    {
                        await Task.Delay(500).ConfigureAwait(false);
                    }
                }
                Logger.Warn($"[RTC] Could not write GameActivity file (locked): {file}");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] GameActivityBridge.PatchSessionAsync failed");
            }
        }

        /// <summary>
        /// JSON を最小侵襲で書き換える。GameActivity の Items[] エントリは Details に
        /// 入れ子オブジェクトを持つため、ブレースで切り出さず、
        /// "DateSession" の位置から次の "DateSession" までを 1 セッションのスコープとし、
        /// その中の "ElapsedSeconds":N だけを置換する。
        /// </summary>
        internal static string PatchJson(
            string json,
            DateTime sessionStartedUtc,
            ulong activeSeconds,
            ulong sessionSeconds,
            out string report)
        {
            report = null;

            var dateRegex = new Regex(
                @"""DateSession""\s*:\s*""(?<date>[^""]+)""",
                RegexOptions.Singleline);
            var elapsedRegex = new Regex(
                @"""ElapsedSeconds""\s*:\s*(?<n>\d+)",
                RegexOptions.Singleline);

            // すべての DateSession 位置を抽出
            var dateMatches = dateRegex.Matches(json);
            if (dateMatches.Count == 0)
            {
                report = "no DateSession entries";
                return null;
            }

            // セッション開始時刻に一番近い DateSession を選ぶ
            Match best = null;
            int bestIndex = -1;
            DateTime bestDate = DateTime.MinValue;
            TimeSpan bestDiff = TimeSpan.MaxValue;

            for (int i = 0; i < dateMatches.Count; i++)
            {
                var m = dateMatches[i];
                var dateStr = m.Groups["date"].Value;
                if (!DateTime.TryParse(
                        dateStr, null,
                        System.Globalization.DateTimeStyles.RoundtripKind,
                        out var sessionDate))
                {
                    continue;
                }
                // GameActivity の日時は "Z" 付き UTC または "+HH:MM" オフセット付きで来る。
                // RoundtripKind なら Kind が適切に設定されるので、UTC に揃えて比較する
                if (sessionDate.Kind == DateTimeKind.Local || sessionDate.Kind == DateTimeKind.Unspecified)
                {
                    sessionDate = sessionDate.ToUniversalTime();
                }
                var diff = (sessionDate - sessionStartedUtc).Duration();
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestDate = sessionDate;
                    best = m;
                    bestIndex = i;
                }
            }

            // 2 分以内のものだけ採用
            if (best == null || bestDiff > TimeSpan.FromMinutes(2))
            {
                report = best == null
                    ? "no parseable DateSession"
                    : $"closest entry off by {bestDiff.TotalSeconds:F0}s (>120s)";
                return null;
            }

            // 該当 DateSession から次の DateSession までが「このセッションのスコープ」
            var scopeStart = best.Index + best.Length;
            var scopeEnd = bestIndex + 1 < dateMatches.Count
                ? dateMatches[bestIndex + 1].Index
                : json.Length;
            if (scopeEnd <= scopeStart)
            {
                report = "invalid scope";
                return null;
            }

            // スコープ内で ElapsedSeconds を探す
            var scope = json.Substring(scopeStart, scopeEnd - scopeStart);
            var elapsedMatch = elapsedRegex.Match(scope);
            if (!elapsedMatch.Success)
            {
                report = "ElapsedSeconds not found in scope";
                return null;
            }

            var oldElapsed = elapsedMatch.Groups["n"].Value;
            if (oldElapsed == activeSeconds.ToString())
            {
                report = $"already patched ({oldElapsed}s)";
                return null;
            }

            var absoluteIndex = scopeStart + elapsedMatch.Index;
            var absoluteLength = elapsedMatch.Length;

            var patched = json.Substring(0, absoluteIndex)
                          + $"\"ElapsedSeconds\":{activeSeconds}"
                          + json.Substring(absoluteIndex + absoluteLength);

            report = $"DateSession={bestDate:O} {oldElapsed}s -> {activeSeconds}s (session was {sessionSeconds}s)";
            return patched;
        }
    }
}
