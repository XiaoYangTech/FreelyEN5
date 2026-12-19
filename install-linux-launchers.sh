#!/bin/sh
# Per-user desktop integration for FreelyEN5 Linux.
# Works on amd64 / arm64 / loongarch / any other Linux with a freedesktop menu.
set -eu

HERE=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
SCRIPT="$HERE/FreelyEN5-Linux.sh"
APPS_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
ENTRY_NAME="easinote5-anyarch.desktop"

if [ "${1:-}" = "--remove" ]; then
    rm -f "$APPS_DIR/$ENTRY_NAME"
    for d in "$HOME/Desktop" "$HOME/桌面"; do
        [ -d "$d" ] && rm -f "$d/$ENTRY_NAME"
    done
    echo "[完成] 已移除 FreelyEN5 启动器（程序脚本仍保留）。"
    exit 0
fi

if [ ! -f "$SCRIPT" ]; then
    echo "[!] 找不到 $SCRIPT" >&2
    exit 1
fi
chmod +x "$SCRIPT" 2>/dev/null || true
mkdir -p "$APPS_DIR"

write_entry() {
    target="$1"
    cat > "$target" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=FreelyEN5 · 希沃白板5一键激活
Name[en]=FreelyEN5 Linux
Comment=自动识别版本并安全激活希沃白板5，不修改官方程序文件
Exec=/bin/sh "$SCRIPT" --pause
Icon=utilities-terminal
Terminal=true
Categories=Utility;Education;
StartupNotify=false
EOF
    chmod +x "$target"
}

write_entry "$APPS_DIR/$ENTRY_NAME"
echo "[完成] 已安装应用菜单入口：$APPS_DIR/$ENTRY_NAME"

found_desktop=0
for d in "$HOME/Desktop" "$HOME/桌面"; do
    if [ -d "$d" ]; then
        target="$d/$ENTRY_NAME"
        write_entry "$target"
        found_desktop=1
        if command -v gio >/dev/null 2>&1; then
            gio set "$target" metadata::trusted true >/dev/null 2>&1 || true
        fi
        echo "[完成] 已放置桌面启动器：$target"
    fi
done
[ "$found_desktop" -eq 1 ] || echo "[提示] 未发现 ~/Desktop 或 ~/桌面；可从应用菜单搜索“希沃白板5 一键激活（跨架构版）”。"

if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database "$APPS_DIR" >/dev/null 2>&1 || true
fi
if command -v kbuildsycoca5 >/dev/null 2>&1; then
    kbuildsycoca5 >/dev/null 2>&1 || true
fi

echo
echo "以后双击桌面上的“FreelyEN5 · 希沃白板5一键激活”即可。"
echo "终端直接运行：sh \"$SCRIPT\" --status    # 查看当前状态"
