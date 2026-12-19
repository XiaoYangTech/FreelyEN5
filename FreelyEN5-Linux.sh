#!/bin/sh
# 希沃白板5 Linux 跨架构激活工具（纯 POSIX shell，无 ELF / Python / Node 依赖）
# 适用：仍保留“旧版 .register 永久授权 + node-machine-id 旧标识”兼容逻辑的 Linux 版本。
# 原理：官方 activationService 接受 node-machine-id 旧标识分支的 96 字符纯文本 .register。
# 依赖：/bin/sh 与常见 coreutils（cat/tr/date/cp/mv/rm/mkdir/wc）及 sha256sum/openssl + md5sum/openssl。

VERSION='1.0.0'
APP_ID='com.seewo.easinote5'
# No version/architecture/hash allowlist. Compatibility is inferred from
# runtime activation-code evidence found heuristically inside app.asar.
HEADER_MD5='fd1aa6e8fd23da7b63515bf9c7e6c3b6'
TRAILER_MD5='3fcb0144048147468626fcdfa9ddaf45'

ACTION='apply'
COLOR='auto'
PAUSE='0'
VERBOSE='0'
FORCE="${EASINOTE_FORCE:-0}"
ROOT="${EASINOTE_ROOT:-}"
USER_DATA_OVERRIDE="${EASINOTE_USER_DATA:-}"
MACHINE_OVERRIDE="${EASINOTE_MACHINE_ID:-}"

usage() {
    cat <<'EOF'
FreelyEN5 · 希沃白板5 Linux 一键激活
====================================
用法：
  sh 脚本名                  一键激活
  sh 脚本名 --status         查看当前状态
  sh 脚本名 --dry-run        预演，不改动任何内容
  sh 脚本名 --rollback       恢复到本次操作前的状态
  sh 脚本名 --version        查看版本
  sh 脚本名 --help           显示本帮助

可选参数：
  --verbose                 显示详细检查信息（排查问题时使用）
  --user-data-dir <目录>    指定希沃白板用户数据目录（一般无需设置）
  --no-color                不显示彩色文字
  --pause                   结束后等待按回车

特点：
  · 自动识别本机版本并完成必要设置，不修改希沃白板官方程序文件。
  · 不需要 root、不需要联网，不修改账号、登录与课件。
  · 适用于常见 Linux 架构；操作前会保留原始状态，可随时恢复。
  · 请先完全退出希沃白板5，再运行本工具。
EOF
}

pause_if_requested() {
    if [ "$PAUSE" = '1' ]; then
        printf '\n按回车键关闭……'
        IFS= read -r _pause_dummy || true
        printf '\n'
    fi
}

die() {
    printf '%s[!] %s%s\n' "$RED" "$*" "$RESET" >&2
    pause_if_requested
    exit 1
}

info() { printf '%s\n' "$*"; }
ok() { printf '%s%s%s\n' "$GREEN" "$*" "$RESET"; }
warn() { printf '%s%s%s\n' "$YELLOW" "$*" "$RESET"; }

while [ "$#" -gt 0 ]; do
    case "$1" in
        --status) ACTION='status'; shift ;;
        --dry-run) ACTION='dry-run'; shift ;;
        --rollback) ACTION='rollback'; shift ;;
        --version) printf 'FreelyEN5 Linux %s\n' "$VERSION"; exit 0 ;;
        --help|-h) usage; exit 0 ;;
        --no-color) COLOR='0'; shift ;;
        --pause) PAUSE='1'; shift ;;
        --verbose|-v) VERBOSE='1'; shift ;;
        --force) FORCE='1'; shift ;;
        --user-data-dir)
            [ "$#" -ge 2 ] || { printf '[!] --user-data-dir 需要一个目录参数\n' >&2; exit 2; }
            USER_DATA_OVERRIDE="$2"; shift 2 ;;
        *) printf '[!] 未识别的参数：%s\n' "$1" >&2; usage >&2; exit 2 ;;
    esac
done

if [ "$COLOR" != '0' ] && [ -t 1 ] && [ -z "${NO_COLOR:-}" ]; then
    RED=$(printf '\033[31m'); GREEN=$(printf '\033[32m'); YELLOW=$(printf '\033[33m'); CYAN=$(printf '\033[36m'); BOLD=$(printf '\033[1m'); RESET=$(printf '\033[0m')
else
    RED=''; GREEN=''; YELLOW=''; CYAN=''; BOLD=''; RESET=''
fi

# Normalize optional sysroot prefix (used for dry-runs/tests on unpacked packages).
if [ -n "$ROOT" ]; then ROOT="${ROOT%/}"; fi
sys_path() { printf '%s%s' "$ROOT" "$1"; }

APP_ROOT=$(sys_path "/opt/apps/$APP_ID")
FILES_DIR="$APP_ROOT/files"
RESOURCES="$FILES_DIR/resources"
ASAR="$RESOURCES/app.asar"
VERSION_FILE="$RESOURCES/public/version"
INSTALL_APPDATA="$RESOURCES/.appData"

target_home=${HOME:-}
if [ "$(id -u)" = '0' ] && [ -n "$USER_DATA_OVERRIDE" ]; then
    :
elif [ "$(id -u)" = '0' ]; then
    invoking=${SUDO_USER:-}
    [ -z "$invoking" ] && invoking=${PKEXEC_UID:-}
    if [ -n "$invoking" ] && [ "$invoking" != '0' ]; then
        home_found=$(getent passwd "$invoking" 2>/dev/null | awk -F: 'NR==1 {print $6}')
        [ -z "$home_found" ] && home_found=$(awk -F: -v u="$invoking" '$1==u {print $6; exit}' /etc/passwd 2>/dev/null)
        [ -n "$home_found" ] && target_home=$home_found
    fi
fi

if [ -n "$USER_DATA_OVERRIDE" ]; then
    USER_DATA=$USER_DATA_OVERRIDE
else
    xdg=${XDG_CONFIG_HOME:-}
    case "$xdg" in /*) ;; *) xdg="$target_home/.config" ;; esac
    if [ "$(id -u)" = '0' ]; then xdg="$target_home/.config"; fi
    USER_DATA="$xdg/easinote"
    if [ ! -d "$USER_DATA/.$APP_ID" ]; then
        for alt in EasiNote5 EasiNote "$APP_ID"; do
            if [ -d "$xdg/$alt/.$APP_ID" ]; then USER_DATA="$xdg/$alt"; break; fi
        done
    fi
fi

ACTIVE_DIR="$USER_DATA/.$APP_ID"
REG_SYS="$ACTIVE_DIR/.register"
V2_SYS="$ACTIVE_DIR/.register-v2"
V2_APP="$INSTALL_APPDATA/.register-v2"
BACKUP_ROOT="$ACTIVE_DIR/.seewo-activator/backups-shell"

# ---------- digest helpers: coreutils first, OpenSSL fallback ----------
sha256_string() {
    if command -v sha256sum >/dev/null 2>&1; then
        out=$(printf '%s' "$1" | sha256sum 2>/dev/null | awk '{print $1}')
        [ -n "$out" ] && { printf '%s\n' "$out"; return 0; }
    fi
    if command -v openssl >/dev/null 2>&1; then
        out=$(printf '%s' "$1" | openssl dgst -sha256 -r 2>/dev/null | awk '{print $1}')
        [ -n "$out" ] && { printf '%s\n' "$out"; return 0; }
    fi
    if command -v shasum >/dev/null 2>&1; then
        out=$(printf '%s' "$1" | shasum -a 256 2>/dev/null | awk '{print $1}')
        [ -n "$out" ] && { printf '%s\n' "$out"; return 0; }
    fi
    return 1
}

md5_string() {
    if command -v md5sum >/dev/null 2>&1; then
        out=$(printf '%s' "$1" | md5sum 2>/dev/null | awk '{print $1}')
        [ -n "$out" ] && { printf '%s\n' "$out"; return 0; }
    fi
    if command -v openssl >/dev/null 2>&1; then
        out=$(printf '%s' "$1" | openssl dgst -md5 -r 2>/dev/null | awk '{print $1}')
        [ -n "$out" ] && { printf '%s\n' "$out"; return 0; }
    fi
    return 1
}

for required in cat tr date cp mv rm mkdir awk wc cmp grep dirname head uname id; do
    command -v "$required" >/dev/null 2>&1 || die "缺少基础命令：$required"
done

# ---------- heuristic archive analysis (no complete-hash allowlist) ----------
# Electron asar keeps file contents uncompressed. We look for independent
# behavioral anchors in the compiled runtime activation service:
#   * compiled method identities for init/readActiveFile/isMD5,
#   * how the old node-machine-id value is computed and matched,
#   * the legacy MD5-chunks -> permanent:true parser,
#   * both legacy file paths and registration-service constants.
# Decision is a score with hard requirements, never an archive SHA-256 table.
HEURISTIC_TOTAL=0
HEURISTIC_FOUND=0
HEURISTIC_RUNTIME=0
HEURISTIC_IDENTITY=0
HEURISTIC_SLICE=0
HEURISTIC_REPORT=''

evidence() {
    ev_label="$1"
    ev_pattern="$2"
    ev_group="$3"
    HEURISTIC_TOTAL=$((HEURISTIC_TOTAL + 1))
    if grep -aFq -- "$ev_pattern" "$ASAR" 2>/dev/null; then
        HEURISTIC_FOUND=$((HEURISTIC_FOUND + 1))
        HEURISTIC_REPORT="${HEURISTIC_REPORT}  [命中] ${ev_label}
"
        case "$ev_group" in
            runtime) HEURISTIC_RUNTIME=$((HEURISTIC_RUNTIME + 1)) ;;
            identity) HEURISTIC_IDENTITY=$((HEURISTIC_IDENTITY + 1)) ;;
            slice) HEURISTIC_SLICE=1 ;;
        esac
        return 0
    else
        HEURISTIC_REPORT="${HEURISTIC_REPORT}  [缺失] ${ev_label}
"
        return 1
    fi
}

analyze_archive_heuristics() {
    HEURISTIC_TOTAL=0; HEURISTIC_FOUND=0; HEURISTIC_RUNTIME=0; HEURISTIC_IDENTITY=0; HEURISTIC_SLICE=0; HEURISTIC_REPORT=''
    evidence '编译后运行时：ActivationService.prototype.init' 'ActivationService.prototype.init = function' 'runtime' || true
    evidence '编译后运行时：ActivationService.prototype.readActiveFile' 'ActivationService.prototype.readActiveFile = function' 'runtime' || true
    evidence '编译后运行时：ActivationService.prototype.isMD5' 'ActivationService.prototype.isMD5 = function' 'runtime' || true
    evidence '旧设备标识参与计算：oldDeviceIdHash = md5(oldDeviceId)' 'oldDeviceIdHash = md5(oldDeviceId)' 'identity' || true
    evidence '旧设备标识参与匹配：oldDeviceIdHash === fileDeviceId' 'oldDeviceIdHash === fileDeviceId' 'identity' || true
    evidence '旧格式永久分支：oldFileContent.slice(hashLen, hashLen * 2)' 'oldFileContent.slice(hashLen, hashLen * 2)' 'slice' || true
    evidence '用户配置旧授权路径：.com.seewo.easinote5/.register' '.com.seewo.easinote5/.register' 'path' || true
    evidence '安装目录镜像路径：../.appData/.register' '../.appData/.register' 'path' || true
    evidence '注册服务锚点：register.seewo.com' 'register.seewo.com' 'service' || true
    evidence '旧版 AES 常量：sau01thw' 'sau01thw' 'service' || true
}

# ---------- rollback uses only its own backups ----------
path_for_label() {
    case "$1" in
        system-register) printf '%s' "$REG_SYS" ;;
        system-register-v2) printf '%s' "$V2_SYS" ;;
        install-register) printf '%s' "$INSTALL_APPDATA/.register" ;;
        install-register-v2) printf '%s' "$V2_APP" ;;
    esac
}

was_present() {
    [ -f "$BK/PRESENT" ] && grep -Fqx "$1" "$BK/PRESENT" 2>/dev/null
}

restore_tree() {
    for label in system-register system-register-v2 install-register install-register-v2; do
        target=$(path_for_label "$label")
        if was_present "$label"; then
            [ -f "$BK/$label" ] || { warn "备份缺少 $label"; return 1; }
            if [ -f "$target" ] && cmp -s "$BK/$label" "$target"; then continue; fi
            mkdir -p "$(dirname "$target")" || return 1
            tmp="$target.seewo-restore.$$"
            if ! cp "$BK/$label" "$tmp" || ! mv -f "$tmp" "$target"; then
                rm -f "$tmp" 2>/dev/null || true
                return 1
            fi
        else
            if [ -e "$target" ] || [ -L "$target" ]; then
                rm -f "$target" || return 1
            fi
        fi
    done
    return 0
}

if [ "$ACTION" = 'rollback' ]; then
    printf '%sFreelyEN5 · 希沃白板5 Linux 一键激活  v%s%s\n' "$BOLD" "$VERSION" "$RESET"
    printf '%s\n' '────────────────────────────────────────────────────────────'
    [ -d "$BACKUP_ROOT" ] || die '没有找到本脚本创建的备份，无法回滚。'
    BK=''
    for candidate in "$BACKUP_ROOT"/*/; do
        [ -d "$candidate" ] || continue
        name=${candidate%/}
        case "$name" in *.restored|*.rolledback) continue ;; esac
        BK=${candidate%/}
    done
    [ -n "$BK" ] || die '没有可回滚的备份。'
    [ "$VERBOSE" = '1' ] && info "[回滚] 使用备份：$BK"
    if ! restore_tree; then die "恢复失败；如涉及 /opt 下的 v2，请退出应用后用 sudo 重试。备份仍保留在 $BK"; fi
    mv "$BK" "$BK.restored" || true
    ok '[完成] 已恢复到本次操作前的状态，请重新启动希沃白板5。'
    pause_if_requested
    exit 0
fi

# ---------- installation + identity ----------
[ -f "$ASAR" ] || die "未检测到希沃白板5 Linux 安装：缺少 $ASAR"
APP_VERSION='未知'
[ -f "$VERSION_FILE" ] && APP_VERSION=$(tr -d '\r\n' < "$VERSION_FILE")

HEURISTIC_OK='0'
HEURISTIC_SUMMARY='已跳过（--force）'
if [ "$FORCE" != '1' ]; then
    analyze_archive_heuristics
    # Hard requirements: at least two compiled runtime methods, the legacy
    # permanent-parser slice and old-device identity evidence; overall >= 8/10.
    if [ "$HEURISTIC_RUNTIME" -ge 2 ] && [ "$HEURISTIC_SLICE" -eq 1 ] && [ "$HEURISTIC_IDENTITY" -ge 1 ] && [ "$HEURISTIC_FOUND" -ge 8 ]; then
        HEURISTIC_OK='1'
        HEURISTIC_SUMMARY="${HEURISTIC_FOUND}/${HEURISTIC_TOTAL} · 运行时方法 ${HEURISTIC_RUNTIME}/3 · 旧标识 ${HEURISTIC_IDENTITY}/2 · 旧格式永久分支 命中"
    else
        HEURISTIC_SUMMARY="${HEURISTIC_FOUND}/${HEURISTIC_TOTAL} · 运行时 ${HEURISTIC_RUNTIME}/3 · 旧标识 ${HEURISTIC_IDENTITY}/2 · 旧格式分支 ${HEURISTIC_SLICE}"
        if [ "$ACTION" = 'status' ]; then
            if [ "$VERBOSE" = '1' ]; then
                warn '[提示] 当前版本未通过详细兼容检查，默认不会写入：'
                printf '%s' "$HEURISTIC_REPORT" | while IFS= read -r line; do warn "$line"; done
            else
                warn '[提示] 当前版本暂未通过兼容检查，自动激活可能不适用。'
            fi
        else
            [ "$VERBOSE" = '1' ] && printf '%s' "$HEURISTIC_REPORT" >&2
            die '当前版本暂未通过兼容检查（启发式分析未通过），未修改任何文件。请更新 FreelyEN5 后再试；如需排查可加 --verbose。'
        fi
    fi
fi

if [ -n "$MACHINE_OVERRIDE" ]; then
    raw_id=$MACHINE_OVERRIDE
    id_source='EASINOTE_MACHINE_ID 调试值'
else
    raw_id=$( (cat /var/lib/dbus/machine-id /etc/machine-id 2>/dev/null || hostname) | head -n 1 )
    id_source='/var/lib/dbus/machine-id 或 /etc/machine-id（node-machine-id 同源）'
fi
normalized_id=$(printf '%s' "$raw_id" | tr -d '[:space:]' | tr 'A-F' 'a-f')
[ -n "$normalized_id" ] || die '系统机器标识为空，拒绝生成无法匹配的授权文件。'
old_sha=$(sha256_string "$normalized_id") || die '缺少可用的 SHA-256 工具（sha256sum / openssl / shasum）。'
old_hash=$(md5_string "$old_sha") || die '缺少可用的 MD5 工具（md5sum / openssl）。'
REGISTER_CONTENT="${HEADER_MD5}${old_hash}${TRAILER_MD5}"
[ "${#REGISTER_CONTENT}" -eq 96 ] || die '内部错误：授权串长度不是 96。'

ALREADY=0
if [ -f "$REG_SYS" ] && [ ! -e "$V2_SYS" ] && [ ! -e "$V2_APP" ]; then
    if printf '%s' "$REGISTER_CONTENT" | cmp -s - "$REG_SYS" 2>/dev/null; then ALREADY=1; fi
fi

V2_SYS_EXISTS=0; [ -e "$V2_SYS" ] && V2_SYS_EXISTS=1
V2_APP_EXISTS=0; [ -e "$V2_APP" ] && V2_APP_EXISTS=1

printf '%sFreelyEN5 · 希沃白板5 Linux 一键激活  v%s%s\n' "$BOLD" "$VERSION" "$RESET"
printf '%s\n' '────────────────────────────────────────────────────────────'
if [ "$VERBOSE" = '1' ]; then
    info "  系统版本   : $APP_VERSION"
    info "  当前架构   : $(uname -m 2>/dev/null || echo unknown)（本工具为纯 POSIX shell，与架构无关）"
    info "  启发式证据 : $HEURISTIC_SUMMARY"
else
    info "  已找到希沃白板  $APP_VERSION"
fi

if [ "$ACTION" = 'status' ]; then
    if [ "$VERBOSE" = '1' ]; then
        if [ "$HEURISTIC_OK" = '1' ]; then
            printf '%s' "$HEURISTIC_REPORT" | while IFS= read -r line; do info "$line"; done
        fi
        info "  用户数据   : $USER_DATA"
        info "  机器标识   : $id_source"
        info "  旧标识哈希 : $old_hash"
        if [ "$ALREADY" = '1' ]; then
            info "  旧授权文件 : $REG_SYS"
            ok ''
            ok '[完成] 当前已是本脚本生成的永久激活状态。'
        else
            info "  旧授权文件 : $REG_SYS（尚未匹配）"
            [ "$V2_SYS_EXISTS" = '1' ] && warn "  优先级提示: 系统目录存在 .register-v2 -> $V2_SYS"
            [ "$V2_APP_EXISTS" = '1' ] && warn "  优先级提示: 安装资源目录存在 .register-v2 -> $V2_APP"
            warn '[待处理] 尚未处于本脚本的永久激活状态。'
        fi
    else
        if [ "$ALREADY" = '1' ]; then
            ok '  当前状态   : 已激活'
            ok ''
            ok '[完成] 希沃白板5已处于激活状态，无需处理。'
        else
            info '  当前状态   : 尚未激活'
            [ "$V2_SYS_EXISTS" = '1' ] || [ "$V2_APP_EXISTS" = '1' ] && warn '  提示：检测到一份现有的新版授权记录，激活时会先为你保留备份。'
            warn '[待处理] 运行本工具即可完成激活。'
        fi
    fi
    pause_if_requested
    exit 0
fi

if [ "$ACTION" = 'dry-run' ]; then
    if [ "$VERBOSE" = '1' ]; then
        info '  [1/4] 检测安装与指纹 : 通过'
        info "  [2/4] 机器标识       : $id_source"
        info "        设备绑定指纹   : $old_hash"
        info "  [3/4] 目标授权文件   : $REG_SYS"
        if [ "$ALREADY" = '1' ]; then
            info '  [4/4] 预演结果       : 已激活，不会修改任何文件'
        else
            printf '  [4/4] 预演结果       : %s将执行以下操作（本次没有写入）%s\n' "$CYAN" "$RESET"
            [ "$V2_SYS_EXISTS" = '1' ] && info "        - 备份并移走：$V2_SYS"
            [ "$V2_APP_EXISTS" = '1' ] && info "        - 备份并移走：$V2_APP （位于 /opt，如普通用户无权限需 sudo）"
            info "        + 写入 96 字符旧格式永久授权：$REG_SYS"
        fi
    elif [ "$ALREADY" = '1' ]; then
        ok '[完成] 当前已激活，无需修改。'
    else
        info '预演结果：正式运行时会为本机写入激活信息，不会修改希沃白板程序文件。'
        [ "$V2_SYS_EXISTS" = '1' ] || [ "$V2_APP_EXISTS" = '1' ] && info '如检测到现有授权记录，会先保留备份再继续。'
        info '本次预演没有改动任何内容。'
    fi
    if [ "$ALREADY" = '1' ] && [ "$VERBOSE" = '1' ]; then ok ''; ok '[完成] 已是激活状态。'; fi
    pause_if_requested
    exit 0
fi

# ---------- apply ----------
if [ "$ALREADY" = '1' ]; then
    if [ "$VERBOSE" = '1' ]; then
        info "  用户数据   : $USER_DATA"
        info "  机器标识   : $id_source"
        info "  设备绑定   : $old_hash"
    fi
    info '  当前已激活，无需修改。'
    ok ''
    ok '[完成] 希沃白板5已经是激活状态，无需重复操作。'
    pause_if_requested
    exit 0
fi

mkdir -p "$BACKUP_ROOT" || die "无法创建备份目录：$BACKUP_ROOT"
stamp=$(date -u '+%Y%m%dT%H%M%SZ')
BK="$BACKUP_ROOT/$stamp"
suffix=1
while [ -e "$BK" ]; do BK="$BACKUP_ROOT/${stamp}-${suffix}"; suffix=$((suffix + 1)); done
mkdir "$BK" || die "无法创建唯一备份目录：$BK"
: > "$BK/PRESENT" || die "无法写备份清单：$BK"

backup_ok=1
for label in system-register system-register-v2 install-register install-register-v2; do
    target=$(path_for_label "$label")
    if [ -e "$target" ] || [ -L "$target" ]; then
        if [ -f "$target" ] && cp "$target" "$BK/$label"; then
            printf '%s\n' "$label" >> "$BK/PRESENT" || backup_ok=0
        else
            backup_ok=0
        fi
    fi
done
if [ "$backup_ok" != '1' ]; then
    rm -rf "$BK"
    die '创建回滚备份失败，尚未修改任何授权文件。'
fi
if [ "$VERBOSE" = '1' ]; then
    info "  [1/4] 检测安装与指纹 : 通过"
    info "  [2/4] 机器标识       : $id_source"
    info "        设备绑定指纹   : $old_hash"
    info "  [3/4] 备份原状态     : $BK"
else
    info '  正在完成激活设置，请稍候…'
fi

rollback_and_die() {
    if restore_tree; then
        mv "$BK" "$BK.rolledback" 2>/dev/null || true
        die "$1；已自动回退到修改前状态。"
    else
        die "$1；自动回退也遇到问题，原备份仍保留在 $BK。"
    fi
}

for v2 in "$V2_SYS" "$V2_APP"; do
    if [ -e "$v2" ] || [ -L "$v2" ]; then
        if rm -f "$v2"; then
            [ "$VERBOSE" = '1' ] && info "        已备份并移走   : $v2"
        else
            rollback_and_die "需要移走 $v2，但权限不足；退出应用后可用 sudo 重跑"
        fi
    fi
done

mkdir -p "$ACTIVE_DIR" || rollback_and_die "无法创建目录 $ACTIVE_DIR"
tmp="$ACTIVE_DIR/.register.seewo-shell.$$"
if ! printf '%s' "$REGISTER_CONTENT" > "$tmp"; then
    rm -f "$tmp" 2>/dev/null || true
    rollback_and_die "写入临时授权文件 $tmp 失败"
fi
chmod 644 "$tmp" 2>/dev/null || true
if ! mv -f "$tmp" "$REG_SYS"; then
    rm -f "$tmp" 2>/dev/null || true
    rollback_and_die "写入 $REG_SYS 失败"
fi

verify_ok=1
printf '%s' "$REGISTER_CONTENT" | cmp -s - "$REG_SYS" 2>/dev/null || verify_ok=0
[ -e "$V2_SYS" ] && verify_ok=0
[ -e "$V2_APP" ] && verify_ok=0
[ "$(wc -c < "$REG_SYS" | tr -d ' ')" = '96' ] || verify_ok=0
if [ "$verify_ok" != '1' ]; then
    rollback_and_die '写入后回读校验失败'
fi

if [ "$VERBOSE" = '1' ]; then
    info '  [4/4] 写入并回读校验 : 通过（96 ASCII 字符）'
    info "        永久授权文件   : $REG_SYS"
    info '        授权格式       : 旧格式兼容文件 / permanent=true / 无在线激活码字段'
fi
ok ''
ok '[成功] 激活已完成。'
info '请完全退出希沃白板5（包括托盘图标），然后重新启动。'
info '原始设置已保留，如需恢复，运行本工具并加 --rollback。'
pause_if_requested
