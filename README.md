# FreelyEN5 · Linux

希沃白板 5 Linux 版的一键激活小工具：自动识别、保留原始设置、可随时恢复。

**当前公开版本：1.0.0**

## 下载与运行

脚本：[FreelyEN5-Linux.sh](FreelyEN5-Linux.sh)  
桌面快捷方式安装：[install-linux-launchers.sh](install-linux-launchers.sh)

在终端进入本目录后运行：

```bash
chmod +x FreelyEN5-Linux.sh

# 先看看当前状态（不会改动任何内容）
./FreelyEN5-Linux.sh --status

# 一键激活
./FreelyEN5-Linux.sh

# 恢复操作前的状态
./FreelyEN5-Linux.sh --rollback
```

也可以使用 `sh FreelyEN5-Linux.sh --status`。运行完成后，请**完全退出并重新启动希沃白板 5**。

## 桌面双击使用

```bash
sh install-linux-launchers.sh
```

之后在应用菜单或桌面找到 **FreelyEN5 · 希沃白板5一键激活**，双击即可。窗口会显示进度，完成后等待按回车关闭。移除快捷方式：

```bash
sh install-linux-launchers.sh --remove
```

## 特点

- **简单**：只有一个脚本，不需要安装 Python、Node 或其它运行环境。
- **不限处理器**：同一份脚本适用于 amd64、ARM64、LoongArch 等常见 Linux 架构，无需选择版本。
- **自动兼容检查**：运行时自动确认当前希沃白板是否适用；遇到尚未支持的版本会停下来，不会修改文件。
- **轻量离线**：不需要 root、不需要联网，不修改官方安装包或程序文件。
- **安全可恢复**：激活前自动保留原始设置，可随时恢复；重复运行不会重复修改。
- **不影响账号与课件**：不修改希沃账号、登录状态、云课件或本地课件。

## 已测试版本

- 统信 UOS / 麒麟 Kylin：希沃白板 5 `5.2.2.4.14307`（amd64、ARM64）
- 统信 UOS：希沃白板 5 `5.2.2.3.12327`（LoongArch 龙芯）

其它版本可以先运行 `./FreelyEN5-Linux.sh --status`，工具会自动检查是否适用。

## 更新后还能用吗

- 本工具不改希沃白板的官方程序文件，只保存本机激活信息。
- 日常的网页资源热更新不会清除激活信息；同一用户覆盖安装新版本时，用户配置通常也会保留。
- 如果新版仍使用相同的激活方式，升级后通常可直接继续使用，无需重跑。
- 如果新版更改了激活方式、清理了用户配置，或在授权记录中出现更高优先级的新文件，可能需要重新运行或等待工具更新。升级后先运行一次 `--status` 即可确认。

## 遇到问题

**提示文件正在使用或权限不足？**  
请先完全退出希沃白板。若仍提示权限不足，请退出应用后使用 `sudo ./FreelyEN5-Linux.sh` 重试，工具会为原先的桌面用户完成设置。

**提示当前版本暂未通过兼容检查？**  
工具不会改写文件。可以更新 FreelyEN5 后再试。

**需要反馈问题？**  
在命令后加 `--verbose` 可显示详细诊断信息，便于维护者定位。例如：

```bash
./FreelyEN5-Linux.sh --status --verbose
```

常用参数：`--status` 查看状态、`--dry-run` 预演、`--rollback` 恢复、`--verbose` 详细诊断、`--help` 帮助。

## 品牌与致谢

- 亿方运维：[www.yfyw.top](https://www.yfyw.top/)
- 作者：B站 **小杨聊科技**（[哔哩哔哩主页](https://space.bilibili.com/413043448)）

维护者可以查看 [技术与维护说明](docs/MAINTENANCE.md)。

## 许可证

本项目采用 [MIT 许可证](LICENSE)，可自由使用、修改与分发。
