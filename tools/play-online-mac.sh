#!/usr/bin/env bash
# 联网手动试玩(macOS):用开发构建的播放器连你自己的服务器,在窗口里手动走
# 登录 → 选服务器 → 选频道 → 选角 → 城镇 → 副本 → 结算。
# 前提:已用 tools/unity-build-town.sh macos-dev 构建;仓库根下有 local.env(DNF_DIR)与 local.secrets.env(账号、口令、鼠标口令密文),
#       游戏数据目录里有 Config.toml(网关地址与密钥)。口令只在播放器里读取并预填(界面上只画圆点),本脚本不读、不打印。
#
# 用法:
#   tools/play-online-mac.sh                 默认:窗口 1200x900(点数)、连真服、选服务器与选频道用真界面
#   tools/play-online-mac.sh --follow        同时把 DNF_ONLINE / DNF_NET 两类脱敏日志行(开了截图还有 DNF_SHOT)滚动打印在这个终端里
#   tools/play-online-mac.sh --fullscreen    不传窗口参数,按工程默认(全屏窗口)
#   tools/play-online-mac.sh --window WxH    窗口大小(点数),例如 1600x1200
#   tools/play-online-mac.sh --charwrite     开放创建/删除角色(会在真服上写数据,默认关闭;每次操作都由你在界面里确认)
#   tools/play-online-mac.sh --shots         开窗口内截图:游戏里按 F10 或 Ctrl+Shift+O(Mac 功能键要加 Fn)把整个窗口存成 PNG,目录 out/playtest/shots-<时间戳>/
#   tools/play-online-mac.sh --shots-auto    在 --shots 之外,每出现新阶段约 0.5 秒后自动截一张(一次运行最多 300 张,其中自动的最多 100 张)
#   tools/play-online-mac.sh --shots-every N 在 --shots-auto 之外,每隔 N 秒(1..3600)再定时截一张:阶段截图拍在新阶段出现约 0.5 秒后,常常还停在加载界面,定时的用来拍加载完之后的城镇与副本画面
#   tools/play-online-mac.sh --no-serverui   选服务器与选频道改用占位自动通过
#   tools/play-online-mac.sh --hud           打开游戏内左上角的调试文字(主角坐标、战斗与音频计数、键位提示;联网下默认关闭,窗口里按 F1 随时开关)
#   tools/play-online-mac.sh --no-jobcombat  关掉『联网神枪手/女枪手进副本按自己的职业档案战斗』(默认开,给播放器传 -dnfjobcombat;其它职业不受影响;战斗按原版规则开枪,没穿枪或子弹配方读不出时回到近战占位;关掉就回到按鬼剑士打)
#   tools/play-online-mac.sh --frame-log     打开逐帧诊断日志(给播放器传 -dnfframelog,默认关):日志里多出 DNF_FRAME 行,每个收发的帧一行,只含方向、类号、包号、整帧长度、信封结果、毫秒数,没有载荷内容(每个会话最多 20000 行,超出只留一条 summary 行);--follow 不滚动它们,事后看日志文件
#   tools/play-online-mac.sh --app <路径>    用另一份 .app(例如拷出来的快照,重新构建时不会覆盖它)
#   tools/play-online-mac.sh --log <文件>    日志文件(默认 out/playtest/ 下按时间命名)
#   tools/play-online-mac.sh --netroot <目录> --netport <端口> --dirport <端口>
#                                            连本地回环假服务端(src/Dnf.NetFake)用:开发配置根与两个端口
#   tools/play-online-mac.sh --dry-run       只做检查并打印命令的形状(不含路径与凭据),不启动
#   tools/play-online-mac.sh --force         已有 DnfTownDemo 进程在跑时仍然启动(默认拒绝:同一账号同时只有一个会话)
#   tools/play-online-mac.sh -- <参数…>      其余参数原样交给播放器(例如 -dnfonlineareas off 关闭城镇换区请求)
#
# 退出:游戏里按 Esc 开系统菜单选"退出游戏",或 Cmd+Q。日志里只有脱敏的 DNF_ONLINE / DNF_NET 行与 Unity 自己的运行日志(开了截图还有 DNF_SHOT 行,只含文件名与尺寸)。
# 退出码:播放器的退出码;2 = 前置条件不满足;3 = 已有同名进程在运行;67 = 读游戏数据目录会被 macOS 隐私设置挡住。
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"

app="unity/DnfUnity/Builds/macos/DnfTownDemo.app"
netroot="$ROOT"
netport=""
dirport=""
window="1200x900"
fullscreen=0
serverui=1
charwrite=0
hud=0
jobcombat=1
framelog=0
follow=0
dry=0
force=0
shots=0
shots_every=""
log=""
passthru=()

while [ $# -gt 0 ]; do
  case "$1" in
    --app) [ $# -ge 2 ] || { echo "--app 缺少参数" >&2; exit 2; }; app="$2"; shift 2 ;;
    --netroot) [ $# -ge 2 ] || { echo "--netroot 缺少参数" >&2; exit 2; }; netroot="$2"; shift 2 ;;
    --netport) [ $# -ge 2 ] || { echo "--netport 缺少参数" >&2; exit 2; }; netport="$2"; shift 2 ;;
    --dirport) [ $# -ge 2 ] || { echo "--dirport 缺少参数" >&2; exit 2; }; dirport="$2"; shift 2 ;;
    --window) [ $# -ge 2 ] || { echo "--window 缺少参数" >&2; exit 2; }; window="$2"; shift 2 ;;
    --log) [ $# -ge 2 ] || { echo "--log 缺少参数" >&2; exit 2; }; log="$2"; shift 2 ;;
    --fullscreen) fullscreen=1; shift ;;
    --no-serverui) serverui=0; shift ;;
    --charwrite) charwrite=1; shift ;;
    --hud) hud=1; shift ;;
    --no-jobcombat) jobcombat=0; shift ;;
    --frame-log) framelog=1; shift ;;
    --shots) [ "$shots" -ge 1 ] || shots=1; shift ;;
    --shots-auto) shots=2; shift ;;
    --shots-every) [ $# -ge 2 ] || { echo "--shots-every 缺少参数" >&2; exit 2; }; shots_every="$2"; shots=2; shift 2 ;;
    --follow) follow=1; shift ;;
    --dry-run) dry=1; shift ;;
    --force) force=1; shift ;;
    --) shift; passthru=("$@"); break ;;
    -h|--help) sed -n '2,29p' "$0"; exit 0 ;;
    *) echo "不认识的参数: $1(--help 看用法)" >&2; exit 2 ;;
  esac
done

if ! [[ "$window" =~ ^[1-9][0-9]*x[1-9][0-9]*$ ]]; then
  echo "--window 要写成 宽x高,例如 1200x900" >&2
  exit 2
fi
win_w="${window%x*}"
win_h="${window#*x}"

if [ -n "$shots_every" ]; then
  if ! [[ "$shots_every" =~ ^[1-9][0-9]{0,3}$ ]] || [ "$shots_every" -gt 3600 ]; then
    echo "--shots-every 要写成 1 到 3600 的整数秒" >&2
    exit 2
  fi
fi

bin=""
if [ -d "$app/Contents/MacOS" ]; then
  bin="$(ls -d "$app"/Contents/MacOS/* 2>/dev/null | head -n 1 || true)"
fi
if [ -z "$bin" ] || [ ! -x "$bin" ]; then
  echo "还没有可运行的播放器:先运行 tools/unity-build-town.sh macos-dev(只有开发构建才读本地凭据并预填口令)" >&2
  exit 2
fi

# 数据目录:只取 DNF_DIR 的值,不把 local.env 整个导出进环境,也不打印
[ -f "$ROOT/local.env" ] || { echo "缺少 local.env(里面要有 DNF_DIR)" >&2; exit 2; }
dnf_dir="$(sed -n 's/^DNF_DIR=//p' "$ROOT/local.env" | head -n 1 | sed -e 's/^"//' -e 's/"$//' -e "s/^'//" -e "s/'\$//")"
[ -n "$dnf_dir" ] || { echo "local.env 里没有 DNF_DIR" >&2; exit 2; }

if [ "$netroot" = "$ROOT" ]; then
  [ -f "$ROOT/local.secrets.env" ] || { echo "缺少 local.secrets.env(账号、口令、鼠标口令密文)" >&2; exit 2; }
  mode_secrets="$(stat -f '%Lp' "$ROOT/local.secrets.env" 2>/dev/null || stat -c '%a' "$ROOT/local.secrets.env")"
  [ "$mode_secrets" = "600" ] || { echo "local.secrets.env 的权限必须是 600(现在是 ${mode_secrets})" >&2; exit 2; }
else
  [ -d "$netroot" ] || { echo "--netroot 不是目录" >&2; exit 2; }
fi

# 先做无副作用预检:5 秒内能打开关闭连接配置文件。卡住说明 macOS 的"文件与文件夹"隐私设置挡住了这个终端/宿主读文档文件夹
probe_file="$dnf_dir/Config.toml"
[ -f "$probe_file" ] || probe_file="$dnf_dir/Script.pvf"
set +e
perl -e 'alarm 5; open(my $f, "<", $ARGV[0]) or exit 1; close($f); exit 0' "$probe_file"
rc_probe=$?
set -e
if [ "$rc_probe" -ne 0 ]; then
  if [ "$rc_probe" -eq 142 ]; then
    echo "读游戏数据目录卡住了:多半是 macOS 的隐私设置在等授权。请到 系统设置 → 隐私与安全性 → 文件与文件夹,给当前终端(或 T3 Code)开『文档文件夹』,或点掉弹窗里的『允许』,再重试。" >&2
    exit 67
  fi
  echo "打不开游戏数据目录里的连接配置文件(Config.toml 或 Script.pvf):检查 local.env 的 DNF_DIR" >&2
  exit 2
fi

# 同一账号同时只有一个会话:别的播放器进程还在就拒绝(只按进程名查看,绝不按名字去杀)
if [ "$force" -ne 1 ] && pgrep -x DnfTownDemo >/dev/null 2>&1; then
  echo "已经有 DnfTownDemo 进程在运行:同一账号同时只有一个会话。先关掉它(或加 --force 仍然启动)。" >&2
  exit 3
fi

ts=""
if [ -z "$log" ]; then
  mkdir -p out/playtest
  ts="$(date +%Y%m%d-%H%M%S)"
  log="out/playtest/player-${ts}.log"
else
  mkdir -p "$(dirname "$log")"
fi
# Unity 播放器不按启动时的当前目录解析相对的 -logFile(日志会落到 .app 所在目录下的同名相对路径里,本脚本的跟随与收尾汇总都读不到);
# 所以交给播放器和本脚本读日志用的一律是绝对路径,界面上仍显示相对仓库根的原样路径。
case "$log" in
  /*) log_abs="$log" ;;
  *) log_abs="$ROOT/$log" ;;
esac

# 截图目录:与默认日志同一个时间戳(自定义了 --log 就取现在的时间)。目录由播放器自己创建,这里只给路径
shotdir=""
if [ "$shots" -ge 1 ]; then
  [ -n "$ts" ] || ts="$(date +%Y%m%d-%H%M%S)"
  shotdir="out/playtest/shots-${ts}"
fi

args=(-logFile "$log_abs" -dnfdir "$dnf_dir" -dnfonline)
if [ "$serverui" -eq 1 ]; then
  args+=(-dnfserverui)
fi
args+=(-dnfnetroot "$netroot")
if [ -n "$netport" ]; then
  args+=(-dnfnetport "$netport")
fi
if [ -n "$dirport" ]; then
  args+=(-dnfdirport "$dirport")
fi
if [ "$charwrite" -eq 1 ]; then
  args+=(-dnfallowcharwrite)
fi
if [ "$hud" -eq 1 ]; then
  args+=(-dnfhud)
fi
if [ "$jobcombat" -eq 1 ]; then
  args+=(-dnfjobcombat)
fi
if [ "$framelog" -eq 1 ]; then
  args+=(-dnfframelog)
fi
if [ "$fullscreen" -ne 1 ]; then
  args+=(-screen-fullscreen 0 -screen-width "$win_w" -screen-height "$win_h")
fi
if [ "$shots" -ge 1 ]; then
  args+=(-dnfshotdir "$ROOT/$shotdir")
fi
if [ "$shots" -ge 2 ]; then
  args+=(-dnfshotauto)
fi
if [ -n "$shots_every" ]; then
  args+=(-dnfshotevery "$shots_every")
fi
if [ "${#passthru[@]}" -gt 0 ]; then
  args+=("${passthru[@]}")
fi

if [ "$netroot" = "$ROOT" ]; then
  target="真服(local.secrets.env 里配置的服务器)"
else
  target="自定义开发配置根(本地回环假服务端或其它)"
fi
echo "== 联网手动试玩 =="
echo "  目标: ${target}"
echo "  窗口: $([ "$fullscreen" -eq 1 ] && echo 工程默认 || echo "${win_w}x${win_h}") | 选服务器与选频道: $([ "$serverui" -eq 1 ] && echo 真界面 || echo 占位自动通过) | 创建/删除角色: $([ "$charwrite" -eq 1 ] && echo 开放 || echo 关闭) | 神枪手副本按自己的职业档案: $([ "$jobcombat" -eq 1 ] && echo 开 || echo 关)$([ "$framelog" -eq 1 ] && echo ' | 逐帧诊断日志: 开(日志里的 DNF_FRAME 行)')"
echo "  日志: ${log}"
if [ "$shots" -ge 1 ]; then
  echo "  截图: ${shotdir}/(游戏里按 F10 或 Ctrl+Shift+O 截图$([ "$shots" -ge 2 ] && echo ';新阶段出现约 0.5 秒后自动截一张')$([ -n "$shots_every" ] && echo ";另每 ${shots_every} 秒定时截一张"))"
fi

if [ "$dry" -eq 1 ]; then
  echo "  命令形状: <播放器> -logFile <日志> -dnfdir <数据目录> -dnfonline$([ "$serverui" -eq 1 ] && echo ' -dnfserverui') -dnfnetroot <配置根>$([ -n "$netport" ] && echo ' -dnfnetport <端口>')$([ -n "$dirport" ] && echo ' -dnfdirport <端口>')$([ "$charwrite" -eq 1 ] && echo ' -dnfallowcharwrite')$([ "$hud" -eq 1 ] && echo ' -dnfhud')$([ "$jobcombat" -eq 1 ] && echo ' -dnfjobcombat')$([ "$framelog" -eq 1 ] && echo ' -dnfframelog')$([ "$fullscreen" -ne 1 ] && echo " -screen-fullscreen 0 -screen-width ${win_w} -screen-height ${win_h}")$([ "$shots" -ge 1 ] && echo ' -dnfshotdir <截图目录>')$([ "$shots" -ge 2 ] && echo ' -dnfshotauto')$([ -n "$shots_every" ] && echo ' -dnfshotevery <秒>')$([ "${#passthru[@]}" -gt 0 ] && echo ' <透传参数>')"
  echo "  (--dry-run:检查通过,没有启动)"
  exit 0
fi

echo "  同一账号同时只有一个会话:确认没有别的客户端或联网探针在线。窗口里 Esc 开系统菜单,选『退出游戏』或按 Cmd+Q 退出。"

follower_pid=""
cleanup() {
  if [ -n "$follower_pid" ] && kill -0 "$follower_pid" 2>/dev/null; then
    kill "$follower_pid" 2>/dev/null || true
    wait "$follower_pid" 2>/dev/null || true
  fi
}
trap cleanup EXIT INT TERM

set +e
if [ "$follow" -eq 1 ]; then
  "$bin" "${args[@]}" &
  player_pid="$!"
  python3 - "$log_abs" "$player_pid" <<'PY' &
import os, sys, time
path, pid = sys.argv[1], int(sys.argv[2])
def alive():
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False
f = None
buf = b""
while True:
    if f is None:
        try:
            f = open(path, "rb")
        except OSError:
            f = None
    if f is not None:
        chunk = f.read()
        if chunk:
            buf += chunk
            *lines, buf = buf.split(b"\n")
            for ln in lines:
                if ln.startswith(b"DNF_ONLINE ") or ln.startswith(b"DNF_NET ") or ln.startswith(b"DNF_SHOT "):
                    sys.stdout.buffer.write(ln + b"\n")
                    sys.stdout.buffer.flush()
            continue
    if not alive():
        break
    time.sleep(0.2)
PY
  follower_pid="$!"
  wait "$player_pid"
  rc=$?
else
  "$bin" "${args[@]}"
  rc=$?
fi
set -e

echo "== 播放器已退出,退出码 ${rc} =="
if [ -f "$log_abs" ]; then
  echo "最后几条 DNF_ONLINE 行(脱敏):"
  grep -E '^DNF_ONLINE ' "$log_abs" | tail -n 12 || true
fi
if [ "$framelog" -eq 1 ] && [ -f "$log_abs" ]; then
  frame_lines="$(grep -c '^DNF_FRAME ' "$log_abs" || true)"
  echo "逐帧诊断日志:日志里共 ${frame_lines} 行 DNF_FRAME(只含方向、类号、包号、整帧长度、信封结果、毫秒数;每个会话最多 20000 行,超出只留一条 summary 行);最后几条:"
  grep -E '^DNF_FRAME ' "$log_abs" | tail -n 4 || true
fi
if [ "$shots" -ge 1 ] && [ -f "$log_abs" ]; then
  shots_saved="$(grep -c '^DNF_SHOT saved=' "$log_abs" || true)"
  echo "截图:已保存 ${shots_saved} 张,目录 ${shotdir}/;最后几条 DNF_SHOT 行(只含文件名、尺寸与阶段):"
  grep -E '^DNF_SHOT ' "$log_abs" | tail -n 8 || true
fi
exit "$rc"
