using System;
using System.Collections.Generic;
using System.Text;

namespace EasiNoteEnvUnlock.Win7
{
    /// <summary>
    /// Locates the environment gates from observed behavior in CLI metadata and
    /// IL, rather than a version table or fixed offsets. Method names are only
    /// used to break ties after a unique IL evidence match is required.
    /// </summary>
    public static class HeuristicAnalyzer
    {
        public static HeuristicAnalysis Analyze(byte[] image)
        {
            var result = new HeuristicAnalysis
            {
                Sha256 = HashUtil.Sha256Hex(image),
                FileSize = image.LongLength,
                PatchCandidates = new List<MethodEvidence>()
            };
            MetadataImage metadata;
            try
            {
                metadata = new MetadataImage(image);
            }
            catch (Exception ex)
            {
                result.Error = "CLI 元数据解析失败：" + ex.Message;
                return result;
            }

            var evidence = new List<MethodEvidence>();
            foreach (MethodRow row in metadata.Methods)
            {
                if (row.Rva == 0 || !row.ReturnsBoolean || (row.Flags & 0x0010) == 0) continue;
                if ((row.ImplFlags & 0x0003) != 0) continue; // only IL method bodies
                var item = new MethodEvidence
                {
                    MetadataToken = 0x06000000 | row.Rid,
                    Name = row.Name,
                    Rva = row.Rva,
                    IsStatic = true,
                    ReturnsBoolean = true,
                    Calls = new List<string>(),
                    UserStrings = new List<string>(),
                    IntConstants = new HashSet<int>()
                };
                try
                {
                    int header = IlReader.GetHeaderOffset(image, row.Rva, metadata);
                    // Heuristic methods of interest are ordinary fat IL bodies.
                    // Decode every static bool method so renamed/obfuscated names
                    // still participate in evidence matching.
                    IlReader.Decode(image, header, metadata, item);
                    evidence.Add(item);
                }
                catch (MetadataFormatException)
                {
                    // An unrelated exotic body must not prevent analysis of the rest.
                }
                catch (IndexOutOfRangeException)
                {
                }
            }

            var wineCandidates = new List<MethodEvidence>();
            var serverCandidates = new List<MethodEvidence>();
            var rdpCandidates = new List<MethodEvidence>();
            var adCandidates = new List<MethodEvidence>();
            foreach (MethodEvidence item in evidence)
            {
                if (item.UserStrings.Contains("ntdll.dll") && item.UserStrings.Contains("wine_get_version"))
                    wineCandidates.Add(item);
                if (item.Calls.Contains("IsOS") && item.IntConstants.Contains(29))
                    serverCandidates.Add(item);
                if (item.Calls.Contains("GetSystemMetrics") && item.IntConstants.Contains(4096))
                    rdpCandidates.Add(item);
                if (item.Calls.Contains("NetGetJoinInformation"))
                    adCandidates.Add(item);
            }

            string ambiguity;
            result.WineGate = Pick(wineCandidates, new[] { "IsRunningOnWine", "Wine" }, out ambiguity);
            if (ambiguity != null) { result.Error = "Wine 门存在歧义：" + ambiguity; return result; }
            result.ServerGate = Pick(serverCandidates, new[] { "IsServerOS", "ServerOS" }, out ambiguity);
            if (ambiguity != null) { result.Error = "服务端系统门存在歧义：" + ambiguity; return result; }
            result.RdpGate = Pick(rdpCandidates, new[] { "GetIsInRDP", "IsInRDP", "RDP" }, out ambiguity);
            if (ambiguity != null) { result.Error = "远程会话门存在歧义：" + ambiguity; return result; }
            result.AdGate = Pick(adCandidates, new[] { "GetIsJoinADDomain", "ADDomain" }, out ambiguity);

            if (result.WineGate == null)
            {
                if (serverCandidates.Count == 0 && rdpCandidates.Count == 0 && adCandidates.Count == 0)
                    result.Error = "未检测到 Wine / Server / RDP 特殊环境门证据。该版本可能早于熔断机制引入（无需处理），或文件已被其它工具改写；未执行任何写入。";
                else
                    result.Error = "启发式分析未找到 Wine 门。需要同一静态 bool 方法同时引用 ntdll.dll 与 wine_get_version；为避免误改未执行任何写入。";
                return result;
            }
            if (result.ServerGate == null && result.RdpGate == null)
            {
                result.Error = "找到 Wine 门，但未找到可验证的 Server / RDP 门；无法关闭远程环境分支，未执行写入。";
                return result;
            }

            result.WineGate.Reason = "IL 同时引用 ntdll.dll 与 wine_get_version，返回 bool";
            if (result.ServerGate != null)
                result.ServerGate.Reason = "IL 含常量 29 (VER_NT_SERVER) 并调用 IsOS，返回 bool";
            if (result.RdpGate != null)
                result.RdpGate.Reason = "IL 含常量 0x1000 (SM_REMOTESESSION) 并调用 GetSystemMetrics，返回 bool";
            if (result.AdGate != null)
                result.AdGate.Reason = "IL 调用 NetGetJoinInformation，返回 bool（仅观测，不修改）";

            AddCandidate(result, result.WineGate);
            AddCandidate(result, result.ServerGate);
            AddCandidate(result, result.RdpGate);
            result.Success = true;
            result.Confidence = result.ServerGate != null && result.RdpGate != null ? "高" : "中";
            var summary = new StringBuilder();
            AppendSummary(summary, "Wine", result.WineGate);
            AppendSummary(summary, "Server", result.ServerGate);
            AppendSummary(summary, "RDP", result.RdpGate);
            result.Summary = summary.ToString();
            return result;
        }

        private static void AddCandidate(HeuristicAnalysis result, MethodEvidence item)
        {
            if (item == null) return;
            foreach (MethodEvidence existing in result.PatchCandidates)
                if (existing.MetadataToken == item.MetadataToken) return;
            result.PatchCandidates.Add(item);
        }

        private static void AppendSummary(StringBuilder sb, string role, MethodEvidence item)
        {
            if (item == null) return;
            if (sb.Length > 0) sb.Append("；");
            sb.Append(role).Append(": ").Append(item.Name).Append(" @ RVA 0x").Append(item.Rva.ToString("X"));
        }

        private static MethodEvidence Pick(List<MethodEvidence> candidates, string[] nameHints, out string ambiguity)
        {
            ambiguity = null;
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];
            MethodEvidence best = null;
            int bestScore = -1;
            int ties = 0;
            foreach (MethodEvidence candidate in candidates)
            {
                int score = 0;
                foreach (string hint in nameHints)
                    if (candidate.Name != null && candidate.Name.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) { score += 10; break; }
                if (score > bestScore) { best = candidate; bestScore = score; ties = 1; }
                else if (score == bestScore) ties++;
            }
            if (ties != 1)
            {
                var names = new List<string>();
                foreach (MethodEvidence candidate in candidates) names.Add(candidate.Name + "@0x" + candidate.Rva.ToString("X"));
                ambiguity = string.Join(", ", names.ToArray());
                return null;
            }
            return best;
        }
    }
}
