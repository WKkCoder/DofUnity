#!/usr/bin/env bash
# r20-e2e 联网全流程 macOS 无人值守验收脚本：
#   默认 --dry：启动本地合成回环假服务端 (src/Dnf.NetFake) 并驱动 macos-dev 播放器走完
#   登录 → 选服务器 → 选频道 → 选角 → 进城 → 选副本 → 进图 → 自动机清怪 → 结算 → 再来一次 → 回城，
#   严格校验 DNF_ONLINE 阶段序列、零 fail、结局 ok 与耗时上限；全程不连任何外部网络，不回显凭据/地址/端口。
#   --live：必须显式提供 --prereg <非空预注册文件> 且 --mincleartime >= 60，单次登录失败即停、绝不自动重试。
#   --check-guards：与 --live 同用，只判定上面的 --live 护栏就退出——通过打印固定一行并退出 0，不通过退出 2 并打印原因行；
#     之后的任何步骤（env.sh、DNF_DIR、构建、播放器、本地凭据文件）一概不碰。
#   --selftest：对日志校验器（含正例与多种负对照）及 --live 护栏做离线自测，不需要 Unity；
#     护栏只经 --check-guards 入口、在隔离沙箱副本上验证，自测本身绝不会走到真服运行。
#     末尾还自带一组"失败路径负对照"：由 --selftest 自己自动运行（不用另外手动跑），把本脚本复制到临时目录、故意改坏几处，
#     在 LC_ALL=C 与 LC_ALL=en_US.UTF-8 下各跑一遍，要求改坏的自测退出 1 并打出 FAIL 行（防"失败被悄悄吞掉、退出 0"这类缺口，
#     见下面 st_negative_control 的说明）；本机没有 en_US.UTF-8 时大声提示并跳过 UTF-8 那一半。
#   S-2 安全上限（--live 才强制，--dry 不强制、可显式带）：--maxlevel / --requireslayer（角色门：播放器以退出码 3 拒绝，本脚本以 64 结束并打印
#     DNF_E2E_GATE reject reason=<job|level>）、--run-cap / --kill-limit / --start-room-only（每局上限）、--townonly / --town-reselect /
#     --town-seconds（只进城：不选副本、不进副本）；各项取值与 --live 的强制规则见 usage()。
set -euo pipefail

# 先记下脚本自身的绝对路径（下一行就 cd 到仓库根；--selftest 要拿它复制出隔离沙箱）
SELF_PATH="$(cd "$(dirname "$0")" && pwd)/$(basename "$0")"
REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$REPO_ROOT"

MODE="dry"
GUARD_ONLY="0"
PREREG_FILE=""
MIN_CLEAR_SECONDS=""
SETTLE_SPEC="retry,town"
CHAR_SLOT="0"
DUNGEON_ID=""
DUNGEON_MODE="0"
MAX_SECONDS="120"
NET_ROOT_LIVE=""
FAKE_ROOMS="1"
FAKE_MONSTERS="2"
EXTRA_NO_DAMAGE="1"
FRAME_LOG="0"

# ---- S-2 安全上限与只进城（含义见 usage()；*_GIVEN=1 表示命令行显式给过，用来分清"没给"与"给了空串"）----
MAX_LEVEL=""
MAX_LEVEL_GIVEN="0"
REQUIRE_SLAYER="0"
TOWN_ONLY="0"
TOWN_RESELECT="0"
TOWN_SECONDS=""
TOWN_SECONDS_GIVEN="0"
KILL_LIMIT=""
KILL_LIMIT_GIVEN="0"
START_ROOM_ONLY="0"
RUN_CAP=""
RUN_CAP_GIVEN="0"
VALIDATE_SHAPE="normal"
# 播放器"角色门拒绝"时的退出码（与宿主里的 OnlineAutoDriver.ExitCodeGateRejected 同值）、本脚本为它专设的退出码（不与既有的 0/1/2/97/198 重叠）
PLAYER_EXIT_GATE_REJECT="3"
E2E_EXIT_GATE_REJECT="64"
# --live 的安全上限（只在 --live 里强制）；每一项只在这里改
LIVE_MAX_LEVEL_LIMIT="10"       # --maxlevel 的缺省值，也是显式值的上限：真服只允许低等级角色进图
LIVE_RUN_CAP_DEFAULT="100"      # --run-cap 的缺省秒数
LIVE_RUN_CAP_LIMIT="110"        # --run-cap 显式值的上限秒数：小于 120 秒装载超时的保守取值；将来整局（T3）要放宽，只改这一处
LIVE_KILL_LIMIT_DEFAULT="8"     # --kill-limit 的缺省值（没有 --townonly 时）
LIVE_KILL_LIMIT_LIMIT="30"      # --kill-limit 显式值的上限

usage() {
  cat <<'EOF'
用法: tools/online-e2e-mac.sh [--dry | --live | --selftest] [选项]

模式:
  --dry                         默认。起本地回环假服务端 (dnf-netfake)，零外部网络与真凭据。
  --live                        真服验收（仅由集成者按预注册执行）：强制 --prereg 与 --mincleartime >= 60。
  --check-guards                须与 --live 同用：只判定 --live 护栏。通过打印 DNF_E2E_GUARDS ok 并退出 0；
                                不通过退出 2 并打印原因行。绝不走到 env.sh、DNF_DIR、构建、播放器与凭据文件。
  --selftest                    离线自测日志断言器（正例 + 负对照）与 --live 护栏（只经 --check-guards，在隔离沙箱副本上）。
                                末尾自动再跑一组失败路径负对照（由 --selftest 自己运行，无需另跑）：把本脚本复制到临时目录
                                故意改坏几处，在 LC_ALL=C 与 en_US.UTF-8 下各跑一遍，要求改坏的自测退出 1 并打出 FAIL 行。

选项:
  --prereg <文件>               --live 必填：非空预注册文件路径。
  --mincleartime <秒>           最短清图时间（--dry 默认 0；--live 必填且必须 >= 60）。
  --settle <序列>               结算菜单选择序列（默认 retry,town；支持 retry/select/town 逗号分隔）。
  --char <槽位>                 角色槽位序号（默认 0）。
  --dungeon <编号> <模式>       可选：指定副本编号与模式（0..4）。
  --max-seconds <秒>            整体墙钟与 elapsedMs 兜底上限（默认 120）。
  --netroot <目录>              --live 用的开发配置根（默认当前仓库根）。
  --rooms <1..8>                --dry 假服务端房间数（默认 1）。
  --monsters <1..16>            --dry 假服务端每房怪数（默认 2）。
  --damage                      关闭 -dnfnodamage（--dry 默认开启 -dnfnodamage）。
  --frame-log                   打开逐帧诊断日志：给播放器多带 -dnfframelog（默认关；--dry 与 --live 都可用，不强开）。
                                日志里多出 DNF_FRAME 行（只含方向、类号、包号、整帧长度、信封结果、毫秒数，没有载荷内容）；日志校验器忽略它们。
  --maxlevel <1..99>            角色门：角色等级高于它就拒绝进游戏（播放器退出码 3，本脚本退出 64）。
                                --live 且没有 --townonly 时缺省 10，显式值必须在 1..10。
  --requireslayer               角色门：只放行鬼剑士，否则拒绝进游戏（退出码同上）。--live 且没有 --townonly 时一律带上，关不掉。
  --townonly                    只进城：进城后停留几秒就成功收场，不选副本、不进副本。与 --start-room-only、--kill-limit 互斥。
                                --live 下不强制 --maxlevel / --requireslayer，显式带上则照常生效。
  --town-reselect               须与 --townonly 同用：停留之后再走一次"回选角"，等回到选角界面算通过（这一段真服上没验证过）。
  --town-seconds <0..300>       须与 --townonly 同用：只进城的停留秒数（缺省 3）。
  --kill-limit <1..9999>        每局击杀数上限：达到就离开副本，算预期内的收场。--live 且没有 --townonly 时缺省 8，显式值必须在 1..30。
  --start-room-only             只清起始房：起始房的怪清完就离开副本。--live 且没有 --townonly 时一律带上。
  --run-cap <1..3600>           每局整局秒数上限：到点就离开副本。--live 缺省 100，显式值必须在 1..110 且大于 --mincleartime。
  -h, --help                    显示本帮助。

环境变量:
  DNF_SKIP_BUILD=1              若 macos-dev 播放器已存在则跳过 tools/unity-build-town.sh macos-dev 构建。
  DNF_DIR                       数据目录（含 Script.pvf）；未设时回退读取 local.env。
  E2E_SELFTEST_NESTED           内部使用：--selftest 的失败路径负对照给改坏的副本设置它来防止递归；手动运行不要设置。

退出码:
  0     通过。
  1     日志校验失败，或其它运行失败。
  2     用法错误，或 --live 护栏拒绝启动。
  64    角色门拒绝：播放器以退出码 3 退出，本脚本打印一行 DNF_E2E_GATE reject reason=<job|level> 后以 64 结束
        （既不是通过也不是失败：没有进游戏，日志里没有失败标记）。
  198   Unity 授权过期。
  其它  播放器自己的非 0 退出码原样透出。
EOF
}

while [ $# -gt 0 ]; do
  case "$1" in
    --dry) MODE="dry"; shift ;;
    --live) MODE="live"; shift ;;
    --check-guards) GUARD_ONLY="1"; shift ;;
    --selftest) MODE="selftest"; shift ;;
    --prereg) [ $# -ge 2 ] || { echo "缺少 --prereg 参数" >&2; exit 2; }; PREREG_FILE="$2"; shift 2 ;;
    --mincleartime) [ $# -ge 2 ] || { echo "缺少 --mincleartime 参数" >&2; exit 2; }; MIN_CLEAR_SECONDS="$2"; shift 2 ;;
    --settle) [ $# -ge 2 ] || { echo "缺少 --settle 参数" >&2; exit 2; }; SETTLE_SPEC="$2"; shift 2 ;;
    --char) [ $# -ge 2 ] || { echo "缺少 --char 参数" >&2; exit 2; }; CHAR_SLOT="$2"; shift 2 ;;
    --dungeon) [ $# -ge 3 ] || { echo "缺少 --dungeon <编号> <模式> 参数" >&2; exit 2; }; DUNGEON_ID="$2"; DUNGEON_MODE="$3"; shift 3 ;;
    --max-seconds) [ $# -ge 2 ] || { echo "缺少 --max-seconds 参数" >&2; exit 2; }; MAX_SECONDS="$2"; shift 2 ;;
    --netroot) [ $# -ge 2 ] || { echo "缺少 --netroot 参数" >&2; exit 2; }; NET_ROOT_LIVE="$2"; shift 2 ;;
    --rooms) [ $# -ge 2 ] || { echo "缺少 --rooms 参数" >&2; exit 2; }; FAKE_ROOMS="$2"; shift 2 ;;
    --monsters) [ $# -ge 2 ] || { echo "缺少 --monsters 参数" >&2; exit 2; }; FAKE_MONSTERS="$2"; shift 2 ;;
    --damage) EXTRA_NO_DAMAGE="0"; shift ;;
    --frame-log) FRAME_LOG="1"; shift ;;
    --maxlevel) [ $# -ge 2 ] || { echo "缺少 --maxlevel 参数" >&2; exit 2; }; MAX_LEVEL="$2"; MAX_LEVEL_GIVEN="1"; shift 2 ;;
    --requireslayer) REQUIRE_SLAYER="1"; shift ;;
    --townonly) TOWN_ONLY="1"; shift ;;
    --town-reselect) TOWN_RESELECT="1"; shift ;;
    --town-seconds) [ $# -ge 2 ] || { echo "缺少 --town-seconds 参数" >&2; exit 2; }; TOWN_SECONDS="$2"; TOWN_SECONDS_GIVEN="1"; shift 2 ;;
    --kill-limit) [ $# -ge 2 ] || { echo "缺少 --kill-limit 参数" >&2; exit 2; }; KILL_LIMIT="$2"; KILL_LIMIT_GIVEN="1"; shift 2 ;;
    --start-room-only) START_ROOM_ONLY="1"; shift ;;
    --run-cap) [ $# -ge 2 ] || { echo "缺少 --run-cap 参数" >&2; exit 2; }; RUN_CAP="$2"; RUN_CAP_GIVEN="1"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "未知参数: $1" >&2; usage >&2; exit 2 ;;
  esac
done

# 第 5 参数（可省，缺省 normal）是日志的校验形态（S-2）：
#   normal        与以前一字不变：完整的 9 个阶段、重试循环、结局 ok。
#   capped        带了每局上限（--run-cap / --kill-limit / --start-room-only）：日志里有 DNF_ONLINE_AUTO bound=<token> 行就按"有界收场"校验
#                 （没有 settle 阶段、重试次数不查、leave 行的原因要与 bound 一致）；没有那一行就是自然收场，按 normal 校验。
#   town          只进城：登录 → 选服 → 选频道 → 选角 → 加载 → 进游戏 → 城镇共 7 个阶段，不许出现副本与结算阶段。
#   town-reselect 在 town 之上，城镇之后还必须再次出现选角阶段（回选角）。
# 任何形态下，result=gate-reject（角色门拒绝，第三种结局）都单独认：打印 DNF_E2E_GATE reject reason=<job|level>，以专用退出码结束，
# 既不当校验失败也不当通过。
validate_log() {
  local log_file="$1"
  local max_ms="$2"
  local expect_retries="$3"
  local check_no_exception="${4:-1}"
  local shape="${5:-normal}"
  python3 - "$log_file" "$max_ms" "$expect_retries" "$check_no_exception" "$shape" "$E2E_EXIT_GATE_REJECT" <<'PY'
import re
import sys

log_path = sys.argv[1]
max_ms = int(sys.argv[2])
expect_retries = int(sys.argv[3])
check_exc = sys.argv[4] == "1"
shape = sys.argv[5]
gate_exit = int(sys.argv[6])
if shape not in ("normal", "capped", "town", "town-reselect"):
    print(f"校验形态未知: {shape}", file=sys.stderr)
    sys.exit(1)

try:
    text = open(log_path, encoding="utf-8", errors="replace").read()
except OSError as exc:
    print(f"日志读取失败: {exc}", file=sys.stderr)
    sys.exit(1)

lines = [line.strip() for line in text.splitlines() if line.strip()]
# 逐帧诊断日志（B12，-dnfframelog）：DNF_FRAME 行只含方向/类号/包号/长度/信封结果/毫秒数，既不是阶段日志也不是失败标记，整行忽略
lines = [line for line in lines if not line.startswith("DNF_FRAME ")]
if check_exc:
    for line in lines:
        if "DNF_TOWN_DEMO failed" in line or re.search(r'\b[A-Za-z0-9_.]+Exception:', line):
            print("日志包含未处理异常或失败标记", file=sys.stderr)
            sys.exit(1)

online_lines = [line for line in lines if line.startswith("DNF_ONLINE ")]
if not online_lines:
    print("日志缺少任何 DNF_ONLINE 行", file=sys.stderr)
    sys.exit(1)

fail_lines = [line for line in online_lines if " event=fail" in line or " result=fail " in line]
if fail_lines:
    print(f"日志出现失败事件 ({len(fail_lines)} 条): {fail_lines[0]}", file=sys.stderr)
    sys.exit(1)

required_stages = ["login", "server", "channel", "charselect", "loading", "ingame", "town", "dungeon", "settle"]
stage_re = re.compile(r'^DNF_ONLINE stage=([a-z]+) event=([a-z]+)\b')
first_index = {}
for idx, line in enumerate(online_lines):
    m = stage_re.match(line)
    if m:
        st = m.group(1)
        if st not in first_index:
            first_index[st] = idx

# ---- S-2：第三种结局——角色门拒绝（既不是失败也不是通过）----
# 门在选角阶段、按回车之前判定：登录 → 选服 → 选频道 → 选角都走过，之后的阶段一个都不该有（进了游戏就说明门没拦住）；
# 整个日志只有这一条结局行，并恰有一条 DNF_ONLINE_AUTO gate=reject 行（它不以 "DNF_ONLINE " 开头，所以不在 online_lines 里，要从 lines 找）。
gate_result_re = re.compile(r'^DNF_ONLINE result=gate-reject stage=([a-z0-9_]+) elapsedMs=(\d+)$')
gate_results = [(m.group(1), int(m.group(2))) for m in (gate_result_re.match(line) for line in online_lines) if m]
if gate_results:
    result_lines = [line for line in online_lines if line.startswith("DNF_ONLINE result=")]
    if len(result_lines) != 1:
        print(f"结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 {len(result_lines)} 条", file=sys.stderr)
        sys.exit(1)
    gate_stage, gate_elapsed = gate_results[0]
    if gate_stage != "charselect":
        print(f"门拒绝的结局阶段应为 charselect: stage={gate_stage}", file=sys.stderr)
        sys.exit(1)
    gate_required = required_stages[:4]
    gate_missing = [st for st in gate_required if st not in first_index]
    if gate_missing:
        print(f"缺少必需阶段: {','.join(gate_missing)}", file=sys.stderr)
        sys.exit(1)
    gate_prev_idx = -1
    gate_prev_st = ""
    for st in gate_required:
        if first_index[st] < gate_prev_idx:
            print(f"阶段首次出现顺序错位: {st} ({first_index[st]}) 早于 {gate_prev_st} ({gate_prev_idx})", file=sys.stderr)
            sys.exit(1)
        gate_prev_idx = first_index[st]
        gate_prev_st = st
    gate_beyond = [st for st in required_stages[4:] if st in first_index]
    if gate_beyond:
        print(f"门拒绝之后不该出现的阶段: {','.join(gate_beyond)}", file=sys.stderr)
        sys.exit(1)
    gate_matches = [m for m in (re.match(r'^DNF_ONLINE_AUTO gate=reject reason=(job|level) job=[0-9]+ level=[0-9]+$', line) for line in lines) if m]
    if len(gate_matches) != 1:
        print(f"门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 {len(gate_matches)} 条", file=sys.stderr)
        sys.exit(1)
    if gate_elapsed > max_ms:
        print(f"总耗时超出上限: elapsedMs={gate_elapsed} > {max_ms}", file=sys.stderr)
        sys.exit(1)
    print(f"DNF_E2E_GATE reject reason={gate_matches[0].group(1)}")
    sys.exit(gate_exit)

# ---- S-2：按校验形态定必需阶段 ----
bound_re = re.compile(r'^DNF_ONLINE_AUTO bound=(run-cap|kill-limit|start-room-done)$')
bound_tokens = [m.group(1) for m in (bound_re.match(line) for line in lines) if m]
bounded = shape == "capped" and len(bound_tokens) > 0
if shape in ("town", "town-reselect"):
    required_stages = required_stages[:7]
elif bounded:
    required_stages = required_stages[:8]

missing = [st for st in required_stages if st not in first_index]
if missing:
    print(f"缺少必需阶段: {','.join(missing)}", file=sys.stderr)
    sys.exit(1)

prev_idx = -1
prev_st = ""
for st in required_stages:
    cur_idx = first_index[st]
    if cur_idx < prev_idx:
        print(f"阶段首次出现顺序错位: {st} ({cur_idx}) 早于 {prev_st} ({prev_idx})", file=sys.stderr)
        sys.exit(1)
    prev_idx = cur_idx
    prev_st = st

if shape in ("town", "town-reselect"):
    # 只进城：不选副本、不进副本，副本与结算阶段一个都不该有
    town_extra = [st for st in ("dungeon", "settle") if st in first_index]
    if town_extra:
        print(f"只进城的日志里出现了不该有的阶段: {','.join(town_extra)}", file=sys.stderr)
        sys.exit(1)
    if shape == "town-reselect":
        # 回选角：城镇之后必须再次出现选角阶段（先于城镇的那次选角不算）
        reselect_hits = []
        for idx, line in enumerate(online_lines):
            m = stage_re.match(line)
            if m and m.group(1) == "charselect" and idx > first_index["town"]:
                reselect_hits.append(idx)
        if not reselect_hits:
            print("缺少回选角阶段: 城镇之后没有再次出现 charselect", file=sys.stderr)
            sys.exit(1)
if bounded:
    # 有界收场：恰一条 bound 行，并且有一条原因与它一致的 leave 行（有界离开走统一离开过程，leave 行的 reason= 就是这个短码）
    if len(bound_tokens) != 1:
        print(f"有界收场行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO bound=..., 实际 {len(bound_tokens)} 条", file=sys.stderr)
        sys.exit(1)
    leave_prefix = "DNF_ONLINE stage=dungeon event=leave reason=" + bound_tokens[0] + " "
    if not any(line.startswith(leave_prefix) for line in online_lines):
        print(f"有界收场缺少对应的离开行: reason={bound_tokens[0]}", file=sys.stderr)
        sys.exit(1)

# 重试循环只在完整形态里查：只进城没有结算，有界收场提前结束、没走到重试
if expect_retries > 0 and shape in ("normal", "capped") and not bounded:
    retry_hits = [line for line in online_lines if line.startswith("DNF_ONLINE stage=settle event=retry status=reenter cycle=")]
    if len(retry_hits) < expect_retries:
        print(f"重试循环次数不足: 期望至少 {expect_retries}, 实际 {len(retry_hits)}", file=sys.stderr)
        sys.exit(1)

result_re = re.compile(r'^DNF_ONLINE result=(ok|fail) stage=([a-z0-9_]+) elapsedMs=(\d+)$')
results = []
for line in online_lines:
    m = result_re.match(line)
    if m:
        results.append((m.group(1), m.group(2), int(m.group(3))))

if len(results) != 1:
    print(f"结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 {len(results)} 条", file=sys.stderr)
    sys.exit(1)

res, st, elapsed_ms = results[0]
if res != "ok" or st != "done":
    print(f"结局未成功: result={res} stage={st}", file=sys.stderr)
    sys.exit(1)

if elapsed_ms > max_ms:
    print(f"总耗时超出上限: elapsedMs={elapsed_ms} > {max_ms}", file=sys.stderr)
    sys.exit(1)

if shape in ("town", "town-reselect"):
    print(f"DNF_E2E_CHECK ok stages={len(required_stages)} retries=0 elapsedMs={elapsed_ms} shape={shape}")
elif bounded:
    print(f"DNF_E2E_CHECK ok stages={len(required_stages)} retries=0 elapsedMs={elapsed_ms} bound={bound_tokens[0]}")
else:
    print(f"DNF_E2E_CHECK ok stages={len(required_stages)} retries={expect_retries} elapsedMs={elapsed_ms}")
PY
}

validate_live_guards() {
  if [ -z "$PREREG_FILE" ] || [ ! -f "$PREREG_FILE" ] || [ ! -s "$PREREG_FILE" ]; then
    echo "--live 拒绝启动：必须提供存在的非空 --prereg 预注册文件" >&2
    return 1
  fi
  if [ -z "$MIN_CLEAR_SECONDS" ] || ! [[ "$MIN_CLEAR_SECONDS" =~ ^[0-9]+$ ]] || [ "$MIN_CLEAR_SECONDS" -lt 60 ]; then
    echo "--live 拒绝启动：必须显式提供 --mincleartime >= 60（防 E-414 通关过快反作弊计数）" >&2
    return 1
  fi
  validate_live_caps || return 1
  return 0
}

# 逐帧诊断日志（B12）：--frame-log 给播放器多带一个 -dnfframelog；--dry 与 --live 共用同一处调用，不强开
append_frame_log_arg() {
  if [ "$FRAME_LOG" = "1" ]; then
    PLAYER_ARGS+=(-dnfframelog)
  fi
}

# ---------------------------------------------------------------------------
# S-2：安全上限与只进城的选项处理（函数一律追加在这里；校验失败只打原因行并 return 1，由调用处退出 2）
# ---------------------------------------------------------------------------

# 十进制非负整数（最多 9 位、允许前导零，按十进制算）且落在 [下限, 上限] 里
uint_in_range() {
  local value="$1" lo="$2" hi="$3"
  [[ "$value" =~ ^[0-9]{1,9}$ ]] || return 1
  [ "$value" -ge "$lo" ] && [ "$value" -le "$hi" ]
}

# --live 的安全上限：显式给了的 --maxlevel / --run-cap / --kill-limit 必须落在更严的范围里（缺省值与强制项在 settle_s2_options 里补）。
# --run-cap 的缺省值不受"必须大于 --mincleartime"约束（--mincleartime 3600 这样的组合照旧能过 --check-guards，上限先到点就先走有界离开）。
validate_live_caps() {
  if [ "$MAX_LEVEL_GIVEN" = "1" ] && ! uint_in_range "$MAX_LEVEL" 1 "$LIVE_MAX_LEVEL_LIMIT"; then
    echo "--live 拒绝启动：--maxlevel 必须是 1..${LIVE_MAX_LEVEL_LIMIT} 的整数（真服只允许低等级角色进图）" >&2
    return 1
  fi
  if [ "$RUN_CAP_GIVEN" = "1" ]; then
    if ! uint_in_range "$RUN_CAP" 1 "$LIVE_RUN_CAP_LIMIT"; then
      echo "--live 拒绝启动：--run-cap 必须是 1..${LIVE_RUN_CAP_LIMIT} 秒的整数（保守取值：小于 120 秒的装载超时）" >&2
      return 1
    fi
    if [ "$RUN_CAP" -le "$MIN_CLEAR_SECONDS" ]; then
      echo "--live 拒绝启动：--run-cap 必须大于 --mincleartime（否则最短清图时间还没到，整局就先到上限了）" >&2
      return 1
    fi
  fi
  if [ "$KILL_LIMIT_GIVEN" = "1" ] && ! uint_in_range "$KILL_LIMIT" 1 "$LIVE_KILL_LIMIT_LIMIT"; then
    echo "--live 拒绝启动：--kill-limit 必须是 1..${LIVE_KILL_LIMIT_LIMIT} 的整数" >&2
    return 1
  fi
  return 0
}

# 任何模式都查的用法错误：互斥与"只能与 --townonly 同用"，以及各数值落在宿主能接受的范围里（--maxlevel 1..99、--kill-limit 1..9999、
# --run-cap 1..3600、--town-seconds 0..300）。--live 下 --maxlevel / --run-cap / --kill-limit 的范围更严，由 validate_live_caps 判，这里不重复。
validate_s2_usage() {
  if [ "$TOWN_ONLY" = "1" ]; then
    if [ "$START_ROOM_ONLY" = "1" ] || [ "$KILL_LIMIT_GIVEN" = "1" ]; then
      echo "--townonly 与 --start-room-only、--kill-limit 互斥：只进城不进副本，没有击杀数与起始房可言" >&2
      return 1
    fi
  elif [ "$TOWN_RESELECT" = "1" ] || [ "$TOWN_SECONDS_GIVEN" = "1" ]; then
    echo "--town-reselect 与 --town-seconds 只能与 --townonly 同用" >&2
    return 1
  fi
  if [ "$TOWN_SECONDS_GIVEN" = "1" ] && ! uint_in_range "$TOWN_SECONDS" 0 300; then
    echo "--town-seconds 必须是 0..300 秒的整数" >&2
    return 1
  fi
  if [ "$MODE" != "live" ]; then
    if [ "$MAX_LEVEL_GIVEN" = "1" ] && ! uint_in_range "$MAX_LEVEL" 1 99; then
      echo "--maxlevel 必须是 1..99 的整数" >&2
      return 1
    fi
    if [ "$KILL_LIMIT_GIVEN" = "1" ] && ! uint_in_range "$KILL_LIMIT" 1 9999; then
      echo "--kill-limit 必须是 1..9999 的整数" >&2
      return 1
    fi
    if [ "$RUN_CAP_GIVEN" = "1" ] && ! uint_in_range "$RUN_CAP" 1 3600; then
      echo "--run-cap 必须是 1..3600 秒的整数" >&2
      return 1
    fi
  fi
  return 0
}

# 校验都过了之后把取值落定：数字写成规范的十进制（去前导零）；--live 且没有 --townonly 时补强制项与缺省值
# （--maxlevel 10、--requireslayer、--run-cap 100、--kill-limit 8、--start-room-only）；最后定下日志的校验形态。
settle_s2_options() {
  local name
  for name in MAX_LEVEL TOWN_SECONDS KILL_LIMIT RUN_CAP; do
    if [ -n "${!name}" ]; then
      printf -v "$name" '%s' "$((10#${!name}))"
    fi
  done
  if [ "$MODE" = "live" ] && [ "$TOWN_ONLY" != "1" ]; then
    [ -n "$MAX_LEVEL" ] || MAX_LEVEL="$LIVE_MAX_LEVEL_LIMIT"
    REQUIRE_SLAYER="1"
    [ -n "$RUN_CAP" ] || RUN_CAP="$LIVE_RUN_CAP_DEFAULT"
    [ -n "$KILL_LIMIT" ] || KILL_LIMIT="$LIVE_KILL_LIMIT_DEFAULT"
    START_ROOM_ONLY="1"
  fi
  if [ "$TOWN_ONLY" = "1" ]; then
    VALIDATE_SHAPE="town"
    if [ "$TOWN_RESELECT" = "1" ]; then
      VALIDATE_SHAPE="town-reselect"
    fi
  elif [ -n "$KILL_LIMIT" ] || [ "$START_ROOM_ONLY" = "1" ] || [ -n "$RUN_CAP" ]; then
    VALIDATE_SHAPE="capped"
  else
    VALIDATE_SHAPE="normal"
  fi
}

# 把 S-2 的选项映射成宿主参数，追加到 PLAYER_ARGS 末尾（没给的选项一个参数也不加，默认行为不变）
append_s2_player_args() {
  if [ -n "$MAX_LEVEL" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-maxlevel "$MAX_LEVEL")
  fi
  if [ "$REQUIRE_SLAYER" = "1" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-requireslayer)
  fi
  if [ "$TOWN_ONLY" = "1" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-townonly)
  fi
  if [ -n "$TOWN_SECONDS" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-townsec "$TOWN_SECONDS")
  fi
  if [ "$TOWN_RESELECT" = "1" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-townreselect)
  fi
  if [ -n "$KILL_LIMIT" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-killlimit "$KILL_LIMIT")
  fi
  if [ "$START_ROOM_ONLY" = "1" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-startroomonly)
  fi
  if [ -n "$RUN_CAP" ]; then
    PLAYER_ARGS+=(-dnfonlinemaxdungeonseconds "$RUN_CAP")
  fi
}

# 组装播放器的全部参数到 PLAYER_ARGS：固定部分、可选的副本与免伤，最后追加 S-2 的选项（顺序固定，没给的选项一个参数也不加）。
# 主流程与 --selftest 共用这一个函数，自测据此逐项核对组装结果（不启动播放器）。
build_player_args() {
  PLAYER_ARGS=(
    -batchmode
    -nographics
    -logFile "$E2E_LOG"
    -dnfdir "$DNF_DIR"
    -dnfonline
    -dnfserverui
    -dnfonlineauto
    -dnfonlineauto-char "$CHAR_SLOT"
    -dnfonlineauto-settle "$SETTLE_SPEC"
    -dnfonlineauto-mincleartime "$MIN_CLEAR_SECONDS"
    -dnfquitafter "$MAX_SECONDS"
  )
  if [ -n "$DUNGEON_ID" ]; then
    PLAYER_ARGS+=(-dnfonlineauto-dungeon "$DUNGEON_ID" "$DUNGEON_MODE")
  fi
  if [ "$EXTRA_NO_DAMAGE" = "1" ]; then
    PLAYER_ARGS+=(-dnfnodamage)
  fi
  append_s2_player_args
}

# 播放器以"角色门拒绝"的专用码退出：既不算通过也不算失败。日志必须是 gate-reject 形态（validate_log 认得，并打印 DNF_E2E_GATE 行、
# 以专用退出码结束）；日志对不上（播放器说拒绝、日志的结局却不是）一律按失败处理，不悄悄放过。
finish_gate_reject() {
  local log_file="$1" max_ms="$2" shape="$3" out="" rc=0
  out="$(validate_log "$log_file" "$max_ms" 0 1 "$shape")" || rc=$?
  if [ "$rc" = "$E2E_EXIT_GATE_REJECT" ]; then
    printf '%s\n' "$out"
    return "$E2E_EXIT_GATE_REJECT"
  fi
  if [ "$rc" = "0" ]; then
    echo "播放器以门拒绝专用码退出，日志的结局却不是 gate-reject" >&2
    return 1
  fi
  return "$rc"
}

# 整局校验通过之后的可见性提示（不影响任何判定）：数一数日志里形如"类型名 Exception at 抛出处"（HostFailureText.Describe 写的降级异常，没有冒号）
# 的行数；大于 0 才打印 DNF_E2E_NOTE caught=<n>（只含计数、不回显行内容），等于 0 什么也不打印，输出与以前逐字相同。
report_caught_exceptions() {
  local log_file="$1" caught=""
  caught="$(python3 - "$log_file" <<'PY'
import re
import sys

pattern = re.compile(r'\b[A-Za-z0-9_.]+Exception at\b')
count = 0
try:
    with open(sys.argv[1], encoding="utf-8", errors="replace") as handle:
        for line in handle:
            if pattern.search(line):
                count += 1
except OSError:
    pass
print(count)
PY
)"
  if [ "$caught" -gt 0 ]; then
    echo "DNF_E2E_NOTE caught=${caught}"
  fi
}

# validate_log 通过之后再给出降级异常的计数提示；validate_log 不通过就原样返回它的退出码、不走提示
check_run_log() {
  validate_log "$@" || return $?
  report_caught_exceptions "$1"
}

# 播放器退出之后的收尾（主流程的最后一步，脚本的退出码就出在这里）：先打印播放器退出码与墙钟，再打印日志里的 DNF_ONLINE / DNF_ONLINE_AUTO 行，
# 然后按播放器退出码分流——198（Unity 授权过期）原样返回；播放器的门拒绝专用码走 finish_gate_reject（返回 64 或 1）；
# 其它非 0 原样返回；0 才做整局校验（check_run_log）。主流程与 --selftest 共用，自测用合成日志与合成的退出码逐支核对（不启动播放器）。
#   finish_player_run <播放器退出码> <墙钟毫秒> <日志文件> <最大秒数> <期望重试数> <校验形态>
finish_player_run() {
  local player_rc="$1" wall_ms="$2" log_file="$3" max_seconds="$4" expect_retries="$5" shape="$6" gate_rc=0
  echo "online-e2e (${MODE}) 播放器退出码=${player_rc} 墙钟=${wall_ms}ms"
  grep -E '^DNF_ONLINE(_AUTO)? ' "$log_file" || true

  if [ "$player_rc" -eq 198 ]; then
    echo "Unity 授权过期（退出码 198），停止执行并报告集成者" >&2
    return 198
  fi
  if [ "$player_rc" -eq "$PLAYER_EXIT_GATE_REJECT" ]; then
    # 角色门拒绝（S-2）：既不算通过也不算失败，以专用退出码结束并打印 DNF_E2E_GATE 行
    finish_gate_reject "$log_file" "$((max_seconds * 1000))" "$shape" || gate_rc=$?
    return "$gate_rc"
  fi
  if [ "$player_rc" -ne 0 ]; then
    echo "播放器返回非 0 退出码 (${player_rc})，详见日志: ${log_file}" >&2
    return "$player_rc"
  fi

  check_run_log "$log_file" "$((max_seconds * 1000))" "$expect_retries" 1 "$shape"
}

# ===========================================================================
# --selftest：离线自测（不需要 Unity、不联网、不读本地凭据）
#   1) 日志校验器 validate_log：正例 + 表驱动负对照，逐项断言退出码与 stderr 原因行（逐字，含行尾换行）。
#   2) --live 护栏：只经 --check-guards 入口、在隔离沙箱副本上逐项断言
#      （退出码恰为 2 且 stderr 逐字等于固定原因行）。自测本身不会走到真服运行。
# ===========================================================================

# 断言失败：整行 FAIL + 缩进细节，整体失败退出（EXIT trap 清理临时目录）
st_fail() {
  echo "FAIL: $1" >&2
  shift
  local detail
  for detail in "$@"; do
    echo "  $detail" >&2
  done
  exit 1
}

# 实际文件与期望文本逐字节比较（含行尾换行）；期望文本为空串表示文件必须是空的
st_check_file() {
  local what="$1" actual="$2" want="$3"
  local expected_file="$_SELFTEST_TMP/expected.txt"
  if [ -n "$want" ]; then
    printf '%s\n' "$want" >"$expected_file"
  else
    : >"$expected_file"
  fi
  if ! cmp -s "$actual" "$expected_file"; then
    st_fail "$what 与期望不一致" "期望: [$want]" "实际: [$(cat "$actual")]"
  fi
}

# 校验器用例：st_log_case <名称> <期望退出码> <期望 stdout 整行，无为空串> <期望 stderr 整行，无为空串>
#                         <max_ms> <期望重试数> <查异常 0|1|->（- 表示省略第 4 参数） <对正例日志的变换…>
# 变换由 editlog.py 解释，可串联：none empty remove / drop <子串> / after <子串> <新行> / before <子串> <新行> /
# append <新行> / replace <唯一旧串> <新串> / swap <子串> <子串> / dup <子串> / crlf / indent <n> / blank / badbytes
st_log_case() {
  local name="$1" want_rc="$2" want_out="$3" want_err="$4" max_ms="$5" retries="$6" check_exc="$7"
  shift 7
  local log="$_SELFTEST_TMP/case.log" out="$_SELFTEST_TMP/case.out" err="$_SELFTEST_TMP/case.err" rc=0
  rm -f "$log"
  python3 "$_SELFTEST_TMP/editlog.py" "${_ST_BASE:-$_ST_GOOD}" "$log" "$@" \
    || st_fail "[校验器 $name] 用例构造失败（变换与正例日志对不上）"
  if [ "$check_exc" = "-" ]; then
    validate_log "$log" "$max_ms" "$retries" >"$out" 2>"$err" || rc=$?
  else
    validate_log "$log" "$max_ms" "$retries" "$check_exc" ${_ST_SHAPE:+"$_ST_SHAPE"} >"$out" 2>"$err" || rc=$?
  fi
  _ST_LOG_CASES=$((_ST_LOG_CASES + 1))
  echo "[selftest] 校验器 $name"
  if [ "$rc" != "$want_rc" ]; then
    st_fail "[校验器 $name] 退出码应为 ${want_rc}，实际 $rc" "stdout: [$(cat "$out")]" "stderr: [$(cat "$err")]"
  fi
  st_check_file "[校验器 $name] stdout" "$out" "$want_out"
  st_check_file "[校验器 $name] stderr" "$err" "$want_err"
}

# 正例：退出 0、stdout 恰为给定一行、stderr 为空
st_ok() {
  local name="$1" want_out="$2"
  shift 2
  st_log_case "$name" 0 "$want_out" "" "$@"
}

# 负对照：退出 1、stdout 为空、stderr 恰为给定原因行
st_bad() {
  local name="$1" want_err="$2"
  shift 2
  st_log_case "$name" 1 "" "$want_err" "$@"
}

# 隔离沙箱：脚本副本 + 触发即记账的假后续步骤 + 空 HOME / 空 DNF_DIR；没有 local.env、local.secrets.env，
# 也没有真实的 tools/env.sh。护栏入口（--check-guards）本来就不会走到后续任何步骤，沙箱是双保险：
# 万一护栏被改坏、入口提前放行，后续步骤也只会撞上假 env.sh（记账并以 97 退出），碰不到真实仓库、凭据与 Unity。
st_make_box() {
  _ST_BOX="$_SELFTEST_TMP/box"
  mkdir -p "$_ST_BOX/tools" "$_ST_BOX/trip"
  cp "$SELF_PATH" "$_ST_BOX/tools/online-e2e-mac.sh"
  local step
  for step in env.sh unity-build-town.sh; do
    cat >"$_ST_BOX/tools/$step" <<EOF
printf 'MODE=%s MIN_CLEAR_SECONDS=%s\n' "\${MODE:-}" "\${MIN_CLEAR_SECONDS:-}" >"$_ST_BOX/trip/$step"
printf 'SETTLE_SPEC=%s CHAR_SLOT=%s DUNGEON_ID=%s DUNGEON_MODE=%s MAX_SECONDS=%s NET_ROOT_LIVE=%s FAKE_ROOMS=%s FAKE_MONSTERS=%s EXTRA_NO_DAMAGE=%s\n' "\${SETTLE_SPEC:-}" "\${CHAR_SLOT:-}" "\${DUNGEON_ID:-}" "\${DUNGEON_MODE:-}" "\${MAX_SECONDS:-}" "\${NET_ROOT_LIVE:-}" "\${FAKE_ROOMS:-}" "\${FAKE_MONSTERS:-}" "\${EXTRA_NO_DAMAGE:-}" >"$_ST_BOX/trip/$step.vars"
printf 'FRAME_LOG=%s\n' "\${FRAME_LOG:-}" >"$_ST_BOX/trip/$step.frame"
printf 'MAX_LEVEL=%s REQUIRE_SLAYER=%s TOWN_ONLY=%s TOWN_RESELECT=%s TOWN_SECONDS=%s KILL_LIMIT=%s START_ROOM_ONLY=%s RUN_CAP=%s VALIDATE_SHAPE=%s\n' "\${MAX_LEVEL:-}" "\${REQUIRE_SLAYER:-}" "\${TOWN_ONLY:-}" "\${TOWN_RESELECT:-}" "\${TOWN_SECONDS:-}" "\${KILL_LIMIT:-}" "\${START_ROOM_ONLY:-}" "\${RUN_CAP:-}" "\${VALIDATE_SHAPE:-}" >"$_ST_BOX/trip/$step.vars2"
exit 97
EOF
  done
}

# 在沙箱副本上、清空的环境里运行一次：st_box_run <参数…>；结果落在 $_ST_RC / $_ST_OUT / $_ST_ERR，触发记账在 $_ST_BOX/trip
st_box_run() {
  _ST_OUT="$_SELFTEST_TMP/box.out"
  _ST_ERR="$_SELFTEST_TMP/box.err"
  _ST_RC=0
  rm -f "$_ST_BOX/trip/"*
  env -i PATH=/usr/bin:/bin:/usr/sbin:/sbin HOME="$_SELFTEST_TMP/home" DNF_DIR="$_SELFTEST_TMP/dnfdir" \
    "$BASH" "$_ST_BOX/tools/online-e2e-mac.sh" "$@" >"$_ST_OUT" 2>"$_ST_ERR" || _ST_RC=$?
}

# 护栏用例：st_guard_case <名称> <期望类别> <参数…>（参数自己带 --live --check-guards）
#   ok 通过（退出 0、stdout 恰为固定一行、stderr 空）/ prereg、mincl 两种护栏拒绝（退出恰为 2、stderr 恰为固定原因行）/
#   needlive、noarg_<选项> 用法错误（退出 2、stderr 恰为固定一行；noarg_ 系列是各选项缺值时脚本现有的提示）/
#   unknown=<原样参数> 未知参数（退出 2、stderr 首行恰为"未知参数: <原样参数>"，其后整段照印 --help 的用法文本）/
#   help 帮助（退出 0、stdout 恰为用法文本、stderr 空；用法文本取自开头那次 --help，并已钉死标题行）。
#   任何类别都不许触发沙箱里的后续步骤。
st_guard_case() {
  local name="$1" kind="$2"
  shift 2
  local want_rc want_out="" want_err=""
  case "$kind" in
    ok)             want_rc=0; want_out="DNF_E2E_GUARDS ok" ;;
    prereg)         want_rc=2; want_err="--live 拒绝启动：必须提供存在的非空 --prereg 预注册文件" ;;
    mincl)          want_rc=2; want_err="--live 拒绝启动：必须显式提供 --mincleartime >= 60（防 E-414 通关过快反作弊计数）" ;;
    needlive)       want_rc=2; want_err="--check-guards 必须与 --live 同用" ;;
    noarg_prereg)   want_rc=2; want_err="缺少 --prereg 参数" ;;
    noarg_mincl)    want_rc=2; want_err="缺少 --mincleartime 参数" ;;
    noarg_settle)   want_rc=2; want_err="缺少 --settle 参数" ;;
    noarg_char)     want_rc=2; want_err="缺少 --char 参数" ;;
    noarg_dungeon)  want_rc=2; want_err="缺少 --dungeon <编号> <模式> 参数" ;;
    noarg_maxsec)   want_rc=2; want_err="缺少 --max-seconds 参数" ;;
    noarg_netroot)  want_rc=2; want_err="缺少 --netroot 参数" ;;
    noarg_rooms)    want_rc=2; want_err="缺少 --rooms 参数" ;;
    noarg_monsters) want_rc=2; want_err="缺少 --monsters 参数" ;;
    noarg_maxlevel)  want_rc=2; want_err="缺少 --maxlevel 参数" ;;
    noarg_townsec)   want_rc=2; want_err="缺少 --town-seconds 参数" ;;
    noarg_killlimit) want_rc=2; want_err="缺少 --kill-limit 参数" ;;
    noarg_runcap)    want_rc=2; want_err="缺少 --run-cap 参数" ;;
    live_maxlevel)   want_rc=2; want_err="--live 拒绝启动：--maxlevel 必须是 1..10 的整数（真服只允许低等级角色进图）" ;;
    live_runcap)     want_rc=2; want_err="--live 拒绝启动：--run-cap 必须是 1..110 秒的整数（保守取值：小于 120 秒的装载超时）" ;;
    live_runcap_mincl) want_rc=2; want_err="--live 拒绝启动：--run-cap 必须大于 --mincleartime（否则最短清图时间还没到，整局就先到上限了）" ;;
    live_killlimit)  want_rc=2; want_err="--live 拒绝启动：--kill-limit 必须是 1..30 的整数" ;;
    usage_townexcl)  want_rc=2; want_err="--townonly 与 --start-room-only、--kill-limit 互斥：只进城不进副本，没有击杀数与起始房可言" ;;
    usage_townonly)  want_rc=2; want_err="--town-reselect 与 --town-seconds 只能与 --townonly 同用" ;;
    usage_townsec)   want_rc=2; want_err="--town-seconds 必须是 0..300 秒的整数" ;;
    usage_maxlevel)  want_rc=2; want_err="--maxlevel 必须是 1..99 的整数" ;;
    usage_killlimit) want_rc=2; want_err="--kill-limit 必须是 1..9999 的整数" ;;
    usage_runcap)    want_rc=2; want_err="--run-cap 必须是 1..3600 秒的整数" ;;
    unknown=*)      want_rc=2; want_err="未知参数: ${kind#unknown=}"$'\n'"${_ST_USAGE}" ;;
    help)           want_rc=0; want_out="${_ST_USAGE}" ;;
    *) st_fail "[护栏 $name] 用例表里的期望类别未知: ${kind}" ;;
  esac
  st_box_run "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$_ST_RC" != "$want_rc" ]; then
    st_fail "[护栏 $name] 退出码应为 ${want_rc}，实际 $_ST_RC" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  st_check_file "[护栏 $name] stdout" "$_ST_OUT" "$want_out"
  st_check_file "[护栏 $name] stderr" "$_ST_ERR" "$want_err"
  if [ -n "$(ls -A "$_ST_BOX/trip")" ]; then
    st_fail "[护栏 $name] 护栏入口走到了后续步骤（沙箱里的假步骤被触发）" "触发记录: $(ls "$_ST_BOX/trip")"
  fi
}

# 沙箱放行对照（不带 --check-guards；后续步骤是沙箱里触发即记账的假 env.sh，退出 97）：
#   st_box_case <名称> <期望退出码> <期望 stderr 整行，无为空串> <期望 env.sh 记账，无为空串> <参数…>
st_box_case() {
  local name="$1" want_rc="$2" want_err="$3" want_trip="$4"
  shift 4
  st_box_run "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$_ST_RC" != "$want_rc" ]; then
    st_fail "[护栏 $name] 退出码应为 ${want_rc}，实际 $_ST_RC" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  st_check_file "[护栏 $name] stdout" "$_ST_OUT" ""
  st_check_file "[护栏 $name] stderr" "$_ST_ERR" "$want_err"
  if [ -n "$want_trip" ]; then
    [ -f "$_ST_BOX/trip/env.sh" ] || st_fail "[护栏 $name] 放行后应进入下一步（假 env.sh），实际没有"
    st_check_file "[护栏 $name] env.sh 记账" "$_ST_BOX/trip/env.sh" "$want_trip"
    [ ! -e "$_ST_BOX/trip/unity-build-town.sh" ] || st_fail "[护栏 $name] 越过 env.sh 走到了构建脚本"
  elif [ -n "$(ls -A "$_ST_BOX/trip")" ]; then
    st_fail "[护栏 $name] 被拒绝的运行却走到了后续步骤" "触发记录: $(ls "$_ST_BOX/trip")"
  fi
}

# 解析结果对照：--dry 走到沙箱里的假 env.sh，它把脚本解析出的各个变量记到 trip/env.sh.vars 再以 97 退出
#   st_parse_case <名称> <期望记账，整行> <参数…>（退出恰为 97、stdout 与 stderr 都空、记账逐字相等）
st_parse_case() {
  local name="$1" want_vars="$2"
  shift 2
  st_box_run "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$_ST_RC" != "97" ]; then
    st_fail "[护栏 $name] 退出码应为 97（走到假 env.sh），实际 ${_ST_RC}" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  st_check_file "[护栏 $name] stdout" "$_ST_OUT" ""
  st_check_file "[护栏 $name] stderr" "$_ST_ERR" ""
  [ -f "$_ST_BOX/trip/env.sh.vars" ] || st_fail "[护栏 $name] 假 env.sh 没有留下解析结果记账"
  st_check_file "[护栏 $name] 解析结果" "$_ST_BOX/trip/env.sh.vars" "$want_vars"
}

# 逐帧日志开关对照（B12）：同 st_parse_case，但看假 env.sh 另记的 FRAME_LOG（不动 .vars 那一行，既有 V01..V12 的期望一字不变）
#   st_frame_case <名称> <期望记账，整行> <参数…>（退出恰为 97、stdout 与 stderr 都空、记账逐字相等）
st_frame_case() {
  local name="$1" want_frame="$2"
  shift 2
  st_box_run "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$_ST_RC" != "97" ]; then
    st_fail "[护栏 $name] 退出码应为 97（走到假 env.sh），实际 ${_ST_RC}" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  st_check_file "[护栏 $name] stdout" "$_ST_OUT" ""
  st_check_file "[护栏 $name] stderr" "$_ST_ERR" ""
  [ -f "$_ST_BOX/trip/env.sh.frame" ] || st_fail "[护栏 $name] 假 env.sh 没有留下 FRAME_LOG 记账"
  st_check_file "[护栏 $name] FRAME_LOG 记账" "$_ST_BOX/trip/env.sh.frame" "$want_frame"
}

# 播放器参数对照（B12）：append_frame_log_arg 只在 FRAME_LOG=1 时往 PLAYER_ARGS 末尾追加 -dnfframelog，否则一个字都不加
#   st_frame_arg_case <名称> <FRAME_LOG 的值> <期望的 PLAYER_ARGS，空格连接>（在子 shell 里跑，不污染本进程；起始参数固定为 x y）
st_frame_arg_case() {
  local name="$1" flag="$2" want_args="$3" got
  got="$( PLAYER_ARGS=(x y); FRAME_LOG="$flag"; append_frame_log_arg; printf '%s' "${PLAYER_ARGS[*]}" )"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$got" != "$want_args" ]; then
    st_fail "[护栏 $name] PLAYER_ARGS 与期望不一致" "期望: [$want_args]" "实际: [$got]"
  fi
}

# ---- S-2 追加的自测辅助（只追加，不动上面各个函数的既有行为）----

# 换一份基准日志、指定校验形态后再跑 st_ok / st_bad / st_log_case（它们读 _ST_BASE 与 _ST_SHAPE）：
#   st_with <基准日志> <形态> <st_ok|st_bad|st_log_case> <那个函数自己的参数…>
st_with() {
  local _ST_BASE="$1" _ST_SHAPE="$2"
  shift 2
  "$@"
}

# S-2 变量的解析结果对照：假 env.sh 把 S-2 的各变量（含 --live 补上的强制项与缺省值、日志校验形态）记到 trip/env.sh.vars2 再以 97 退出
#   st_vars2_case <名称> <期望记账，整行> <参数…>（退出恰为 97、stdout 与 stderr 都空、记账逐字相等）
st_vars2_case() {
  local name="$1" want_vars="$2"
  shift 2
  st_box_run "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$_ST_RC" -ne 97 ]; then
    st_fail "[护栏 $name] 退出码应为 97（走到假 env.sh），实际 ${_ST_RC}" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  st_check_file "[护栏 $name] stdout" "$_ST_OUT" ""
  st_check_file "[护栏 $name] stderr" "$_ST_ERR" ""
  [ -f "$_ST_BOX/trip/env.sh.vars2" ] || st_fail "[护栏 $name] 假 env.sh 没有留下 S-2 变量的记账"
  st_check_file "[护栏 $name] S-2 变量" "$_ST_BOX/trip/env.sh.vars2" "$want_vars"
}

# 选项到宿主参数的映射（append_s2_player_args）：子 shell 里先把 S-2 的变量复位成缺省，再按给定的 变量=值 赋值，
# 在种子数组 seed 之后追加参数，用空格连成一行与期望逐字比较
#   st_args_case <名称> <期望，整行> <变量=值…>（一个都不给就是全缺省）
st_args_case() {
  local name="$1" want="$2" got="" kv
  shift 2
  got="$(
    MAX_LEVEL="" REQUIRE_SLAYER="0" TOWN_ONLY="0" TOWN_RESELECT="0" TOWN_SECONDS="" KILL_LIMIT="" START_ROOM_ONLY="0" RUN_CAP=""
    for kv in "$@"; do
      printf -v "${kv%%=*}" '%s' "${kv#*=}"
    done
    PLAYER_ARGS=(seed)
    append_s2_player_args
    printf '%s' "${PLAYER_ARGS[*]}"
  )"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$got" != "$want" ]; then
    st_fail "[护栏 $name] 宿主参数与期望不一致" "期望: [$want]" "实际: [$got]"
  fi
}

# 用法文本里必须有的片段（按子串逐字找）：st_usage_has <名称> <片段>
st_usage_has() {
  local name="$1" needle="$2"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 用法 $name"
  if ! grep -qF -- "$needle" <<<"$_ST_USAGE"; then
    st_fail "[用法 $name] 用法文本里没有这一段" "期望含有: [$needle]"
  fi
}

# 播放器以门拒绝专用码退出时的收尾（finish_gate_reject）与整局校验后的降级异常提示（check_run_log）共用的对照：
#   st_tail_case <名称> <finish_gate_reject|check_run_log> <期望退出码> <期望 stdout 整行（多行写成 $'a\nb'），无为空串>
#                <期望 stderr 整行，无为空串> <基准日志> <对基准日志的变换…>
st_tail_case() {
  local name="$1" fn="$2" want_rc="$3" want_out="$4" want_err="$5" base="$6" got_rc=0
  shift 6
  local log="$_SELFTEST_TMP/tail.log" out="$_SELFTEST_TMP/tail.out" err="$_SELFTEST_TMP/tail.err"
  rm -f "$log"
  python3 "$_SELFTEST_TMP/editlog.py" "$base" "$log" "$@" \
    || st_fail "[收尾 $name] 用例构造失败（变换与基准日志对不上）"
  case "$fn" in
    finish_gate_reject) finish_gate_reject "$log" 60000 normal >"$out" 2>"$err" || got_rc=$? ;;
    check_run_log)      check_run_log "$log" 60000 1 1 normal >"$out" 2>"$err" || got_rc=$? ;;
    *) st_fail "[收尾 $name] 用例表里的函数名未知: ${fn}" ;;
  esac
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 收尾 $name"
  if [ "$got_rc" -ne "$want_rc" ]; then
    st_fail "[收尾 $name] 退出码应为 ${want_rc}，实际 ${got_rc}" "stdout: [$(cat "$out")]" "stderr: [$(cat "$err")]"
  fi
  st_check_file "[收尾 $name] stdout" "$out" "$want_out"
  st_check_file "[收尾 $name] stderr" "$err" "$want_err"
}

# 主流程组装的播放器参数（build_player_args）：子 shell 里先给全合成的固定值（不碰真实的本地配置、路径与账号），
# S-2 的变量复位成缺省，再按给定的 变量=值 覆盖，组装后用空格连成一行与期望逐字比较
#   st_build_case <名称> <期望，整行> <变量=值…>（一个都不给就是全缺省：没有副本、没有免伤、没有 S-2 选项）
st_build_case() {
  local name="$1" want="$2" got="" kv
  shift 2
  got="$(
    E2E_LOG="/syn/e2e.log" DNF_DIR="/syn/dnf" CHAR_SLOT="2" SETTLE_SPEC="a,b" MIN_CLEAR_SECONDS="60" MAX_SECONDS="300"
    DUNGEON_ID="" DUNGEON_MODE="" EXTRA_NO_DAMAGE="0"
    MAX_LEVEL="" REQUIRE_SLAYER="0" TOWN_ONLY="0" TOWN_RESELECT="0" TOWN_SECONDS="" KILL_LIMIT="" START_ROOM_ONLY="0" RUN_CAP=""
    for kv in "$@"; do
      printf -v "${kv%%=*}" '%s' "${kv#*=}"
    done
    build_player_args
    printf '%s' "${PLAYER_ARGS[*]}"
  )"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 $name"
  if [ "$got" != "$want" ]; then
    st_fail "[护栏 $name] 组装出的播放器参数与期望不一致" "期望: [$want]" "实际: [$got]"
  fi
}

# 播放器退出之后的收尾（finish_player_run）：合成日志 + 合成的播放器退出码，逐支核对退出码、stdout 与 stderr
#   st_finish_case <名称> <播放器退出码> <校验形态> <最大秒数> <期望重试数> <期望退出码>
#                  <期望 stdout 末尾追加的整行（多行写成 $'a\nb'），无为空串> <期望 stderr 整行（@LOG@ 代表日志路径），无为空串> <基准日志> <对基准日志的变换…>
# 期望的 stdout 恒为：头一行（模式、播放器退出码、墙钟 1234 毫秒）+ 日志里以 "DNF_ONLINE " 或 "DNF_ONLINE_AUTO " 开头的行（逐行原样，由 python 另行取出，
# 不借被测函数里的 grep）+ 末尾追加的整行
st_finish_case() {
  local name="$1" player_rc="$2" shape="$3" max_seconds="$4" retries="$5" want_rc="$6" want_tail="$7" want_err="$8" base="$9" got_rc=0
  shift 9
  local log="$_SELFTEST_TMP/finish.log" out="$_SELFTEST_TMP/finish.out" err="$_SELFTEST_TMP/finish.err" want_out="" body=""
  rm -f "$log"
  python3 "$_SELFTEST_TMP/editlog.py" "$base" "$log" "$@" \
    || st_fail "[收尾 $name] 用例构造失败（变换与基准日志对不上）"
  body="$(python3 - "$log" <<'PY'
import sys

with open(sys.argv[1], encoding="utf-8", errors="replace") as handle:
    for line in handle:
        if line.startswith(("DNF_ONLINE ", "DNF_ONLINE_AUTO ")):
            print(line.rstrip("\r\n"))
PY
)"
  want_out="online-e2e (dry) 播放器退出码=${player_rc} 墙钟=1234ms"
  if [ -n "$body" ]; then
    want_out="${want_out}"$'\n'"${body}"
  fi
  if [ -n "$want_tail" ]; then
    want_out="${want_out}"$'\n'"${want_tail}"
  fi
  want_err="${want_err//@LOG@/$log}"
  ( MODE="dry"; finish_player_run "$player_rc" 1234 "$log" "$max_seconds" "$retries" "$shape" ) >"$out" 2>"$err" || got_rc=$?
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 收尾 $name"
  if [ "$got_rc" -ne "$want_rc" ]; then
    st_fail "[收尾 $name] 退出码应为 ${want_rc}，实际 ${got_rc}" "stdout: [$(cat "$out")]" "stderr: [$(cat "$err")]"
  fi
  st_check_file "[收尾 $name] stdout" "$out" "$want_out"
  st_check_file "[收尾 $name] stderr" "$err" "$want_err"
}

# ---- 整条 --live 主流程的集成对照（"深沙箱"；接力追加，只追加、不动上面各个函数的既有行为）----
# st_make_box 的假步骤只把主流程验到 env.sh 那一步（它以 97 退出）；组装播放器参数、起播放器、收尾这几步，此前只有各自的单函数对照
# （st_build_case / st_finish_case / st_frame_arg_case），"选项解析 → 落定 → 组装 → 帧日志 → 起播放器 → 收尾"连成一条线的组合没人验过。
# 深沙箱让 --live 的主流程在临时目录里一路跑到底，外部依赖全换成合成物：空的 env.sh（被 source，什么也不做）、空的 Script.pvf、
# 空的 local.env 与 local.secrets.env（脚本只验这几个文件在不在，不读内容）、DNF_SKIP_BUILD=1 加沙箱里的假播放器——
# 一个 shell 脚本：把收到的参数一行一个记下来，把合成日志拷到 -logFile 指的文件，按预设的码退出。
# 环境用 env -i 清空，HOME、DNF_DIR 与凭据根都在临时目录里：不联网、不起任何真实的播放器或服务、不读本地配置与游戏数据。
# 只走 --live 路径（--dry 要起假服务端进程，自测不碰）。
st_make_deep() {
  _ST_DEEP="$_SELFTEST_TMP/deep"
  local app="$_ST_DEEP/unity/DnfUnity/Builds/macos/DnfTownDemo.app/Contents/MacOS"
  mkdir -p "$_ST_DEEP/tools" "$_ST_DEEP/trip" "$_ST_DEEP/dnfdir" "$app"
  cp "$SELF_PATH" "$_ST_DEEP/tools/online-e2e-mac.sh"
  : >"$_ST_DEEP/tools/env.sh"
  : >"$_ST_DEEP/dnfdir/Script.pvf"
  : >"$_ST_DEEP/local.env"
  : >"$_ST_DEEP/local.secrets.env"
  printf '%s\n' "prereg-synthetic" >"$_ST_DEEP/prereg.txt"
  _ST_DEEP_PATH="$(dirname "$(command -v python3)"):/usr/bin:/bin:/usr/sbin:/sbin"
  cat >"$app/fakeplayer" <<'EOF'
#!/bin/bash
printf '%s\n' "$@" >"$ST_TRIP/player.args"
prev=""
for arg in "$@"; do
  if [ "$prev" = "-logFile" ]; then
    cp "$ST_TRIP/player.log" "$arg"
  fi
  prev="$arg"
done
exit "$(cat "$ST_TRIP/player.rc")"
EOF
  chmod +x "$app/fakeplayer"
}

# 在深沙箱里跑一次主流程：st_deep_run <播放器退出码> <合成日志> <脚本参数…>；
# 结果落在 $_ST_RC / $_ST_OUT / $_ST_ERR，假播放器收到的参数在 $_ST_DEEP/trip/player.args（一行一个）
st_deep_run() {
  local player_rc="$1" player_log="$2"
  shift 2
  _ST_OUT="$_SELFTEST_TMP/deep.out"
  _ST_ERR="$_SELFTEST_TMP/deep.err"
  _ST_RC=0
  rm -f "$_ST_DEEP/trip/"* "$_ST_DEEP/re/"*
  printf '%s\n' "$player_rc" >"$_ST_DEEP/trip/player.rc"
  cp "$player_log" "$_ST_DEEP/trip/player.log"
  env -i PATH="$_ST_DEEP_PATH" HOME="$_SELFTEST_TMP/home" DNF_DIR="$_ST_DEEP/dnfdir" DNF_SKIP_BUILD=1 ST_TRIP="$_ST_DEEP/trip" \
    "$BASH" "$_ST_DEEP/tools/online-e2e-mac.sh" "$@" >"$_ST_OUT" 2>"$_ST_ERR" || _ST_RC=$?
}

# 深沙箱用例：
#   st_deep_case <名称> <播放器退出码> <合成日志> <期望脚本退出码> <期望 stdout 末尾追加的整行，无为空串> <期望 stderr 整行，无为空串（@LOG@ 代表日志路径）>
#                <期望播放器收到的参数，空格连成一行（@BOX@ 代表沙箱根）> <脚本参数…>
# 期望的 stdout 恒为：构建跳过的一行 + 头一行（模式、播放器退出码、墙钟——墙钟是真实耗时，比较前把数字抹成 N）
# + 合成日志里以 DNF_ONLINE 或 DNF_ONLINE_AUTO 开头的行（由 python 另行取出，不借被测函数里的 grep）+ 末尾追加的整行
st_deep_case() {
  local name="$1" player_rc="$2" player_log="$3" want_rc="$4" want_tail="$5" want_err="$6" want_args="$7" body="" want_out="" got_args="" arg_line=""
  shift 7
  st_deep_run "$player_rc" "$player_log" "$@"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 集成 $name"
  if [ "$_ST_RC" -ne "$want_rc" ]; then
    st_fail "[集成 $name] 退出码应为 ${want_rc}，实际 ${_ST_RC}" "stdout: [$(cat "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  body="$(python3 - "$player_log" <<'PY'
import sys

with open(sys.argv[1], encoding="utf-8", errors="replace") as handle:
    for line in handle:
        if line.startswith(("DNF_ONLINE ", "DNF_ONLINE_AUTO ")):
            print(line.rstrip("\r\n"))
PY
)"
  want_out="DNF_SKIP_BUILD=1: 复用已构建的 macos-dev 播放器"$'\n'"online-e2e (live) 播放器退出码=${player_rc} 墙钟=Nms"
  if [ -n "$body" ]; then
    want_out="${want_out}"$'\n'"${body}"
  fi
  if [ -n "$want_tail" ]; then
    want_out="${want_out}"$'\n'"${want_tail}"
  fi
  sed -E 's/墙钟=[0-9]+ms/墙钟=Nms/' "$_ST_OUT" >"$_SELFTEST_TMP/deep.out.masked"
  st_check_file "[集成 $name] stdout" "$_SELFTEST_TMP/deep.out.masked" "$want_out"
  want_err="${want_err//@LOG@/$_ST_DEEP/re/unity-online-e2e-live-macos.log}"
  st_check_file "[集成 $name] stderr" "$_ST_ERR" "$want_err"
  [ -f "$_ST_DEEP/trip/player.args" ] || st_fail "[集成 $name] 假播放器没有被启动（主流程没走到起播放器那一步）"
  while IFS= read -r arg_line; do
    got_args="${got_args:+$got_args }$arg_line"
  done <"$_ST_DEEP/trip/player.args"
  want_args="${want_args//@BOX@/$_ST_DEEP}"
  if [ "$got_args" != "$want_args" ]; then
    st_fail "[集成 $name] 主流程传给播放器的参数与期望不一致" "期望: [$want_args]" "实际: [$got_args]"
  fi
}

# ---- 失败路径负对照 ----
# 为什么要有它：--selftest 打印"通过"，不等于它在失败时真的会失败。上一轮发现过一个真缺口：macOS 自带的 bash 3.2 在 UTF-8
# 语言环境下，会把紧跟在 "$变量名" 后面的全角标点当成变量名的一部分，set -u 之下报 unbound variable，脚本悄悄退出且退出码为 0——
# --selftest 的失败路径（FAIL: 行 + 退出 1）在 UTF-8 下就这样被整个吞掉，C 语言环境下却一切正常，所以一直没被发现。
# 谁来运行：--selftest 自己在最后自动运行，不需要、也不应该另外手动跑；它只在隔离的临时目录里动手，不碰仓库文件。
# 做法：把本脚本复制到临时目录并故意改坏一处（BREAKS 表里的 5 种：三处退出码比较、stdout 期望、stderr 期望），在空环境
# （只有 HOME 与 PATH，另加 LC_ALL 与递归标记）里用 /bin/bash，分别在 LC_ALL=C 与 LC_ALL=en_US.UTF-8 下跑改坏的副本的 --selftest。
# 要求：退出码恰为 1；stderr 里第一条以 FAIL: 开头的行逐字符符合预期（包括"退出码应为 N，实际 M"里的数字——正是 UTF-8 下被吞的那一段）；
# stdout 里没有 ALL PASSED。另有一条没改坏的副本：带着递归标记跑，必须不再递归、照常以 ALL PASSED 收尾。
# 本机没有 en_US.UTF-8 时：大声说出来并跳过 UTF-8 那一半（stdout 与 stderr 各一行），绝不当作通过。
# 递归：改坏的副本里也有这段代码，所以外层给它们设了环境变量 E2E_SELFTEST_NESTED；带着它的运行跳过本段并打印说明。
st_negative_control() {
  local ctl="$_SELFTEST_TMP/negctl" utf8_ok=0
  mkdir -p "$ctl"
  if [ "$(LC_ALL=en_US.UTF-8 locale charmap 2>/dev/null || true)" = "UTF-8" ]; then
    utf8_ok=1
  fi
  echo "[selftest] 失败路径负对照（由本 --selftest 自动运行，不用另外手动跑）："
  echo "[selftest]   把本脚本复制到临时目录、各故意改坏一处；空环境（只有 HOME 与 PATH，另加 LC_ALL 与递归标记）、/bin/bash 下，"
  echo "[selftest]   分别用 LC_ALL=C 与 LC_ALL=en_US.UTF-8 跑改坏的副本的 --selftest，要求退出 1 且 stderr 有预期的失败行"
  python3 - "$SELF_PATH" "$ctl" "$utf8_ok" >"$ctl/result.txt" <<'NEGCTL_PY' || st_fail "负对照的驱动自己出错了（不是改坏的副本没失败）" "驱动的报错见上方 stderr"
import concurrent.futures
import os
import re
import subprocess
import sys

self_path, ctl, utf8_ok = sys.argv[1], sys.argv[2], sys.argv[3] == "1"
BASH = "/bin/bash"
MARK = "# ---- 失败路径负对照 ----"
text = open(self_path, encoding="utf-8").read()
head = text[: text.index(MARK)]   # 只在负对照段之前找锚点：本段自己的代码里也写着这些锚点，不能算进去

RC_RE = r"^FAIL: \[{what} [^\]]+\] 退出码应为 (\d+)，实际 \1$"
# (编号, 说明, 锚点, 锚点在 head 里应出现的次数, 改第几处（0 起）, 改成, 预期的第一条 FAIL 行)
BREAKS = [
    ("L1", "校验器用例的退出码比较反过来", '  if [ "$rc" != "$want_rc" ]; then', 1, 0,
     '  if [ "$rc" = "$want_rc" ]; then', RC_RE.format(what="校验器")),
    ("G1", "护栏用例的退出码比较反过来", '  if [ "$_ST_RC" != "$want_rc" ]; then', 2, 0,
     '  if [ "$_ST_RC" = "$want_rc" ]; then', RC_RE.format(what="护栏")),
    ("H1", "沙箱放行用例的退出码比较反过来", '  if [ "$_ST_RC" != "$want_rc" ]; then', 2, 1,
     '  if [ "$_ST_RC" = "$want_rc" ]; then', RC_RE.format(what="护栏")),
    ("O1", "校验器用例的 stdout 期望被污染", '  st_check_file "[校验器 $name] stdout" "$out" "$want_out"', 1, 0,
     '  st_check_file "[校验器 $name] stdout" "$out" "x${want_out}"', r"^FAIL: \[校验器 [^\]]+\] stdout 与期望不一致$"),
    ("E1", "校验器用例的 stderr 期望被污染", '  st_check_file "[校验器 $name] stderr" "$err" "$want_err"', 1, 0,
     '  st_check_file "[校验器 $name] stderr" "$err" "x${want_err}"', r"^FAIL: \[校验器 [^\]]+\] stderr 与期望不一致$"),
]
LANGS = ["C"] + (["en_US.UTF-8"] if utf8_ok else [])
JOBS = [("break", b, lang) for b in BREAKS for lang in LANGS] + [("clean", None, lang) for lang in LANGS]


def run(job):
    kind, b, lang = job
    bid = b[0] if b else "R1"
    what = b[1] if b else "没改坏的副本带着递归标记：不再递归、照常通过"
    label = "%s %s [LC_ALL=%s]" % (bid, what, lang)

    def result(status, detail):
        return status, bid, lang, label, detail

    body = text
    if b:
        anchor, count, which, repl = b[2], b[3], b[4], b[5]
        n = head.count(anchor)
        if n != count:
            return result("BAD", "锚点出现 %d 次、期望 %d 次（脚本被改动过？同步更新本段的锚点）：%s" % (n, count, anchor.strip()))
        pos = -1
        for _ in range(which + 1):
            pos = head.index(anchor, pos + 1)
        body = head[:pos] + repl + head[pos + len(anchor):] + text[len(head):]
    folder = os.path.join(ctl, "%s-%s" % (bid, "C" if lang == "C" else "UTF8"))
    os.makedirs(os.path.join(folder, "tools"))
    path = os.path.join(folder, "tools", "online-e2e-mac.sh")
    with open(path, "w", encoding="utf-8") as f:
        f.write(body)
    os.chmod(path, 0o755)
    env = {"HOME": ctl, "PATH": os.environ.get("PATH", "/usr/bin:/bin:/usr/sbin:/sbin"), "LC_ALL": lang, "E2E_SELFTEST_NESTED": "1"}
    try:
        p = subprocess.run([BASH, path, "--selftest"], env=env, cwd=folder, capture_output=True, timeout=300)
    except subprocess.TimeoutExpired:
        return result("BAD", "超过 300 秒没有结束")
    except OSError as e:
        return result("BAD", "起不来 %s：%s" % (BASH, e))
    out = p.stdout.decode("utf-8", "replace")
    err = p.stderr.decode("utf-8", "replace")
    problems = []
    if b:
        fails = [ln for ln in err.splitlines() if ln.startswith("FAIL: ")]
        if p.returncode != 1:
            problems.append("退出码应为 1，实际 %d（改坏的自测失败了却没有以 1 退出）" % p.returncode)
        if not fails:
            problems.append("stderr 里没有以 FAIL: 开头的行（失败被吞掉了）")
        elif not re.match(b[6], fails[0]):
            problems.append("第一条 FAIL 行与预期不符：[%s]" % fails[0])
        if "ALL PASSED" in out:
            problems.append("stdout 里居然出现了自测的收尾通过标记")
        if problems:
            tail = (err.strip().splitlines() or ["<空>"])[:2]
            problems.append("stderr 开头: %s" % " / ".join(tail).replace(path, "<改坏的副本>").replace(ctl, "<临时目录>"))
            return result("BAD", "；".join(problems))
        return result("OK", "退出 1，按预期失败：" + fails[0][len("FAIL: "):])
    lines = out.splitlines()
    if p.returncode != 0:
        problems.append("退出码应为 0，实际 %d" % p.returncode)
    if not lines or lines[-1] != "[selftest] ALL PASSED":
        problems.append("最后一行不是自测的收尾通过标记")
    if not any(ln.startswith("[selftest] 负对照: 本次是嵌套运行") for ln in lines):
        problems.append("没有打印嵌套运行的跳过说明（递归标记没起作用？）")
    if any(re.match(r"\[selftest\] 负对照 [A-Z][0-9] ", ln) for ln in lines):
        problems.append("它又跑了一遍负对照（递归没被挡住）")
    if err.strip():
        problems.append("stderr 应为空，实际: %s" % err.strip().splitlines()[0].replace(path, "<副本>").replace(ctl, "<临时目录>"))
    if problems:
        return result("BAD", "；".join(problems))
    return result("OK", "退出 0，自测照常收尾，已打印嵌套跳过说明、没有再递归")


with concurrent.futures.ThreadPoolExecutor(max_workers=6) as ex:
    for status, bid, lang, label, detail in ex.map(run, JOBS):
        print("|".join((status, bid, lang, label, detail)))
if not utf8_ok:
    print("|".join(("SKIP", "U8", "en_US.UTF-8", "UTF-8 语言环境下的全部负对照",
                    "本机没有 en_US.UTF-8（LC_ALL=en_US.UTF-8 locale charmap 的结果不是 UTF-8），这一半没有被验证")))
NEGCTL_PY
  local kind bid lang label detail bad=0 skipped=0 ok_c=0 ok_u=0 seen_c="" seen_u=""
  while IFS='|' read -r kind bid lang label detail; do
    case "$kind" in
      OK)
        echo "[selftest] 负对照 ${label}: ${detail}"
        if [ "$lang" = "C" ]; then
          ok_c=$((ok_c + 1)); seen_c="${seen_c} ${bid} "
        else
          ok_u=$((ok_u + 1)); seen_u="${seen_u} ${bid} "
        fi
        ;;
      SKIP)
        skipped=$((skipped + 1))
        echo "[selftest] 警告：负对照 ${label} 被跳过——${detail}"
        echo "WARNING: 负对照 ${label} 被跳过：${detail}" >&2
        ;;
      BAD)
        bad=$((bad + 1))
        echo "FAIL: [负对照 ${label}] ${detail}" >&2
        ;;
      *)
        bad=$((bad + 1))
        echo "FAIL: [负对照] 驱动输出了无法识别的一行: ${kind}|${bid}|${lang}|${label}|${detail}" >&2
        ;;
    esac
  done <"$ctl/result.txt"
  [ "$bad" = "0" ] || st_fail "失败路径负对照有 ${bad} 项没通过（逐项见上）"
  # 表被悄悄删掉几行也要能发现：每种改坏与那条没改坏的副本，在每个跑过的语言环境下都必须有一条通过的记录
  local id
  for id in L1 G1 H1 O1 E1 R1; do
    case "$seen_c" in *" ${id} "*) ;; *) st_fail "失败路径负对照缺了 ${id}（LC_ALL=C 下没有通过记录）" ;; esac
    if [ "$skipped" = "0" ]; then
      case "$seen_u" in *" ${id} "*) ;; *) st_fail "失败路径负对照缺了 ${id}（LC_ALL=en_US.UTF-8 下没有通过记录）" ;; esac
    fi
  done
  if [ "$skipped" = "0" ]; then
    echo "[selftest] 失败路径负对照：LC_ALL=C ${ok_c} 项、LC_ALL=en_US.UTF-8 ${ok_u} 项，全部通过"
  else
    echo "[selftest] 警告：失败路径负对照只验证了 LC_ALL=C 的 ${ok_c} 项；UTF-8 那一半被跳过，没有验证"
  fi
}

run_selftest() {
  _SELFTEST_TMP="$(mktemp -d)"
  trap 'rm -rf "${_SELFTEST_TMP:-}"' EXIT
  local tmp="$_SELFTEST_TMP"
  _ST_LOG_CASES=0
  _ST_GUARD_CASES=0

  # 双保险（不是唯一依据：唯一依据是 --live 护栏入口 --check-guards 根本不会走到后续任何步骤）：
  # 先清掉与真服相关的环境变量（DNF_* 含 DNF_DIR / DNF_SECRETS_FILE / 服务器连接项，另有 SSHPASS），
  # 再让 HOME 与 DNF_DIR 指向空目录——即使护栏被改坏，也读不到凭据与游戏目录。
  local v
  for v in $(compgen -v | grep -E '^(DNF_|SSHPASS$)' || true); do
    unset "$v"
  done
  mkdir -p "$tmp/home" "$tmp/dnfdir"
  export HOME="$tmp/home"
  export DNF_DIR="$tmp/dnfdir"
  echo "[selftest] 隔离: 已清除 DNF_* 与 SSHPASS，HOME 与 DNF_DIR 指向空目录"

  # ---- 正例日志（每条都是合成数据；第 0..23 条，下面的乱序用例按这些下标手算期望）----
  _ST_GOOD="$tmp/good.log"
  cat >"$_ST_GOOD" <<'EOF'
DNF_ONLINE stage=login event=enter reason=start
DNF_ONLINE stage=login event=ok reason=auth
DNF_ONLINE stage=server event=enter reason=login_ok
DNF_ONLINE stage=server event=ok reason=directory
DNF_ONLINE stage=server event=ok reason=choose
DNF_ONLINE stage=channel event=enter reason=choose
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE stage=charselect event=ok reason=confirm
DNF_ONLINE stage=loading event=enter reason=select
DNF_ONLINE stage=loading event=ok reason=selected
DNF_ONLINE stage=ingame event=enter reason=handover
DNF_ONLINE stage=town event=enter mode=online unsynced=inventory,equips,gold jobfallback=false townfallback=false areasync=on perms=present snap=present slot=match level=match job=match grow=match
DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3
DNF_ONLINE stage=dungeon event=enter areakind=Normal entrance=false difficulty=0
DNF_ONLINE stage=dungeon event=room status=Ready multi=off spawned=2 expected=2 rooms=1
DNF_ONLINE stage=dungeon event=leave reason=ReturnReady reported=2 dropped=0 rooms=1 result=Succeeded reward=Succeeded
DNF_ONLINE stage=settle event=advance step=score_scroll status=sent
DNF_ONLINE stage=settle event=advance step=score_scroll status=ok
DNF_ONLINE stage=settle event=choose choice=Retry source=player
DNF_ONLINE stage=settle event=retry status=reenter cycle=1
DNF_ONLINE stage=settle event=choose choice=ReturnToTown source=player
DNF_ONLINE stage=settle event=town reason=confirmed area=server_area signal=area_pair
DNF_ONLINE result=ok stage=done elapsedMs=8420
EOF

  # ---- 日志变换器：把正例日志改成各种坏日志 / 边界日志（只用于自测）----
  cat >"$tmp/editlog.py" <<'PY'
import sys

src, dst = sys.argv[1], sys.argv[2]
ops = sys.argv[3:]
lines = open(src, encoding="utf-8").read().splitlines()
tail = b""
eol = "\n"
pad = ""
blank = False
remove = False


def first(pat):
    for k, text in enumerate(lines):
        if pat in text:
            return k
    raise SystemExit("editlog: 正例日志里找不到: " + pat)


i = 0
while i < len(ops):
    op = ops[i]
    i += 1
    if op == "none":
        pass
    elif op == "empty":
        lines = []
    elif op == "remove":
        remove = True
    elif op == "drop":
        pat = ops[i]
        i += 1
        lines = [text for text in lines if pat not in text]
    elif op == "after":
        pat, new = ops[i], ops[i + 1]
        i += 2
        lines.insert(first(pat) + 1, new)
    elif op == "before":
        pat, new = ops[i], ops[i + 1]
        i += 2
        lines.insert(first(pat), new)
    elif op == "append":
        lines.append(ops[i])
        i += 1
    elif op == "replace":
        old, new = ops[i], ops[i + 1]
        i += 2
        joined = "\n".join(lines)
        if joined.count(old) != 1:
            raise SystemExit("editlog: replace 的旧串必须在日志里恰出现一次: " + old)
        lines = joined.replace(old, new).split("\n")
    elif op == "swap":
        a, b = first(ops[i]), first(ops[i + 1])
        i += 2
        lines[a], lines[b] = lines[b], lines[a]
    elif op == "dup":
        k = first(ops[i])
        i += 1
        lines.insert(k + 1, lines[k])
    elif op == "crlf":
        eol = "\r\n"
    elif op == "indent":
        pad = " " * int(ops[i])
        i += 1
    elif op == "blank":
        blank = True
    elif op == "badbytes":
        tail = b"noise \xff\xfe line\n"
    else:
        raise SystemExit("editlog: 未知变换: " + op)

if not remove:
    out = []
    for text in lines:
        out.append(pad + text + ("   " if blank else ""))
        if blank:
            out.append("")
    body = eol.join(out) + (eol if out else "")
    with open(dst, "wb") as fh:
        fh.write(body.encode("utf-8") + tail)
PY

  # ======================= 一、日志校验器 =======================
  # 期望值都是手算的字面量：每条原因行逐字；耗时/重试数的边界（恰等于、差 1）与期望 0/1/2/3 各有对照。

  # ---- 正例（stdout 整行逐字；stderr 必须为空）----
  st_ok "P01 完整日志，期望 1 次重试且恰有 1 次" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 none
  st_ok "P02 期望 0 次重试（日志里有 1 次也不查）" "DNF_E2E_CHECK ok stages=9 retries=0 elapsedMs=8420" 60000 0 1 none
  st_ok "P03 期望 0 次重试且日志里确实 0 次" "DNF_E2E_CHECK ok stages=9 retries=0 elapsedMs=8420" 60000 0 1 drop "event=retry"
  st_ok "P04 期望 2 次重试且恰有 2 次" "DNF_E2E_CHECK ok stages=9 retries=2 elapsedMs=8420" 60000 2 1 \
    after "event=retry status=reenter cycle=1" "DNF_ONLINE stage=settle event=retry status=reenter cycle=2"
  st_ok "P05 期望 1 次重试而日志里有 2 次（多于期望放行）" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    after "event=retry status=reenter cycle=1" "DNF_ONLINE stage=settle event=retry status=reenter cycle=2"
  st_ok "P06 耗时 8420 恰等于上限 8420 放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 8420 1 1 none
  st_ok "P07 耗时 8420 比上限 8421 小 1 放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 8421 1 1 none
  st_ok "P08 另一组耗时 61234 恰等于上限 61234 放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=61234" 61234 1 1 \
    replace "elapsedMs=8420" "elapsedMs=61234"
  st_ok "P09 耗时 0 对上限 0 放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=0" 0 1 1 replace "elapsedMs=8420" "elapsedMs=0"
  st_ok "P10 不查异常（第 4 参数为 0）时异常行放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 0 \
    append "System.InvalidOperationException: boom"
  st_ok "P11 日志用 CRLF 行尾放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 crlf
  st_ok "P12 每行缩进 4 个空格并夹空行、行尾带空格放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 indent 4 blank
  st_ok "P13 夹带非 UTF-8 字节的噪声行放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 badbytes
  st_ok "P14 夹带无关噪声行放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    after "stage=login event=enter" "[Unity] noise line"
  st_ok "P15 出现 Exception 字样但没有冒号的行放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "NullReferenceException at Foo.Bar"
  st_ok "P16 没有类型名前缀的 Exception: 行放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "Exception: plain"
  st_ok "P17 类型名只有点号前缀（..Exception:）的行放行（\\b 要求类型名从字母数字起头）" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "..Exception: dotted"
  st_ok "P18 DNF_ONLINEX 开头（前缀后没有空格）的 event=fail 行不算 DNF_ONLINE 行，放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "DNF_ONLINEX stage=login event=fail reason=stray"
  st_ok "P19 日志里夹带逐帧日志行（DNF_FRAME，B12）放行：既不是失败也不是阶段日志" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    after "stage=login event=enter" "DNF_FRAME dir=in cls=0 id=1 len=385 env=ok t=37" \
    after "stage=town event=enter" "DNF_FRAME dir=out cls=1 id=15 len=13 env=ok t=3116" \
    append "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=3655"
  st_ok "P20 逐帧日志的上限摘要行（DNF_FRAME summary）放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "DNF_FRAME summary written=20000 suppressed=3"
  st_ok "P21 DNF_FRAME 行整行忽略：即使带着失败字样（event=fail、result=fail）也不算失败" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "DNF_FRAME dir=in cls=0 id=1 len=15 env=ok t=1 event=fail" \
    append "DNF_FRAME dir=in cls=0 id=1 len=15 env=ok t=1 result=fail x"
  st_ok "P22 DNF_FRAME 行整行忽略：即使带着异常字样（Foo.BarException:）也不算未处理异常" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    append "DNF_FRAME dir=in cls=0 id=1 len=15 env=ok t=1 Foo.BarException: x"
  st_bad "P23 对照：DNF_FRAME 之外的失败行照样判失败（DNF_FRAME 夹在中间不影响）" "日志出现失败事件 (1 条): DNF_ONLINE stage=channel event=fail reason=network" 60000 1 1 \
    after "stage=channel event=ok reason=connected" "DNF_ONLINE stage=channel event=fail reason=network" \
    append "DNF_FRAME dir=in cls=0 id=1 len=15 env=ok t=1"
  st_bad "P24 对照：DNF_FRAMEX 开头（前缀后没有空格）的行不算 DNF_FRAME 行，带异常字样照样判失败" "日志包含未处理异常或失败标记" 60000 1 1 \
    append "DNF_FRAMEX dir=in cls=0 id=1 len=15 env=ok t=1 Foo.BarException: x"
  # ---- S-6：结算校准行（DNF_ONLINE stage=settle calib reveal … / calib eplp …，控制器打开 CalibrationLog 时写）----
  # 它们没有 event= 字段，只带数字与固定词：既不是失败（失败只认 " event=fail" 与 " result=fail "）、也不是阶段日志（阶段首次出现只认 "stage=<名> event=<名>"）、
  # 也不是重试证据（只认 "stage=settle event=retry status=reenter cycle=" 开头的行）。校验器对它们既不挑剔，也不被它们蒙混过关。
  st_ok "P25 校准行（calib reveal 与 calib eplp）夹在结算段里放行：既不是失败也不是阶段日志" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    after "step=score_scroll status=ok" "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950" \
    after "choice=ReturnToTown source=player" "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50"
  st_ok "P26 校准行的另几种形状（全零与 first_push_ms=none、reply=rejected、reply=timeout）同样放行" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 \
    after "step=score_scroll status=ok" "DNF_ONLINE stage=settle calib reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none" \
    after "choice=Retry source=player" "DNF_ONLINE stage=settle calib eplp reply=rejected since_menu_ms=100 since_send_ms=32" \
    after "choice=ReturnToTown source=player" "DNF_ONLINE stage=settle calib eplp reply=timeout since_menu_ms=368 since_send_ms=300"
  st_bad "P27 对照：校准行不是阶段日志——去掉真正的 settle 事件行、只剩校准行，照样判缺 settle 阶段" "缺少必需阶段: settle" 60000 0 1 \
    after "step=score_scroll status=ok" "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950" \
    after "choice=ReturnToTown source=player" "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50" \
    drop "stage=settle event="
  st_bad "P28 对照：校准行不是重试证据——去掉真正的重试行、只剩校准行，期望 1 次重试照样判不足" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 \
    after "step=score_scroll status=ok" "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950" \
    drop "event=retry"
  st_bad "P29 对照：真正的失败行照样判失败（与 calib eplp reply=timeout 并排也不被冲淡）" "日志出现失败事件 (1 条): DNF_ONLINE stage=settle event=fail reason=eplp_timeout step=ReturnToTown" 60000 1 1 \
    after "choice=ReturnToTown source=player" "DNF_ONLINE stage=settle event=fail reason=eplp_timeout step=ReturnToTown" \
    after "event=fail reason=eplp_timeout" "DNF_ONLINE stage=settle calib eplp reply=timeout since_menu_ms=368 since_send_ms=300"

  # ---- 负对照：异常与失败标记（原因行恒为同一句）----
  local m_exc="日志包含未处理异常或失败标记"
  st_bad "E01 异常行 System.InvalidOperationException:" "$m_exc" 60000 1 1 append "System.InvalidOperationException: boom"
  st_bad "E02 异常行 System.Exception:（类型名就叫 Exception）" "$m_exc" 60000 1 1 append "System.Exception: boom"
  st_bad "E03 异常行 SomeException:" "$m_exc" 60000 1 1 append "SomeException: boom"
  st_bad "E04 异常行 Type2Exception:（类型名带数字）" "$m_exc" 60000 1 1 append "Type2Exception: boom"
  st_bad "E05 异常行 My_TypeException:（类型名带下划线）" "$m_exc" 60000 1 1 append "My_TypeException: boom"
  st_bad "E06 含 DNF_TOWN_DEMO failed 的行" "$m_exc" 60000 1 1 append "DNF_TOWN_DEMO failed reason=x"
  st_bad "E07 异常行出现在第一条 DNF_ONLINE 之前" "$m_exc" 60000 1 1 before "stage=login event=enter" "Foo.BarException: early"
  st_bad "E08 省略第 4 参数时默认查异常" "$m_exc" 60000 1 - append "System.InvalidOperationException: boom"

  # ---- 负对照：无 DNF_ONLINE 行 / 读不到日志 ----
  st_bad "N01 空日志" "日志缺少任何 DNF_ONLINE 行" 60000 1 1 empty
  st_bad "N02 只有噪声行没有 DNF_ONLINE 行" "日志缺少任何 DNF_ONLINE 行" 60000 1 1 drop "DNF_ONLINE" append "[Unity] player started"
  st_bad "N03 日志文件不存在" "日志读取失败: [Errno 2] No such file or directory: '$tmp/case.log'" 60000 1 1 remove
  st_bad "N04 只有 DNF_ONLINEX 开头（前缀后没有空格）的行不算 DNF_ONLINE 行" "日志缺少任何 DNF_ONLINE 行" 60000 1 1 \
    drop "DNF_ONLINE" append "DNF_ONLINEX stage=login event=enter reason=start"

  # ---- 负对照：缺必需阶段（每个必需阶段单独一条；原因行逐字）----
  st_bad "M01 缺 login 阶段" "缺少必需阶段: login" 60000 1 1 drop "stage=login "
  st_bad "M02 缺 server 阶段" "缺少必需阶段: server" 60000 1 1 drop "stage=server "
  st_bad "M03 缺 channel 阶段" "缺少必需阶段: channel" 60000 1 1 drop "stage=channel "
  st_bad "M04 缺 charselect 阶段" "缺少必需阶段: charselect" 60000 1 1 drop "stage=charselect "
  st_bad "M05 缺 loading 阶段" "缺少必需阶段: loading" 60000 1 1 drop "stage=loading "
  st_bad "M06 缺 ingame 阶段" "缺少必需阶段: ingame" 60000 1 1 drop "stage=ingame "
  st_bad "M07 缺 town 阶段" "缺少必需阶段: town" 60000 1 1 drop "stage=town "
  st_bad "M08 缺 dungeon 阶段" "缺少必需阶段: dungeon" 60000 1 1 drop "stage=dungeon "
  st_bad "M09 缺 settle 阶段" "缺少必需阶段: settle" 60000 1 1 drop "stage=settle "
  st_bad "M10 同时缺 server 与 dungeon（按必需阶段表顺序、逗号相连）" "缺少必需阶段: server,dungeon" 60000 1 1 \
    drop "stage=server " drop "stage=dungeon "
  st_bad "M11 九个阶段行全缺（只剩结局行）" "缺少必需阶段: login,server,channel,charselect,loading,ingame,town,dungeon,settle" 60000 1 1 \
    drop "DNF_ONLINE stage="
  st_bad "M12 没有 event= 的残缺 settle 行不算阶段" "缺少必需阶段: settle" 60000 0 1 \
    drop "stage=settle " append "DNF_ONLINE stage=settle reason=partial"
  st_bad "M13 事件名带数字后缀（event=ok2）不算阶段" "缺少必需阶段: settle" 60000 0 1 \
    drop "stage=settle " append "DNF_ONLINE stage=settle event=ok2 reason=x"
  st_bad "M14 事件名以数字开头（event=1）不算阶段" "缺少必需阶段: settle" 60000 0 1 \
    drop "stage=settle " append "DNF_ONLINE stage=settle event=1"
  st_bad "M15 阶段名大写（stage=Settle）不算阶段" "缺少必需阶段: settle" 60000 0 1 \
    drop "stage=settle " append "DNF_ONLINE stage=Settle event=ok"
  st_bad "M16 事件名大写（event=OK）不算阶段" "缺少必需阶段: settle" 60000 0 1 \
    drop "stage=settle " append "DNF_ONLINE stage=settle event=OK"

  # ---- 负对照：阶段乱序（后一阶段的首次出现早于前一阶段；括号里是手算的 0 起下标）----
  st_bad "O01 server 首现早于 login" "阶段首次出现顺序错位: server (0) 早于 login (1)" 60000 1 1 \
    before "stage=login " "DNF_ONLINE stage=server event=enter reason=stray"
  st_bad "O02 channel 首现早于 server" "阶段首次出现顺序错位: channel (2) 早于 server (3)" 60000 1 1 \
    before "stage=server " "DNF_ONLINE stage=channel event=enter reason=stray"
  st_bad "O03 charselect 首现早于 channel" "阶段首次出现顺序错位: charselect (5) 早于 channel (6)" 60000 1 1 \
    before "stage=channel " "DNF_ONLINE stage=charselect event=enter reason=stray"
  st_bad "O04 loading 首现早于 charselect" "阶段首次出现顺序错位: loading (7) 早于 charselect (8)" 60000 1 1 \
    before "stage=charselect " "DNF_ONLINE stage=loading event=enter reason=stray"
  st_bad "O05 ingame 首现早于 loading" "阶段首次出现顺序错位: ingame (9) 早于 loading (10)" 60000 1 1 \
    before "stage=loading " "DNF_ONLINE stage=ingame event=enter reason=stray"
  st_bad "O06 town 首现早于 ingame" "阶段首次出现顺序错位: town (11) 早于 ingame (12)" 60000 1 1 \
    before "stage=ingame " "DNF_ONLINE stage=town event=enter reason=stray"
  st_bad "O07 dungeon 首现早于 town" "阶段首次出现顺序错位: dungeon (12) 早于 town (13)" 60000 1 1 \
    before "stage=town " "DNF_ONLINE stage=dungeon event=enter reason=stray"
  st_bad "O08 settle 首现早于 dungeon" "阶段首次出现顺序错位: settle (13) 早于 dungeon (14)" 60000 1 1 \
    before "stage=dungeon " "DNF_ONLINE stage=settle event=enter reason=stray"
  st_bad "O09 town 与 dungeon 两行对调（原负对照 4）" "阶段首次出现顺序错位: dungeon (12) 早于 town (13)" 60000 1 1 \
    swap "stage=town " "stage=dungeon event=select"

  # ---- 负对照：失败事件（计数与展示的是最先出现的一条）----
  st_bad "F01 多出一条 event=fail" "日志出现失败事件 (1 条): DNF_ONLINE stage=channel event=fail reason=network" 60000 1 1 \
    after "stage=channel event=ok reason=connected" "DNF_ONLINE stage=channel event=fail reason=network"
  st_bad "F02 两条 event=fail（计数 2，展示更早出现的那条）" "日志出现失败事件 (2 条): DNF_ONLINE stage=server event=fail reason=refused" 60000 1 1 \
    after "stage=channel event=ok reason=connected" "DNF_ONLINE stage=channel event=fail reason=network" \
    after "stage=server event=ok reason=choose" "DNF_ONLINE stage=server event=fail reason=refused"
  st_bad "F03 结局行本身是 result=fail" "日志出现失败事件 (1 条): DNF_ONLINE result=fail stage=town elapsedMs=8420" 60000 1 1 \
    replace "result=ok stage=done" "result=fail stage=town"

  # ---- 负对照：重试次数（期望 1、2、3 各一条；只有 stage=settle event=retry status=reenter cycle= 开头的行才计数）----
  st_bad "R01 期望 1 次重试而日志里没有" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 drop "event=retry"
  st_bad "R02 期望 2 次重试而日志里只有 1 次" "重试循环次数不足: 期望至少 2, 实际 1" 60000 2 1 none
  st_bad "R03 期望 3 次重试而日志里只有 2 次" "重试循环次数不足: 期望至少 3, 实际 2" 60000 3 1 \
    after "event=retry status=reenter cycle=1" "DNF_ONLINE stage=settle event=retry status=reenter cycle=2"
  st_bad "R04 retry 行的 status 不是 reenter 不计入" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 \
    replace "event=retry status=reenter cycle=1" "event=retry status=failed cycle=1"
  st_bad "R05 reenter 行缺 cycle= 不计入" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 \
    replace "status=reenter cycle=1" "status=reenter"
  st_bad "R06 阶段不是 settle 的 retry 行不计入" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 \
    replace "stage=settle event=retry" "stage=town event=retry"
  st_bad "R07 retry 前缀只出现在行中间（不在行首）不计入" "重试循环次数不足: 期望至少 1, 实际 0" 60000 1 1 \
    replace "DNF_ONLINE stage=settle event=retry status=reenter cycle=1" "DNF_ONLINE stage=settle event=note text=DNF_ONLINE stage=settle event=retry status=reenter cycle=1"

  # ---- 负对照：结局行（数量、格式、内容）----
  st_bad "Z01 缺结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 drop "DNF_ONLINE result="
  st_bad "Z02 两行结局" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 2 条" 60000 1 1 \
    append "DNF_ONLINE result=ok stage=done elapsedMs=9000"
  st_bad "Z03 三行结局" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 3 条" 60000 1 1 \
    append "DNF_ONLINE result=ok stage=done elapsedMs=9000" append "DNF_ONLINE result=ok stage=done elapsedMs=9100"
  st_bad "Z04 结局行行尾带多余字符不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace "elapsedMs=8420" "elapsedMs=8420 extra=1"
  st_bad "Z05 elapsedMs 不是数字不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace "elapsedMs=8420" "elapsedMs=abc"
  st_bad "Z06 elapsedMs 为空不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace "elapsedMs=8420" "elapsedMs="
  st_bad "Z07 缺 elapsedMs 字段不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace " elapsedMs=8420" ""
  st_bad "Z08 result 值大写（result=OK）不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace "result=ok stage=done" "result=OK stage=done"
  st_bad "Z09 结局阶段名大写（stage=Done）不算结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 1 1 \
    replace "result=ok stage=done" "result=ok stage=Done"
  st_bad "J01 结局 result=ok 但 stage=town（不是 done）" "结局未成功: result=ok stage=town" 60000 1 1 \
    replace "result=ok stage=done" "result=ok stage=town"
  st_bad "J02 结局阶段名带数字与下划线（stage=town_2）仍按结局行判" "结局未成功: result=ok stage=town_2" 60000 1 1 \
    replace "result=ok stage=done" "result=ok stage=town_2"

  # ---- 负对照：耗时上限（差 1 即超；换一组不同数值再来一条）----
  st_bad "T01 耗时 8420 超上限 5000" "总耗时超出上限: elapsedMs=8420 > 5000" 5000 1 1 none
  st_bad "T02 耗时 8420 比上限 8419 大 1" "总耗时超出上限: elapsedMs=8420 > 8419" 8419 1 1 none
  st_bad "T03 另一组耗时 61234 比上限 61233 大 1" "总耗时超出上限: elapsedMs=61234 > 61233" 61233 1 1 \
    replace "elapsedMs=8420" "elapsedMs=61234"

  # ======================= 二、--live 护栏（只经 --check-guards 入口，隔离沙箱副本）=======================
  st_make_box
  local pre_ok="$tmp/prereg.ok" pre_empty="$tmp/prereg.empty" pre_missing="$tmp/prereg.missing"
  local pre_dir="$tmp/prereg.dir" pre_one="$tmp/prereg.one"
  printf '%s\n' "prereg-synthetic" >"$pre_ok"
  : >"$pre_empty"
  mkdir "$pre_dir"
  printf '\n' >"$pre_one"

  # 用法文本：取自沙箱副本的 --help（stdout）。后面 help、unknown= 两类用例都拿它当期望，所以先把它钉住：
  # 退出 0、stderr 为空、标题行逐字不变、不止一行——免得"两边都是空"也算过。
  st_box_run --help
  _ST_USAGE="$(cat "$_ST_OUT")"
  if [ "$_ST_RC" != "0" ] || [ -s "$_ST_ERR" ] \
    || [ "$(head -n 1 "$_ST_OUT")" != "用法: tools/online-e2e-mac.sh [--dry | --live | --selftest] [选项]" ] \
    || [ "$(wc -l <"$_ST_OUT" | tr -d ' ')" -lt 10 ]; then
    st_fail "[用法文本] --help 应退出 0、stderr 为空、stdout 标题行逐字不变且不止一行" \
      "退出码: ${_ST_RC}" "stdout 首行: [$(head -n 1 "$_ST_OUT")]" "stderr: [$(cat "$_ST_ERR")]"
  fi
  # 用法文本里要有逐帧日志开关（B12）：--frame-log 一行，且写明给播放器带 -dnfframelog、校验器忽略 DNF_FRAME 行
  case "$_ST_USAGE" in
    *"  --frame-log "*"-dnfframelog"*"DNF_FRAME"*"日志校验器忽略它们。"*) ;;
    *) st_fail "[用法文本] --help 里没有 --frame-log 一行（要写明 -dnfframelog、DNF_FRAME 与校验器忽略它们）" ;;
  esac

  # ---- --mincleartime 的每个边界各自一条（预注册文件合格）----
  st_guard_case "G01 秒数 59 拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 59
  st_guard_case "G02 秒数 60 放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G03 秒数 61 放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 61
  st_guard_case "G04 秒数 0 拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 0
  st_guard_case "G05 秒数为空串拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime ""
  st_guard_case "G06 没提供 --mincleartime 拒绝" mincl --live --check-guards --prereg "$pre_ok"
  st_guard_case "G07 秒数 abc 拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime abc
  st_guard_case "G08 秒数 60abc 拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 60abc
  st_guard_case "G09 秒数 -1 拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime -1
  st_guard_case "G10 秒数前带空格拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime " 60"
  st_guard_case "G11 秒数后带空格拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime "60 "
  st_guard_case "G12 秒数前缀带字母（x60）拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime x60
  st_guard_case "G13 秒数带正号（+60）拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime +60
  st_guard_case "G14 秒数带小数（60.5）拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 60.5
  st_guard_case "G15 秒数写成十六进制（0x3c）拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 0x3c
  st_guard_case "G16 秒数后带换行拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime $'60\n'
  st_guard_case "G17 秒数 059（前导零，按十进制 59）拒绝" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 059
  st_guard_case "G18 秒数 060（前导零，按十进制 60）放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 060
  st_guard_case "G19 秒数 3600 放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 3600

  # ---- --prereg 的每种情形各自一条（秒数合格）----
  st_guard_case "G20 没提供 --prereg 拒绝" prereg --live --check-guards --mincleartime 60
  st_guard_case "G21 --prereg 为空串拒绝" prereg --live --check-guards --prereg "" --mincleartime 60
  st_guard_case "G22 --prereg 指向不存在的文件拒绝" prereg --live --check-guards --prereg "$pre_missing" --mincleartime 60
  st_guard_case "G23 --prereg 指向存在但为空的文件拒绝" prereg --live --check-guards --prereg "$pre_empty" --mincleartime 60
  st_guard_case "G24 --prereg 指向目录拒绝（目录不是预注册文件）" prereg --live --check-guards --prereg "$pre_dir" --mincleartime 60
  st_guard_case "G25 --prereg 指向非空文件放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G26 --prereg 指向恰 1 字节的文件放行" ok --live --check-guards --prereg "$pre_one" --mincleartime 60

  # ---- 两项都不合格：只报先判的预注册这一行 ----
  st_guard_case "G27 预注册不存在且秒数 59：只报预注册" prereg --live --check-guards --prereg "$pre_missing" --mincleartime 59

  # ---- 入口本身：参数顺序、与 --live 同用、缺值 ----
  st_guard_case "G30 --check-guards 写在 --live 之前，秒数 59 同样拒绝" mincl --check-guards --live --prereg "$pre_ok" --mincleartime 59
  st_guard_case "G31 --check-guards 写在 --live 之前，合格同样放行" ok --check-guards --live --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G32 --check-guards 不带 --live 拒绝（不得悄悄放行）" needlive --check-guards --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G33 --dry 与 --check-guards 同用拒绝" needlive --dry --check-guards --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G34 --live 之后又写 --dry（最后一个模式生效）拒绝" needlive --live --dry --check-guards --prereg "$pre_ok" --mincleartime 60
  st_guard_case "G35 --prereg 缺值" noarg_prereg --live --check-guards --prereg
  st_guard_case "G36 --mincleartime 缺值" noarg_mincl --live --check-guards --prereg "$pre_ok" --mincleartime

  # ---- 其余选项的参数解析：解析循环先于护栏判定，缺值与未知参数在护栏之前就退出 2 ----
  # q 是一组合格的 --live 护栏参数；每条用例在它后面接要测的选项，"解析不过"与"护栏不过"一眼分得开：
  # 解析不过 → 退出 2 且 stderr 是解析阶段的固定提示；解析过了 → 走到护栏、打印固定一行（ok）。
  local q=(--live --check-guards --prereg "$pre_ok" --mincleartime 60)

  # 缺值：每个带参数的选项各一条，选项写在最后、后面一个词都没有（--dungeon 要三个词：完全缺值、只给编号各一条）
  st_guard_case "Q01 --settle 缺值" noarg_settle "${q[@]}" --settle
  st_guard_case "Q02 --char 缺值" noarg_char "${q[@]}" --char
  st_guard_case "Q03 --dungeon 缺值" noarg_dungeon "${q[@]}" --dungeon
  st_guard_case "Q04 --dungeon 只给编号、缺模式" noarg_dungeon "${q[@]}" --dungeon 3
  st_guard_case "Q05 --max-seconds 缺值" noarg_maxsec "${q[@]}" --max-seconds
  st_guard_case "Q06 --netroot 缺值" noarg_netroot "${q[@]}" --netroot
  st_guard_case "Q07 --rooms 缺值" noarg_rooms "${q[@]}" --rooms
  st_guard_case "Q08 --monsters 缺值" noarg_monsters "${q[@]}" --monsters

  # 值恰好是最后一个（--dungeon 是最后三个）词：不能因为"后面没东西了"就判缺值，也不能多吃或少吃
  st_guard_case "Q11 --settle 带值放在最后：放行" ok "${q[@]}" --settle retry,select,town
  st_guard_case "Q12 --char 带值放在最后：放行" ok "${q[@]}" --char 2
  st_guard_case "Q13 --dungeon 带编号与模式放在最后（三个词恰好用完）：放行" ok "${q[@]}" --dungeon 3 2
  st_guard_case "Q14 --max-seconds 带值放在最后：放行" ok "${q[@]}" --max-seconds 90
  st_guard_case "Q15 --netroot 带值放在最后：放行" ok "${q[@]}" --netroot "$tmp/netroot"
  st_guard_case "Q16 --rooms 带值放在最后：放行" ok "${q[@]}" --rooms 2
  st_guard_case "Q17 --monsters 带值放在最后：放行" ok "${q[@]}" --monsters 3
  # 每个选项后面都还有别的选项：各吃几个词、吃完正好接上下一个选项（--damage 不带值）
  st_guard_case "Q18 七个带值选项连写、--damage 收尾：放行" ok "${q[@]}" --settle retry,select,town --char 1 --dungeon 3 2 --max-seconds 90 --netroot "$tmp/netroot" --rooms 2 --monsters 3 --damage
  st_guard_case "Q19 --damage 夹在中间、也放在最后：放行" ok "${q[@]}" --damage --rooms 2 --damage

  # 未知参数：退出 2、stdout 空；stderr 首行恰为"未知参数: <原样>"，其后整段是用法文本
  st_guard_case "Q20 未知参数 --bogus 放在合格参数之后" unknown=--bogus "${q[@]}" --bogus
  st_guard_case "Q21 未知参数放在最前面" unknown=bogus bogus "${q[@]}"
  st_guard_case "Q22 --选项=值 的写法不被接受，原样回显" unknown=--mincleartime=60 --live --check-guards --prereg "$pre_ok" --mincleartime=60
  st_guard_case "Q23 未知参数含空格与汉字，原样回显" "unknown=带 空格 的参数" "${q[@]}" "带 空格 的参数"
  st_guard_case "Q24 空字符串参数也是未知参数" unknown= "${q[@]}" ""
  st_guard_case "Q25 --dry 之后多出一个位置参数" unknown=extra --dry extra

  # 帮助：-h / --help 把用法文本打到 stdout 并退出 0（不是 stderr）；写在别的选项之后也是先帮助、不走护栏
  st_guard_case "Q30 -h 打印用法并退出 0" help -h
  st_guard_case "Q31 --help 打印用法并退出 0" help --help
  st_guard_case "Q32 --help 写在合格参数之后：照样是帮助，不走护栏" help "${q[@]}" --help

  # 逐帧日志开关（B12）：--frame-log 不带值，放在哪里都不是未知参数，也不吞前后的词
  st_guard_case "Q40 --frame-log 写在合格 --live 参数之后：放行（不是未知参数）" ok "${q[@]}" --frame-log
  st_guard_case "Q41 --frame-log 写两遍：放行" ok "${q[@]}" --frame-log --frame-log
  st_guard_case "Q42 --frame-log 夹在带值选项之间、--damage 之后：放行（不吞词）" ok "${q[@]}" --rooms 2 --frame-log --monsters 3 --damage --frame-log

  # 解析结果落到正确的变量：--dry 走到假 env.sh，它把各变量原样记下来；每个选项用互不相同的合成值，串错变量就对不上
  st_parse_case "V01 不带任何选项：全是缺省值" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry
  st_parse_case "V02 --settle 只改 SETTLE_SPEC" \
    "SETTLE_SPEC=select,retry CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --settle select,retry
  st_parse_case "V03 --char 只改 CHAR_SLOT" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=3 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --char 3
  st_parse_case "V04 --dungeon 编号进 DUNGEON_ID、模式进 DUNGEON_MODE" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID=4 DUNGEON_MODE=1 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --dungeon 4 1
  st_parse_case "V05 --max-seconds 只改 MAX_SECONDS" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=77 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --max-seconds 77
  st_parse_case "V06 --netroot 只改 NET_ROOT_LIVE" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE=/synthetic/netroot FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --netroot /synthetic/netroot
  st_parse_case "V07 --rooms 只改 FAKE_ROOMS" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=5 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" --dry --rooms 5
  st_parse_case "V08 --monsters 只改 FAKE_MONSTERS" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=9 EXTRA_NO_DAMAGE=1" --dry --monsters 9
  st_parse_case "V09 --damage 只把 EXTRA_NO_DAMAGE 置 0" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=0" --dry --damage
  st_parse_case "V10 全部选项连写（与缺省顺序相反）：各归各的变量、互不吞词" \
    "SETTLE_SPEC=town CHAR_SLOT=5 DUNGEON_ID=2 DUNGEON_MODE=3 MAX_SECONDS=33 NET_ROOT_LIVE=/synthetic/nr2 FAKE_ROOMS=6 FAKE_MONSTERS=11 EXTRA_NO_DAMAGE=0" \
    --dry --damage --monsters 11 --rooms 6 --netroot /synthetic/nr2 --max-seconds 33 --dungeon 2 3 --char 5 --settle town
  st_parse_case "V11 同一选项写两遍：后面的覆盖前面的" \
    "SETTLE_SPEC=town CHAR_SLOT=0 DUNGEON_ID=2 DUNGEON_MODE=2 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=7 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" \
    --dry --rooms 2 --dungeon 1 1 --settle select --rooms 7 --dungeon 2 2 --settle town
  st_parse_case "V12 值里的空格与汉字原样保留（不拆词、不裁边）" \
    "SETTLE_SPEC=retry, town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE=/synthetic/带 空格 目录 FAKE_ROOMS=1 FAKE_MONSTERS=2 EXTRA_NO_DAMAGE=1" \
    --dry --settle "retry, town" --netroot "/synthetic/带 空格 目录"

  # ---- 逐帧日志开关（B12）：FRAME_LOG 缺省 0；--frame-log 把它置 1，别的变量一个不动 ----
  st_frame_case "V13 不带 --frame-log：FRAME_LOG 缺省为 0（默认关）" "FRAME_LOG=0" --dry
  st_frame_case "V14 --frame-log 把 FRAME_LOG 置 1" "FRAME_LOG=1" --dry --frame-log
  st_frame_case "V15 --frame-log 写在别的选项之间也是 1" "FRAME_LOG=1" --dry --rooms 3 --frame-log --monsters 4
  st_parse_case "V16 --frame-log 夹在带值选项之间：前后的值各归各的变量、不吞词" \
    "SETTLE_SPEC=retry,town CHAR_SLOT=0 DUNGEON_ID= DUNGEON_MODE=0 MAX_SECONDS=120 NET_ROOT_LIVE= FAKE_ROOMS=3 FAKE_MONSTERS=4 EXTRA_NO_DAMAGE=1" \
    --dry --rooms 3 --frame-log --monsters 4
  st_frame_case "V17 --live 合格时 --frame-log 同样解析为 1（--dry 与 --live 都可用）" "FRAME_LOG=1" --live --prereg "$pre_ok" --mincleartime 60 --frame-log

  # ---- 播放器参数（B12）：只在 FRAME_LOG=1 时追加 -dnfframelog，追加在已有参数之后，且恰一个 ----
  st_frame_arg_case "A01 FRAME_LOG=0：不追加" "0" "x y"
  st_frame_arg_case "A02 FRAME_LOG=1：追加 -dnfframelog" "1" "x y -dnfframelog"
  st_frame_arg_case "A03 FRAME_LOG 为空串：不追加" "" "x y"
  st_frame_arg_case "A04 FRAME_LOG=2（只认 1）：不追加" "2" "x y"
  # 调用点：脚本里恰有一处，在 PLAYER_ARGS 组装（主流程里的 build_player_args 调用，S-2 把数组初始化抽进了这个函数）之后、
  # --dry/--live 分支之前（两种模式共用，不强开）
  local fl_call fl_init fl_mode
  fl_call="$(grep -n '^append_frame_log_arg$' "$SELF_PATH" | cut -d: -f1 | tr '\n' ' ')"
  fl_init="$(grep -n '^build_player_args$' "$SELF_PATH" | cut -d: -f1 | tr '\n' ' ')"
  fl_mode="$(grep -n '^if \[ "\$MODE" = "dry" \]; then$' "$SELF_PATH" | cut -d: -f1 | tr '\n' ' ')"
  _ST_GUARD_CASES=$((_ST_GUARD_CASES + 1))
  echo "[selftest] 护栏 A05 append_frame_log_arg 恰有一处调用，在 PLAYER_ARGS 组装（build_player_args）之后、--dry/--live 分支之前"
  if [ -z "$fl_call" ] || [ -z "$fl_init" ] || [ -z "$fl_mode" ] \
    || [ "$(printf '%s' "$fl_call" | wc -w | tr -d ' ')" != "1" ] \
    || [ "$(printf '%s' "$fl_init" | wc -w | tr -d ' ')" != "1" ] \
    || [ "$(printf '%s' "$fl_mode" | wc -w | tr -d ' ')" != "1" ] \
    || [ "${fl_init// /}" -ge "${fl_call// /}" ] || [ "${fl_call// /}" -ge "${fl_mode// /}" ]; then
    st_fail "[护栏 A05] append_frame_log_arg 的调用点不对" "调用行: [$fl_call] build_player_args 调用行: [$fl_init] dry 分支行: [$fl_mode]"
  fi

  # ---- 沙箱放行对照：不带 --check-guards 时，护栏照样挡；放行后确实进入下一步（沙箱里的假 env.sh，退出 97）----
  st_box_case "H01 --live 合格（不带 --check-guards）放行后进入下一步，MODE 与秒数原样带过去" 97 "" "MODE=live MIN_CLEAR_SECONDS=60" \
    --live --prereg "$pre_ok" --mincleartime 60
  st_box_case "H02 --live 秒数 59（不带 --check-guards）同样在护栏处退出 2，没进下一步" 2 \
    "--live 拒绝启动：必须显式提供 --mincleartime >= 60（防 E-414 通关过快反作弊计数）" "" \
    --live --prereg "$pre_ok" --mincleartime 59
  st_box_case "H03 --live 没有预注册（不带 --check-guards）同样在护栏处退出 2，没进下一步" 2 \
    "--live 拒绝启动：必须提供存在的非空 --prereg 预注册文件" "" \
    --live --mincleartime 60
  st_box_case "H04 --dry 放行后进入下一步，秒数缺省为 0" 97 "" "MODE=dry MIN_CLEAR_SECONDS=0" --dry
  st_box_case "H05 --dry 显式秒数 7 原样保留" 97 "" "MODE=dry MIN_CLEAR_SECONDS=7" --dry --mincleartime 7

  # ======================= 二点五、S-2：安全上限、只进城与第三种结局（追加；上面的用例一字未动）=======================
  # ---- 新形态的基准日志（合成数据）。下标按 DNF_ONLINE 行从 0 起数；DNF_ONLINE_AUTO 行不以 "DNF_ONLINE " 开头，不占下标 ----
  # 只进城（不回选角）：第 0..12 行与正例日志相同，第 13 行是结局行
  _ST_TOWN="$tmp/town.log"
  cat >"$_ST_TOWN" <<'EOF'
DNF_ONLINE stage=login event=enter reason=start
DNF_ONLINE stage=login event=ok reason=auth
DNF_ONLINE stage=server event=enter reason=login_ok
DNF_ONLINE stage=server event=ok reason=directory
DNF_ONLINE stage=server event=ok reason=choose
DNF_ONLINE stage=channel event=enter reason=choose
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE stage=charselect event=ok reason=confirm
DNF_ONLINE stage=loading event=enter reason=select
DNF_ONLINE stage=loading event=ok reason=selected
DNF_ONLINE stage=ingame event=enter reason=handover
DNF_ONLINE stage=town event=enter mode=online unsynced=inventory,equips,gold jobfallback=false townfallback=false areasync=on perms=present snap=present slot=match level=match job=match grow=match
DNF_ONLINE result=ok stage=done elapsedMs=5230
EOF
  # 只进城 + 回选角：第 13..17 行是回选角那一段（城镇退出 → 回外壳重连当前频道 → 再次进选角），第 18 行是结局行
  _ST_TOWNRS="$tmp/townrs.log"
  cat >"$_ST_TOWNRS" <<'EOF'
DNF_ONLINE stage=login event=enter reason=start
DNF_ONLINE stage=login event=ok reason=auth
DNF_ONLINE stage=server event=enter reason=login_ok
DNF_ONLINE stage=server event=ok reason=directory
DNF_ONLINE stage=server event=ok reason=choose
DNF_ONLINE stage=channel event=enter reason=choose
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE stage=charselect event=ok reason=confirm
DNF_ONLINE stage=loading event=enter reason=select
DNF_ONLINE stage=loading event=ok reason=selected
DNF_ONLINE stage=ingame event=enter reason=handover
DNF_ONLINE stage=town event=enter mode=online unsynced=inventory,equips,gold jobfallback=false townfallback=false areasync=on perms=present snap=present slot=match level=match job=match grow=match
DNF_ONLINE stage=town event=exit target=charselect outcome=requested
DNF_ONLINE stage=ingame event=ok reason=return_select
DNF_ONLINE stage=channel event=enter reason=return_select
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE result=ok stage=done elapsedMs=9120
EOF
  # 有界收场（起始房清完离开）：第 13..16 行是副本，第 16 行 leave 的 reason 与随后的 bound 行一致，没有 settle 阶段
  _ST_BOUND="$tmp/bound.log"
  cat >"$_ST_BOUND" <<'EOF'
DNF_ONLINE stage=login event=enter reason=start
DNF_ONLINE stage=login event=ok reason=auth
DNF_ONLINE stage=server event=enter reason=login_ok
DNF_ONLINE stage=server event=ok reason=directory
DNF_ONLINE stage=server event=ok reason=choose
DNF_ONLINE stage=channel event=enter reason=choose
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE stage=charselect event=ok reason=confirm
DNF_ONLINE stage=loading event=enter reason=select
DNF_ONLINE stage=loading event=ok reason=selected
DNF_ONLINE stage=ingame event=enter reason=handover
DNF_ONLINE stage=town event=enter mode=online unsynced=inventory,equips,gold jobfallback=false townfallback=false areasync=on perms=present snap=present slot=match level=match job=match grow=match
DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3
DNF_ONLINE stage=dungeon event=enter areakind=Normal entrance=false difficulty=0
DNF_ONLINE stage=dungeon event=room status=Ready multi=off spawned=2 expected=2 rooms=1
DNF_ONLINE stage=dungeon event=leave reason=start-room-done reported=2 dropped=0 rooms=1 confirmed=true belief=in
DNF_ONLINE_AUTO bound=start-room-done
DNF_ONLINE result=ok stage=done elapsedMs=12450
EOF
  # 角色门拒绝：登录 → 选服 → 选频道 → 进选角界面，门拒绝（没按回车），结局行是 gate-reject；DNF_ONLINE_AUTO 行不占下标
  _ST_GATE="$tmp/gate.log"
  cat >"$_ST_GATE" <<'EOF'
DNF_ONLINE stage=login event=enter reason=start
DNF_ONLINE stage=login event=ok reason=auth
DNF_ONLINE stage=server event=enter reason=login_ok
DNF_ONLINE stage=server event=ok reason=directory
DNF_ONLINE stage=server event=ok reason=choose
DNF_ONLINE stage=channel event=enter reason=choose
DNF_ONLINE stage=channel event=ok reason=connected
DNF_ONLINE stage=charselect event=enter reason=connected
DNF_ONLINE_AUTO gate=reject reason=level job=0 level=11
DNF_ONLINE result=gate-reject stage=charselect elapsedMs=3120
EOF

  # ---- 校验器：只进城（town）----
  st_with "$_ST_TOWN" town st_ok "TO01 只进城完整日志放行（期望重试数 1 被忽略，不要求 dungeon 与 settle）" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" 60000 1 1 none
  st_with "$_ST_TOWN" town st_ok "TO02 耗时 5230 恰等于上限 5230 放行" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" 5230 0 1 none
  st_with "$_ST_TOWN" town st_bad "TO03 耗时 5230 比上限 5229 大 1" "总耗时超出上限: elapsedMs=5230 > 5229" 5229 0 1 none
  st_with "$_ST_TOWN" town st_ok "TO04 期望重试数 3 也被忽略" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" 60000 3 1 none
  st_with "$_ST_TOWN" town st_bad "TO05 缺 town 阶段" "缺少必需阶段: town" 60000 0 1 drop "stage=town "
  st_with "$_ST_TOWN" town st_bad "TO06 缺 login 阶段" "缺少必需阶段: login" 60000 0 1 drop "stage=login "
  st_with "$_ST_TOWN" town st_bad "TO07 缺 ingame 阶段" "缺少必需阶段: ingame" 60000 0 1 drop "stage=ingame "
  st_with "$_ST_TOWN" town st_bad "TO08 出现 dungeon 阶段（进了副本）" "只进城的日志里出现了不该有的阶段: dungeon" 60000 0 1 \
    after "stage=town event=enter" "DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3"
  st_with "$_ST_TOWN" town st_bad "TO09 出现 settle 阶段" "只进城的日志里出现了不该有的阶段: settle" 60000 0 1 \
    after "stage=town event=enter" "DNF_ONLINE stage=settle event=advance step=score_scroll status=ok"
  st_with "$_ST_TOWN" town st_bad "TO10 dungeon 与 settle 都出现（按固定顺序、逗号相连）" "只进城的日志里出现了不该有的阶段: dungeon,settle" 60000 0 1 \
    after "stage=town event=enter" "DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3" \
    after "stage=town event=enter" "DNF_ONLINE stage=settle event=advance step=score_scroll status=ok"
  st_with "$_ST_TOWN" town st_bad "TO11 town 首现早于 ingame" "阶段首次出现顺序错位: town (11) 早于 ingame (12)" 60000 0 1 \
    before "stage=ingame " "DNF_ONLINE stage=town event=enter reason=stray"
  st_with "$_ST_TOWN" town st_bad "TO12 结局行是 result=fail" "日志出现失败事件 (1 条): DNF_ONLINE result=fail stage=town elapsedMs=5230" 60000 0 1 \
    replace "result=ok stage=done" "result=fail stage=town"
  st_with "$_ST_TOWN" town st_bad "TO13 结局 result=ok 但 stage=town（不是 done）" "结局未成功: result=ok stage=town" 60000 0 1 \
    replace "result=ok stage=done" "result=ok stage=town"
  st_with "$_ST_TOWN" town st_bad "TO14 缺结局行" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 0 条" 60000 0 1 drop "DNF_ONLINE result="
  st_with "$_ST_TOWNRS" town st_ok "TO15 带回选角段的日志按 town 形态也放行（不要求、也不禁止回选角）" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=9120 shape=town" 60000 0 1 none
  st_with "$_ST_TOWN" normal st_bad "TO16 同一份只进城日志按 normal 形态校验：缺副本与结算阶段" "缺少必需阶段: dungeon,settle" 60000 0 1 none
  st_with "$_ST_TOWN" town st_ok "TO17 夹着退出协调器的 stage=quit 行（不是必需阶段）放行" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" 60000 0 1 \
    before "result=ok stage=done" "DNF_ONLINE stage=quit event=enter reason=auto"
  st_with "$_ST_TOWN" town st_ok "TO18 CRLF 行尾放行" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" 60000 0 1 crlf

  # ---- 校验器：只进城 + 回选角（town-reselect）----
  st_with "$_ST_TOWNRS" town-reselect st_ok "TR01 回选角完整日志放行" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=9120 shape=town-reselect" 60000 1 1 none
  st_with "$_ST_TOWN" town-reselect st_bad "TR02 没有回选角段（城镇之后没有再次出现选角阶段）" "缺少回选角阶段: 城镇之后没有再次出现 charselect" 60000 0 1 none
  st_with "$_ST_TOWN" town-reselect st_bad "TR03 另一次 charselect 在城镇之前，不算回选角" "缺少回选角阶段: 城镇之后没有再次出现 charselect" 60000 0 1 \
    before "stage=town " "DNF_ONLINE stage=charselect event=enter reason=stray"
  st_with "$_ST_TOWN" town-reselect st_bad "TR04 回选角走到一半（城镇之后有别的阶段行，但没有再进选角）" "缺少回选角阶段: 城镇之后没有再次出现 charselect" 60000 0 1 \
    after "stage=town event=enter" "DNF_ONLINE stage=town event=exit target=charselect outcome=requested" \
    after "stage=town event=exit" "DNF_ONLINE stage=ingame event=ok reason=return_select" \
    after "reason=return_select" "DNF_ONLINE stage=channel event=enter reason=return_select"
  st_with "$_ST_TOWNRS" town-reselect st_bad "TR05 回选角形态下结局行是 result=fail" "日志出现失败事件 (1 条): DNF_ONLINE result=fail stage=reselect elapsedMs=9120" 60000 0 1 \
    replace "result=ok stage=done" "result=fail stage=reselect"
  st_with "$_ST_TOWNRS" town-reselect st_bad "TR06 回选角形态下出现 dungeon 阶段" "只进城的日志里出现了不该有的阶段: dungeon" 60000 0 1 \
    after "stage=town event=enter" "DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3"
  st_with "$_ST_TOWNRS" town-reselect st_bad "TR07 回选角形态下缺 town 阶段" "缺少必需阶段: town" 60000 0 1 drop "stage=town "
  st_with "$_ST_TOWNRS" town-reselect st_ok "TR08 耗时 9120 恰等于上限 9120 放行" "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=9120 shape=town-reselect" 9120 0 1 none
  st_with "$_ST_TOWNRS" town-reselect st_bad "TR09 耗时 9120 比上限 9119 大 1" "总耗时超出上限: elapsedMs=9120 > 9119" 9119 0 1 none

  # ---- 校验器：带每局上限（capped）：有界收场与自然收场两种形态都放行 ----
  st_with "$_ST_BOUND" capped st_ok "BD01 起始房清完的有界收场放行（没有 settle 阶段；期望重试数 1 不查）" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" 60000 1 1 none
  st_with "$_ST_BOUND" capped st_ok "BD02 击杀数上限的有界收场放行" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=kill-limit" 60000 1 1 \
    replace "reason=start-room-done" "reason=kill-limit" replace "bound=start-room-done" "bound=kill-limit"
  st_with "$_ST_BOUND" capped st_ok "BD03 整局秒数上限的有界收场放行" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=run-cap" 60000 1 1 \
    replace "reason=start-room-done" "reason=run-cap" replace "bound=start-room-done" "bound=run-cap"
  st_with "$_ST_GOOD" capped st_ok "BD04 带上限但自然收场（没有 bound 行）：按完整形态放行，输出与 normal 一字不差" "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" 60000 1 1 none
  st_with "$_ST_GOOD" capped st_bad "BD05 自然收场仍查重试次数" "重试循环次数不足: 期望至少 2, 实际 1" 60000 2 1 none
  st_with "$_ST_GOOD" capped st_bad "BD06 自然收场仍要求 settle 阶段" "缺少必需阶段: settle" 60000 1 1 drop "stage=settle "
  st_with "$_ST_BOUND" capped st_bad "BD07 leave 行的原因与 bound 行对不上" "有界收场缺少对应的离开行: reason=start-room-done" 60000 1 1 \
    replace "reason=start-room-done" "reason=kill-limit"
  st_with "$_ST_BOUND" capped st_bad "BD08 有 bound 行却没有 leave 行" "有界收场缺少对应的离开行: reason=start-room-done" 60000 1 1 drop "event=leave"
  st_with "$_ST_BOUND" capped st_bad "BD09 两条 bound 行" "有界收场行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO bound=..., 实际 2 条" 60000 1 1 \
    append "DNF_ONLINE_AUTO bound=start-room-done"
  st_with "$_ST_BOUND" capped st_bad "BD10 bound 行的短码不认（bound=other）：不算有界收场，按完整形态缺 settle" "缺少必需阶段: settle" 60000 1 1 \
    replace "bound=start-room-done" "bound=other"
  st_with "$_ST_BOUND" capped st_bad "BD11 bound 行行尾多余字符不认" "缺少必需阶段: settle" 60000 1 1 \
    replace "bound=start-room-done" "bound=start-room-done extra"
  st_with "$_ST_BOUND" capped st_bad "BD12 bound 行的前缀不是 DNF_ONLINE_AUTO 不认" "缺少必需阶段: settle" 60000 1 1 \
    replace "DNF_ONLINE_AUTO bound" "DNF_ONLINE_AUTOX bound"
  st_with "$_ST_BOUND" capped st_bad "BD13 有界收场缺 dungeon 阶段" "缺少必需阶段: dungeon" 60000 1 1 drop "stage=dungeon "
  st_with "$_ST_BOUND" capped st_bad "BD14 有界收场缺 town 阶段" "缺少必需阶段: town" 60000 1 1 drop "stage=town "
  st_with "$_ST_BOUND" capped st_ok "BD15 有界收场之前已经走过一轮结算（出现 settle 阶段）也放行" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" 60000 1 1 \
    after "event=room status=Ready" "DNF_ONLINE stage=settle event=advance step=score_scroll status=ok"
  st_with "$_ST_BOUND" normal st_bad "BD16 normal 形态不认有界收场：缺 settle" "缺少必需阶段: settle" 60000 1 1 none
  st_with "$_ST_BOUND" capped st_bad "BD17 有界收场的结局行是 result=fail" "日志出现失败事件 (1 条): DNF_ONLINE result=fail stage=town elapsedMs=12450" 60000 1 1 \
    replace "result=ok stage=done" "result=fail stage=town"
  st_with "$_ST_BOUND" capped st_ok "BD18 耗时 12450 恰等于上限 12450 放行" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" 12450 1 1 none
  st_with "$_ST_BOUND" capped st_bad "BD19 耗时 12450 比上限 12449 大 1" "总耗时超出上限: elapsedMs=12450 > 12449" 12449 1 1 none
  st_with "$_ST_BOUND" capped st_ok "BD20 有界收场日志用 CRLF 行尾、每行缩进并夹空行也放行（行先 strip 再认 bound 行）" "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" 60000 1 1 crlf indent 4 blank
  st_with "$_ST_BOUND" capped st_bad "BD21 有界收场里夹着异常行仍判失败" "日志包含未处理异常或失败标记" 60000 1 1 append "System.InvalidOperationException: boom"
  st_with "$_ST_BOUND" bogus st_bad "SH01 未知的校验形态一律拒绝（不悄悄当 normal）" "校验形态未知: bogus" 60000 1 1 none
  st_with "$_ST_BOUND" capped st_bad "BD22 leave 行的原因只是 bound 行短码的前缀（start-room-done2）不算对上" "有界收场缺少对应的离开行: reason=start-room-done" 60000 1 1 \
    replace "reason=start-room-done" "reason=start-room-done2"
  st_with "$_ST_BOUND" capped st_bad "BD23 leave 文字不在行首（前面多了字符）不算离开行" "有界收场缺少对应的离开行: reason=start-room-done" 60000 1 1 \
    replace "DNF_ONLINE stage=dungeon event=leave" "x DNF_ONLINE stage=dungeon event=leave"

  # ---- 校验器：第三种结局——角色门拒绝（任何形态都认；退出码 64，不是失败也不是通过）----
  st_with "$_ST_GATE" normal st_log_case "GR01 等级超限的门拒绝：打印 DNF_E2E_GATE 行，退出专用码 64" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 none
  st_with "$_ST_GATE" normal st_log_case "GR02 职业不符的门拒绝" 64 "DNF_E2E_GATE reject reason=job" "" 60000 0 1 replace "reason=level job=0 level=11" "reason=job job=1 level=7"
  st_with "$_ST_GATE" normal st_log_case "GR03 耗时 3120 恰等于上限 3120 放行" 64 "DNF_E2E_GATE reject reason=level" "" 3120 0 1 none
  st_with "$_ST_GATE" normal st_log_case "GR04 耗时 3120 比上限 3119 大 1" 1 "" "总耗时超出上限: elapsedMs=3120 > 3119" 3119 0 1 none
  st_with "$_ST_GATE" normal st_log_case "GR05 缺 DNF_ONLINE_AUTO gate=reject 行" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 drop "gate=reject"
  st_with "$_ST_GATE" normal st_log_case "GR06 两条 gate=reject 行" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 2 条" 60000 0 1 \
    append "DNF_ONLINE_AUTO gate=reject reason=job job=1 level=7"
  st_with "$_ST_GATE" normal st_log_case "GR07 原因不是 job 也不是 level 不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace "reason=level" "reason=other"
  st_with "$_ST_GATE" normal st_log_case "GR08 缺 level 字段不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace " level=11" ""
  st_with "$_ST_GATE" normal st_log_case "GR09 缺 job 字段不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace " job=0 level=11" " level=11"
  st_with "$_ST_GATE" normal st_log_case "GR10 gate 行行尾多余字符不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace "level=11" "level=11 x"
  st_with "$_ST_GATE" normal st_log_case "GR11 结局阶段不是 charselect" 1 "" "门拒绝的结局阶段应为 charselect: stage=town" 60000 0 1 \
    replace "result=gate-reject stage=charselect" "result=gate-reject stage=town"
  st_with "$_ST_GATE" normal st_log_case "GR12 门拒绝之后出现 loading 阶段（门没拦住）" 1 "" "门拒绝之后不该出现的阶段: loading" 60000 0 1 \
    after "stage=charselect event=enter" "DNF_ONLINE stage=loading event=enter reason=select"
  st_with "$_ST_GATE" normal st_log_case "GR13 门拒绝之后出现 ingame 与 town 阶段" 1 "" "门拒绝之后不该出现的阶段: ingame,town" 60000 0 1 \
    after "stage=charselect event=enter" "DNF_ONLINE stage=ingame event=enter reason=handover" \
    after "stage=charselect event=enter" "DNF_ONLINE stage=town event=enter reason=stray"
  st_with "$_ST_GATE" normal st_log_case "GR14 门拒绝之后出现 dungeon 与 settle 阶段" 1 "" "门拒绝之后不该出现的阶段: dungeon,settle" 60000 0 1 \
    after "stage=charselect event=enter" "DNF_ONLINE stage=dungeon event=select outcome=enter difficulty=0 max=3" \
    after "stage=charselect event=enter" "DNF_ONLINE stage=settle event=advance step=score_scroll status=ok"
  st_with "$_ST_GATE" normal st_log_case "GR15 门拒绝日志缺 charselect 阶段" 1 "" "缺少必需阶段: charselect" 60000 0 1 drop "stage=charselect event="
  st_with "$_ST_GATE" normal st_log_case "GR16 门拒绝日志缺 login 与 server 阶段" 1 "" "缺少必需阶段: login,server" 60000 0 1 drop "stage=login " drop "stage=server "
  st_with "$_ST_GATE" normal st_log_case "GR17 门拒绝日志里 server 首现早于 login" 1 "" "阶段首次出现顺序错位: server (0) 早于 login (1)" 60000 0 1 \
    before "stage=login " "DNF_ONLINE stage=server event=enter reason=stray"
  st_with "$_ST_GATE" normal st_log_case "GR18 门拒绝与另一条结局行并存" 1 "" "结局行数量异常: 期望恰 1 条 DNF_ONLINE result=..., 实际 2 条" 60000 0 1 \
    append "DNF_ONLINE result=ok stage=done elapsedMs=9000"
  st_with "$_ST_GATE" normal st_log_case "GR19 门拒绝日志里有失败事件仍判失败（先判失败）" 1 "" "日志出现失败事件 (1 条): DNF_ONLINE stage=channel event=fail reason=network" 60000 0 1 \
    append "DNF_ONLINE stage=channel event=fail reason=network"
  st_with "$_ST_GATE" normal st_log_case "GR20 门拒绝日志里有异常行仍判失败" 1 "" "日志包含未处理异常或失败标记" 60000 0 1 append "System.InvalidOperationException: boom"
  st_with "$_ST_GATE" normal st_log_case "GR21 不查异常（第 4 参数为 0）时放行" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 0 append "System.InvalidOperationException: boom"
  st_with "$_ST_GATE" normal st_log_case "GR22 结局写成大写 Gate-Reject 不认，按完整形态缺阶段" 1 "" "缺少必需阶段: loading,ingame,town,dungeon,settle" 60000 0 1 \
    replace "result=gate-reject" "result=Gate-Reject"
  st_with "$_ST_GATE" normal st_log_case "GR23 结局行缺 elapsedMs 不认" 1 "" "缺少必需阶段: loading,ingame,town,dungeon,settle" 60000 0 1 replace " elapsedMs=3120" ""
  st_with "$_ST_GATE" town st_log_case "GR24 town 形态下门拒绝同样放行（与形态无关）" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 none
  st_with "$_ST_GATE" capped st_log_case "GR25 capped 形态下门拒绝同样放行" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 none
  st_with "$_ST_GATE" town-reselect st_log_case "GR26 town-reselect 形态下门拒绝同样放行" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 none
  st_with "$_ST_GATE" normal st_log_case "GR27 门拒绝日志用 CRLF 行尾、每行缩进并夹空行也认" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 crlf indent 4 blank
  st_with "$_ST_GATE" normal st_log_case "GR28 门拒绝日志里夹着无关噪声行也认" 64 "DNF_E2E_GATE reject reason=level" "" 60000 0 1 after "stage=login event=enter" "[Unity] noise line"
  st_with "$_ST_GATE" normal st_log_case "GR29 gate 行的 job 数字为空不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace " job=0 level=11" " job= level=11"
  st_with "$_ST_GATE" normal st_log_case "GR30 gate 行的 level 数字为空不认" 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" 60000 0 1 \
    replace "level=11" "level="

  # ---- 播放器以门拒绝专用码退出时的收尾（finish_gate_reject）----
  st_tail_case "FG01 门拒绝日志：打印 DNF_E2E_GATE 行并返回 64" finish_gate_reject 64 "DNF_E2E_GATE reject reason=level" "" "$_ST_GATE" none
  st_tail_case "FG02 播放器说拒绝、日志的结局却是普通通过：按失败处理，不打印校验通过行" finish_gate_reject 1 "" "播放器以门拒绝专用码退出，日志的结局却不是 gate-reject" "$_ST_GOOD" none
  st_tail_case "FG03 门拒绝日志缺 gate 行：按校验失败返回 1" finish_gate_reject 1 "" "门拒绝行数量异常: 期望恰 1 条 DNF_ONLINE_AUTO gate=reject ..., 实际 0 条" "$_ST_GATE" drop "gate=reject"
  st_tail_case "FG04 日志里没有任何 DNF_ONLINE 行" finish_gate_reject 1 "" "日志缺少任何 DNF_ONLINE 行" "$_ST_GATE" empty
  st_tail_case "FG05 日志的结局是 result=fail" finish_gate_reject 1 "" "日志出现失败事件 (1 条): DNF_ONLINE result=fail stage=town elapsedMs=8420" "$_ST_GOOD" replace "result=ok stage=done" "result=fail stage=town"

  # ---- 降级异常的可见性（check_run_log = validate_log 通过之后再数 "Exception at" 行；不改任何判定）----
  local good_out="DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420"
  st_tail_case "NT01 没有降级异常行：不打印提示，输出与以前逐字相同" check_run_log 0 "$good_out" "" "$_ST_GOOD" none
  st_tail_case "NT02 一行降级异常：打印 caught=1（P15 同款行）" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" \
    append "NullReferenceException at Foo.Bar"
  st_tail_case "NT03 三行降级异常：打印 caught=3，不回显行内容" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=3" "" "$_ST_GOOD" \
    append "System.InvalidOperationException at A.B" append "IOException at C.D" append "Foo.Bar.BazException at E.F"
  st_tail_case "NT04 同一行里出现两次只算一行" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" \
    append "AException at X then BException at Y"
  st_tail_case "NT05 Exception: 形式仍判失败，不走提示" check_run_log 1 "" "日志包含未处理异常或失败标记" "$_ST_GOOD" \
    append "System.InvalidOperationException: boom"
  st_tail_case "NT06 同时有 Exception: 与 Exception at：判失败，不走提示" check_run_log 1 "" "日志包含未处理异常或失败标记" "$_ST_GOOD" \
    append "NullReferenceException at Foo.Bar" append "System.InvalidOperationException: boom"
  st_tail_case "NT07 没有类型名前缀的 Exception at 不数" check_run_log 0 "$good_out" "" "$_ST_GOOD" append "Exception at Foo"
  st_tail_case "NT08 ExceptionAt（中间没有空格）不数" check_run_log 0 "$good_out" "" "$_ST_GOOD" append "FooExceptionAt Bar"
  st_tail_case "NT09 Exception at 后面紧跟字母（atlas）不数" check_run_log 0 "$good_out" "" "$_ST_GOOD" append "FooException atlas"
  st_tail_case "NT10 类型名带点号与数字也数" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" append "My.Type2Exception at Z"
  st_tail_case "NT11 CRLF 行尾的日志也数" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" append "NullReferenceException at Foo.Bar" crlf
  st_tail_case "NT12 整局校验没过（缺 town 阶段）：只报校验失败，不走提示" check_run_log 1 "" "缺少必需阶段: town" "$_ST_GOOD" \
    drop "stage=town " append "NullReferenceException at Foo.Bar"
  st_tail_case "NT13 夹着非 UTF-8 字节噪声也数" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" \
    append "NullReferenceException at Foo.Bar" badbytes
  st_tail_case "NT14 缩进行也数" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" \
    append "NullReferenceException at Foo.Bar" indent 4
  st_tail_case "NT15 不以 DNF_ONLINE 开头的无关行里的降级异常也数（数的是整份日志）" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=2" "" "$_ST_GOOD" \
    append "DNF_AUDIO disabled NullReferenceException at Foo.Bar" append "DNF_SAVE problem IOException at Baz.Qux"
  st_tail_case "NT16 门拒绝日志交给 check_run_log：原样返回 64、只打印门拒绝行，不走降级异常提示" check_run_log 64 "DNF_E2E_GATE reject reason=level" "" "$_ST_GATE" \
    append "NullReferenceException at Foo.Bar"
  st_tail_case "NT17 命名空间限定的类型（点号紧挨着 Exception）也数" check_run_log 0 "${good_out}"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_GOOD" append "System.Exception at Foo.Bar"

  # ---- 播放器退出之后的收尾（finish_player_run = 头行 + 日志里的 DNF_ONLINE / DNF_ONLINE_AUTO 行 + 按播放器退出码分流）----
  # 参数：名称 播放器退出码 形态 最大秒数 期望重试数 期望退出码 期望 stdout 末尾 期望 stderr 基准日志 [变换…]
  st_finish_case "PF01 退出码 0、整局校验通过：头行、DNF_ONLINE 与 DNF_ONLINE_AUTO 行，最后是校验通过行" \
    0 capped 60 1 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" "$_ST_BOUND" none
  st_finish_case "PF02 退出码 0、日志里有降级异常行：校验通过行之后再打印 DNF_E2E_NOTE（走 check_run_log）" \
    0 capped 60 1 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done"$'\n'"DNF_E2E_NOTE caught=1" "" "$_ST_BOUND" \
    append "NullReferenceException at Foo.Bar"
  st_finish_case "PF03 事后打印只含行首是 DNF_ONLINE 或 DNF_ONLINE_AUTO 加空格的行：噪声行与 DNF_ONLINEX 行不打印" \
    0 capped 60 1 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" "$_ST_BOUND" \
    after "stage=login event=enter" "[Unity] noise line" after "stage=login event=enter" "DNF_ONLINEX not a result line"
  st_finish_case "PF04 最大秒数乘 1000 再比：12 秒（12000 毫秒）小于耗时 12450 毫秒，整局校验失败" \
    0 capped 12 1 1 "" "总耗时超出上限: elapsedMs=12450 > 12000" "$_ST_BOUND" none
  st_finish_case "PF05 最大秒数 13（13000 毫秒）不小于耗时 12450 毫秒，放行" \
    0 capped 13 1 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" "$_ST_BOUND" none
  st_finish_case "PF06 期望重试数原样交给校验器：自然收场要求 2 次、日志只有 1 次" \
    0 normal 60 2 1 "" "重试循环次数不足: 期望至少 2, 实际 1" "$_ST_GOOD" none
  st_finish_case "PF07 整局校验不过（缺 settle 阶段）：返回 1，只报校验失败" \
    0 normal 60 1 1 "" "缺少必需阶段: settle" "$_ST_GOOD" drop "stage=settle "
  st_finish_case "PF08 播放器退出码 198（Unity 授权过期）：先打印头行与日志行，再报授权过期并原样返回 198" \
    198 normal 60 1 198 "" "Unity 授权过期（退出码 198），停止执行并报告集成者" "$_ST_GATE" none
  st_finish_case "PF09 播放器退出码 3（门拒绝）：打印 DNF_E2E_GATE 行并返回 64" \
    3 normal 60 1 64 "DNF_E2E_GATE reject reason=level" "" "$_ST_GATE" none
  st_finish_case "PF10 播放器退出码 3、职业不符的门拒绝：原因照日志打印" \
    3 normal 60 1 64 "DNF_E2E_GATE reject reason=job" "" "$_ST_GATE" replace "reason=level job=0 level=11" "reason=job job=1 level=7"
  st_finish_case "PF11 播放器退出码 3、日志的结局却是普通通过：按失败处理，不打印校验通过行" \
    3 normal 60 1 1 "" "播放器以门拒绝专用码退出，日志的结局却不是 gate-reject" "$_ST_GOOD" none
  st_finish_case "PF12 播放器退出码 3、校验形态原样交给校验器（未知形态一律拒绝）" \
    3 bogus 60 1 1 "" "校验形态未知: bogus" "$_ST_GATE" none
  st_finish_case "PF13 播放器退出码 3、最大秒数 3（3000 毫秒）小于耗时 3120 毫秒：门拒绝的收尾也按失败" \
    3 normal 3 1 1 "" "总耗时超出上限: elapsedMs=3120 > 3000" "$_ST_GATE" none
  st_finish_case "PF14 播放器退出码 1：原样返回 1，报非 0 退出码与日志路径，不做整局校验" \
    1 normal 60 1 1 "" "播放器返回非 0 退出码 (1)，详见日志: @LOG@" "$_ST_BOUND" none
  st_finish_case "PF15 播放器退出码 4：原样返回 4" \
    4 normal 60 1 4 "" "播放器返回非 0 退出码 (4)，详见日志: @LOG@" "$_ST_BOUND" none
  st_finish_case "PF16 播放器退出码 64（脚本自己的门拒绝码，不是播放器的）：按普通非 0 退出码处理" \
    64 normal 60 1 64 "" "播放器返回非 0 退出码 (64)，详见日志: @LOG@" "$_ST_GATE" none

  # ---- --check-guards / 用法错误：缺值 ----
  st_guard_case "K01 --maxlevel 缺值" noarg_maxlevel "${q[@]}" --maxlevel
  st_guard_case "K02 --town-seconds 缺值" noarg_townsec "${q[@]}" --town-seconds
  st_guard_case "K03 --kill-limit 缺值" noarg_killlimit "${q[@]}" --kill-limit
  st_guard_case "K04 --run-cap 缺值" noarg_runcap "${q[@]}" --run-cap
  st_guard_case "K05 --maxlevel 带值放在最后：放行" ok "${q[@]}" --maxlevel 5
  st_guard_case "K06 --kill-limit 带值放在最后：放行" ok "${q[@]}" --kill-limit 12
  st_guard_case "K07 --run-cap 带值放在最后：放行" ok "${q[@]}" --run-cap 90
  st_guard_case "K08 --townonly --town-seconds 带值放在最后：放行" ok "${q[@]}" --townonly --town-seconds 7
  st_guard_case "K09 --requireslayer 放在最后：放行" ok "${q[@]}" --requireslayer
  st_guard_case "K10 --start-room-only 放在最后：放行" ok "${q[@]}" --start-room-only
  st_guard_case "K11 --townonly 放在最后：放行" ok "${q[@]}" --townonly
  st_guard_case "K12 --townonly --town-reselect 放在最后：放行" ok "${q[@]}" --townonly --town-reselect
  st_guard_case "K13 八个新选项里能共存的连写（没有 --townonly）：放行" ok "${q[@]}" --maxlevel 5 --requireslayer --kill-limit 12 --start-room-only --run-cap 90

  # ---- --live：--maxlevel（缺省 10，显式值必须在 1..10；带不带 --townonly 的显式值都要过）----
  st_guard_case "K20 --maxlevel 10 放行" ok "${q[@]}" --maxlevel 10
  st_guard_case "K21 --maxlevel 1 放行" ok "${q[@]}" --maxlevel 1
  st_guard_case "K22 --maxlevel 11 拒绝" live_maxlevel "${q[@]}" --maxlevel 11
  st_guard_case "K23 --maxlevel 0 拒绝" live_maxlevel "${q[@]}" --maxlevel 0
  st_guard_case "K24 --maxlevel abc 拒绝" live_maxlevel "${q[@]}" --maxlevel abc
  st_guard_case "K25 --maxlevel 空串拒绝" live_maxlevel "${q[@]}" --maxlevel ""
  st_guard_case "K26 --maxlevel 010（前导零，按十进制 10）放行" ok "${q[@]}" --maxlevel 010
  st_guard_case "K27 --maxlevel 011（前导零，按十进制 11）拒绝" live_maxlevel "${q[@]}" --maxlevel 011
  st_guard_case "K28 --maxlevel -1 拒绝" live_maxlevel "${q[@]}" --maxlevel -1
  st_guard_case "K29 --maxlevel 1.5 拒绝" live_maxlevel "${q[@]}" --maxlevel 1.5
  st_guard_case "K30 --maxlevel 前带空格拒绝" live_maxlevel "${q[@]}" --maxlevel " 5"
  st_guard_case "K31 --maxlevel 后带换行拒绝" live_maxlevel "${q[@]}" --maxlevel $'5\n'
  st_guard_case "K32 --maxlevel 十位数字拒绝（最多 9 位）" live_maxlevel "${q[@]}" --maxlevel 1234567890
  st_guard_case "K33 --live --townonly 不带 --maxlevel 与 --requireslayer 也放行" ok "${q[@]}" --townonly
  st_guard_case "K34 --live --townonly --maxlevel 11 仍然拒绝" live_maxlevel "${q[@]}" --townonly --maxlevel 11
  st_guard_case "K35 --live --townonly --maxlevel 10 放行" ok "${q[@]}" --townonly --maxlevel 10
  st_guard_case "K36 --live --townonly --maxlevel 0 拒绝" live_maxlevel "${q[@]}" --townonly --maxlevel 0
  st_guard_case "K37 --live --townonly --requireslayer 放行" ok "${q[@]}" --townonly --requireslayer

  # ---- --live：--run-cap（缺省 100；显式值必须在 1..110，且大于 --mincleartime；缺省值不受后一条约束）----
  st_guard_case "K40 --run-cap 110 放行" ok "${q[@]}" --run-cap 110
  st_guard_case "K41 --run-cap 111 拒绝" live_runcap "${q[@]}" --run-cap 111
  st_guard_case "K42 --run-cap 0 拒绝" live_runcap "${q[@]}" --run-cap 0
  st_guard_case "K43 --run-cap abc 拒绝" live_runcap "${q[@]}" --run-cap abc
  st_guard_case "K44 --run-cap 空串拒绝" live_runcap "${q[@]}" --run-cap ""
  st_guard_case "K45 --run-cap 61（mincleartime 60）放行" ok "${q[@]}" --run-cap 61
  st_guard_case "K46 --run-cap 60（等于 mincleartime 60）拒绝" live_runcap_mincl "${q[@]}" --run-cap 60
  st_guard_case "K47 --run-cap 59（小于 mincleartime 60）拒绝" live_runcap_mincl "${q[@]}" --run-cap 59
  st_guard_case "K48 --run-cap 1（范围内但小于 mincleartime）拒绝" live_runcap_mincl "${q[@]}" --run-cap 1
  st_guard_case "K49 mincleartime 100、--run-cap 101 放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 100 --run-cap 101
  st_guard_case "K50 mincleartime 100、--run-cap 100 拒绝" live_runcap_mincl --live --check-guards --prereg "$pre_ok" --mincleartime 100 --run-cap 100
  st_guard_case "K51 mincleartime 109、--run-cap 110 放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 109 --run-cap 110
  st_guard_case "K52 mincleartime 110、--run-cap 110 拒绝" live_runcap_mincl --live --check-guards --prereg "$pre_ok" --mincleartime 110 --run-cap 110
  st_guard_case "K53 mincleartime 100 不给 --run-cap：缺省 100 不受'必须大于'约束，放行" ok --live --check-guards --prereg "$pre_ok" --mincleartime 100
  st_guard_case "K54 --live --townonly --run-cap 111 拒绝（显式值照样过关）" live_runcap "${q[@]}" --townonly --run-cap 111
  st_guard_case "K55 --live --townonly --run-cap 50（不大于 mincleartime）拒绝" live_runcap_mincl "${q[@]}" --townonly --run-cap 50
  st_guard_case "K56 --run-cap 前带空格拒绝" live_runcap "${q[@]}" --run-cap " 90"

  # ---- --live：--kill-limit（缺省 8；显式值必须在 1..30）----
  st_guard_case "K60 --kill-limit 30 放行" ok "${q[@]}" --kill-limit 30
  st_guard_case "K61 --kill-limit 31 拒绝" live_killlimit "${q[@]}" --kill-limit 31
  st_guard_case "K62 --kill-limit 0 拒绝" live_killlimit "${q[@]}" --kill-limit 0
  st_guard_case "K63 --kill-limit abc 拒绝" live_killlimit "${q[@]}" --kill-limit abc
  st_guard_case "K64 --kill-limit 1 放行" ok "${q[@]}" --kill-limit 1
  st_guard_case "K65 --kill-limit 空串拒绝" live_killlimit "${q[@]}" --kill-limit ""
  st_guard_case "K66 --kill-limit 030（前导零，按十进制 30）放行" ok "${q[@]}" --kill-limit 030
  st_guard_case "K67 --kill-limit 031 拒绝" live_killlimit "${q[@]}" --kill-limit 031
  st_guard_case "K68 --maxlevel 000000005（恰好九位、前导零，按十进制 5）放行" ok "${q[@]}" --maxlevel 000000005
  st_guard_case "K69 --maxlevel 0000000005（十位、前导零，数值本来在范围里）拒绝：位数上限是 9" live_maxlevel "${q[@]}" --maxlevel 0000000005

  # ---- --live：几项都不合格时，按"预注册 → 秒数 → maxlevel → run-cap → kill-limit"的顺序只报先判的那一项 ----
  st_guard_case "K70 maxlevel、run-cap、kill-limit 都不合格：只报 maxlevel" live_maxlevel "${q[@]}" --kill-limit 99 --run-cap 200 --maxlevel 11
  st_guard_case "K71 run-cap、kill-limit 都不合格：只报 run-cap" live_runcap "${q[@]}" --kill-limit 99 --run-cap 200
  st_guard_case "K72 预注册不存在且 maxlevel 不合格：只报预注册" prereg --live --check-guards --mincleartime 60 --maxlevel 11
  st_guard_case "K73 秒数 59 且 maxlevel 不合格：只报秒数" mincl --live --check-guards --prereg "$pre_ok" --mincleartime 59 --maxlevel 11

  # ---- 用法错误（任何模式）：互斥、"只能与 --townonly 同用"、取值范围 ----
  st_guard_case "K80 --live --townonly --start-room-only 互斥" usage_townexcl "${q[@]}" --townonly --start-room-only
  st_guard_case "K81 --live --townonly --kill-limit 互斥" usage_townexcl "${q[@]}" --townonly --kill-limit 5
  st_guard_case "K82 --dry --townonly --start-room-only 互斥" usage_townexcl --dry --townonly --start-room-only
  st_guard_case "K83 --dry --townonly --kill-limit 互斥" usage_townexcl --dry --townonly --kill-limit 5
  st_guard_case "K84 --townonly --kill-limit 给了空串也算互斥（按'给过'判，不按值判）" usage_townexcl --dry --townonly --kill-limit ""
  st_guard_case "K85 --live --town-reselect 没有 --townonly" usage_townonly "${q[@]}" --town-reselect
  st_guard_case "K86 --dry --town-reselect 没有 --townonly" usage_townonly --dry --town-reselect
  st_guard_case "K87 --dry --town-seconds 没有 --townonly" usage_townonly --dry --town-seconds 5
  st_guard_case "K88 --live --town-seconds 没有 --townonly" usage_townonly "${q[@]}" --town-seconds 5
  st_guard_case "K89 --town-seconds 给了空串、没有 --townonly" usage_townonly --dry --town-seconds ""
  st_guard_case "K90 --town-seconds 301 拒绝" usage_townsec --dry --townonly --town-seconds 301
  st_guard_case "K91 --town-seconds abc 拒绝" usage_townsec --dry --townonly --town-seconds abc
  st_guard_case "K92 --town-seconds -1 拒绝" usage_townsec --dry --townonly --town-seconds -1
  st_guard_case "K93 --town-seconds 空串拒绝" usage_townsec --dry --townonly --town-seconds ""
  st_guard_case "K94 --live --townonly --town-seconds 301 拒绝（任何模式同一范围）" usage_townsec "${q[@]}" --townonly --town-seconds 301
  st_guard_case "K95 --live --townonly --town-seconds 300 放行" ok "${q[@]}" --townonly --town-seconds 300
  st_guard_case "K96 --live --townonly --town-seconds 0 放行" ok "${q[@]}" --townonly --town-seconds 0
  st_guard_case "K97 --dry --maxlevel 100 拒绝" usage_maxlevel --dry --maxlevel 100
  st_guard_case "K98 --dry --maxlevel 0 拒绝" usage_maxlevel --dry --maxlevel 0
  st_guard_case "K99 --dry --maxlevel 空串拒绝" usage_maxlevel --dry --maxlevel ""
  st_guard_case "L01 --dry --kill-limit 10000 拒绝" usage_killlimit --dry --kill-limit 10000
  st_guard_case "L02 --dry --kill-limit 0 拒绝" usage_killlimit --dry --kill-limit 0
  st_guard_case "L03 --dry --run-cap 3601 拒绝" usage_runcap --dry --run-cap 3601
  st_guard_case "L04 --dry --run-cap 0 拒绝" usage_runcap --dry --run-cap 0
  st_guard_case "L05 --dry --run-cap abc 拒绝" usage_runcap --dry --run-cap abc

  # ---- 沙箱放行对照（不带 --check-guards）：S-2 的拒绝同样在护栏处退出 2、没进下一步；放行后进入下一步 ----
  st_box_case "H06 --live --maxlevel 11（不带 --check-guards）在护栏处退出 2，没进下一步" 2 \
    "--live 拒绝启动：--maxlevel 必须是 1..10 的整数（真服只允许低等级角色进图）" "" \
    --live --prereg "$pre_ok" --mincleartime 60 --maxlevel 11
  st_box_case "H07 --live --townonly（不带 --check-guards）放行后进入下一步" 97 "" "MODE=live MIN_CLEAR_SECONDS=60" \
    --live --prereg "$pre_ok" --mincleartime 60 --townonly
  st_box_case "H08 --dry --townonly --kill-limit 5 在用法检查处退出 2，没进下一步" 2 \
    "--townonly 与 --start-room-only、--kill-limit 互斥：只进城不进副本，没有击杀数与起始房可言" "" \
    --dry --townonly --kill-limit 5

  # ---- 解析与强制项落定后的 S-2 变量（假 env.sh 记账）：--live 补强制项与缺省值，--dry 不强制 ----
  st_vars2_case "W01 --dry 不带任何 S-2 选项：全是缺省，形态 normal" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=normal" --dry
  st_vars2_case "W02 --live（没有 --townonly）：补上 maxlevel 10、requireslayer、kill-limit 8、start-room-only、run-cap 100，形态 capped" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 60
  st_vars2_case "W03 --live 显式值原样保留（requireslayer 与 start-room-only 照样强制）" \
    "MAX_LEVEL=5 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=12 START_ROOM_ONLY=1 RUN_CAP=90 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 60 --maxlevel 5 --run-cap 90 --kill-limit 12
  st_vars2_case "W04 --live --townonly：不强制 maxlevel、requireslayer、kill-limit、start-room-only、run-cap，形态 town" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town" \
    --live --prereg "$pre_ok" --mincleartime 60 --townonly
  st_vars2_case "W05 --live --townonly 显式带 maxlevel 与 requireslayer：照常生效（前导零规范化）" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=1 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town" \
    --live --prereg "$pre_ok" --mincleartime 60 --townonly --maxlevel 010 --requireslayer
  st_vars2_case "W06 --live --townonly --town-reselect --town-seconds：形态 town-reselect" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=1 TOWN_SECONDS=4 KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town-reselect" \
    --live --prereg "$pre_ok" --mincleartime 60 --townonly --town-reselect --town-seconds 004
  st_vars2_case "W07 --dry 可以显式带 maxlevel 50 与 requireslayer（不强制上限），形态仍是 normal" \
    "MAX_LEVEL=50 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=normal" \
    --dry --maxlevel 50 --requireslayer
  st_vars2_case "W08 --dry --kill-limit 9999 --run-cap 3600：形态 capped" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=9999 START_ROOM_ONLY=0 RUN_CAP=3600 VALIDATE_SHAPE=capped" \
    --dry --kill-limit 9999 --run-cap 3600
  st_vars2_case "W09 --dry 只带 --start-room-only：形态 capped" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=1 RUN_CAP= VALIDATE_SHAPE=capped" --dry --start-room-only
  st_vars2_case "W10 --dry 只带 --run-cap 7：形态 capped" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP=7 VALIDATE_SHAPE=capped" --dry --run-cap 7
  st_vars2_case "W11 --dry --townonly：形态 town" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town" --dry --townonly
  st_vars2_case "W12 --dry --townonly --town-reselect --town-seconds 0（0 是合法值、也算给过）：形态 town-reselect" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=1 TOWN_SECONDS=0 KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town-reselect" \
    --dry --townonly --town-reselect --town-seconds 0
  st_vars2_case "W13 同一选项写两遍：后面的覆盖前面的" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=4 START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=capped" --dry --kill-limit 3 --kill-limit 4
  st_vars2_case "W14 --live、mincleartime 99、显式 --run-cap 100（大于 99）放行" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 99 --run-cap 100
  st_vars2_case "W15 --live、mincleartime 3600、不给 --run-cap：缺省 100 照常补上" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 3600
  st_vars2_case "W16 --live 显式带 requireslayer 与 start-room-only（本来就强制）：与不带时一样" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 60 --requireslayer --start-room-only
  st_vars2_case "W17 --live --townonly --run-cap 100：显式 run-cap 原样保留，形态仍是 town" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP=100 VALIDATE_SHAPE=town" \
    --live --prereg "$pre_ok" --mincleartime 60 --townonly --run-cap 100
  st_vars2_case "W18 --live --kill-limit 030（前导零）：规范化成 30" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=30 START_ROOM_ONLY=1 RUN_CAP=100 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 60 --kill-limit 030
  st_vars2_case "W19 --dry --maxlevel 99 放行（宿主范围的上界）" \
    "MAX_LEVEL=99 REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=normal" --dry --maxlevel 99
  st_vars2_case "W20 --dry --townonly --town-seconds 300 放行（上界）" \
    "MAX_LEVEL= REQUIRE_SLAYER=0 TOWN_ONLY=1 TOWN_RESELECT=0 TOWN_SECONDS=300 KILL_LIMIT= START_ROOM_ONLY=0 RUN_CAP= VALIDATE_SHAPE=town" --dry --townonly --town-seconds 300
  st_vars2_case "W21 --live --run-cap 090（前导零）：规范化成 90" \
    "MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=0 TOWN_RESELECT=0 TOWN_SECONDS= KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=90 VALIDATE_SHAPE=capped" \
    --live --prereg "$pre_ok" --mincleartime 60 --run-cap 090

  # ---- 选项到宿主参数的映射（append_s2_player_args）----
  st_args_case "X01 没给任何 S-2 选项：一个宿主参数也不加" "seed"
  st_args_case "X02 maxlevel" "seed -dnfonlineauto-maxlevel 10" MAX_LEVEL=10
  st_args_case "X03 requireslayer" "seed -dnfonlineauto-requireslayer" REQUIRE_SLAYER=1
  st_args_case "X04 townonly" "seed -dnfonlineauto-townonly" TOWN_ONLY=1
  st_args_case "X05 town-seconds" "seed -dnfonlineauto-townsec 5" TOWN_SECONDS=5
  st_args_case "X06 town-reselect" "seed -dnfonlineauto-townreselect" TOWN_RESELECT=1
  st_args_case "X07 kill-limit" "seed -dnfonlineauto-killlimit 8" KILL_LIMIT=8
  st_args_case "X08 start-room-only" "seed -dnfonlineauto-startroomonly" START_ROOM_ONLY=1
  st_args_case "X09 run-cap 映射成宿主级参数 -dnfonlinemaxdungeonseconds" "seed -dnfonlinemaxdungeonseconds 100" RUN_CAP=100
  st_args_case "X10 全部选项一起：按固定顺序追加" \
    "seed -dnfonlineauto-maxlevel 10 -dnfonlineauto-requireslayer -dnfonlineauto-townonly -dnfonlineauto-townsec 5 -dnfonlineauto-townreselect -dnfonlineauto-killlimit 8 -dnfonlineauto-startroomonly -dnfonlinemaxdungeonseconds 100" \
    MAX_LEVEL=10 REQUIRE_SLAYER=1 TOWN_ONLY=1 TOWN_SECONDS=5 TOWN_RESELECT=1 KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100
  st_args_case "X11 --live 缺省组合（没有 --townonly）" \
    "seed -dnfonlineauto-maxlevel 10 -dnfonlineauto-requireslayer -dnfonlineauto-killlimit 8 -dnfonlineauto-startroomonly -dnfonlinemaxdungeonseconds 100" \
    MAX_LEVEL=10 REQUIRE_SLAYER=1 KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100
  st_args_case "X12 town-seconds 为 0 也要传（0 是合法值）" "seed -dnfonlineauto-townonly -dnfonlineauto-townsec 0" TOWN_ONLY=1 TOWN_SECONDS=0
  st_args_case "X13 开关为 0 不传" "seed" REQUIRE_SLAYER=0 TOWN_ONLY=0 TOWN_RESELECT=0 START_ROOM_ONLY=0

  # ---- 主流程组装的播放器参数（build_player_args）：固定部分 → 副本 → 免伤 → S-2 选项，顺序固定 ----
  local pb_fixed="-batchmode -nographics -logFile /syn/e2e.log -dnfdir /syn/dnf -dnfonline -dnfserverui -dnfonlineauto -dnfonlineauto-char 2 -dnfonlineauto-settle a,b -dnfonlineauto-mincleartime 60 -dnfquitafter 300"
  st_build_case "PB01 只有固定部分：没有副本、没有免伤、没有 S-2 选项" "$pb_fixed"
  st_build_case "PB02 指定副本：编号与模式紧跟在固定部分之后" "$pb_fixed -dnfonlineauto-dungeon 77 1" DUNGEON_ID=77 DUNGEON_MODE=1
  st_build_case "PB03 免伤" "$pb_fixed -dnfnodamage" EXTRA_NO_DAMAGE=1
  st_build_case "PB04 副本、免伤与 --live 缺省的 S-2 选项一起：S-2 选项在最后" \
    "$pb_fixed -dnfonlineauto-dungeon 77 1 -dnfnodamage -dnfonlineauto-maxlevel 10 -dnfonlineauto-requireslayer -dnfonlineauto-killlimit 8 -dnfonlineauto-startroomonly -dnfonlinemaxdungeonseconds 100" \
    DUNGEON_ID=77 DUNGEON_MODE=1 EXTRA_NO_DAMAGE=1 MAX_LEVEL=10 REQUIRE_SLAYER=1 KILL_LIMIT=8 START_ROOM_ONLY=1 RUN_CAP=100
  st_build_case "PB05 只进城加回选角与停留秒数" "$pb_fixed -dnfonlineauto-townonly -dnfonlineauto-townsec 5 -dnfonlineauto-townreselect" TOWN_ONLY=1 TOWN_SECONDS=5 TOWN_RESELECT=1

  # ---- 整条 --live 主流程的集成对照（接力追加）：S-2 与 S-3 的选项在主流程里一路组装成播放器参数、起假播放器、再收尾 ----
  # 任务书的 T1 命令是 --live --townonly --town-seconds <n> --frame-log --prereg <非空文件> --mincleartime 60（另可带 --char）：
  # 护栏入口放行；组装出的播放器参数含 -dnfonlineauto-townonly、-dnfonlineauto-townsec <n>、-dnfframelog，不含门与每局上限的任何参数；
  # 不带 --townonly 的 --live 则必须带上门与每局上限的强制项。每条用例都核对：退出码、stdout 整个、stderr 整个、播放器收到的全部参数（逐项、顺序）。
  st_guard_case "IT00 T1 命令（--live --townonly --town-seconds 5 --frame-log --char 2）过护栏" ok \
    --live --check-guards --prereg "$pre_ok" --mincleartime 60 --townonly --town-seconds 5 --frame-log --char 2
  st_make_deep
  local it_pre="$_ST_DEEP/prereg.txt"
  local it_fixed="-batchmode -nographics -logFile @BOX@/re/unity-online-e2e-live-macos.log -dnfdir @BOX@/dnfdir -dnfonline -dnfserverui -dnfonlineauto"
  local it_mid="-dnfonlineauto-settle retry,town -dnfonlineauto-mincleartime 60 -dnfquitafter 120 -dnfnodamage"
  local it_caps="-dnfonlineauto-maxlevel 10 -dnfonlineauto-requireslayer -dnfonlineauto-killlimit 8 -dnfonlineauto-startroomonly -dnfonlinemaxdungeonseconds 100"
  local it_gate_err="播放器以门拒绝专用码退出，日志的结局却不是 gate-reject"
  st_deep_case "IT01 T1：--townonly --town-seconds 5 --frame-log --char 2（帧日志在 S-2 选项之后、-dnfnetroot 之前；没有门与上限参数）" \
    0 "$_ST_TOWN" 0 "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" "" \
    "$it_fixed -dnfonlineauto-char 2 $it_mid -dnfonlineauto-townonly -dnfonlineauto-townsec 5 -dnfframelog -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly --town-seconds 5 --frame-log --char 2
  st_deep_case "IT02 T1 最简：只有 --townonly（没有停留秒数、没有帧日志、角色槽缺省 0）" \
    0 "$_ST_TOWN" 0 "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly
  st_deep_case "IT03 T1 加回选角：校验形态 town-reselect，-dnfonlineauto-townreselect 跟在停留秒数之后" \
    0 "$_ST_TOWNRS" 0 "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=9120 shape=town-reselect" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfonlineauto-townsec 5 -dnfonlineauto-townreselect -dnfframelog -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly --town-seconds 5 --town-reselect --frame-log
  st_deep_case "IT04 T1 显式带门（--maxlevel 5 --requireslayer）照常生效，且在 --townonly 之前" \
    0 "$_ST_TOWN" 0 "DNF_E2E_CHECK ok stages=7 retries=0 elapsedMs=5230 shape=town" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-maxlevel 5 -dnfonlineauto-requireslayer -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly --maxlevel 5 --requireslayer
  st_deep_case "IT05 不带 --townonly 的 --live：门与每局上限的强制项（等级 10、只放鬼剑士、击杀 8、只清起始房、整局 100 秒）全在，有界收场校验通过" \
    0 "$_ST_BOUND" 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid $it_caps -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60
  st_deep_case "IT06 同上加 --frame-log：-dnfframelog 在每局上限参数之后" \
    0 "$_ST_BOUND" 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid $it_caps -dnfframelog -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --frame-log
  st_deep_case "IT07 不带 --townonly 的 --live 显式取值（--maxlevel 7 --run-cap 90 --kill-limit 3）覆盖缺省，强制项照旧" \
    0 "$_ST_BOUND" 0 "DNF_E2E_CHECK ok stages=8 retries=0 elapsedMs=12450 bound=start-room-done" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-maxlevel 7 -dnfonlineauto-requireslayer -dnfonlineauto-killlimit 3 -dnfonlineauto-startroomonly -dnfonlinemaxdungeonseconds 90 -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --maxlevel 7 --run-cap 90 --kill-limit 3
  st_deep_case "IT08 带每局上限的 --live，日志是自然通关收场（没有 bound 行）：按完整形态校验，期望 1 次重试且恰有 1 次" \
    0 "$_ST_GOOD" 0 "DNF_E2E_CHECK ok stages=9 retries=1 elapsedMs=8420" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid $it_caps -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60
  st_deep_case "IT09 同上，--settle retry,retry,town 要求 2 次重试而日志只有 1 次：期望重试数从主流程一路传到校验器" \
    0 "$_ST_GOOD" 1 "" "重试循环次数不足: 期望至少 2, 实际 1" \
    "$it_fixed -dnfonlineauto-char 0 -dnfonlineauto-settle retry,retry,town -dnfonlineauto-mincleartime 60 -dnfquitafter 120 -dnfnodamage $it_caps -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --settle retry,retry,town
  st_deep_case "IT10 门拒绝：播放器退出 3、日志是 gate-reject → 脚本退出 64，打印 DNF_E2E_GATE 行" \
    3 "$_ST_GATE" 64 "DNF_E2E_GATE reject reason=level" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid $it_caps -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60
  st_deep_case "IT11 T1 显式带门时的门拒绝：同样退出 64" \
    3 "$_ST_GATE" 64 "DNF_E2E_GATE reject reason=level" "" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-maxlevel 5 -dnfonlineauto-requireslayer -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly --maxlevel 5 --requireslayer
  st_deep_case "IT12 播放器退出 3 而日志的结局却是只进城通过：按失败处理（退出 1），不悄悄放过" \
    3 "$_ST_TOWN" 1 "" "$it_gate_err" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly
  st_deep_case "IT13 --townonly 的日志里出现副本与结算阶段：校验形态 town 从主流程传到校验器，校验失败" \
    0 "$_ST_GOOD" 1 "" "只进城的日志里出现了不该有的阶段: dungeon,settle" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly
  st_deep_case "IT14 --max-seconds 5：播放器的 -dnfquitafter 与校验上限都是 5 秒（耗时 5230 毫秒超限）" \
    0 "$_ST_TOWN" 1 "" "总耗时超出上限: elapsedMs=5230 > 5000" \
    "$it_fixed -dnfonlineauto-char 0 -dnfonlineauto-settle retry,town -dnfonlineauto-mincleartime 60 -dnfquitafter 5 -dnfnodamage -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly --max-seconds 5
  st_deep_case "IT15 播放器退出 4（既不是 0 也不是门拒绝码）：原样透出，不做整局校验" \
    4 "$_ST_TOWN" 4 "" "播放器返回非 0 退出码 (4)，详见日志: @LOG@" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly
  st_deep_case "IT16 播放器退出 198（Unity 授权过期）：原样透出" \
    198 "$_ST_TOWN" 198 "" "Unity 授权过期（退出码 198），停止执行并报告集成者" \
    "$it_fixed -dnfonlineauto-char 0 $it_mid -dnfonlineauto-townonly -dnfnetroot @BOX@" \
    --live --prereg "$it_pre" --mincleartime 60 --townonly

  # ---- usage() 文字：新选项、各自的 --live 规则与新退出码都要写进去 ----
  st_usage_has "U01 --maxlevel" "--maxlevel <1..99>"
  st_usage_has "U02 --maxlevel 的 --live 规则" "--live 且没有 --townonly 时缺省 10，显式值必须在 1..10"
  st_usage_has "U03 --requireslayer" "--requireslayer"
  st_usage_has "U04 --townonly" "--townonly                    只进城"
  st_usage_has "U05 --town-reselect" "--town-reselect               须与 --townonly 同用"
  st_usage_has "U06 --town-seconds" "--town-seconds <0..300>"
  st_usage_has "U07 --kill-limit" "--kill-limit <1..9999>"
  st_usage_has "U08 --kill-limit 的 --live 规则" "缺省 8，显式值必须在 1..30"
  st_usage_has "U09 --start-room-only" "--start-room-only             只清起始房"
  st_usage_has "U10 --run-cap" "--run-cap <1..3600>"
  st_usage_has "U11 --run-cap 的 --live 规则" "--live 缺省 100，显式值必须在 1..110 且大于 --mincleartime"
  st_usage_has "U12 退出码小节" "退出码:"
  st_usage_has "U13 门拒绝的专用退出码 64" "64    角色门拒绝：播放器以退出码 3 退出"
  st_usage_has "U14 DNF_E2E_GATE 行" "DNF_E2E_GATE reject reason=<job|level>"

  # ======================= 三、失败路径负对照（自测自己证明"失败时真的会失败"）=======================
  if [ -n "${E2E_SELFTEST_NESTED:-}" ]; then
    echo "[selftest] 负对照: 本次是嵌套运行（环境变量 E2E_SELFTEST_NESTED 已设置，由外层 --selftest 启动），不再递归；手动运行时不要设置它"
  else
    st_negative_control
  fi

  echo "[selftest] 共 ${_ST_LOG_CASES} 条校验器对照、${_ST_GUARD_CASES} 条护栏对照"
  echo "[selftest] ALL PASSED"
}

if [ "$MODE" = "selftest" ]; then
  run_selftest
  exit 0
fi

# S-2：新选项的用法检查（任何模式：互斥、"只能与 --townonly 同用"、取值范围），不过退出 2
validate_s2_usage || exit 2

if [ "$MODE" = "live" ]; then
  validate_live_guards || exit 2
else
  if [ -z "$MIN_CLEAR_SECONDS" ]; then
    MIN_CLEAR_SECONDS="0"
  fi
fi

# S-2：落定取值（数字规范化；--live 且没有 --townonly 时补强制项与缺省值；定下日志校验形态）
settle_s2_options

# --check-guards：护栏判定到此为止。通过就打印固定一行并退出 0；以下任何一步（env.sh、DNF_DIR、构建、播放器、凭据文件）一概不碰。
if [ "$GUARD_ONLY" = "1" ]; then
  if [ "$MODE" != "live" ]; then
    echo "--check-guards 必须与 --live 同用" >&2
    exit 2
  fi
  echo "DNF_E2E_GUARDS ok"
  exit 0
fi

. "$REPO_ROOT/tools/env.sh"

# 解析本地 DNF_DIR（含 Script.pvf），不打印路径内容以外的机密
if [ -z "${DNF_DIR:-}" ] && [ -f "$REPO_ROOT/local.env" ]; then
  DNF_DIR="$(python3 - "$REPO_ROOT/local.env" <<'PY'
import sys
for line in open(sys.argv[1], encoding="utf-8", errors="replace"):
    s = line.strip()
    if s.startswith("DNF_DIR="):
        v = s.split("=", 1)[1].strip().strip('"').strip("'")
        print(v)
        break
PY
)"
fi
if [ -z "${DNF_DIR:-}" ] || [ ! -f "$DNF_DIR/Script.pvf" ]; then
  echo "缺少有效的 DNF_DIR（需含 Script.pvf）" >&2
  exit 2
fi

# 复用 tools/unity-build-town.sh macos-dev（只调用，不 source、不复制）
APP_BUNDLE="$REPO_ROOT/unity/DnfUnity/Builds/macos/DnfTownDemo.app"
if [ "${DNF_SKIP_BUILD:-}" = "1" ] && [ -d "$APP_BUNDLE" ]; then
  echo "DNF_SKIP_BUILD=1: 复用已构建的 macos-dev 播放器"
else
  set +e
  bash "$REPO_ROOT/tools/unity-build-town.sh" macos-dev
  build_rc=$?
  set -e
  if [ "$build_rc" -eq 198 ]; then
    echo "Unity 授权过期（退出码 198），停止执行并报告集成者" >&2
    exit 198
  fi
  [ "$build_rc" -eq 0 ] || exit "$build_rc"
fi

APP_BIN="$(ls -d "$APP_BUNDLE"/Contents/MacOS/* 2>/dev/null | head -1 || true)"
[ -x "$APP_BIN" ] || { echo "找不到可执行播放器: $APP_BUNDLE" >&2; exit 2; }

mkdir -p "$REPO_ROOT/re"
E2E_LOG="$REPO_ROOT/re/unity-online-e2e-${MODE}-macos.log"
rm -f "$E2E_LOG"

EXPECT_RETRIES="$(python3 - "$SETTLE_SPEC" <<'PY'
import sys
parts = [p.strip().lower() for p in sys.argv[1].split(",") if p.strip()]
print(sum(1 for p in parts if p == "retry"))
PY
)"

TMP_DIR=""
FAKE_PID=""
cleanup() {
  if [ -n "$FAKE_PID" ] && kill -0 "$FAKE_PID" 2>/dev/null; then
    kill "$FAKE_PID" 2>/dev/null || true
    wait "$FAKE_PID" 2>/dev/null || true
  fi
  if [ -n "$TMP_DIR" ] && [ -d "$TMP_DIR" ]; then
    rm -rf "$TMP_DIR"
  fi
}
trap cleanup EXIT INT TERM

build_player_args
append_frame_log_arg

if [ "$MODE" = "dry" ]; then
  dotnet build "$REPO_ROOT/src/Dnf.NetFake/Dnf.NetFake.csproj" -c Release -nologo -v q -p:NuGetAudit=false >/dev/null
  TMP_DIR="$(mktemp -d)"
  READY_FILE="$TMP_DIR/ready.env"
  FAKE_LOG="$TMP_DIR/netfake.log"
  FAKE_ARGS=(
    "$REPO_ROOT/src/Dnf.NetFake/bin/Release/net10.0/dnf-netfake.dll"
    --ready-file "$READY_FILE"
    --write-dev-root "$TMP_DIR/devroot"
    --rooms "$FAKE_ROOMS"
    --monsters "$FAKE_MONSTERS"
  )
  if [ -n "$DUNGEON_ID" ]; then
    FAKE_ARGS+=(--dungeon-id "$DUNGEON_ID")
  fi
  dotnet "${FAKE_ARGS[@]}" >"$FAKE_LOG" 2>&1 &
  FAKE_PID="$!"

  # 条件轮询等待假服写好 ready 文件（上限 10 秒）
  ready_ok=0
  for _ in $(seq 1 100); do
    if [ -s "$READY_FILE" ]; then
      ready_ok=1
      break
    fi
    if ! kill -0 "$FAKE_PID" 2>/dev/null; then
      echo "dnf-netfake 启动即退出" >&2
      exit 1
    fi
    sleep 0.1
  done
  [ "$ready_ok" -eq 1 ] || { echo "等待 dnf-netfake 就绪超时" >&2; exit 1; }

  # 进程内读取端口，绝不写入日志或 stdout
  CHAN_PORT="$(grep '^channel_port=' "$READY_FILE" | cut -d= -f2)"
  DIR_PORT="$(grep '^dir_port=' "$READY_FILE" | cut -d= -f2)"
  [ -n "$CHAN_PORT" ] && [ -n "$DIR_PORT" ] || { echo "dnf-netfake ready 文件缺少端口字段" >&2; exit 1; }

  PLAYER_ARGS+=(-dnfnetroot "$TMP_DIR/devroot" -dnfnetport "$CHAN_PORT" -dnfdirport "$DIR_PORT")
else
  LIVE_ROOT="${NET_ROOT_LIVE:-$REPO_ROOT}"
  [ -f "$LIVE_ROOT/local.env" ] && [ -f "$LIVE_ROOT/local.secrets.env" ] \
    || { echo "--live 缺少本地开发配置根下的凭据文件" >&2; exit 2; }
  PLAYER_ARGS+=(-dnfnetroot "$LIVE_ROOT")
fi

START_TS="$(python3 -c 'import time; print(int(time.monotonic()*1000))')"
set +e
"$APP_BIN" "${PLAYER_ARGS[@]}"
PLAYER_RC=$?
set -e
END_TS="$(python3 -c 'import time; print(int(time.monotonic()*1000))')"
WALL_MS=$((END_TS - START_TS))

finish_player_run "$PLAYER_RC" "$WALL_MS" "$E2E_LOG" "$MAX_SECONDS" "$EXPECT_RETRIES" "$VALIDATE_SHAPE"
