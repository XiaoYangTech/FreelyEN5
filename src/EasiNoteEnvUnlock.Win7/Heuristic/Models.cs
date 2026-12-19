using System;
using System.Collections.Generic;

namespace EasiNoteEnvUnlock.Win7
{
    public enum PatchState
    {
        Ready,
        Patched,
        Unsupported,
        NotFound
    }

    public sealed class MethodEvidence
    {
        public int MetadataToken { get; set; }
        public string Name { get; set; }
        public uint Rva { get; set; }
        public int HeaderFileOffset { get; set; }
        public int IlLength { get; set; }
        public bool IsStatic { get; set; }
        public bool ReturnsBoolean { get; set; }
        public List<string> Calls { get; set; }
        public List<string> UserStrings { get; set; }
        public HashSet<int> IntConstants { get; set; }
        public string Reason { get; set; }
    }

    public sealed class HeuristicAnalysis
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string Sha256 { get; set; }
        public long FileSize { get; set; }
        public MethodEvidence WineGate { get; set; }
        public MethodEvidence ServerGate { get; set; }
        public MethodEvidence RdpGate { get; set; }
        public MethodEvidence AdGate { get; set; }
        public List<MethodEvidence> PatchCandidates { get; set; }
        public string Confidence { get; set; }
        public string Summary { get; set; }
        public int ChangedByteCount
        {
            get { return PatchCandidates == null ? 0 : PatchCandidates.Count * 3; }
        }
    }

    public sealed class PatchStatus
    {
        public PatchState State { get; set; }
        public string Message { get; set; }
        public string AssemblyPath { get; set; }
        public string DisplayVersion { get; set; }
        public string Sha256 { get; set; }
        public string OriginalSha256 { get; set; }
        public long FileSize { get; set; }
        public string BackupPath { get; set; }
        public bool BackupExists { get; set; }
        public bool BackupValid { get; set; }
        public string BackupSha256 { get; set; }
        public string ManifestPath { get; set; }
        public HeuristicAnalysis Analysis { get; set; }
        public int PatchedMethodCount { get; set; }
    }

    public sealed class PatchResult
    {
        public bool Success { get; set; }
        public bool Changed { get; set; }
        public bool AlreadyDone { get; set; }
        public PatchState StateBefore { get; set; }
        public PatchState StateAfter { get; set; }
        public string DisplayVersion { get; set; }
        public string BeforeSha256 { get; set; }
        public string AfterSha256 { get; set; }
        public string BackupPath { get; set; }
        public string Message { get; set; }
        public List<string> Warnings { get; set; }
        public int ChangedBytes { get; set; }
        public int PatchedMethods { get; set; }

        public PatchResult()
        {
            Warnings = new List<string>();
        }
    }

    internal sealed class PatchManifest
    {
        public string Tool { get; set; }
        public string ToolVersion { get; set; }
        public string OriginalSha256 { get; set; }
        public string PatchedSha256 { get; set; }
        public long FileSize { get; set; }
        public int ChangedByteCount { get; set; }
        public int PatchedMethodCount { get; set; }
        public string AppliedAtUtc { get; set; }
        public string BackupFile { get; set; }
        public List<string> PatchedMethods { get; set; }
    }
}
