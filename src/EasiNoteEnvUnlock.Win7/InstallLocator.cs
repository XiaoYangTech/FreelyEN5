using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace EasiNoteEnvUnlock.Win7
{
    public sealed class EasiNoteInstallation
    {
        public string MainDirectory { get; set; }
        public string RegistryVersion { get; set; }
        public string ActualExePath { get; set; }
        public string VersionPath { get; set; }
        public string Source { get; set; }
    }

    public static class InstallLocator
    {
        public static EasiNoteInstallation Locate()
        {
            var candidates = new[]
            {
                new KeyValuePair<RegistryView, string>(RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Seewo\EasiNote5"),
                new KeyValuePair<RegistryView, string>(RegistryView.Registry64, @"SOFTWARE\Seewo\EasiNote5"),
                new KeyValuePair<RegistryView, string>(RegistryView.Registry32, @"SOFTWARE\Seewo\EasiNote5")
            };
            foreach (KeyValuePair<RegistryView, string> candidate in candidates)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, candidate.Key))
                    using (RegistryKey key = baseKey.OpenSubKey(candidate.Value, false))
                    {
                        if (key == null) continue;
                        string actual = key.GetValue("ActualExePath") as string;
                        string versionPath = key.GetValue("VersionPath") as string;
                        string version = key.GetValue("version") as string;
                        var dirs = new List<string>();
                        if (!string.IsNullOrWhiteSpace(actual))
                        {
                            string d = Path.GetDirectoryName(actual);
                            if (!string.IsNullOrWhiteSpace(d)) dirs.Add(d);
                        }
                        if (!string.IsNullOrWhiteSpace(versionPath))
                        {
                            dirs.Add(Path.Combine(versionPath, "Main"));
                            dirs.Add(versionPath);
                        }
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (string dir in dirs)
                        {
                            if (!seen.Add(dir)) continue;
                            if (!File.Exists(Path.Combine(dir, PatchEngine.AssemblyFileName))) continue;
                            return new EasiNoteInstallation
                            {
                                MainDirectory = Path.GetFullPath(dir),
                                RegistryVersion = version,
                                ActualExePath = actual,
                                VersionPath = versionPath,
                                Source = @"HKLM\" + candidate.Value
                            };
                        }
                    }
                }
                catch
                {
                    // On a 32-bit OS a 64-bit registry view can be unavailable; try next.
                }
            }
            return null;
        }
    }
}
