using System;
using System.IO;
using System.Web;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EasiNoteEnvUnlock.Win7
{
    internal enum HeadlessAction
    {
        None,
        Status,
        Apply,
        Restore
    }

    internal sealed class LaunchOptions
    {
        public string MainDirectory { get; private set; }
        public string ReportPath { get; private set; }
        public string RenderPreviewPath { get; private set; }
        public bool Headless { get; private set; }
        public HeadlessAction Action { get; private set; }

        public static LaunchOptions Parse(string[] args)
        {
            var result = new LaunchOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                switch (arg)
                {
                    case "--main-dir":
                        if (i + 1 < args.Length) result.MainDirectory = Path.GetFullPath(args[++i]);
                        break;
                    case "--report":
                        if (i + 1 < args.Length) result.ReportPath = Path.GetFullPath(args[++i]);
                        break;
                    case "--render-preview":
                        if (i + 1 < args.Length) result.RenderPreviewPath = Path.GetFullPath(args[++i]);
                        break;
                    case "--headless":
                        result.Headless = true;
                        break;
                    case "--status":
                        result.Action = HeadlessAction.Status;
                        break;
                    case "--apply":
                        result.Action = HeadlessAction.Apply;
                        break;
                    case "--restore":
                        result.Action = HeadlessAction.Restore;
                        break;
                }
            }
            if (result.Headless && result.Action == HeadlessAction.None) result.Action = HeadlessAction.Status;
            return result;
        }
    }

    internal static class HeadlessRunner
    {
        public static int Run(LaunchOptions options)
        {
            string mainDir = options.MainDirectory;
            if (mainDir == null)
            {
                EasiNoteInstallation located = InstallLocator.Locate();
                if (located != null) mainDir = located.MainDirectory;
            }
            int exit = 0;
            PatchStatus state = null;
            PatchResult result = null;
            bool ok;
            string action = options.Action.ToString().ToLowerInvariant();
            if (mainDir == null)
            {
                ok = false;
                exit = 2;
            }
            else if (options.Action == HeadlessAction.Apply)
            {
                result = PatchEngine.Apply(mainDir);
                state = PatchEngine.Inspect(mainDir);
                ok = result.Success;
                exit = ok ? 0 : 1;
            }
            else if (options.Action == HeadlessAction.Restore)
            {
                result = PatchEngine.Restore(mainDir);
                state = PatchEngine.Inspect(mainDir);
                ok = result.Success;
                exit = ok ? 0 : 1;
            }
            else
            {
                state = PatchEngine.Inspect(mainDir);
                ok = state.State == PatchState.Ready || state.State == PatchState.Patched;
                exit = ok ? 0 : 3;
            }
            string json = SimpleJson.Report(ok, action, mainDir, state, result);
            if (!string.IsNullOrWhiteSpace(options.ReportPath))
            {
                string dir = Path.GetDirectoryName(options.ReportPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(options.ReportPath, json, new System.Text.UTF8Encoding(false));
            }
            return exit;
        }
    }

    internal static class SimpleJson
    {
        public static string Escape(string value)
        {
            if (value == null) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        public static string Report(bool ok, string action, string mainDir, PatchStatus s, PatchResult r)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"ok\": ").Append(ok ? "true" : "false").Append(",\n");
            sb.Append("  \"action\": \"").Append(Escape(action)).Append("\",\n");
            sb.Append("  \"mainDir\": \"").Append(Escape(mainDir)).Append("\",\n");
            sb.Append("  \"runtime\": {\"framework\": \"").Append(Escape(Environment.Version.ToString())).Append("\", \"is64BitProcess\": ")
              .Append(Environment.Is64BitProcess ? "true" : "false").Append(", \"is64BitOS\": ").Append(Environment.Is64BitOperatingSystem ? "true" : "false").Append("},\n");
            sb.Append("  \"state\": ");
            AppendStatus(sb, s, "  ");
            sb.Append(",\n  \"result\": ");
            AppendResult(sb, r, "  ");
            sb.Append("\n}\n");
            return sb.ToString();
        }

        private static void AppendStatus(System.Text.StringBuilder sb, PatchStatus s, string indent)
        {
            if (s == null) { sb.Append("null"); return; }
            sb.Append("{\n");
            sb.Append(indent).Append("  \"state\": \"").Append(s.State).Append("\",\n");
            sb.Append(indent).Append("  \"message\": \"").Append(Escape(s.Message)).Append("\",\n");
            sb.Append(indent).Append("  \"displayVersion\": \"").Append(Escape(s.DisplayVersion)).Append("\",\n");
            sb.Append(indent).Append("  \"sha256\": \"").Append(Escape(s.Sha256)).Append("\",\n");
            sb.Append(indent).Append("  \"originalSha256\": \"").Append(Escape(s.OriginalSha256)).Append("\",\n");
            sb.Append(indent).Append("  \"fileSize\": ").Append(s.FileSize).Append(",\n");
            sb.Append(indent).Append("  \"backupPath\": \"").Append(Escape(s.BackupPath)).Append("\",\n");
            sb.Append(indent).Append("  \"backupExists\": ").Append(s.BackupExists ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"backupValid\": ").Append(s.BackupValid ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"manifestPath\": \"").Append(Escape(s.ManifestPath)).Append("\",\n");
            sb.Append(indent).Append("  \"patchedMethodCount\": ").Append(s.PatchedMethodCount).Append(",\n");
            sb.Append(indent).Append("  \"heuristic\": ");
            HeuristicAnalysis a = s.Analysis;
            if (a == null) sb.Append("null");
            else
            {
                sb.Append("{\"success\": ").Append(a.Success ? "true" : "false");
                sb.Append(", \"confidence\": \"").Append(Escape(a.Confidence)).Append("\"");
                sb.Append(", \"error\": \"").Append(Escape(a.Error)).Append("\"");
                sb.Append(", \"summary\": \"").Append(Escape(a.Summary)).Append("\"");
                sb.Append(", \"changedByteCount\": ").Append(a.ChangedByteCount);
                sb.Append(", \"candidates\": [");
                if (a.PatchCandidates != null)
                {
                    for (int i = 0; i < a.PatchCandidates.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        MethodEvidence c = a.PatchCandidates[i];
                        sb.Append("{\"name\": \"").Append(Escape(c.Name)).Append("\", \"rva\": \"0x").Append(c.Rva.ToString("X"))
                          .Append("\", \"fileOffset\": ").Append(c.HeaderFileOffset).Append(", \"ilLength\": ").Append(c.IlLength)
                          .Append(", \"reason\": \"").Append(Escape(c.Reason)).Append("\"}");
                    }
                }
                sb.Append("]}");
            }
            sb.Append("\n").Append(indent).Append("}");
        }

        private static void AppendResult(System.Text.StringBuilder sb, PatchResult r, string indent)
        {
            if (r == null) { sb.Append("null"); return; }
            sb.Append("{\n");
            sb.Append(indent).Append("  \"success\": ").Append(r.Success ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"changed\": ").Append(r.Changed ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"alreadyDone\": ").Append(r.AlreadyDone ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"stateBefore\": \"").Append(r.StateBefore).Append("\",\n");
            sb.Append(indent).Append("  \"stateAfter\": \"").Append(r.StateAfter).Append("\",\n");
            sb.Append(indent).Append("  \"beforeSha256\": \"").Append(Escape(r.BeforeSha256)).Append("\",\n");
            sb.Append(indent).Append("  \"afterSha256\": \"").Append(Escape(r.AfterSha256)).Append("\",\n");
            sb.Append(indent).Append("  \"changedBytes\": ").Append(r.ChangedBytes).Append(",\n");
            sb.Append(indent).Append("  \"patchedMethods\": ").Append(r.PatchedMethods).Append(",\n");
            sb.Append(indent).Append("  \"message\": \"").Append(Escape(r.Message)).Append("\"\n");
            sb.Append(indent).Append("}");
        }
    }

    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            LaunchOptions options = LaunchOptions.Parse(e.Args);
            if (options.Headless)
            {
                int code = HeadlessRunner.Run(options);
                Shutdown(code);
                return;
            }
            var window = new MainWindow(options.MainDirectory);
            MainWindow = window;
            if (!string.IsNullOrWhiteSpace(options.RenderPreviewPath))
            {
                RenderPreviewAndExit(window, options.RenderPreviewPath);
                return;
            }
            window.Show();
        }

        private static async void RenderPreviewAndExit(MainWindow window, string outputPath)
        {
            try
            {
                window.ShowInTaskbar = false;
                window.ShowActivated = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Top = -10000;
                window.Show();
                for (int i = 0; i < 80 && window.IsBusy; i++) await System.Threading.Tasks.Task.Delay(100);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await System.Threading.Tasks.Task.Delay(180);
                const double scale = 2.0;
                int width = (int)Math.Ceiling(window.ActualWidth * scale);
                int height = (int)Math.Ceiling(window.ActualHeight * scale);
                var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None)) encoder.Save(fs);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(outputPath + ".error.txt", ex.ToString()); } catch { }
            }
            finally
            {
                try { window.Close(); } catch { }
                Current.Shutdown();
            }
        }
    }
}
