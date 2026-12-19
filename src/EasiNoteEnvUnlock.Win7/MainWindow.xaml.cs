using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EasiNoteEnvUnlock.Win7
{
    public partial class MainWindow : Window
    {
        private enum PrimaryMode
        {
            None,
            Apply,
            Complete,
            RetryCheck
        }

        private sealed class Inspection
        {
            public EasiNoteInstallation Installation { get; set; }
            public PatchStatus Status { get; set; }
        }

        private readonly string _mainDirectoryOverride;
        private string _mainDirectory;
        private EasiNoteInstallation _installation;
        private PatchStatus _status;
        private PrimaryMode _primaryMode = PrimaryMode.None;
        private bool _busy = true;

        internal bool IsBusy { get { return _busy; } }

        private static readonly SolidColorBrush NeutralDot = Frozen(0xFF, 0xE8, 0xFF, 0xF1);
        private static readonly SolidColorBrush AmberDot = Frozen(0xFF, 0xFF, 0xD2, 0x7A);
        private static readonly SolidColorBrush RedDot = Frozen(0xFF, 0xFF, 0xB4, 0xA8);
        private static readonly SolidColorBrush NeutralCard = Frozen(0x27, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush NeutralBorder = Frozen(0x32, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush SuccessCard = Frozen(0x3D, 0x0A, 0x51, 0x34);
        private static readonly SolidColorBrush SuccessBorder = Frozen(0x66, 0xB7, 0xFF, 0xD0);
        private static readonly SolidColorBrush WarningCard = Frozen(0x30, 0x8A, 0x58, 0x1A);
        private static readonly SolidColorBrush WarningBorder = Frozen(0x55, 0xFF, 0xE2, 0xA3);
        private static readonly SolidColorBrush ErrorCard = Frozen(0x40, 0x8E, 0x2E, 0x28);
        private static readonly SolidColorBrush ErrorBorder = Frozen(0x66, 0xFF, 0xC4, 0xB8);

        public MainWindow(string mainDirectoryOverride)
        {
            _mainDirectoryOverride = mainDirectoryOverride;
            InitializeComponent();
            Loaded += async delegate { await RefreshAsync(null); };
        }

        private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy) Close();
        }

        private void BrandLink_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // Brand hyperlink: no background connection. Only a user click opens the default browser.
            try
            {
                Process.Start(new ProcessStartInfo("https://www.yfyw.top/") { UseShellExecute = true });
            }
            catch
            {
                try { Process.Start("https://www.yfyw.top/"); }
                catch { }
            }
            e.Handled = true;
        }

        private void ShowStatusVisual(string title, string detail, SolidColorBrush dot, SolidColorBrush card, SolidColorBrush border)
        {
            StatusDot.Fill = dot;
            StatusTitleText.Text = title;
            StatusDetailText.Text = detail;
            StatusCard.Background = card;
            StatusCard.BorderBrush = border;
        }

        private void SetBusyUi(string title, string detail)
        {
            _busy = true;
            ShowStatusVisual(title, detail, NeutralDot, NeutralCard, NeutralBorder);
            PrimaryButton.IsEnabled = false;
            RestoreButton.IsEnabled = false;
            CloseButton.IsEnabled = false;
        }

        private void ConfigurePrimary(string content, bool enabled, PrimaryMode mode)
        {
            PrimaryButton.Content = content;
            PrimaryButton.IsEnabled = enabled;
            _primaryMode = mode;
        }

        private async Task RefreshAsync(PatchResult lastResult)
        {
            if (lastResult == null)
                SetBusyUi("正在检查希沃白板…", "正在查找本机安装并检查兼容情况，请稍候。");
            else
                SetBusyUi("正在确认当前状态…", "请稍候。");
            try
            {
                Inspection inspection = await Task.Run(delegate
                {
                    EasiNoteInstallation installation;
                    if (!string.IsNullOrWhiteSpace(_mainDirectoryOverride))
                    {
                        installation = new EasiNoteInstallation
                        {
                            MainDirectory = _mainDirectoryOverride,
                            Source = "command-line override"
                        };
                    }
                    else
                    {
                        installation = InstallLocator.Locate();
                    }
                    return installation == null
                        ? new Inspection()
                        : new Inspection { Installation = installation, Status = PatchEngine.Inspect(installation.MainDirectory) };
                });

                _installation = inspection.Installation;
                _status = inspection.Status;
                _mainDirectory = _installation == null ? null : _installation.MainDirectory;
                if (_mainDirectory == null || _status == null)
                {
                    VersionPillText.Text = "FreelyEN5 · Windows 版  ·  v" + PatchEngine.ToolVersion;
                    ShowStatusVisual("未找到希沃白板5", "请先安装希沃白板5，或确认程序已经安装完整。本工具没有改动任何文件。",
                        AmberDot, WarningCard, WarningBorder);
                    ConfigurePrimary("未检测到安装", false, PrimaryMode.None);
                    RestoreButton.Visibility = Visibility.Collapsed;
                    return;
                }

                string shownVersion = _installation.RegistryVersion;
                if (string.IsNullOrWhiteSpace(shownVersion)) shownVersion = _status.DisplayVersion;
                if (shownVersion == "5.2.4.0") shownVersion = null; // generic assembly version from non-registry copies
                if (!string.IsNullOrWhiteSpace(shownVersion) && _status.State == PatchState.Ready)
                {
                    VersionPillText.Text = "希沃白板 " + shownVersion + "  ·  已就绪  ·  v" + PatchEngine.ToolVersion;
                }
                else if (!string.IsNullOrWhiteSpace(shownVersion) && _status.State == PatchState.Patched)
                {
                    VersionPillText.Text = "希沃白板 " + shownVersion + "  ·  已解除限制  ·  v" + PatchEngine.ToolVersion;
                }
                else
                {
                    VersionPillText.Text = "FreelyEN5 · "
                        + (_status.State == PatchState.Patched ? "已解除限制" : _status.State == PatchState.Ready ? "已就绪" : "Windows 版")
                        + "  ·  v" + PatchEngine.ToolVersion;
                }

                if (lastResult != null)
                {
                    if (!lastResult.Success)
                    {
                        string failTitle = lastResult.StateBefore == PatchState.Patched ? "还原没有完成" : "解除没有完成";
                        ShowOperationFailure(failTitle, FriendlyFailure(lastResult.Message), _status.State == PatchState.Patched);
                        return;
                    }
                    if (lastResult.StateAfter == PatchState.Patched)
                    {
                        ShowPatchedAfterApply(lastResult);
                        return;
                    }
                    if (lastResult.StateAfter == PatchState.Ready)
                    {
                        ShowStatusVisual("已恢复原始文件", "希沃白板已恢复到本次操作前的状态。\n重新启动后即可生效。",
                            NeutralDot, SuccessCard, SuccessBorder);
                        ConfigurePrimary("一键解除限制", true, PrimaryMode.Apply);
                        RestoreButton.Visibility = Visibility.Collapsed;
                        return;
                    }
                }

                switch (_status.State)
                {
                    case PatchState.Ready:
                        ShowStatusVisual("已就绪，可以解除限制",
                            "已确认当前版本可以处理。\n点击下方按钮，完成后重新启动希沃白板即可。",
                            NeutralDot, NeutralCard, NeutralBorder);
                        ConfigurePrimary("一键解除限制", true, PrimaryMode.Apply);
                        RestoreButton.Visibility = Visibility.Collapsed;
                        break;
                    case PatchState.Patched:
                        ShowPatchedDefault();
                        break;
                    case PatchState.Unsupported:
                        ShowStatusVisual("当前版本暂未通过检查",
                            "没有找到预期的程序特征，可能版本暂不支持、已经处理过，或文件被其他程序改动。\n为安全起见，本工具没有修改任何文件。",
                            AmberDot, WarningCard, WarningBorder);
                        ConfigurePrimary("当前版本暂不可用", false, PrimaryMode.None);
                        RestoreButton.Visibility = Visibility.Collapsed;
                        break;
                    case PatchState.NotFound:
                        ShowStatusVisual("程序文件不完整", "安装目录中缺少关键文件，请重新安装希沃白板5。\n本工具没有修改任何文件。",
                            AmberDot, WarningCard, WarningBorder);
                        ConfigurePrimary("请重新安装希沃白板", false, PrimaryMode.None);
                        RestoreButton.Visibility = Visibility.Collapsed;
                        break;
                    default:
                        ShowOperationFailure("状态异常", "暂时无法确认当前状态，请重新打开本工具再试。", false);
                        break;
                }
            }
            catch (Exception ex)
            {
                ShowOperationFailure("检查没有完成", FriendlyFailure(ex.Message), false);
            }
            finally
            {
                _busy = false;
                CloseButton.IsEnabled = true;
            }
        }

        private void ShowPatchedDefault()
        {
            ShowStatusVisual("环境限制已解除", "Wine 与 Server 环境限制已解除。\n请完全退出并重启；恢复可点下方“还原原始文件”。",
                NeutralDot, SuccessCard, SuccessBorder);
            ConfigurePrimary("完成", true, PrimaryMode.Complete);
            RestoreButton.Visibility = Visibility.Visible;
            RestoreButton.IsEnabled = true;
        }

        private void ShowPatchedAfterApply(PatchResult result)
        {
            string detail = "Wine 与 Server 环境已解除，设置已保存。\n请完全退出并重新启动希沃白板。";
            if (result.Warnings != null && result.Warnings.Count > 0) detail += "\n部分附加记录未能保存，不影响正常使用。";
            ShowStatusVisual("解除成功", detail, NeutralDot, SuccessCard, SuccessBorder);
            ConfigurePrimary("完成", true, PrimaryMode.Complete);
            RestoreButton.Visibility = Visibility.Visible;
            RestoreButton.IsEnabled = true;
        }

        private void ShowOperationFailure(string title, string detail, bool restoreAvailable)
        {
            ShowStatusVisual(title, detail, RedDot, ErrorCard, ErrorBorder);
            ConfigurePrimary("重新检查", true, PrimaryMode.RetryCheck);
            RestoreButton.Visibility = restoreAvailable ? Visibility.Visible : Visibility.Collapsed;
            RestoreButton.IsEnabled = restoreAvailable;
        }

        private static string FriendlyFailure(string technicalMessage)
        {
            string message = technicalMessage ?? string.Empty;
            if (message.IndexOf("占用", StringComparison.Ordinal) >= 0 || message.IndexOf("正在被", StringComparison.Ordinal) >= 0)
                return "希沃白板正在运行。请先保存课件并完全退出程序，然后点击“重新检查”再试。";
            if (message.IndexOf("拒绝", StringComparison.Ordinal) >= 0 || message.IndexOf("管理员", StringComparison.Ordinal) >= 0)
                return "系统需要更高权限。请先退出希沃白板，再右键本工具选择“以管理员身份运行”。";
            if (message.IndexOf("备份", StringComparison.Ordinal) >= 0)
                return "原始文件的备份检查没有通过。为保护数据，本次没有继续操作；建议重新安装官方版本或联系协助。";
            if (message.IndexOf("发生变化", StringComparison.Ordinal) >= 0)
                return "希沃白板的文件发生了变化，请关闭其它管理工具后重新打开本工具再试。原始文件保持原样。";
            return "操作没有完成，原始文件保持原样。请先完全退出希沃白板，再点击“重新检查”后重试。";
        }

        private async void PrimaryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            switch (_primaryMode)
            {
                case PrimaryMode.Complete:
                    Close();
                    return;
                case PrimaryMode.RetryCheck:
                    await RefreshAsync(null);
                    return;
                case PrimaryMode.Apply:
                    await ApplyAsync();
                    return;
            }
        }

        private async Task ApplyAsync()
        {
            if (_mainDirectory == null || _status == null || _status.State != PatchState.Ready) return;
            string dir = _mainDirectory;
            SetBusyUi("正在解除限制…", "正在保留原始文件并完成必要设置，请稍候。");
            PatchResult result;
            try
            {
                result = await Task.Run(delegate { return PatchEngine.Apply(dir); });
            }
            catch (Exception ex)
            {
                _busy = false;
                CloseButton.IsEnabled = true;
                ShowOperationFailure("解除没有完成", FriendlyFailure(ex.Message), false);
                return;
            }
            await RefreshAsync(result);
        }

        private async void RestoreButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _mainDirectory == null || _status == null || _status.State != PatchState.Patched) return;
            string dir = _mainDirectory;
            SetBusyUi("正在还原原始文件…", "请稍候，过程中请不要关闭本窗口。");
            PatchResult result;
            try
            {
                result = await Task.Run(delegate { return PatchEngine.Restore(dir); });
            }
            catch (Exception ex)
            {
                _busy = false;
                CloseButton.IsEnabled = true;
                ShowOperationFailure("还原没有完成", FriendlyFailure(ex.Message), true);
                return;
            }
            await RefreshAsync(result);
        }
    }
}
