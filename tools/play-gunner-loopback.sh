#!/usr/bin/env bash
# 神枪手窗口验证台(本地回环):一条命令起假服(第一个角色是枪手夹具)和开发播放器窗口,
# 手动试玩,或无人值守定时截图。只连回环、只用自己的临时开发根,不连真服、不碰任何真实凭据;
# 退出时清掉自己启动的进程组与临时目录。
#
# 用法(全部选项见 --help):
#   tools/play-gunner-loopback.sh                            手动试玩:窗口里自己玩;F10 / Ctrl+Shift+O 截图;Esc 菜单或 Cmd+Q 退出
#   tools/play-gunner-loopback.sh --mode auto --job 5        无人值守:定时截图,到点自动退出(默认整体不超过 100 秒)
#   tools/play-gunner-loopback.sh --mode auto --town-only    只进城,看城里的枪手外观、底栏与扩展技能行
#   tools/play-gunner-loopback.sh --mode auto --keys-preset jump-shot
#                                                            无人值守 + 按键时间表预设(jump-shot / buffs-1 / buffs-2 / aim;buffs-1 配 --batch 1、buffs-2 配 --batch 2)
#   tools/play-gunner-loopback.sh --mode auto --keys "4:none,4.2:jump,4.4:attack,7:none"
#                                                            自己写按键时间表(透传 -dnfonlineauto-keys;时间用机器人的心跳钟,进房间第一个心跳 = 0 秒;校验不过只报类别)
#   tools/play-gunner-loopback.sh --app <路径>               用别处已有的播放器 .app(例如一份只读的构建快照)
#   tools/play-gunner-loopback.sh --dry-run                  只做检查并打印命令形状,什么都不启动
#   tools/play-gunner-loopback.sh --selftest                 离线自测(不启动播放器、不读游戏数据)
#
# 它做的事:预检(读游戏数据会不会被 macOS 隐私挡住;机器上没有别的 DnfTownDemo / dnf-netprobe)
#   → dotnet dnf.dll gunner-fixture 从本机游戏数据里挑夹具(默认不打印)→ 起 dnf-netfake 并核对只监听回环
#   → 经 tools/play-online-mac.sh 启动播放器窗口(必带 --netroot / --netport / --dirport,缺一拒绝启动)
#   → 播放器退出、超时或 Ctrl+C 后清理,并打印摘要(只有个数与枚举词)。
#
# 退出码:0 正常;1 运行失败;2 用法错误或护栏拒绝;3 机器上已有 DnfTownDemo / dnf-netprobe;
#         67 读游戏数据会被 macOS 隐私挡住(什么也没启动);130 被中断。
# 前提:仓库根下有 local.env(DNF_DIR);有一个可运行的播放器 .app(默认位置或 --app);已装 dotnet。
# 实现在 tools/py/gunner_loopback.py;自测在 tools/py/gunner_loopback_selftest.py。
set -euo pipefail
cd "$(dirname "$0")/.."

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
case ":$PATH:" in
  *":${DOTNET_ROOT}:"*) ;;
  *) PATH="${DOTNET_ROOT}:$PATH" ;;
esac
export PATH
export PYTHONDONTWRITEBYTECODE=1

if ! command -v python3 >/dev/null 2>&1; then
  echo "需要 python3" >&2
  exit 2
fi
exec python3 tools/py/gunner_loopback.py "$@"
