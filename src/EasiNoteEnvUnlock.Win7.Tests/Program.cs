using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using EasiNoteEnvUnlock.Win7;

namespace EasiNoteEnvUnlock.Win7.Tests
{
    internal static class Program
    {
        private static int passed;

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
            passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("=== " + title + " ===");
        }

        private static byte[] ReplaceAscii(byte[] source, string oldValue, string newValue)
        {
            return ReplaceBytes(source, Encoding.ASCII.GetBytes(oldValue), Encoding.ASCII.GetBytes(newValue));
        }

        private static byte[] ReplaceUnicode(byte[] source, string oldValue, string newValue)
        {
            return ReplaceBytes(source, Encoding.Unicode.GetBytes(oldValue), Encoding.Unicode.GetBytes(newValue));
        }

        private static byte[] ReplaceBytes(byte[] source, byte[] oldBytes, byte[] newBytes)
        {
            if (oldBytes.Length != newBytes.Length) throw new ArgumentException("replacement must be same length");
            byte[] result = (byte[])source.Clone();
            int hits = 0;
            for (int i = 0; i <= result.Length - oldBytes.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < oldBytes.Length; j++)
                    if (result[i + j] != oldBytes[j]) { match = false; break; }
                if (!match) continue;
                Buffer.BlockCopy(newBytes, 0, result, i, newBytes.Length);
                hits++;
                i += oldBytes.Length - 1;
            }
            if (hits == 0) throw new InvalidOperationException("byte pattern not found while building test sample");
            return result;
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length < 2)
            {
                Console.Error.WriteLine("usage: EasiNoteEnvUnlock.Win7.Tests <latest-Utils.dll> <older-Utils.dll> [repo-root]");
                return 2;
            }
            string repo = Path.GetFullPath(args.Length >= 3 ? args[2] : Directory.GetCurrentDirectory());
            string root = Path.Combine(repo, "work", "verification", "win7-heuristic-tests");
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                Console.WriteLine("Runtime: " + Environment.Version + ", process x86=" + (IntPtr.Size == 4));
                Check(IntPtr.Size == 4, "test engine runs as a 32-bit x86 process");
                var inputs = new[]
                {
                    new KeyValuePair<string, string>("5.2.4.12240", Path.GetFullPath(args[0])),
                    new KeyValuePair<string, string>("5.2.4.11451", Path.GetFullPath(args[1]))
                };
                foreach (var input in inputs)
                {
                    Section("Heuristic lifecycle " + input.Key);
                    string dir = Path.Combine(root, input.Key);
                    Directory.CreateDirectory(dir);
                    string dll = Path.Combine(dir, PatchEngine.AssemblyFileName);
                    File.Copy(input.Value, dll);
                    byte[] original = File.ReadAllBytes(dll);
                    string originalSha = HashUtil.Sha256Hex(original);

                    HeuristicAnalysis a = HeuristicAnalyzer.Analyze(original);
                    Check(a.Success, input.Key + ": heuristic analysis succeeds without a version table");
                    Check(a.Confidence == "高" && a.PatchCandidates.Count == 3, input.Key + ": high confidence, 3 patched gates");
                    Check(a.WineGate != null && a.WineGate.Name == "IsRunningOnWine" && a.WineGate.Rva == 0x122AC, input.Key + ": Wine evidence resolves ntdll+wine_get_version -> RVA 0x122AC");
                    Check(a.ServerGate != null && a.ServerGate.Name == "get_IsServerOS" && a.ServerGate.Rva == 0x11FC4, input.Key + ": constant 29 + IsOS -> RVA 0x11FC4");
                    Check(a.RdpGate != null && a.RdpGate.Name == "GetIsInRDP" && a.RdpGate.Rva == 0x1201C, input.Key + ": constant 0x1000 + GetSystemMetrics -> RVA 0x1201C");
                    Check(a.AdGate != null && a.AdGate.Name == "GetIsJoinADDomain" && a.AdGate.Rva == 0x1205C, input.Key + ": AD gate observed via NetGetJoinInformation, left out of patch list");
                    Check(!a.PatchCandidates.Any(c => c.Name == "GetIsJoinADDomain"), input.Key + ": AD predicate is not modified");
                    Check(a.PatchCandidates.Select(c => c.HeaderFileOffset).OrderBy(x => x).SequenceEqual(new[] { 0x101C4, 0x1021C, 0x104AC }), input.Key + ": metadata RVA mapping gives exact body offsets");
                    Console.WriteLine("       " + a.Summary);

                    PatchStatus st = PatchEngine.Inspect(dir);
                    Check(st.State == PatchState.Ready && st.OriginalSha256 == originalSha && st.Analysis != null && st.Analysis.Success, input.Key + ": Inspect Ready with live heuristic evidence");
                    PatchResult applied = PatchEngine.Apply(dir);
                    Check(applied.Success && applied.Changed && applied.PatchedMethods == 3 && applied.ChangedBytes == 9, input.Key + ": heuristic Apply succeeds, 3 methods / 9 bytes");
                    byte[] patched = File.ReadAllBytes(dll);
                    Check(patched.Length == original.Length, input.Key + ": file length unchanged");
                    int diffs = 0;
                    for (int i = 0; i < original.Length; i++) if (original[i] != patched[i]) diffs++;
                    Check(diffs == 9, input.Key + ": exactly nine bytes differ");
                    foreach (int off in new[] { 0x101C4, 0x1021C, 0x104AC })
                        Check(patched[off] == 0x0A && patched[off + 1] == 0x16 && patched[off + 2] == 0x2A, input.Key + ": 0x" + off.ToString("X") + " = 0A 16 2A");
                    Check(applied.AfterSha256 == HashUtil.Sha256Hex(patched), input.Key + ": patched SHA reported (" + applied.AfterSha256.Substring(0, 16) + "...)");
                    Check(!st.BackupExists, input.Key + ": before Apply, no backup existed yet");
                    PatchStatus patchedStatus = PatchEngine.Inspect(dir);
                    Check(patchedStatus.State == PatchState.Patched && patchedStatus.BackupExists && patchedStatus.BackupValid && patchedStatus.OriginalSha256 == originalSha, input.Key + ": manifest authenticates current patched hash and valid backup");
                    Check(Path.GetFileName(patchedStatus.BackupPath).Contains(originalSha.Substring(0, 12)), input.Key + ": backup filename is derived from original content hash");
                    PatchResult again = PatchEngine.Apply(dir);
                    Check(again.Success && again.AlreadyDone && !again.Changed, input.Key + ": repeated Apply is idempotent");
                    PatchResult restored = PatchEngine.Restore(dir);
                    Check(restored.Success && restored.Changed && restored.StateAfter == PatchState.Ready, input.Key + ": Restore succeeds");
                    Check(File.ReadAllBytes(dll).SequenceEqual(original), input.Key + ": restored bytes equal official original");
                    PatchResult againRestore = PatchEngine.Restore(dir);
                    Check(againRestore.Success && againRestore.AlreadyDone && !againRestore.Changed, input.Key + ": repeated Restore is idempotent");
                }

                Section("Evidence-only discovery with renamed methods");
                byte[] latest = File.ReadAllBytes(inputs[0].Value);
                byte[] renamed = ReplaceAscii(latest, "IsRunningOnWine", "XxRunningOnWine");
                renamed = ReplaceAscii(renamed, "get_IsServerOS", "get_XxServerOS");
                renamed = ReplaceAscii(renamed, "GetIsInRDP", "GetIsInXYZ");
                renamed = ReplaceAscii(renamed, "GetIsJoinADDomain", "GetIsJoinADDomXYZ");
                Check(HashUtil.Sha256Hex(renamed) != HashUtil.Sha256Hex(latest), "renamed sample has a different whole-file hash");
                HeuristicAnalysis renamedAnalysis = HeuristicAnalyzer.Analyze(renamed);
                Check(renamedAnalysis.Success && renamedAnalysis.Confidence == "高", "renamed methods still found at high confidence");
                Check(renamedAnalysis.WineGate.Name == "XxRunningOnWine" && renamedAnalysis.WineGate.Rva == 0x122AC, "Wine gate located by IL strings/calls, not hardcoded name");
                Check(renamedAnalysis.ServerGate.Name == "get_XxServerOS" && renamedAnalysis.RdpGate.Name == "GetIsInXYZ", "Server/RDP gates located by constants + called API names");
                string renamedDir = Path.Combine(root, "renamed");
                Directory.CreateDirectory(renamedDir);
                string renamedDll = Path.Combine(renamedDir, PatchEngine.AssemblyFileName);
                File.WriteAllBytes(renamedDll, renamed);
                PatchResult renamedApplied = PatchEngine.Apply(renamedDir);
                Check(renamedApplied.Success && renamedApplied.Changed && renamedApplied.PatchedMethods == 3, "uncharted renamed build is patched heuristically");
                Check(PatchEngine.Restore(renamedDir).Success && File.ReadAllBytes(renamedDll).SequenceEqual(renamed), "renamed patched build restored to exact original bytes");

                Section("Fail-closed and damaged-backup behavior");
                byte[] brokenWine = ReplaceUnicode(latest, "wine_get_version", "wine_get_versioX");
                string brokenDir = Path.Combine(root, "broken-wine-evidence");
                Directory.CreateDirectory(brokenDir);
                string brokenDll = Path.Combine(brokenDir, PatchEngine.AssemblyFileName);
                File.WriteAllBytes(brokenDll, brokenWine);
                HeuristicAnalysis brokenAnalysis = HeuristicAnalyzer.Analyze(brokenWine);
                Check(!brokenAnalysis.Success && brokenAnalysis.WineGate == null, "missing wine_get_version evidence is rejected");
                PatchStatus brokenStatus = PatchEngine.Inspect(brokenDir);
                Check(brokenStatus.State == PatchState.Unsupported, "Inspect reports Unsupported for unrecognized IL");
                Check(!PatchEngine.Apply(brokenDir).Success && File.ReadAllBytes(brokenDll).SequenceEqual(brokenWine), "failed heuristic refuses write and leaves target byte-identical");

                string damagedDir = Path.Combine(root, "damaged-backup");
                Directory.CreateDirectory(damagedDir);
                string damagedDll = Path.Combine(damagedDir, PatchEngine.AssemblyFileName);
                File.Copy(inputs[0].Value, damagedDll);
                PatchResult damagedApply = PatchEngine.Apply(damagedDir);
                Check(damagedApply.Success, "fresh Apply for damaged-backup test");
                byte[] patchedBefore = File.ReadAllBytes(damagedDll);
                byte[] corrupt = File.ReadAllBytes(damagedApply.BackupPath);
                corrupt[0] ^= 0xFF;
                File.WriteAllBytes(damagedApply.BackupPath, corrupt);
                PatchStatus damagedStatus = PatchEngine.Inspect(damagedDir);
                Check(damagedStatus.State == PatchState.Patched && damagedStatus.BackupExists && !damagedStatus.BackupValid, "corrupted backup is detected by pinned original hash");
                PatchResult damagedRestore = PatchEngine.Restore(damagedDir);
                Check(!damagedRestore.Success && File.ReadAllBytes(damagedDll).SequenceEqual(patchedBefore), "Restore refuses corrupt backup and leaves target untouched");

                Console.WriteLine();
                Console.WriteLine("All " + passed + " Windows 7 heuristic-engine checks passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[FAIL] " + ex);
                return 1;
            }
        }
    }
}
