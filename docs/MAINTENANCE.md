# FreelyEN5 Linux 技术与维护说明

本文面向维护者。普通用户阅读根目录 README 即可。

## 工作方式

`FreelyEN5-Linux.sh` 是纯 POSIX shell，无编译机器码、无 Python/Node/Go 依赖。它只在 **Linux 用户配置目录**写入官方仍兼容的旧格式 `.register` 文件，不修改 `app.asar`、官方可执行文件或库。

默认路径：

```text
用户数据:   ${XDG_CONFIG_HOME:-~/.config}/easinote
授权文件:   <userData>/.com.seewo.easinote5/.register
安装镜像:   /opt/apps/com.seewo.easinote5/files/resources/.appData/
备份:       <userData>/.com.seewo.easinote5/.seewo-activator/backups-shell/
```

实际 userData 会识别 `SUDO_USER`/`PKEXEC_UID`，也可用 `--user-data-dir` 指定。脚本遵循 `XDG_CONFIG_HOME`，并在已有替代目录包含激活目录时沿用该目录。

## 生成规则

授权文件为 96 个小写十六进制字符：

```text
md5("seewo-easinote") + md5(SHA-256(normalized_machine_id)) + md5("easinote5")
```

`normalized_machine_id` 与 `node-machine-id` 1.1.12 的 Linux 行为一致：依次读取 `/var/lib/dbus/machine-id`、`/etc/machine-id`，拼接后取首行、去空白、转小写；两者都不存在时回退主机名。中间值命中官方 `init()` 中 `oldDeviceIdHash === fileDeviceId` 分支。

HASH 由 `sha256sum`/`md5sum` 完成，缺失时尝试 `openssl` 或 `shasum`。脚本不下载任何依赖。

## 兼容性启发式（无白名单）

完整归档哈希、版本号和 CPU 架构都不作为放行条件。脚本直接扫描 Electron asar 中未压缩的运行时激活模块，统计十项独立证据：

| 分组 | 证据 |
| --- | --- |
| 编译后运行时 | `ActivationService.prototype.init = function` |
| 编译后运行时 | `ActivationService.prototype.readActiveFile = function` |
| 编译后运行时 | `ActivationService.prototype.isMD5 = function` |
| 旧设备身份 | `oldDeviceIdHash = md5(oldDeviceId)` |
| 旧设备身份 | `oldDeviceIdHash === fileDeviceId` |
| 旧格式永久分支 | `oldFileContent.slice(hashLen, hashLen * 2)` |
| 路径 | `.com.seewo.easinote5/.register` |
| 镜像路径 | `../.appData/.register` |
| 服务锚点 | `register.seewo.com` |
| 旧版常量 | `sau01thw` |

放行必须同时满足：

1. 总分至少 `8/10`；
2. 编译后运行时方法至少 `2/3`；
3. 旧格式永久分支证据命中；
4. 旧设备身份证据至少命中一项。

`--verbose` 显示每项命中情况。`--force` 仅供研究测试，可跳过证据检查。真实 amd64、ARM64（5.2.2.4.14307）与 LoongArch（5.2.2.3.12327）归档均命中 `10/10`。

新版若修改了变量名、拆分了方法或重写旧兼容分支，可以更新证据规则；若旧分支被移除，则应停止支持该版本，不能继续盲写旧文件。

## 备份、幂等、回滚

- 备份目录使用 `PRESENT` 清单记录原文件是否存在，并保存原 `.register`、系统 v2、安装资源 v2、安装资源旧 register（若存在）的副本。
- 写入前完成全部备份；删除 v2 或写授权失败会自动调用恢复。
- `.register` 须逐字节等于期望且大小为 96 字节、两处 v2 都不存在，状态才判定为“已激活”。
- `--rollback` 选择最近一个尚未恢复的 `backups-shell` 备份，目标已与备份相同时跳过重写；成功后目录改名 `.restored`。再次回滚会提示没有备份。

## 更新影响

官方 `dist/services/appUpdateService/hotUpdater.js` 只替换 `public/statics` 等网页资源，并把旧资源备份在 `<userData>/EasiNote5/backup/statics/`，不会触碰 `.register`。

`otaManager.js` 的全量更新调用 Alfred `InstallDeb` 或 `udiService.installUpdateFile` 重装系统应用目录，不清理用户配置。新版启动后是否继续承认旧 `.register` 取决于新版运行时代码；用 `--status --verbose` 重跑启发式即可判断。

## 跨架构核验记录

| 归档 | 版本 | 运行时模块特征 |
| --- | --- | --- |
| UOS / Kylin amd64 | 5.2.2.4.14307 | `dist/services/activationService/activationService.js`，两发行版相同 |
| UOS / Kylin ARM64 | 5.2.2.4.14307 | 上述编译文件与 amd64 字节相同；完整 asar 因架构模块不同而哈希不同 |
| UOS LoongArch | 5.2.2.3.12327 | 旧路径 `dist/activationService.js`，相同旧标识/旧格式分支，内置依赖版本一致 |

验证场景包括：真实三架构归档 `10/10`；真实归档追加模拟更新字节并修改版本号后仍 `10/10` 并成功激活；缺旧格式分支的 `9/10`、缺旧身份证据的 `8/10`、弱相关文本均拒绝零写入；未修改官方 `activationService.js` 实跑通过基线未激活、写入后激活、永久有效、在线复核、幂等、回滚、v2 优先级与换机不匹配测试。

## 手工检查

```bash
sh -n FreelyEN5-Linux.sh
./FreelyEN5-Linux.sh --status --verbose
./FreelyEN5-Linux.sh --dry-run
./FreelyEN5-Linux.sh --rollback
```

脚本中的 `EASINOTE_ROOT`、`EASINOTE_USER_DATA`、`EASINOTE_MACHINE_ID` 仅用于离线夹具测试；普通用户无需设置。
