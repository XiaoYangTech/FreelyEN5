using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace EasiNoteEnvUnlock.Win7
{
    /// <summary>
    /// Heuristic, offline, reversible patcher for EasiNote.Utils.dll.
    /// Targets are discovered from metadata/IL evidence on every run.
    /// </summary>
    public static class PatchEngine
    {
        public const string ToolVersion = "1.0.0";
        public const string ToolTitle = "解除希沃白板5特殊环境限制";
        public const string AssemblyFileName = "EasiNote.Utils.dll";
        public const string BackupMarker = ".seewo-env-unlock";

        public static string AssemblyPath(string mainDirectory)
        {
            return Path.Combine(Path.GetFullPath(mainDirectory), AssemblyFileName);
        }

        public static string BackupPath(string mainDirectory, string originalSha256)
        {
            return AssemblyPath(mainDirectory) + BackupMarker + "." + originalSha256.Substring(0, 12) + ".bak";
        }

        public static string ManifestPath(string mainDirectory, string originalSha256)
        {
            return AssemblyPath(mainDirectory) + BackupMarker + "." + originalSha256.Substring(0, 12) + ".json";
        }

        public static PatchStatus Inspect(string mainDirectory)
        {
            if (string.IsNullOrWhiteSpace(mainDirectory))
                return new PatchStatus { State = PatchState.NotFound, Message = "未指定希沃白板安装目录。" };
            string path = AssemblyPath(mainDirectory);
            if (!File.Exists(path))
                return new PatchStatus { State = PatchState.NotFound, Message = "安装目录下缺少 EasiNote.Utils.dll。", AssemblyPath = path };
            byte[] data = File.ReadAllBytes(path);
            string sha = HashUtil.Sha256Hex(data);
            string displayVersion = TryGetDisplayVersion(path);
            HeuristicAnalysis analysis = HeuristicAnalyzer.Analyze(data);
            if (analysis.Success)
            {
                string backup = BackupPath(mainDirectory, sha);
                PatchStatus ready = new PatchStatus
                {
                    State = PatchState.Ready,
                    AssemblyPath = path,
                    DisplayVersion = displayVersion,
                    Sha256 = sha,
                    OriginalSha256 = sha,
                    FileSize = data.LongLength,
                    BackupPath = backup,
                    ManifestPath = ManifestPath(mainDirectory, sha),
                    Analysis = analysis,
                    PatchedMethodCount = analysis.PatchCandidates.Count,
                    Message = "启发式命中 " + analysis.PatchCandidates.Count + " 个环境门，置信度：" + analysis.Confidence + "。"
                };
                FillBackupInfo(ready);
                return ready;
            }

            // Already patched by this heuristic tool: find the state record whose
            // patched hash authenticates the current file.
            foreach (PatchManifest manifest in ReadManifests(mainDirectory))
            {
                if (manifest.PatchedSha256 == sha && manifest.FileSize == data.LongLength)
                {
                    string backup = Path.Combine(Path.GetFullPath(mainDirectory), manifest.BackupFile ?? string.Empty);
                    PatchStatus patched = new PatchStatus
                    {
                        State = PatchState.Patched,
                        AssemblyPath = path,
                        DisplayVersion = displayVersion,
                        Sha256 = sha,
                        OriginalSha256 = manifest.OriginalSha256,
                        FileSize = data.LongLength,
                        BackupPath = backup,
                        ManifestPath = ManifestPath(mainDirectory, manifest.OriginalSha256),
                        PatchedMethodCount = manifest.PatchedMethodCount,
                        Message = "本工具启发式补丁已生效（" + manifest.PatchedMethodCount + " 个门 / " + manifest.ChangedByteCount + " 字节）。"
                    };
                    FillBackupInfo(patched);
                    return patched;
                }
            }

            return new PatchStatus
            {
                State = PatchState.Unsupported,
                Message = "启发式分析未通过：" + analysis.Error,
                AssemblyPath = path,
                DisplayVersion = displayVersion,
                Sha256 = sha,
                FileSize = data.LongLength,
                Analysis = analysis
            };
        }

        private static string TryGetDisplayVersion(string path)
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrWhiteSpace(info.FileVersion)) return info.FileVersion.Trim();
                if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion.Trim();
            }
            catch
            {
            }
            return null;
        }

        private static void FillBackupInfo(PatchStatus status)
        {
            if (string.IsNullOrEmpty(status.BackupPath)) return;
            status.BackupExists = File.Exists(status.BackupPath);
            if (!status.BackupExists) return;
            try
            {
                byte[] b = File.ReadAllBytes(status.BackupPath);
                status.BackupSha256 = HashUtil.Sha256Hex(b);
                status.BackupValid = string.Equals(status.BackupSha256, status.OriginalSha256, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                status.BackupValid = false;
            }
        }

        public static PatchResult Apply(string mainDirectory)
        {
            PatchStatus before;
            try
            {
                before = Inspect(mainDirectory);
            }
            catch (Exception ex)
            {
                return Fail(new PatchStatus { State = PatchState.Unsupported, Message = ex.Message }, "读取目标失败：" + ex.Message);
            }
            if (before.State == PatchState.NotFound)
                return Fail(before, "未找到可处理的希沃白板文件：" + before.Message);
            if (before.State == PatchState.Unsupported)
                return Fail(before, "启发式校验未通过，没有修改任何文件。" + before.Message);
            if (before.State == PatchState.Patched)
            {
                return new PatchResult
                {
                    Success = true,
                    AlreadyDone = true,
                    Changed = false,
                    StateBefore = PatchState.Patched,
                    StateAfter = PatchState.Patched,
                    DisplayVersion = before.DisplayVersion,
                    BeforeSha256 = before.Sha256,
                    AfterSha256 = before.Sha256,
                    BackupPath = before.BackupPath,
                    PatchedMethods = before.PatchedMethodCount,
                    Message = "当前已是解限状态，无需重复写入。"
                };
            }

            HeuristicAnalysis analysis = before.Analysis;
            if (analysis == null || !analysis.Success || analysis.PatchCandidates.Count == 0)
                return Fail(before, "缺少有效的启发式分析结果，未修改任何文件。");
            string target = before.AssemblyPath;
            string mainDir = Path.GetDirectoryName(target);
            string backup = before.BackupPath;
            var warnings = new List<string>();
            try
            {
                byte[] original = File.ReadAllBytes(target);
                if (HashUtil.Sha256Hex(original) != before.Sha256 || original.LongLength != before.FileSize)
                    throw new IOException("读取期间文件发生变化，请重试。");
                if (!File.Exists(backup))
                {
                    File.WriteAllBytes(backup, original);
                    if (HashUtil.Sha256Hex(File.ReadAllBytes(backup)) != before.Sha256)
                        throw new IOException("备份回读校验失败，尚未修改原文件。");
                }
                else
                {
                    byte[] existing = File.ReadAllBytes(backup);
                    if (HashUtil.Sha256Hex(existing) != before.Sha256 || existing.LongLength != original.LongLength)
                        throw new IOException("目标目录已有同名备份但指纹不匹配，为保护原件已停止。");
                }

                byte[] patched = (byte[])original.Clone();
                var patchedNames = new List<string>();
                foreach (MethodEvidence candidate in analysis.PatchCandidates)
                {
                    int off = candidate.HeaderFileOffset;
                    if (off < 0 || off + 3 > original.Length || (original[off] & 3) != 3)
                        throw new IOException("候选方法 0x" + candidate.Rva.ToString("X") + " 的方法头不再是 fat IL，拒绝写入。");
                    patched[off] = 0x0A;
                    patched[off + 1] = 0x16;
                    patched[off + 2] = 0x2A;
                    patchedNames.Add(candidate.Name + " @ RVA 0x" + candidate.Rva.ToString("X"));
                }
                int diffs = 0;
                for (int i = 0; i < original.Length; i++) if (original[i] != patched[i]) diffs++;
                if (diffs != analysis.PatchCandidates.Count * 3)
                    throw new IOException("补丁差异数异常（" + diffs + "），拒绝写入。");
                string patchedSha = HashUtil.Sha256Hex(patched);
                var manifest = new PatchManifest
                {
                    Tool = "EasiNoteEnvUnlock.Win7",
                    ToolVersion = ToolVersion,
                    OriginalSha256 = before.Sha256,
                    PatchedSha256 = patchedSha,
                    FileSize = original.LongLength,
                    ChangedByteCount = diffs,
                    PatchedMethodCount = analysis.PatchCandidates.Count,
                    AppliedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    BackupFile = Path.GetFileName(backup),
                    PatchedMethods = patchedNames
                };
                string manifestPath = ManifestPath(mainDir, before.Sha256);
                File.WriteAllText(manifestPath, SerializeManifest(manifest), new UTF8Encoding(false));

                ReplaceAtomically(target, patched, patchedSha);
                byte[] stored = File.ReadAllBytes(target);
                if (stored.LongLength != patched.LongLength || HashUtil.Sha256Hex(stored) != patchedSha)
                {
                    TryRestoreAfterFailedVerification(target, original, before.Sha256);
                    throw new IOException("补丁写后回读校验失败，已尝试恢复原始文件。");
                }
                foreach (MethodEvidence candidate in analysis.PatchCandidates)
                {
                    int off = candidate.HeaderFileOffset;
                    if (stored[off] != 0x0A || stored[off + 1] != 0x16 || stored[off + 2] != 0x2A)
                        throw new IOException("补丁方法头复核失败。");
                }
                PatchStatus after = Inspect(mainDir);
                if (after.State != PatchState.Patched)
                    throw new IOException("最终状态复核未通过。");
                return new PatchResult
                {
                    Success = true,
                    Changed = true,
                    AlreadyDone = false,
                    StateBefore = PatchState.Ready,
                    StateAfter = PatchState.Patched,
                    DisplayVersion = before.DisplayVersion,
                    BeforeSha256 = before.Sha256,
                    AfterSha256 = patchedSha,
                    BackupPath = backup,
                    ChangedBytes = diffs,
                    PatchedMethods = analysis.PatchCandidates.Count,
                    Warnings = warnings,
                    Message = "启发式定位并解除 " + analysis.PatchCandidates.Count + " 个环境门（" + diffs + " 字节），回读校验通过。"
                };
            }
            catch (UnauthorizedAccessException ex)
            {
                return Fail(before, AccessMessage(ex));
            }
            catch (IOException ex)
            {
                return Fail(before, FriendlyIoMessage(ex));
            }
        }

        public static PatchResult Restore(string mainDirectory)
        {
            PatchStatus before = Inspect(mainDirectory);
            if (before.State == PatchState.Ready)
            {
                return new PatchResult
                {
                    Success = true,
                    AlreadyDone = true,
                    Changed = false,
                    StateBefore = PatchState.Ready,
                    StateAfter = PatchState.Ready,
                    DisplayVersion = before.DisplayVersion,
                    BeforeSha256 = before.Sha256,
                    AfterSha256 = before.Sha256,
                    BackupPath = before.BackupPath,
                    Message = "当前已是官方原始状态，无需还原。"
                };
            }
            if (before.State != PatchState.Patched)
                return Fail(before, "当前不是可识别的启发式补丁状态，未执行还原。" + before.Message);
            if (!before.BackupExists)
                return Fail(before, "找不到与该补丁匹配的原始备份，未修改文件。备份应位于：" + before.BackupPath);
            if (!before.BackupValid)
                return Fail(before, "原始备份的 SHA-256 校验失败，拒绝写回。");
            string target = before.AssemblyPath;
            try
            {
                byte[] original = File.ReadAllBytes(before.BackupPath);
                if (HashUtil.Sha256Hex(original) != before.OriginalSha256)
                    throw new IOException("备份校验失败。");
                ReplaceAtomically(target, original, before.OriginalSha256);
                byte[] stored = File.ReadAllBytes(target);
                if (HashUtil.Sha256Hex(stored) != before.OriginalSha256)
                    throw new IOException("还原后的回读校验未通过。");
                PatchStatus after = Inspect(mainDirectory);
                return new PatchResult
                {
                    Success = after.State == PatchState.Ready,
                    Changed = true,
                    AlreadyDone = false,
                    StateBefore = PatchState.Patched,
                    StateAfter = after.State,
                    DisplayVersion = before.DisplayVersion,
                    BeforeSha256 = before.Sha256,
                    AfterSha256 = before.OriginalSha256,
                    BackupPath = before.BackupPath,
                    Message = after.State == PatchState.Ready ? "已还原为官方原始文件，SHA-256 校验一致。" : "还原后状态异常。"
                };
            }
            catch (UnauthorizedAccessException ex)
            {
                return Fail(before, AccessMessage(ex));
            }
            catch (IOException ex)
            {
                return Fail(before, FriendlyIoMessage(ex));
            }
        }

        private static PatchResult Fail(PatchStatus state, string message)
        {
            return new PatchResult
            {
                Success = false,
                Changed = false,
                AlreadyDone = false,
                StateBefore = state.State,
                StateAfter = state.State,
                DisplayVersion = state.DisplayVersion,
                BeforeSha256 = state.Sha256,
                AfterSha256 = state.Sha256,
                BackupPath = state.BackupPath,
                Message = message
            };
        }

        private static void ReplaceAtomically(string target, byte[] contents, string expectedSha256)
        {
            string directory = Path.GetDirectoryName(target);
            string temp = Path.Combine(directory, "." + Path.GetFileName(target) + ".seewo-env-unlock.tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
                {
                    fs.Write(contents, 0, contents.Length);
                    fs.Flush(true);
                }
                if (HashUtil.Sha256Hex(File.ReadAllBytes(temp)) != expectedSha256)
                    throw new IOException("临时文件回读校验失败。");
                try
                {
                    File.Replace(temp, target, null);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Copy(temp, target, true);
                }
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch { }
            }
        }

        private static void TryRestoreAfterFailedVerification(string target, byte[] original, string sha)
        {
            try { ReplaceAtomically(target, original, sha); }
            catch { }
        }

        private static string AccessMessage(Exception ex)
        {
            return "写入被拒绝。请先完全退出希沃白板（包括托盘进程）；若安装目录位于 Program Files，请右键以管理员身份运行本工具。（" + ex.GetType().Name + "）";
        }

        private static string FriendlyIoMessage(IOException ex)
        {
            int code = ex.HResult & 0xFFFF;
            if (code == 0x20 || code == 0x21)
                return "文件正在被占用，请先完全退出希沃白板后重试。";
            return "文件操作失败：" + ex.Message;
        }

        private static string JsonEscape(string value)
        {
            if (value == null) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string SerializeManifest(PatchManifest m)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"tool\": \"").Append(JsonEscape(m.Tool)).Append("\",\n");
            sb.Append("  \"toolVersion\": \"").Append(JsonEscape(m.ToolVersion)).Append("\",\n");
            sb.Append("  \"originalSha256\": \"").Append(m.OriginalSha256).Append("\",\n");
            sb.Append("  \"patchedSha256\": \"").Append(m.PatchedSha256).Append("\",\n");
            sb.Append("  \"fileSize\": ").Append(m.FileSize.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"changedByteCount\": ").Append(m.ChangedByteCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"patchedMethodCount\": ").Append(m.PatchedMethodCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"appliedAtUtc\": \"").Append(JsonEscape(m.AppliedAtUtc)).Append("\",\n");
            sb.Append("  \"backupFile\": \"").Append(JsonEscape(m.BackupFile)).Append("\",\n");
            sb.Append("  \"patchedMethods\": [");
            for (int i = 0; i < m.PatchedMethods.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("\"").Append(JsonEscape(m.PatchedMethods[i])).Append("\"");
            }
            sb.Append("]\n}\n");
            return sb.ToString();
        }

        private static string ReadStringField(string json, string name)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static long ReadLongField(string json, string name)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*([0-9]+)");
            long value;
            if (m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return value;
            return -1;
        }

        private static IEnumerable<PatchManifest> ReadManifests(string mainDirectory)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(mainDirectory, AssemblyFileName + BackupMarker + ".*.json");
            }
            catch
            {
                yield break;
            }
            foreach (string file in files)
            {
                PatchManifest manifest = null;
                try
                {
                    string json = File.ReadAllText(file);
                    manifest = new PatchManifest
                    {
                        Tool = ReadStringField(json, "tool"),
                        ToolVersion = ReadStringField(json, "toolVersion"),
                        OriginalSha256 = ReadStringField(json, "originalSha256"),
                        PatchedSha256 = ReadStringField(json, "patchedSha256"),
                        FileSize = ReadLongField(json, "fileSize"),
                        ChangedByteCount = (int)ReadLongField(json, "changedByteCount"),
                        PatchedMethodCount = (int)ReadLongField(json, "patchedMethodCount"),
                        AppliedAtUtc = ReadStringField(json, "appliedAtUtc"),
                        BackupFile = ReadStringField(json, "backupFile"),
                        PatchedMethods = new List<string>()
                    };
                }
                catch
                {
                }
                if (manifest != null && manifest.OriginalSha256 != null && manifest.PatchedSha256 != null && manifest.BackupFile != null)
                    yield return manifest;
            }
        }
    }
}
