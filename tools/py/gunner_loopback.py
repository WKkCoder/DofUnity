#!/usr/bin/env python3
"""神枪手窗口验证台(本地回环)的编排器。入口是 tools/play-gunner-loopback.sh。

一条命令做这几件事:
  1. 预检:读游戏数据会不会被 macOS 文件夹隐私挡住(挡住就退出码 67、什么也不启动);机器上没有别的
     DnfTownDemo / dnf-netprobe 进程(有就退出码 3,只看不杀);
  2. 用 `dotnet dnf.dll gunner-fixture` 从本机游戏数据里挑出枪手夹具(武器 + 技能栏 + 技能点),
     结果只写进临时目录里的参数文件,默认不打印;
  3. 启动回环假服 dnf-netfake(第一个角色 = 夹具),确认它的监听口都在回环地址上;
  4. 经 tools/play-online-mac.sh 启动开发播放器窗口(手动试玩,或无人值守定时截图);播放器退出(或超时、
     Ctrl+C)后,清掉自己启动的全部进程组与临时开发根,并核对没有残留。

硬护栏(任何一条不满足就不启动播放器):
  - 只连回环 + 自己的临时开发根:给启动器的命令里必须同时带 --netroot <临时开发根> --netport <端口>
    --dirport <端口>,缺一就拒绝(退出码 2)。不带 --netroot 时播放器会沿数据目录向上找本机的真实连接配置,
    所以这一条不能省;
  - 假服与播放器各占一个独立进程组,只按自己记下的进程组号结束,绝不按名字、绝不碰别人的进程;
  - 不读 local.secrets.env,不打印 local.env(只取其中 DNF_DIR 的值用来做读取预检);
  - 不向播放器传"角色闸门"类参数(-dnfonlineauto-maxlevel / -dnfonlineauto-requireslayer);
  - 按键时间表(--keys / --keys-preset,只在 --mode auto):先按宿主同一套规则校验(长度、项数、时刻范围、动作词白名单,
    出招指令键 z / buff / holdz 不收),通过才作为 -dnfonlineauto-keys 的值透传——紧跟在 -dnfonlineauto 后面、恰好一次、
    值是单独一个参数;这个参数在"禁止透传表"里,护栏只放行这一处经过校验的透传。校验不过只报类别、不回显内容;
    终端与摘要里只出现项数。

终端上只出现个数、枚举词和相对路径;夹具里真实的物品号、技能号不会被打印。
自测:tools/play-gunner-loopback.sh --selftest(实现在同目录的 gunner_loopback_selftest.py)。
"""
from __future__ import annotations

import argparse
import dataclasses
import math
import os
import re
import select
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path
from typing import Callable, Dict, Iterable, List, NamedTuple, Optional, Sequence, Tuple

REPO_ROOT = Path(__file__).resolve().parents[2]

EXIT_OK = 0
EXIT_FAIL = 1
EXIT_USAGE = 2
EXIT_PLAYER_RUNNING = 3
EXIT_DOCS_BLOCKED = 67
EXIT_INTERRUPTED = 130

LAUNCHER_REL = "tools/play-online-mac.sh"
NETFAKE_DLL_REL = "src/Dnf.NetFake/bin/Release/net10.0/dnf-netfake.dll"
CLI_DLL_REL = "src/Dnf.Cli/bin/Release/net10.0/dnf.dll"
NETFAKE_PROJ_REL = "src/Dnf.NetFake/Dnf.NetFake.csproj"
CLI_PROJ_REL = "src/Dnf.Cli/Dnf.Cli.csproj"
DEFAULT_APP_REL = "unity/DnfUnity/Builds/macos/DnfTownDemo.app"

PS_COLUMNS = "pid,ppid,pgid,state,etime,comm"
LSOF_PATH = "/usr/sbin/lsof"

# 机器上出现这些进程名就拒绝启动(同账号单会话;只看进程名,不看命令行,也绝不去结束它们)。
FORBIDDEN_PROCESS_NAMES = ("DnfTownDemo", "dnf-netprobe")
# 这些是"角色闸门"或会改写连接目标 / 数据目录的参数,本脚本绝不向播放器传。
FORBIDDEN_PASSTHRU = (
    "-dnfonlineauto-maxlevel",
    "-dnfonlineauto-requireslayer",
    "-dnfnetroot",
    "-dnfnetport",
    "-dnfdirport",
    "-dnfdir",
    "-dnfallowcharwrite",
    "-logFile",
    # 按键时间表:只有 --keys / --keys-preset 校验通过之后的那一处透传可以出现(check_launcher_argv 的 allowed_keys 例外),
    # 别的写法(带 = 的、重复的、值对不上的、没有校验过的)一律拒绝。
    "-dnfonlineauto-keys",
)
# 这些启动器选项会绕过启动器自己的保护或开放写操作,本脚本绝不传。
FORBIDDEN_LAUNCHER_OPTIONS = ("--force", "--charwrite", "--live")

MAX_UNATTENDED_SECONDS = 180
SHOTS_MAX_EVERY = 3600
SETTLE_WORDS = ("retry", "select", "town")
ALLOWED_FIXTURE_FLAGS = ("--job", "--level", "--equip", "--skill", "--sp")
MAX_SKILL_ENTRIES = 255

# 按键时间表(--keys / --keys-preset → 播放器的 -dnfonlineauto-keys)。校验规则是宿主那一份的逐条移植
# (OnlineAutoOptions.TryValidateKeyScript + CombatScript.Parse):长度、项数、时刻范围、动作词白名单,出招指令键不收。
KEYS_FLAG = "-dnfonlineauto-keys"
KEYS_MAX_LENGTH = 512  # 宿主算的是 UTF-16 单元数(string.Length)
KEYS_MAX_ITEMS = 64
KEYS_MAX_SECONDS = 3600
KEYS_ACTION_WORDS = (
    "left", "right", "up", "down", "attack", "jump", "a", "s", "d", "f", "g", "h", "none",
    "holda", "holds", "holdd", "holdf", "holdg", "holdh", "holdx",
)
KEYS_COMMAND_WORDS = ("z", "buff", "holdz")  # 出招指令的键:宿主在 Parse 之前先挡掉
# 校验不过时终端上只出现这几个类别词(宿主的 BadKeys 同样不回显文本)。
KEYS_REASON_BLANK = "是空的或只有空白"
KEYS_REASON_LONG = "太长(超过 %d 个字符)" % KEYS_MAX_LENGTH
KEYS_REASON_COMMAND = "含出招指令的键(z、buff、holdz 不收)"
KEYS_REASON_FORMAT = "格式不对(每一项要写成 秒:动作,恰好一个冒号,秒是十进制数)"
KEYS_REASON_WORD = "含不认识的动作词"
KEYS_REASON_ITEMS = "项数不在 1..%d 之内" % KEYS_MAX_ITEMS
KEYS_REASON_RANGE = "时刻不在 0..%d 秒之内(或不是有限的数)" % KEYS_MAX_SECONDS
# .NET 的 char.IsWhiteSpace 认的字符(string.IsNullOrWhiteSpace 用它);注意没有 U+001C..U+001F,Python 的 str.isspace 却认。
_NET_WHITESPACE = frozenset(
    "\t\n\v\f\r \x85\xa0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000")
# double.TryParse(NumberStyles.Float, InvariantCulture) 认的十进制写法:前后可以有 \t\n\v\f\r 与空格,可带正负号、小数点、指数;
# 只认 ASCII 数字。Python 的 float() 宽松得多(下划线、全角数字、各种空白),所以必须先过这个正则再交给 float()。
_KEYS_BLANKS = " \t\n\v\f\r"
_KEYS_NUMBER_RE = re.compile(r"[ \t\n\v\f\r]*[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?[ \t\n\v\f\r]*")


class KeyPreset(NamedTuple):
    """按键时间表预设:batch = 要求的技能栏批次(None = 不限);text = 时间表(时间用机器人自己的心跳钟:进房间第一个心跳 = 0 秒)。"""

    batch: Optional[int]
    text: str
    what: str


# 预设的时刻:机器人的心跳钟从"副本场景真正开始"算(进房间的回执在加载画面时就写了,第一个心跳大约在回执之后 4 秒),
# 第一项之前机器人自己打,最后一项之后机器人又接着打。空中开火要"先跳(一次性的边沿),再把攻击键按住(攻击+holdx)":
# 空中序列过了第一发之后要靠攻击键的"按住"才继续,只给攻击边沿会停在第一发。
# 起跳键只在主角站着、走着、跑着(闲着)的那一个心跳里被认:施法、地面连发链、受击、倒地、起跳与落地的过程里按跳,
# 边沿被吃掉、不会补发(实跑 R2 的 10.2 秒、R3 的 12.0 秒两处尾部起跳都是这样没跳成:怪已贴身、主角正在受击)。
# 所以 buffs 预设把起跳排在最后一次施法之后、怪贴身之前,起跳与攻击的边沿各留一个冗余拍。
KEYS_PRESETS: Dict[str, KeyPreset] = {
    "jump-shot": KeyPreset(
        None,
        "0.3:none,0.6:jump,0.9:attack+holdx,2.9:none,5:jump,5.3:attack+holdx,7.3:none",
        "站定,跳起来在空中开火(两轮,每轮落地后接地面连发)"),
    "buffs-1": KeyPreset(
        1,
        "0.4:none,0.6:a,1.8:s,3:d,4.2:f,5.4:g,6.6:jump,6.75:jump,6.9:attack+holdx,7.2:attack+holdx,9.2:none",
        "批次 1 的主行 A S D F G 各按一次(间隔 1.2 秒留够施法动作;H 夹具主角的蓝不够、放不出,不按),紧接着在怪贴身之前起跳、空中开火(起跳与攻击的边沿各留一个冗余拍),落地后接地面连发"),
    "buffs-2": KeyPreset(
        2,
        "0.4:none,0.6:a,1.8:s,3:d,4.2:f,5.4:g,6.6:jump,6.75:jump,6.9:attack+holdx,7.2:attack+holdx,9.2:none",
        "批次 2 的主行 A S D F G 各按一次(间隔 1.2 秒留够施法动作;H 夹具主角的蓝不够、放不出,不按),紧接着在怪贴身之前起跳、空中开火(起跳与攻击的边沿各留一个冗余拍),落地后接地面连发"),
    "aim": KeyPreset(
        None,
        "0.3:none,0.5:attack+holdx,10:none",
        "站定不动,按住攻击键(看自动瞄准与命中)"),
}


def _net_blank(text: str) -> bool:
    """string.IsNullOrWhiteSpace:空串或每个字符都是 .NET 认的空白。"""
    return all(ch in _NET_WHITESPACE for ch in text)


def _utf16_length(text: str) -> int:
    """string.Length(UTF-16 单元数);孤立代理项也照数。"""
    return len(text.encode("utf-16-le", "surrogatepass")) // 2


def validate_keys(text: str) -> Tuple[int, str]:
    """按宿主的规则校验按键时间表,返回 (项数, 原因类别词);通过时原因是空串。**绝不回显文本。**

    顺序与宿主一样:空白 → 长度 → 先挡出招指令的键(按第一个冒号之后的 + 拆词,在 Parse 之前) → 逐项 Parse(恰好一个冒号、
    时刻是十进制数、每个动作词都在白名单里;空项 ",," 被丢掉,只有空白的项不丢) → 项数 1..64 → 时刻都有限且在 0..3600 秒内。
    宿主把 NaN / 无穷大归在"越界"、这里因为它们不是十进制写法归在"格式"——都是拒绝,只是类别词不同。"""
    if _net_blank(text):
        return 0, KEYS_REASON_BLANK
    if _utf16_length(text) > KEYS_MAX_LENGTH:
        return 0, KEYS_REASON_LONG
    items = [part for part in text.split(",") if part != ""]
    for item in items:
        colon = item.find(":")
        if colon < 0:
            continue  # 格式不对,交给下面的逐项解析去拒
        if any(word in KEYS_COMMAND_WORDS for word in item[colon + 1:].split("+")):
            return 0, KEYS_REASON_COMMAND
    seconds: List[float] = []
    for item in items:
        parts = item.split(":")
        if len(parts) != 2 or not _KEYS_NUMBER_RE.fullmatch(parts[0]):
            return 0, KEYS_REASON_FORMAT
        if any(word not in KEYS_ACTION_WORDS for word in parts[1].split("+")):
            return 0, KEYS_REASON_WORD
        seconds.append(float(parts[0].strip(_KEYS_BLANKS)))
    if len(seconds) < 1 or len(seconds) > KEYS_MAX_ITEMS:
        return 0, KEYS_REASON_ITEMS
    if not all(math.isfinite(s) for s in seconds) or not (min(seconds) * 1000.0 >= 0.0) \
            or not (max(seconds) * 1000.0 <= KEYS_MAX_SECONDS * 1000.0):
        return 0, KEYS_REASON_RANGE
    return len(seconds), ""


# 清理时每个进程组先 SIGTERM,等这么久再 SIGKILL。
GRACE_SERVER_SECONDS = 6.0
GRACE_PLAYER_SECONDS = 12.0

USAGE_TEXT = """\
用法: tools/play-gunner-loopback.sh [选项]

本地回环"神枪手窗口验证台":一条命令起假服(第一个角色是枪手夹具)和开发播放器窗口。
只连回环、只用自己的临时开发根,不连真服、不碰任何真实凭据;结束时清掉自己启动的进程与临时目录。

模式:
  --mode manual|auto      manual(默认)= 你在窗口里自己玩;auto = 无人值守,定时截图,到点自动退出
  --dry-run               只做检查并打印命令形状,什么都不启动
  --selftest              离线自测(不启动播放器、不读游戏数据);只能单独使用
夹具与假服:
  --job 2|5               职业:2 枪手(默认)、5 女枪手
  --level N               英雄等级 1..85(默认由数据决定,不低于 85)
  --gun K                 挑哪一种枪(默认 0)
  --batch 1|2             技能栏批次(默认 1)
  --rooms N               副本房间数 1..8(默认 1;2 以上与宿主的迷宫规划不兼容,已知旧问题)
  --monsters N            每房怪数 1..16(默认 10)
播放器:
  --app PATH              播放器 .app(默认仓库里的构建位置)
  --window WxH            窗口大小(默认 960x720)
  --shots-every N         定时截图间隔秒数 1..3600(auto 默认 2;manual 默认不定时,只有 F10 / Ctrl+Shift+O)
  --damage / --no-damage  伤害系统:默认开(--damage 是显式写法)。--no-damage 会让枪手退化成赤手占位,没有技能栏
  --hud                   打开播放器的 HUD
  --serverui              (manual)选服务器 / 频道用真界面;默认占位自动通过
  --save-dir DIR          结束后把截图、播放器日志、假服日志与摘要存进这个新目录
无人值守(只在 --mode auto):
  --quit-after S          整体时长上限秒数 1..180(默认 100)
  --run-cap S             单次副本时长上限秒数 1..180(默认 90)
  --kill-limit N          击杀数上限 1..9999
  --start-room-only       只清起始房
  --settle LIST           结算后的动作,retry / select / town 的逗号列表(默认 retry,town)
  --keys "T:动作,…"       按键时间表(透传 -dnfonlineauto-keys):每项 秒:动作,用逗号隔开,动作用 + 连接,
                          例如 4:none,4.2:jump,4.4:attack,7:none。时间用机器人自己的心跳钟(进房间第一个心跳 = 0 秒);
                          第一项到最后一项之间主角完全听时间表的,窗口之外机器人照常打。动作词:left right up down
                          attack jump a s d f g h none holda..holdh holdx;最多 64 项、文本 ≤ 512 字符、时刻 0..3600
                          秒;出招指令的键 z / buff / holdz 不收。校验不过只说类别、不回显内容;终端与摘要只出现项数。
                          播放器是旧快照时会悄悄忽略它,所以摘要里要看"回执"那一行
  --keys-preset NAME      按键时间表预设(与 --keys 二选一):jump-shot(站定、跳起来空中开火)、buffs-1 / buffs-2
                          (技能栏主行 A S D F G 五个键各按一次,紧接着起跳、空中开火,落地后接地面连发;必须分别配 --batch 1 / --batch 2)、
                          aim(站定不动、按住攻击)
  --town-only             只进城、不进副本(看城里的枪手外观、底栏、扩展技能行)
  --town-sec S            只进城时停留秒数 0..300(默认 30)
构建与等待:
  --no-build              不构建假服与 CLI(产物必须已存在)
  --ready-timeout S       等假服就绪的秒数 5..600(默认 90)
退出码: 0 正常;1 运行失败;2 用法错误或护栏拒绝;3 机器上已有 DnfTownDemo / dnf-netprobe;
        67 读游戏数据会被 macOS 隐私挡住;130 被中断
"""


class UsageError(Exception):
    """命令行写错了(退出码 2)。"""


class RunError(Exception):
    """运行中途的失败;带退出码。"""

    def __init__(self, message: str, code: int = EXIT_FAIL):
        super().__init__(message)
        self.code = code


class Interrupted(Exception):
    """收到终止信号(SIGTERM / SIGHUP);按 Ctrl+C 同样处理。"""


# --------------------------------------------------------------------------- 选项


@dataclasses.dataclass
class Config:
    mode: str = "manual"
    job: int = 2
    level: int = 0  # 0 = 让数据决定(技能全部解锁所需的最低等级与 85 里较大的那个)
    gun: int = 0
    batch: int = 1
    rooms: int = 1
    monsters: int = 10
    town_only: bool = False
    town_sec: int = 30
    damage: bool = True
    window: str = "960x720"
    shots_every: int = 0  # 0 = 没给(手动模式只靠 F10 / Ctrl+Shift+O)
    quit_after: int = 100
    run_cap: int = 90
    kill_limit: int = 0
    start_room_only: bool = False
    settle: str = "retry,town"
    keys: str = ""  # 校验通过的按键时间表文本(--keys 原文,或预设的文本);"" = 没给。只在内存里,终端与摘要都不打印它
    keys_items: int = 0  # 它的项数(终端上唯一出现的信息)
    keys_preset: str = ""  # 用的是哪个预设(--keys 自己写的是 "")
    hud: bool = False
    serverui: bool = False
    app: str = ""
    no_build: bool = False
    ready_timeout: int = 90
    save_dir: str = ""
    dry_run: bool = False


class _Parser(argparse.ArgumentParser):
    def error(self, message):  # 不让 argparse 自己 exit,统一走 UsageError
        raise UsageError(message)


_VALUE_OPTS = (
    "--mode", "--job", "--level", "--gun", "--batch", "--rooms", "--monsters", "--window", "--shots-every",
    "--quit-after", "--run-cap", "--kill-limit", "--settle", "--town-sec", "--app", "--ready-timeout", "--save-dir",
    "--keys", "--keys-preset",
)
_FLAG_OPTS = (
    "--town-only", "--damage", "--no-damage", "--start-room-only", "--hud", "--serverui", "--no-build", "--dry-run",
)


def _build_parser() -> argparse.ArgumentParser:
    p = _Parser(add_help=False, allow_abbrev=False, prog="play-gunner-loopback.sh")
    for name in _VALUE_OPTS:
        p.add_argument(name, dest=name[2:].replace("-", "_"), default=None, metavar="X")
    for name in _FLAG_OPTS:
        p.add_argument(name, dest=name[2:].replace("-", "_"), action="store_true", default=False)
    return p


_WHOLE_RE = re.compile(r"[0-9]{1,6}")
_WINDOW_RE = re.compile(r"([0-9]{3,5})x([0-9]{3,5})")


def parse_cli(argv: Sequence[str]) -> Config:
    """命令行 → Config;写错抛 UsageError(每个问题一行)。-h / --selftest 不在这里处理。"""
    ns = _build_parser().parse_args(list(argv))
    errors: List[str] = []
    given = set()

    def num(name: str, lo: int, hi: int, label: str) -> Optional[int]:
        raw = getattr(ns, name)
        if raw is None:
            return None
        given.add(name)
        if not _WHOLE_RE.fullmatch(raw) or not (lo <= int(raw) <= hi):
            errors.append("--%s 要写成 %d 到 %d 的整数(%s)" % (name.replace("_", "-"), lo, hi, label))
            return None
        return int(raw)

    cfg = Config()
    if ns.mode is not None:
        given.add("mode")
        if ns.mode not in ("manual", "auto"):
            errors.append("--mode 只能是 manual 或 auto")
        else:
            cfg.mode = ns.mode

    job = num("job", 0, 99, "职业")
    if job is not None:
        if job not in (2, 5):
            errors.append("--job 只能是 2(枪手)或 5(女枪手)")
        else:
            cfg.job = job
    cfg.level = num("level", 1, 85, "英雄等级") or 0
    gun = num("gun", 0, 99, "枪种类")
    cfg.gun = gun if gun is not None else 0
    batch = num("batch", 1, 2, "技能栏批次")
    cfg.batch = batch if batch is not None else 1
    rooms = num("rooms", 1, 8, "房间数")
    cfg.rooms = rooms if rooms is not None else 1
    monsters = num("monsters", 1, 16, "每房怪数")
    cfg.monsters = monsters if monsters is not None else 10
    cfg.shots_every = num("shots_every", 1, SHOTS_MAX_EVERY, "定时截图间隔秒数") or 0
    quit_after = num("quit_after", 1, MAX_UNATTENDED_SECONDS, "无人值守时长上限秒数")
    run_cap = num("run_cap", 1, MAX_UNATTENDED_SECONDS, "单次副本时长上限秒数")
    kill_limit = num("kill_limit", 1, 9999, "击杀数上限")
    town_sec = num("town_sec", 0, 300, "进城后停留秒数")
    ready_timeout = num("ready_timeout", 5, 600, "等假服就绪的秒数")
    cfg.ready_timeout = ready_timeout if ready_timeout is not None else 90

    if ns.window is not None:
        given.add("window")
        m = _WINDOW_RE.fullmatch(ns.window)
        if not m or not (320 <= int(m.group(1)) <= 7680) or not (240 <= int(m.group(2)) <= 4320):
            errors.append("--window 要写成 宽x高(例如 960x720;宽 320..7680、高 240..4320)")
        else:
            cfg.window = ns.window
    if ns.settle is not None:
        given.add("settle")
        parts = [x.strip().lower() for x in ns.settle.split(",")]
        if any(x not in SETTLE_WORDS for x in parts):
            errors.append("--settle 只能是 retry、select、town 的逗号列表")
        else:
            cfg.settle = ",".join(parts)
    if ns.keys is not None:
        given.add("keys")
    if ns.keys_preset is not None:
        given.add("keys_preset")
    if ns.keys is not None and ns.keys_preset is not None:
        errors.append("--keys 与 --keys-preset 不能同用(二选一)")
    elif ns.keys is not None:
        items, reason = validate_keys(ns.keys)
        if reason:
            errors.append("--keys 的时间表不合格:%s(为免回显,这里不打印它的内容)" % reason)
        else:
            cfg.keys, cfg.keys_items = ns.keys, items
    elif ns.keys_preset is not None:
        preset = KEYS_PRESETS.get(ns.keys_preset)
        if preset is None:
            errors.append("--keys-preset 只能是 %s" % "、".join(sorted(KEYS_PRESETS)))
        elif preset.batch is not None and preset.batch != cfg.batch:
            errors.append("--keys-preset %s 要和 --batch %d 一起用(技能栏批次对不上,主行的键就不是预设设想的技能)" % (ns.keys_preset, preset.batch))
        else:
            items, reason = validate_keys(preset.text)
            if reason:
                errors.append("--keys-preset %s 的时间表没通过校验(预设表写错了):%s" % (ns.keys_preset, reason))
            else:
                cfg.keys, cfg.keys_items, cfg.keys_preset = preset.text, items, ns.keys_preset
    if ns.app is not None:
        given.add("app")
        if not ns.app.strip():
            errors.append("--app 不能为空")
        cfg.app = ns.app
    if ns.save_dir is not None:
        given.add("save_dir")
        if not ns.save_dir.strip():
            errors.append("--save-dir 不能为空")
        cfg.save_dir = ns.save_dir

    for flag in ("town_only", "damage", "no_damage", "start_room_only", "hud", "serverui", "no_build", "dry_run"):
        if getattr(ns, flag):
            given.add(flag)
    if ns.damage and ns.no_damage:
        errors.append("--damage 与 --no-damage 不能同用")
    cfg.damage = not ns.no_damage
    cfg.town_only = ns.town_only
    cfg.start_room_only = ns.start_room_only
    cfg.hud = ns.hud
    cfg.serverui = ns.serverui
    cfg.no_build = ns.no_build
    cfg.dry_run = ns.dry_run

    auto_only = ("quit_after", "run_cap", "kill_limit", "start_room_only", "settle", "town_only", "town_sec", "keys", "keys_preset")
    if cfg.mode == "manual":
        bad = [n.replace("_", "-") for n in auto_only if n in given]
        if bad:
            errors.append("手动模式(manual)下没有这些选项:--" + "、--".join(bad) + "(要用请加 --mode auto)")
    else:
        if cfg.serverui:
            errors.append("--serverui 只用于手动模式(无人值守没人点界面)")
        if cfg.shots_every == 0:
            cfg.shots_every = 2
        if quit_after is not None:
            cfg.quit_after = quit_after
        if run_cap is not None:
            cfg.run_cap = run_cap
        if kill_limit is not None:
            cfg.kill_limit = kill_limit
        if town_sec is not None:
            cfg.town_sec = town_sec
        if cfg.town_only:
            clash = [n.replace("_", "-") for n in ("run_cap", "kill_limit", "start_room_only", "settle", "keys", "keys_preset") if n in given]
            if clash:
                errors.append("--town-only 不进副本,不能和 --" + "、--".join(clash) + " 同用")
        elif "town_sec" in given:
            errors.append("--town-sec 只在 --town-only 时有意义")
    if errors:
        raise UsageError("\n".join(errors))
    return cfg


def player_passthru(cfg: Config) -> List[str]:
    """给播放器的透传参数(接在启动器的 -- 后面)。不含连接目标、数据目录、角色闸门这类参数。"""
    a: List[str] = []
    if cfg.mode == "auto":
        a += ["-dnfonlineauto"]
        if cfg.keys:
            a += [KEYS_FLAG, cfg.keys]  # 紧跟在 -dnfonlineauto 后面,恰好一次,值是单独一个参数
        a += ["-dnfonlineauto-char", "0", "-dnfonlineauto-settle", cfg.settle]
        if cfg.town_only:
            a += ["-dnfonlineauto-townonly", "-dnfonlineauto-townsec", str(cfg.town_sec)]
        else:
            a += ["-dnfonlinemaxdungeonseconds", str(cfg.run_cap)]
            if cfg.kill_limit:
                a += ["-dnfonlineauto-killlimit", str(cfg.kill_limit)]
            if cfg.start_room_only:
                a += ["-dnfonlineauto-startroomonly"]
        a += ["-dnfquitafter", str(cfg.quit_after)]
    if not cfg.damage:
        a += ["-dnfnodamage"]
    return a


def launcher_argv(cfg: Config, repo: Path, devroot: str, netport: int, dirport: int, app: str) -> List[str]:
    """tools/play-online-mac.sh 的完整命令。--netroot / --netport / --dirport 永远在里面。"""
    argv = ["bash", str(repo / LAUNCHER_REL)]
    if app:
        argv += ["--app", app]
    argv += ["--netroot", devroot, "--netport", str(netport), "--dirport", str(dirport), "--window", cfg.window]
    if not cfg.serverui:
        argv += ["--no-serverui"]
    if cfg.mode == "auto":
        argv += ["--shots-every", str(cfg.shots_every)]
    else:
        argv += ["--shots"]
        if cfg.shots_every:
            argv += ["--shots-every", str(cfg.shots_every)]
    if cfg.hud:
        argv += ["--hud"]
    passthru = player_passthru(cfg)
    if passthru:
        argv += ["--"] + passthru
    return argv


# --------------------------------------------------------------------------- 护栏:启动器命令自检


def _norm(path: str) -> str:
    return os.path.realpath(os.path.expanduser(path))


def _inside(child: str, parent: str) -> bool:
    c, p = _norm(child), _norm(parent)
    return c != p and (c + os.sep).startswith(p + os.sep)


def keys_exemption(tokens: Sequence[str], allowed_keys: Optional[str]) -> frozenset:
    """按键时间表那一处透传的放行位置(token 下标的集合;空 = 不放行)。放行要同时满足:调用方给了 allowed_keys 且它自己
    重新通得过 validate_keys;命令里有 `--` 分隔,KEYS_FLAG 在 `--` 之后恰好出现一次(不管是单独写还是带 = 写,出现几次都算数),
    就写成单独的一个 token、紧跟在 -dnfonlineauto 后面,下一个 token 恰好就是 allowed_keys。任何一条不满足都是空集,
    于是 check_launcher_argv 照"禁止透传表"拒绝。"""
    if allowed_keys is None or validate_keys(allowed_keys)[1] or "--" not in tokens:
        return frozenset()
    after = tokens.index("--") + 1
    flags = [i for i, t in enumerate(tokens) if t == KEYS_FLAG or t.startswith(KEYS_FLAG + "=")]
    if len(flags) != 1:
        return frozenset()
    i = flags[0]
    if i < after or tokens[i] != KEYS_FLAG or i + 1 >= len(tokens) or tokens[i + 1] != allowed_keys:
        return frozenset()
    if tokens[i - 1] != "-dnfonlineauto":
        return frozenset()
    return frozenset({i})


def check_launcher_argv(
    argv: Sequence[str], devroot: str, netport: int, dirport: int, repo: Path, tmp_base: Optional[str] = None,
    allowed_keys: Optional[str] = None,
) -> List[str]:
    """启动播放器之前的自检:返回违规说明,空表 = 合格。

    1. 命令必须是 `bash <本仓库>/tools/play-online-mac.sh ...`;
    2. 必须各有且只有一个 --netroot / --netport / --dirport,且值就是我们自己的临时开发根与假服的两个回环端口;
    3. 临时开发根必须是已存在的目录,位于系统临时目录之内,不能是仓库根、仓库的上级或仓库里的目录;
    4. 不得出现 --force / --charwrite / --live;命令里任何位置都不得出现角色闸门与会改写连接目标的播放器参数;
    5. -dnfonlineauto-keys 也在禁止表里:只有 allowed_keys 指明的那一处(见 keys_exemption)放行。"""
    problems: List[str] = []
    tokens = list(argv)
    if len(tokens) < 2 or tokens[0] != "bash" or os.path.realpath(tokens[1]) != os.path.realpath(str(repo / LAUNCHER_REL)):
        problems.append("命令不是 bash tools/play-online-mac.sh")
    head = tokens[:tokens.index("--")] if "--" in tokens else tokens

    def single_value(option: str) -> Optional[str]:
        idx = [i for i, t in enumerate(head) if t == option]
        if len(idx) != 1:
            problems.append("%s 出现了 %d 次(必须恰好 1 次)" % (option, len(idx)))
            return None
        i = idx[0]
        if i + 1 >= len(head) or head[i + 1].startswith("--"):
            problems.append("%s 后面没有值" % option)
            return None
        return head[i + 1]

    root_value = single_value("--netroot")
    if root_value is not None and _norm(root_value) != _norm(devroot):
        problems.append("--netroot 不是本次的临时开发根")
    port_value = single_value("--netport")
    if port_value is not None and port_value != str(netport):
        problems.append("--netport 不是假服的频道回环端口")
    dir_value = single_value("--dirport")
    if dir_value is not None and dir_value != str(dirport):
        problems.append("--dirport 不是假服的目录回环端口")
    for port, name in ((netport, "频道"), (dirport, "目录")):
        if not isinstance(port, int) or not (1 <= port <= 65535):
            problems.append("%s端口不在 1..65535" % name)

    if not os.path.isdir(devroot):
        problems.append("临时开发根不是已存在的目录")
    else:
        base = tmp_base if tmp_base is not None else tempfile.gettempdir()
        if not _inside(devroot, base):
            problems.append("临时开发根不在系统临时目录之内")
        if _norm(devroot) == _norm(str(repo)) or _inside(str(repo), devroot) or _inside(devroot, str(repo)):
            problems.append("临时开发根不能是仓库根、仓库的上级或仓库里的目录")

    for t in head:
        if t in FORBIDDEN_LAUNCHER_OPTIONS:
            problems.append("命令里有被禁止的启动器选项 %s" % t)
    exempt = keys_exemption(tokens, allowed_keys)
    for i, t in enumerate(tokens[2:], 2):
        if i in exempt:
            continue
        for bad in FORBIDDEN_PASSTHRU:  # 不管出现在 -- 之前还是之后,这些播放器参数都不许出现
            if t == bad or t.startswith(bad + "="):
                problems.append("命令里有被禁止的播放器参数 %s" % bad)
    return problems


def guarded_launch(
    argv: Sequence[str],
    devroot: str,
    netport: int,
    dirport: int,
    repo: Path,
    spawn_fn: Callable[[Sequence[str]], object],
    tmp_base: Optional[str] = None,
    allowed_keys: Optional[str] = None,
):
    """护栏自检通过才调用 spawn_fn 启动播放器;不合格抛 RunError(退出码 2),spawn_fn 一次都不会被调用。"""
    violations = check_launcher_argv(argv, devroot, netport, dirport, repo, tmp_base, allowed_keys)
    if violations:
        raise RunError("护栏自检不合格,没有启动播放器:" + ";".join(violations), EXIT_USAGE)
    return spawn_fn(argv)


# --------------------------------------------------------------------------- 进程表与进程组


class Proc(NamedTuple):
    pid: int
    ppid: int
    pgid: int
    state: str
    etime: str
    comm: str


def parse_ps(text: str) -> List[Proc]:
    """解析 `ps -Ao pid,ppid,pgid,state,etime,comm` 的输出(只有这六列,没有命令行)。"""
    procs: List[Proc] = []
    for line in text.splitlines():
        parts = line.split(None, 5)
        if len(parts) < 6 or not parts[0].isdigit() or not parts[1].isdigit() or not parts[2].isdigit():
            continue
        procs.append(Proc(int(parts[0]), int(parts[1]), int(parts[2]), parts[3], parts[4], parts[5].strip()))
    return procs


def run_capture(
    argv: Sequence[str],
    timeout: float,
    input_text: Optional[str] = None,
    env: Optional[Dict[str, str]] = None,
    cwd: Optional[str] = None,
    merge_stderr: bool = False,
) -> Tuple[int, str]:
    """在独立进程组里跑一个会结束的外部命令。超时或被中断时按组 SIGKILL(不依赖 subprocess.run 只杀直接子进程)。"""
    proc = subprocess.Popen(
        list(argv),
        stdin=subprocess.PIPE if input_text is not None else subprocess.DEVNULL,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT if merge_stderr else subprocess.DEVNULL,
        text=True,
        errors="replace",
        start_new_session=True,
        env=env,
        cwd=cwd,
    )
    try:
        out, _ = proc.communicate(input=input_text, timeout=timeout)
    except BaseException:
        try:
            os.killpg(proc.pid, signal.SIGKILL)  # 领头进程还没被回收,组号不会被别人占用
        except (ProcessLookupError, PermissionError):
            pass
        try:
            proc.communicate(timeout=10)
        except Exception:
            pass
        raise
    return proc.returncode, out or ""


def ps_snapshot() -> List[Proc]:
    rc, out = run_capture(["ps", "-Ao", PS_COLUMNS], timeout=60)
    if rc != 0:
        raise RunError("ps 没能给出进程表")
    return parse_ps(out)


def _is_zombie(p: Proc) -> bool:
    return p.state.startswith("Z")


def find_forbidden(procs: Iterable[Proc], names: Sequence[str] = FORBIDDEN_PROCESS_NAMES) -> List[Proc]:
    """进程名(去掉路径后整个相等)命中的未退出进程;名字只是相似的不算,僵尸不算。"""
    return [p for p in procs if not _is_zombie(p) and p.comm.rsplit("/", 1)[-1] in names]


class Child:
    """自己启动的一个进程组(领头进程 pid == 组号 pgid)。"""

    def __init__(self, label: str, popen: "subprocess.Popen"):
        self.label = label
        self.popen = popen
        self.pid = popen.pid
        self.pgid = popen.pid


def spawn(
    label: str,
    argv: Sequence[str],
    cwd: Optional[str] = None,
    env: Optional[Dict[str, str]] = None,
    stdout=None,
) -> Child:
    popen = subprocess.Popen(
        list(argv),
        stdin=subprocess.DEVNULL,
        stdout=stdout if stdout is not None else subprocess.DEVNULL,
        stderr=subprocess.STDOUT,
        start_new_session=True,
        cwd=cwd,
        env=env,
    )
    return Child(label, popen)


def members_of(pgid: int, procs: Iterable[Proc]) -> List[Proc]:
    return [p for p in procs if p.pgid == pgid and not _is_zombie(p)]


def leader_exited(child: Child, procs: Iterable[Proc]) -> bool:
    """领头进程已退出(僵尸或不在表里)。不用 Popen.poll():那会回收领头进程,让组号有机会被别人占用。"""
    for p in procs:
        if p.pid == child.pid:
            return _is_zombie(p)
    return True


def kill_group(
    child: Child,
    snapshot_fn: Callable[[], List[Proc]] = ps_snapshot,
    grace: float = GRACE_SERVER_SECONDS,
    sleep: Callable[[float], None] = time.sleep,
    now: Callable[[], float] = time.monotonic,
    killpg: Callable[[int, int], None] = os.killpg,
    kill_wait: float = 10.0,
) -> bool:
    """结束自己记下的进程组:组里还有活成员才发 SIGTERM,等 grace 秒,还有就 SIGKILL(再等 kill_wait 秒),最后核对一遍。

    绝不按名字;组号取自 spawn 时记下的值,不是按名字或命令行查出来的。返回 True = 确认组里已经没有活成员。"""

    def alive() -> bool:
        return bool(members_of(child.pgid, snapshot_fn()))

    def send(sig: int) -> None:
        try:
            killpg(child.pgid, sig)
        except (ProcessLookupError, PermissionError):
            pass

    if not alive():
        return True
    send(signal.SIGTERM)
    deadline = now() + grace
    while now() < deadline:
        if not alive():
            return True
        sleep(0.3)
    if alive():
        send(signal.SIGKILL)
        deadline = now() + kill_wait
        while now() < deadline:
            if not alive():
                return True
            sleep(0.3)
    return not alive()


def scrub_env(environ: Dict[str, str]) -> Dict[str, str]:
    """给假服与播放器的环境:去掉名字里带 KEY / TOKEN / SECRET / PASSW / AUTH / CREDENTIAL 的变量,
    以及 CURSOR_ 与 T3_ 开头的变量(它们对本地回环没有用处,也不该被带进去)。"""
    bad = re.compile(r"(KEY|TOKEN|SECRET|PASSW|AUTH|CREDENTIAL)", re.IGNORECASE)
    env = {k: v for k, v in environ.items() if not bad.search(k) and not k.startswith(("CURSOR_", "T3_"))}
    env.setdefault("DOTNET_CLI_TELEMETRY_OPTOUT", "1")
    env.setdefault("DOTNET_NOLOGO", "1")
    return env


class _SignalsIgnored:
    """清理期间忽略 SIGINT / SIGTERM / SIGHUP:清理不能被第二次 Ctrl+C 打断。"""

    SIGS = (signal.SIGINT, signal.SIGTERM, signal.SIGHUP)

    def __enter__(self):
        self.saved = {}
        for s in self.SIGS:
            try:
                self.saved[s] = signal.signal(s, signal.SIG_IGN)
            except ValueError:  # 不在主线程
                pass
        return self

    def __exit__(self, *exc):
        for s, h in self.saved.items():
            try:
                signal.signal(s, h)
            except ValueError:
                pass
        return False


class Session:
    """记录自己启动的进程组和临时目录;cleanup() 幂等,返回没清干净的问题(空表 = 干净)。"""

    def __init__(self, snapshot_fn: Callable[[], List[Proc]] = ps_snapshot):
        self.snapshot_fn = snapshot_fn
        self.children: List[Child] = []
        self.grace: Dict[int, float] = {}
        self.kill_wait = 10.0
        self.tmp: Optional[str] = None

    def track(self, child: Child, grace: float = GRACE_SERVER_SECONDS) -> Child:
        self.children.append(child)
        self.grace[child.pgid] = grace
        if self.tmp is not None:
            self._write_groups()
        return child

    def _write_groups(self) -> None:
        """把进程组号写进临时目录里的 groups.txt:万一编排器被 SIGKILL,人可以按组号收拾(kill -KILL -<组号>)。"""
        try:
            with open(os.path.join(self.tmp, "groups.txt"), "w", encoding="utf-8") as fh:
                for c in self.children:
                    fh.write("%s %d\n" % (c.label, c.pgid))
        except OSError:
            pass

    def make_tmp(self) -> str:
        self.tmp = os.path.realpath(tempfile.mkdtemp(prefix="dnf-gloop-"))
        os.chmod(self.tmp, 0o700)
        return self.tmp

    def cleanup(self) -> List[str]:
        problems: List[str] = []
        with _SignalsIgnored():
            for child in reversed(self.children):  # 先播放器、后假服
                clean = False
                try:
                    clean = kill_group(
                        child, self.snapshot_fn, grace=self.grace.get(child.pgid, GRACE_SERVER_SECONDS),
                        kill_wait=self.kill_wait)
                except Exception as exc:  # ps 失败等
                    problems.append("%s进程组 %d:清理时出错(%s)" % (child.label, child.pgid, type(exc).__name__))
                try:
                    child.popen.wait(timeout=15)
                except Exception:
                    pass
                if not clean:
                    problems.append("%s进程组 %d 没有清干净" % (child.label, child.pgid))
            if self.children:  # 最后再对一遍进程表
                try:
                    snap = self.snapshot_fn()
                    for child in self.children:
                        left = [p.pid for p in members_of(child.pgid, snap)]
                        if left:
                            problems.append("%s进程组 %d 还有成员 %s" % (child.label, child.pgid, left))
                except Exception:
                    problems.append("没能核对进程残留")
            self.children = []
            if self.tmp is not None:
                try:
                    shutil.rmtree(self.tmp)
                except OSError as exc:
                    problems.append("临时目录没删掉(%s)" % type(exc).__name__)
                if os.path.exists(self.tmp):
                    problems.append("临时目录仍然存在")
                else:
                    self.tmp = None
        return problems


# --------------------------------------------------------------------------- 预检


def read_dnf_dir(local_env: Path) -> Optional[str]:
    """只取 local.env 里 DNF_DIR 的值(不打印、不导出整个文件);支持引号与 ~ / $HOME。"""
    try:
        text = local_env.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return None
    for line in text.splitlines():
        m = re.match(r"^\s*(?:export\s+)?DNF_DIR\s*=\s*(.*?)\s*$", line)
        if not m:
            continue
        value = m.group(1)
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
            value = value[1:-1]
        return os.path.expandvars(os.path.expanduser(value)) or None
    return None


_PROBE_CODE = (
    "import os, sys\n"
    "p = sys.stdin.readline().rstrip('\\n')\n"
    "sys.stdout.write('S\\n')\n"
    "sys.stdout.flush()\n"
    "fd = os.open(p, os.O_RDONLY)\n"
    "os.close(fd)\n"
)


def probe_open(path: str, timeout: float = 5.0, startup_timeout: float = 90.0) -> str:
    """对一个文件做带超时的 open/close(只开关,不读内容)。返回 ok / blocked / unreadable。

    子进程先回一个 S 表示已经跑到 open 之前(机器负载高时启动本身可能很慢,这段不算进 timeout),
    之后 open() 在 timeout 秒内回不来就按组 SIGKILL 并返回 blocked(macOS 文件夹隐私弹窗还在等授权的典型表现)。
    路径经 stdin 传入,不进命令行。"""
    proc = subprocess.Popen(
        [sys.executable, "-S", "-c", _PROBE_CODE],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
        text=True,
        start_new_session=True,
    )

    def kill() -> None:
        try:
            os.killpg(proc.pid, signal.SIGKILL)
        except (ProcessLookupError, PermissionError):
            pass
        try:
            proc.wait(timeout=10)
        except Exception:
            pass

    try:
        try:
            proc.stdin.write(path + "\n")
            proc.stdin.flush()
            proc.stdin.close()
        except (BrokenPipeError, OSError):
            pass
        ready, _, _ = select.select([proc.stdout], [], [], startup_timeout)
        if not ready or proc.stdout.readline().strip() != "S":
            if proc.poll() is None:
                kill()
            return "unreadable"
        try:
            rc = proc.wait(timeout=timeout)
        except subprocess.TimeoutExpired:
            kill()
            return "blocked"
        return "ok" if rc == 0 else "unreadable"
    except BaseException:
        if proc.poll() is None:
            kill()
        raise


def docs_precheck(repo: Path, probe: Callable[[str, float], str] = probe_open) -> Tuple[str, str]:
    """游戏数据目录的读取预检。返回 (状态, 说明);状态:ok / blocked / config / unreadable。说明里不含路径。"""
    local_env = repo / "local.env"
    if not local_env.is_file():
        return "config", "缺少 local.env(里面要有 DNF_DIR)"
    dnf_dir = read_dnf_dir(local_env)
    if not dnf_dir:
        return "config", "local.env 里没有 DNF_DIR"
    candidates = [os.path.join(dnf_dir, "Config.toml"), os.path.join(dnf_dir, "Script.pvf")]
    target = next((c for c in candidates if os.path.exists(c)), None)
    if target is None:
        return "unreadable", "游戏数据目录里找不到 Config.toml 或 Script.pvf:检查 local.env 的 DNF_DIR"
    status = probe(target, 5.0)
    if status == "ok":
        return "ok", "游戏数据读取预检通过"
    if status == "blocked":
        return "blocked", (
            "读游戏数据目录会被 macOS 文件夹隐私挡住(open 卡住):请先在 系统设置 → 隐私与安全性 → 文件与文件夹 里"
            "给运行这个脚本的宿主应用开 \"文档文件夹\",或点掉弹窗里的 \"允许\";这次没有启动任何东西"
        )
    return "unreadable", "打不开游戏数据目录里的连接配置文件:检查 local.env 的 DNF_DIR"


# --------------------------------------------------------------------------- 夹具参数、就绪文件、回环核对


def validate_fixture_tokens(tokens: Sequence[str]) -> List[str]:
    """核对 gunner-fixture 写出的参数文件:只允许 --job/--level/--equip/--skill/--sp 五种,取值格式固定。"""
    if not tokens:
        return ["参数文件是空的"]
    shapes = {
        "--job": re.compile(r"[0-9]{1,2}"),
        "--level": re.compile(r"[0-9]{1,3}"),
        "--equip": re.compile(r"[0-9]{1,3}=[0-9]{1,10}"),
        "--skill": re.compile(r"[0-9]{1,3}=[0-9]{1,3}:[0-9]{1,3}"),
        "--sp": re.compile(r"[0-9]{1,5}"),
    }
    problems: List[str] = []
    seen: Dict[str, int] = {}
    i = 0
    while i < len(tokens):
        flag = tokens[i]
        if flag not in ALLOWED_FIXTURE_FLAGS:
            problems.append("参数文件里有不认识的项")
            break
        if i + 1 >= len(tokens) or not shapes[flag].fullmatch(tokens[i + 1]):
            problems.append("%s 的取值格式不对" % flag)
            break
        seen[flag] = seen.get(flag, 0) + 1
        i += 2
    if not problems:
        for flag in ("--job", "--level", "--sp"):
            if seen.get(flag, 0) > 1:
                problems.append("%s 出现了多次" % flag)
        for flag in ("--job", "--equip", "--skill"):
            if seen.get(flag, 0) == 0:
                problems.append("参数文件里没有 %s" % flag)
        if seen.get("--skill", 0) > MAX_SKILL_ENTRIES:
            problems.append("技能项超过 %d" % MAX_SKILL_ENTRIES)
    return problems


def parse_ready(text: str) -> Tuple[Optional[Dict[str, int]], str]:
    """假服的就绪文件:key=value 行;需要 channel_port 与 dir_port(1..65535 的整数)。"""
    values: Dict[str, str] = {}
    for line in text.splitlines():
        if "=" in line:
            k, _, v = line.partition("=")
            values[k.strip()] = v.strip()
    ports: Dict[str, int] = {}
    for key in ("channel_port", "dir_port"):
        raw = values.get(key)
        if raw is None:
            return None, "就绪文件里没有 %s" % key
        if not re.fullmatch(r"[0-9]{1,5}", raw) or not (1 <= int(raw) <= 65535):
            return None, "就绪文件里的 %s 不是合法端口" % key
        ports[key] = int(raw)
    return ports, ""


def parse_lsof(text: str) -> List[Tuple[str, int]]:
    """解析 `lsof -nP -a -p <pid> -iTCP -sTCP:LISTEN -Fn` 的输出,得到 [(主机, 端口), ...]。"""
    listeners: List[Tuple[str, int]] = []
    for line in text.splitlines():
        if not line.startswith("n"):
            continue
        addr = line[1:].split(" ")[0]
        host, sep, port = addr.rpartition(":")
        if not sep or not port.isdigit():
            continue
        listeners.append((host.strip("[]"), int(port)))
    return listeners


def is_loopback_host(host: str) -> bool:
    return host == "::1" or re.fullmatch(r"127(\.[0-9]{1,3}){3}", host) is not None


def verify_loopback(listeners: Sequence[Tuple[str, int]], expected_ports: Sequence[int]) -> List[str]:
    """假服的监听口必须全部在回环地址上,且包含预期的端口;一个监听口都没找到按不合格算(fail closed)。"""
    if not listeners:
        return ["没有查到假服的监听口(按不合格处理)"]
    problems: List[str] = []
    for host, port in listeners:
        if not is_loopback_host(host):
            problems.append("有监听口不在回环地址上(端口 %d)" % port)
    have = {port for _, port in listeners}
    for port in expected_ports:
        if port not in have:
            problems.append("预期的端口 %d 没有在监听" % port)
    return problems


# --------------------------------------------------------------------------- 日志摘要(只有个数与枚举词)


_EXC_RE = re.compile(r"\b[A-Za-z0-9_.]+Exception at\b")
_STAGE_RE = re.compile(r"DNF_ONLINE stage=([A-Za-z0-9_]+)")
_RESULT_RE = re.compile(r"DNF_ONLINE result=([A-Za-z0-9_]+) stage=([A-Za-z0-9_]+)")
_BOUND_RE = re.compile(r"DNF_ONLINE_AUTO bound=([A-Za-z0-9_.-]+)")
_PROFILE_RE = re.compile(r"event=jobcombat job=([0-9]+) profile=(on|off)(?: reason=([A-Za-z0-9_.-]+))?")
_SHOT_RE = re.compile(r"event=gunshot job=[0-9]+ gun=[0-9]+ hit=([01]) air=([01])")
# V2a 加的两种日志行:按键时间表的回执(每个房间机器人创建时一行,只有项数)与枪口火光累计行(三个累计整数,有变化才打一行)。
_KEYS_RECEIPT_RE = re.compile(r"DNF_ONLINE_AUTO keys items=([0-9]+)")
_MUZZLE_RE = re.compile(r"DNF_ONLINE stage=dungeon event=muzzle flashes=([0-9]+) extras=([0-9]+) missing=([0-9]+)")
_EXC_TYPE_RE = re.compile(r"\b([A-Za-z0-9_.]+Exception)\b")
# 击杀数的真实来源(V1-b:前任曾去找日志里不存在的 kills= 行,摘要里恒为 0)。联网房间里一局的击杀是这几行:
#   DNF_NET stage=combat begin monsters=<怪数>                                              一局战斗开始
#   DNF_NET stage=combat event=KillSent|KillConfirmed local=<本地编号> sent=<n> confirmed=<n> total=<怪数>
#   DNF_NET stage=combat done outcome=<词> phase=<词> monsters=<怪数> sent=<n> confirmed=<n> ...   一局战斗收尾
#   DNF_ONLINE stage=dungeon event=leave reason=<词> reported=<n> dropped=<n> ...          离开副本(结算页的"击杀 N (未计 M)"就是它)
# 注意 local= 是怪的本地编号,不是计数;DNF_HUD 行里的 skills=3 里含有 kills= 这四个字母,不能拿它当击杀数。
_COMBAT_BEGIN_RE = re.compile(r"DNF_NET stage=combat begin monsters=([0-9]+)")
_KILL_RE = re.compile(r"DNF_NET stage=combat event=Kill(?:Sent|Confirmed) local=[0-9]+ sent=([0-9]+) confirmed=([0-9]+) total=([0-9]+)")
_COMBAT_DONE_RE = re.compile(
    r"DNF_NET stage=combat done outcome=([A-Za-z0-9_.-]+) phase=[A-Za-z0-9_.-]+ monsters=([0-9]+) sent=([0-9]+) confirmed=([0-9]+)")
_LEAVE_RE = re.compile(r"DNF_ONLINE stage=dungeon event=leave reason=([A-Za-z0-9_.-]+) reported=([0-9]+) dropped=([0-9]+)")


def _new_run() -> Dict[str, object]:
    """一局副本的击杀记录。reported / dropped / reason 要等到"离开副本"那一行才有(None = 还没走到离开)。"""
    return {"monsters": 0, "sent": 0, "confirmed": 0, "reported": None, "dropped": 0, "reason": None, "outcome": None,
            "closed": False}


def _current_run(runs: List[Dict[str, object]]) -> Dict[str, object]:
    """正在记的那一局;没有、或上一局已经走到"离开副本"了,就新开一局(日志从中间开始、或缺 combat begin 行时也不丢数)。"""
    if not runs or runs[-1]["closed"]:
        runs.append(_new_run())
    return runs[-1]


def run_kills(run: Dict[str, object]) -> int:
    """一局的击杀数:走到"离开副本"的取 reported(= 结算页的"击杀 N");没走到的取已上报的 sent。"""
    return int(run["reported"]) if run["reported"] is not None else int(run["sent"])


def summarize_log(text: str) -> Dict[str, object]:
    """从播放器日志里数:阶段先后、结局词、profile on/off 与原因词、枪弹条数(命中/地面连段/跳射)、逐局击杀(上报数、
    服务端确认数、怪数、未计数、离开原因词)、降级异常行数、结束原因词。只产出个数与枚举词。"""
    stages: List[str] = []
    result = None
    bound = None
    profile_on = profile_off = 0
    reasons: Dict[str, int] = {}
    shots = hits = ground = air = 0
    receipts: List[int] = []
    muzzles: List[Tuple[int, int, int]] = []
    runs: List[Dict[str, object]] = []
    exceptions = 0
    for line in text.splitlines():
        if _EXC_RE.search(line):
            exceptions += 1
        m = _STAGE_RE.search(line)
        if m and m.group(1) not in stages:
            stages.append(m.group(1))
        m = _RESULT_RE.search(line)
        if m:
            result = (m.group(1), m.group(2))
        m = _BOUND_RE.search(line)
        if m:
            bound = m.group(1)
        m = _PROFILE_RE.search(line)
        if m:
            if m.group(2) == "on":
                profile_on += 1
            else:
                profile_off += 1
                if m.group(3):
                    reasons[m.group(3)] = reasons.get(m.group(3), 0) + 1
        m = _SHOT_RE.search(line)
        if m:
            shots += 1
            hits += 1 if m.group(1) == "1" else 0
            if m.group(2) == "1":
                air += 1
            else:
                ground += 1
        m = _KEYS_RECEIPT_RE.search(line)
        if m:
            receipts.append(int(m.group(1)))
        m = _MUZZLE_RE.search(line)
        if m:
            muzzles.append((int(m.group(1)), int(m.group(2)), int(m.group(3))))
        m = _COMBAT_BEGIN_RE.search(line)
        if m:
            run = _new_run()
            run["monsters"] = int(m.group(1))
            runs.append(run)
            continue
        m = _KILL_RE.search(line)
        if m:
            run = _current_run(runs)
            run["sent"] = max(int(run["sent"]), int(m.group(1)))
            run["confirmed"] = max(int(run["confirmed"]), int(m.group(2)))
            run["monsters"] = int(m.group(3))
            continue
        m = _COMBAT_DONE_RE.search(line)
        if m:
            run = _current_run(runs)
            run["outcome"] = m.group(1)
            run["monsters"] = int(m.group(2))
            run["sent"] = max(int(run["sent"]), int(m.group(3)))
            run["confirmed"] = max(int(run["confirmed"]), int(m.group(4)))
            continue
        m = _LEAVE_RE.search(line)
        if m:
            run = _current_run(runs)
            run["reason"] = m.group(1)
            run["reported"] = int(m.group(2))
            run["dropped"] = int(m.group(3))
            run["closed"] = True
    return {
        "stages": stages,
        "result": result,
        "bound": bound,
        "profile_on": profile_on,
        "profile_off": profile_off,
        "profile_off_reasons": reasons,
        "gunshots": shots,
        "gunshot_hits": hits,
        "gunshot_ground": ground,
        "gunshot_air": air,
        "keys_receipts": receipts,
        "muzzle_lines": len(muzzles),
        "muzzle_last": muzzles[-1] if muzzles else None,
        "muzzle_monotonic": all(b[k] >= a[k] for a, b in zip(muzzles, muzzles[1:]) for k in range(3)),
        "runs": runs,
        "kills_total": sum(run_kills(r) for r in runs),
        "exceptions": exceptions,
    }


def count_exceptions(text: str) -> int:
    return len(re.findall(r"Exception|Unhandled", text))


def exception_types(text: str, limit: int = 5) -> List[str]:
    """日志里出现的异常类型名(只取类型名,不回显消息:消息里可能带夹具参数)。"""
    return sorted(set(_EXC_TYPE_RE.findall(text)))[:limit]


def format_kill_lines(info: Dict[str, object]) -> List[str]:
    """逐局的击杀行。数取"上报给服务端的只数"(与结算页的『击杀 N』同源),括号里是怪数、服务端确认数、未计数与离开原因词;
    没走到"离开副本"的局(被总时限截断)取已上报数并标出来。"""
    runs = info.get("runs") or []
    if not runs:
        return ["  击杀: 日志里没有战斗行(没进副本,或日志不全)"]
    parts: List[str] = []
    for i, r in enumerate(runs, 1):
        detail = "怪 %d、确认 %d" % (r["monsters"], r["confirmed"])
        if r["reported"] is None:
            detail += ";没走到离开副本,取已上报数"
        else:
            if r["dropped"]:
                detail += "、未计 %d" % r["dropped"]
            if r["reason"]:
                detail += "、离开原因 %s" % r["reason"]
        parts.append("第 %d 局 %d(%s)" % (i, run_kills(r), detail))
    return ["  击杀(上报给服务端的只数,与结算页『击杀』同源;共 %d 局,合计 %d): %s" % (len(runs), info.get("kills_total", 0), ";".join(parts))]


def keys_receipt_ok(info: Dict[str, object], keys_items: int) -> bool:
    """给了按键时间表(keys_items > 0)时:日志里至少有一条回执,而且每条回执的项数都等于给的项数。没给时恒为真。
    旧快照的播放器不认新旗标、会悄悄忽略它,所以回执缺了就是"按键脚本没有生效",这一轮不能算成功。"""
    if keys_items <= 0:
        return True
    receipts = list(info.get("keys_receipts") or [])
    return bool(receipts) and all(r == keys_items for r in receipts)


def format_keys_lines(info: Dict[str, object], keys_items: int) -> List[str]:
    """按键时间表那一行(只有项数):没给就没有这一行(摘要与没有这个功能时一字不变);给了而没有回执要明确标出来。"""
    receipts = list(info.get("keys_receipts") or [])
    if keys_items <= 0:
        return ["  按键时间表: 没给,但日志里有回执 %d 次(不该出现)" % len(receipts)] if receipts else []
    if not receipts:
        return ["  按键时间表: 给了 %d 项,但日志里没有回执(DNF_ONLINE_AUTO keys items=…)——播放器很可能是旧快照、悄悄忽略了新旗标,"
                "按键脚本没有生效(这一轮按失败算)" % keys_items]
    wrong = sorted(set(r for r in receipts if r != keys_items))
    if wrong:
        return ["  按键时间表: 给了 %d 项,回执 %d 次,但其中有项数 %s,与给的不符(这一轮按失败算)"
                % (keys_items, len(receipts), "、".join(str(w) for w in wrong))]
    return ["  按键时间表: 给了 %d 项,回执 %d 次(每次 items=%d,与给的一致)" % (keys_items, len(receipts), keys_items)]


def format_muzzle_line(info: Dict[str, object]) -> str:
    """枪口火光累计行的摘要:条数、最后一条的三个累计数、累计数有没有下降过(只有整数与枚举词)。"""
    last = info.get("muzzle_last")
    if not info.get("muzzle_lines") or last is None:
        return "  枪口火光计数行(event=muzzle): 没有(没开过火,或这版播放器没有这条日志)"
    return "  枪口火光计数行(event=muzzle): %d 条;最后一条 flashes=%d extras=%d missing=%d;累计数%s" % (
        info["muzzle_lines"], last[0], last[1], last[2], "单调不减" if info.get("muzzle_monotonic") else "出现过下降(不该有)")


def format_summary(
    info: Dict[str, object], shots: int, player_rc: Optional[int], outcome: str, server_exceptions: Optional[int],
    keys_items: int = 0,
) -> List[str]:
    lines = ["== 摘要(只有个数与枚举词) =="]
    lines.append("  结束方式: %s | 播放器退出码: %s" % (outcome, "无" if player_rc is None else player_rc))
    stages = info.get("stages") or []
    lines.append("  阶段: %s" % (" → ".join(stages) if stages else "(日志里没有 DNF_ONLINE stage 行)"))
    result = info.get("result")
    lines.append("  结局: %s" % (("result=%s stage=%s" % result) if result else "(没有 result 行)"))
    if info.get("bound"):
        lines.append("  自动流程结束原因: %s" % info["bound"])
    lines.append("  截图: %d 张" % shots)
    reasons = info.get("profile_off_reasons") or {}
    lines.append(
        "  jobcombat: profile=on %d 次,profile=off %d 次%s"
        % (
            info.get("profile_on", 0),
            info.get("profile_off", 0),
            ("(原因词 " + ",".join("%s×%d" % kv for kv in sorted(reasons.items())) + ")") if reasons else "",
        )
    )
    lines.append(
        "  枪弹日志: 共 %d 条(命中 %d、地面连段 %d、跳射 %d)"
        % (info.get("gunshots", 0), info.get("gunshot_hits", 0), info.get("gunshot_ground", 0), info.get("gunshot_air", 0))
    )
    lines.append(format_muzzle_line(info))
    lines.extend(format_keys_lines(info, keys_items))
    lines.extend(format_kill_lines(info))
    lines.append("  降级异常(Exception at): %d 行" % info.get("exceptions", 0))
    if server_exceptions is not None:
        lines.append("  假服日志里的异常关键词: %d 行" % server_exceptions)
    return lines


# --------------------------------------------------------------------------- 一次完整运行


def say(text: str = "") -> None:
    print(text, flush=True)


def dotnet_executable() -> Optional[str]:
    found = shutil.which("dotnet")
    if found:
        return found
    candidate = os.path.join(os.path.expanduser("~"), ".dotnet", "dotnet")
    return candidate if os.access(candidate, os.X_OK) else None


@dataclasses.dataclass
class Deps:
    """可替换的外部依赖(自测里换成假的)。"""

    snapshot: Callable[[], List[Proc]] = ps_snapshot
    probe: Callable[[str, float], str] = probe_open
    dotnet: Callable[[], Optional[str]] = dotnet_executable
    platform: str = sys.platform


def app_bundle(cfg: Config, repo: Path) -> Path:
    return Path(cfg.app).expanduser() if cfg.app else repo / DEFAULT_APP_REL


def process_guard(deps: Deps) -> int:
    """机器上有 DnfTownDemo / dnf-netprobe 就拒绝(只看进程名,只打印 pid 与名字,绝不杀)。"""
    try:
        hits = find_forbidden(deps.snapshot())
    except RunError as exc:
        say("错误: %s" % exc)
        return EXIT_USAGE
    if hits:
        names = "、".join(sorted({p.comm.rsplit("/", 1)[-1] for p in hits}))
        say("错误: 机器上已经有 %s 在运行(pid %s);同账号单会话,先让它自然退出。本脚本不会替你结束它。" % (
            names, ",".join(str(p.pid) for p in hits)))
        return EXIT_PLAYER_RUNNING
    return 0


def preflight(cfg: Config, repo: Path, deps: Deps) -> int:
    """全部只读的检查。返回 0 = 通过;其余是退出码(2 用法/环境、3 已有进程、67 读数据会被挡)。"""
    if deps.platform != "darwin":
        say("错误: 只支持 macOS(启动器 play-online-mac.sh 是 macOS 专用)")
        return EXIT_USAGE
    if not (repo / LAUNCHER_REL).is_file():
        say("错误: 找不到 %s" % LAUNCHER_REL)
        return EXIT_USAGE
    if deps.dotnet() is None:
        say("错误: 找不到 dotnet(需要 $HOME/.dotnet 或 PATH 里有)")
        return EXIT_USAGE
    if not (repo / "local.env").is_file():
        say("错误: 缺少 local.env(里面要有 DNF_DIR)")
        return EXIT_USAGE
    if not (app_bundle(cfg, repo) / "Contents" / "MacOS").is_dir():
        say("错误: 找不到可运行的播放器 .app(--app 指的路径或默认位置):先 bash tools/unity-build-town.sh macos-dev,或用 --app 指一个已有的构建")
        return EXIT_USAGE
    rc = process_guard(deps)
    if rc:
        return rc
    status, message = docs_precheck(repo, deps.probe)
    if status == "ok":
        say("  预检: 机器上没有别的 DnfTownDemo / dnf-netprobe;" + message)
        return 0
    say("错误: " + message)
    return EXIT_DOCS_BLOCKED if status == "blocked" else EXIT_USAGE


def build_projects(cfg: Config, repo: Path, tmp: str, env: Dict[str, str], dotnet: str) -> None:
    """构建假服与 CLI(增量;不留 msbuild 节点与共享编译服务进程)。--no-build 时只核对产物在不在。"""
    for rel_dll in (NETFAKE_DLL_REL, CLI_DLL_REL):
        if cfg.no_build and not (repo / rel_dll).is_file():
            raise RunError("--no-build 但找不到构建产物 %s;去掉 --no-build 让脚本构建" % rel_dll, EXIT_USAGE)
    if cfg.no_build:
        return
    for rel_proj in (NETFAKE_PROJ_REL, CLI_PROJ_REL):
        name = Path(rel_proj).stem
        say("  构建 %s ……" % name)
        argv = [dotnet, "build", str(repo / rel_proj), "-c", "Release", "-nologo", "-v", "q",
                "-p:NuGetAudit=false", "-nodeReuse:false", "-p:UseSharedCompilation=false"]
        try:
            rc, out = run_capture(argv, timeout=1200, env=env, cwd=str(repo), merge_stderr=True)
        except subprocess.TimeoutExpired:
            raise RunError("构建超时(20 分钟)")
        if rc != 0:
            raise RunError("构建失败(退出码 %d)。最后几行:\n%s" % (rc, "\n".join(out.splitlines()[-15:])))


def pick_fixture(cfg: Config, repo: Path, tmp: str, env: Dict[str, str], dotnet: str) -> List[str]:
    """跑 gunner-fixture,把给假服的参数写进临时目录;读回并核对格式。参数本身不打印。"""
    dump = os.path.join(tmp, "fixture.args")
    argv = [dotnet, str(repo / CLI_DLL_REL), "gunner-fixture", "--only-job", str(cfg.job),
            "--out", os.path.join(tmp, "cli-out"), "--dump", dump, "gun=%d" % cfg.gun, "batch=%d" % cfg.batch]
    if cfg.level:
        argv += ["--level", str(cfg.level)]
    try:
        rc, out = run_capture(argv, timeout=600, env=env, cwd=str(repo), merge_stderr=True)
    except subprocess.TimeoutExpired:
        raise RunError("挑夹具超时(10 分钟):读游戏数据可能被挡住,或机器负载太高")
    for line in out.splitlines():
        say("  " + line)
    if rc != 0:
        raise RunError("夹具没有挑出来(gunner-fixture 退出码 %d)" % rc)
    try:
        tokens = Path(dump).read_text(encoding="utf-8").split()
    except OSError:
        raise RunError("夹具参数文件没有生成")
    problems = validate_fixture_tokens(tokens)
    if problems:
        raise RunError("夹具参数文件格式不对:" + ";".join(problems))
    return tokens


def start_fake_server(
    cfg: Config, repo: Path, tmp: str, tokens: Sequence[str], env: Dict[str, str], dotnet: str, session: Session
) -> Tuple[Child, Dict[str, int], str]:
    ready = os.path.join(tmp, "ready.env")
    devroot = os.path.join(tmp, "devroot")
    log_path = os.path.join(tmp, "netfake.log")
    argv = [dotnet, str(repo / NETFAKE_DLL_REL), "--ready-file", ready, "--write-dev-root", devroot,
            "--rooms", str(cfg.rooms), "--monsters", str(cfg.monsters)] + list(tokens)
    with open(log_path, "wb") as log:
        child = session.track(spawn("假服", argv, cwd=str(repo), env=env, stdout=log), GRACE_SERVER_SECONDS)
    deadline = time.monotonic() + cfg.ready_timeout
    last_check = 0.0
    ports: Optional[Dict[str, int]] = None
    while ports is None:
        if os.path.isfile(ready) and os.path.getsize(ready) > 0:
            ports, why = parse_ready(Path(ready).read_text(encoding="utf-8", errors="replace"))
            if ports is None:
                time.sleep(0.3)  # 可能刚好写到一半
                ports, why = parse_ready(Path(ready).read_text(encoding="utf-8", errors="replace"))
            if ports is None:
                raise RunError("假服的就绪文件不合格:" + why)
            break
        now = time.monotonic()
        if now - last_check > 2.0:
            last_check = now
            if leader_exited(child, session.snapshot_fn()):
                types = exception_types(Path(log_path).read_text(encoding="utf-8", errors="replace"))
                raise RunError("假服在就绪之前就退出了" + (("(日志里的异常类型:%s)" % "、".join(types)) if types else ""))
        if now > deadline:
            raise RunError("等假服就绪超过 %d 秒" % cfg.ready_timeout)
        time.sleep(0.2)
    if not os.path.isdir(devroot):
        raise RunError("假服没有写出临时开发根")
    return child, ports, devroot


def lsof_listeners(pid: int) -> List[Tuple[str, int]]:
    if not os.access(LSOF_PATH, os.X_OK):
        raise RunError("找不到 lsof,没法核对假服只监听回环地址(按不合格处理)")
    rc, out = run_capture([LSOF_PATH, "-nP", "-a", "-p", str(pid), "-iTCP", "-sTCP:LISTEN", "-Fn"], timeout=60)
    return parse_lsof(out)


class _Pump(threading.Thread):
    """把启动器的输出一边转给终端、一边留一份。"""

    def __init__(self, stream):
        super().__init__(daemon=True)
        self.stream = stream
        self.lines: List[str] = []

    def run(self):
        try:
            for raw in iter(self.stream.readline, ""):
                line = raw.rstrip("\n")
                self.lines.append(line)
                say(line)
        except (ValueError, OSError):
            pass


def launcher_artifacts(lines: Sequence[str], repo: Path) -> Tuple[Optional[Path], Optional[Path]]:
    """从启动器的输出里取日志文件与截图目录(它们是相对仓库根的路径)。"""
    log = shots = None
    for line in lines:
        m = re.match(r"^\s*日志:\s*(\S+)\s*$", line)
        if m and log is None:
            log = repo / m.group(1)
        m = re.match(r"^\s*截图:\s*(\S+?)/\(", line)
        if m and shots is None:
            shots = repo / m.group(1)
    return log, shots


def count_shots(shot_dir: Optional[Path]) -> int:
    if shot_dir is None or not shot_dir.is_dir():
        return 0
    return len([p for p in shot_dir.iterdir() if p.suffix.lower() == ".png"])


def save_artifacts(
    save_dir: str, log: Optional[Path], shots: Optional[Path], tmp: str, launcher_lines: Sequence[str], summary: Sequence[str]
) -> None:
    target = Path(save_dir)
    target.mkdir(parents=True, exist_ok=True)
    if shots is not None and shots.is_dir():
        shutil.copytree(shots, target / "shots", dirs_exist_ok=True)
    if log is not None and log.is_file():
        shutil.copy2(log, target / "player.log")
    netfake_log = os.path.join(tmp, "netfake.log")
    if os.path.isfile(netfake_log):
        shutil.copy2(netfake_log, target / "netfake.log")
    (target / "launcher.out").write_text("\n".join(launcher_lines) + "\n", encoding="utf-8")
    (target / "summary.txt").write_text("\n".join(summary) + "\n", encoding="utf-8")


def prepare_save_dir(cfg: Config) -> None:
    if not cfg.save_dir:
        return
    target = Path(cfg.save_dir)
    if target.exists():
        if not target.is_dir() or any(target.iterdir()):
            raise RunError("--save-dir 已经存在且不是空目录:换一个新目录", EXIT_USAGE)
    elif not target.parent.is_dir():
        raise RunError("--save-dir 的上级目录不存在", EXIT_USAGE)


def describe_plan(cfg: Config) -> None:
    say("== 神枪手窗口验证台(本地回环) ==")
    say("  模式: %s | 职业: %d | 窗口: %s | 伤害系统: %s" % (
        "无人值守 auto" if cfg.mode == "auto" else "手动试玩 manual", cfg.job, cfg.window,
        "开" if cfg.damage else "关(--no-damage:枪手会退化成赤手占位,没有技能栏)"))
    say("  夹具: gun=%d batch=%d 等级=%s | 假服: %d 个房间 × 每房 %d 只怪" % (
        cfg.gun, cfg.batch, cfg.level or "按数据决定", cfg.rooms, cfg.monsters))
    if cfg.rooms >= 2:
        say("  注意: --rooms >= 2 与宿主的迷宫规划不兼容(已知旧问题,本脚本不修),建议保持 1")
    if cfg.mode == "auto":
        if cfg.town_only:
            say("  无人值守: 只进城停 %d 秒 | 整体上限 %d 秒 | 定时截图每 %d 秒" % (cfg.town_sec, cfg.quit_after, cfg.shots_every))
        else:
            say("  无人值守: 副本上限 %d 秒%s%s | 整体上限 %d 秒 | 定时截图每 %d 秒 | 结算后 %s" % (
                cfg.run_cap, (" | 击杀上限 %d" % cfg.kill_limit) if cfg.kill_limit else "",
                " | 只清起始房" if cfg.start_room_only else "", cfg.quit_after, cfg.shots_every, cfg.settle))
        if cfg.keys:
            say("  按键时间表: %d 项(%s);时间用机器人自己的心跳钟(进房间第一个心跳 = 0 秒);内容不打印" % (
                cfg.keys_items, ("预设 " + cfg.keys_preset) if cfg.keys_preset else "自己写的"))
    else:
        say("  手动: 在窗口里自己玩;F10 / Ctrl+Shift+O 截图;Esc 菜单或 Cmd+Q 退出。Ctrl+C 同样会清理。")


def print_shape(argv_player: Sequence[str]) -> None:
    shown = list(argv_player)
    shown[1] = LAUNCHER_REL
    for flag, placeholder in (("--app", "<播放器.app>"), ("--netroot", "<临时开发根>"),
                              ("--netport", "<频道回环端口>"), ("--dirport", "<目录回环端口>")):
        if flag in shown:
            shown[shown.index(flag) + 1] = placeholder
    if KEYS_FLAG in shown:
        shown[shown.index(KEYS_FLAG) + 1] = "<按键时间表,内容不打印>"
    say("  命令形状(假服): dotnet <dnf-netfake.dll> --ready-file <就绪文件> --write-dev-root <临时开发根> "
        "--rooms N --monsters N <夹具参数(默认不打印)>")
    say("  命令形状(播放器): " + " ".join(shown))


def run_dry(cfg: Config, repo: Path, deps: Deps) -> int:
    """--dry-run:做完只读检查与护栏自检,打印命令形状,什么都不启动。"""
    session = Session(deps.snapshot)
    try:
        tmp = session.make_tmp()
        devroot = os.path.join(tmp, "devroot")
        os.mkdir(devroot)
        app = str(app_bundle(cfg, repo)) if cfg.app else ""
        argv = launcher_argv(cfg, repo, devroot, 1, 2, app)  # 假端口,只用来核对命令形状
        violations = check_launcher_argv(argv, devroot, 1, 2, repo, allowed_keys=cfg.keys or None)
        if violations:
            say("护栏自检不合格:" + ";".join(violations))
            return EXIT_USAGE
        say("  护栏自检通过(命令里有 --netroot / --netport / --dirport,开发根在系统临时目录里)")
        say("  构建产物: 假服%s | CLI%s%s" % (
            "在" if (repo / NETFAKE_DLL_REL).is_file() else "缺", "在" if (repo / CLI_DLL_REL).is_file() else "缺",
            "" if cfg.no_build else "(没带 --no-build:真实运行时会增量构建)"))
        print_shape(argv)
        say("  --dry-run:没有启动任何东西(假服、播放器、构建、夹具都没跑)")
        return EXIT_OK
    finally:
        for p in session.cleanup():
            say("清理问题: " + p)


def run(cfg: Config, repo: Path = REPO_ROOT, deps: Optional[Deps] = None) -> int:
    deps = deps or Deps()
    describe_plan(cfg)
    rc = preflight(cfg, repo, deps)
    if rc:
        return rc
    try:
        prepare_save_dir(cfg)
    except RunError as exc:
        say("错误: %s" % exc)
        return exc.code
    if cfg.dry_run:
        return run_dry(cfg, repo, deps)

    session = Session(deps.snapshot)
    exit_code = EXIT_FAIL
    try:
        env = scrub_env(dict(os.environ))
        env["DOTNET_ROOT"] = os.environ.get("DOTNET_ROOT", os.path.join(os.path.expanduser("~"), ".dotnet"))
        dotnet = deps.dotnet()
        tmp = session.make_tmp()
        build_projects(cfg, repo, tmp, env, dotnet)
        tokens = pick_fixture(cfg, repo, tmp, env, dotnet)
        server, ports, devroot = start_fake_server(cfg, repo, tmp, tokens, env, dotnet, session)
        problems = verify_loopback(lsof_listeners(server.pid), [ports["channel_port"], ports["dir_port"]])
        if problems:
            raise RunError("假服的监听口自检不合格:" + ";".join(problems))
        say("  假服已就绪,监听口都在回环地址上(进程组 %d)" % server.pgid)
        app = str(app_bundle(cfg, repo)) if cfg.app else ""
        argv = launcher_argv(cfg, repo, devroot, ports["channel_port"], ports["dir_port"], app)
        rc = process_guard(deps)  # 构建、挑夹具期间可能有人启动了别的播放器
        if rc:
            raise RunError("启动前复查:机器上出现了别的 DnfTownDemo / dnf-netprobe", rc)

        def start_player(a: Sequence[str]) -> "subprocess.Popen":
            return subprocess.Popen(
                list(a), stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                errors="replace", bufsize=1, start_new_session=True, cwd=str(repo), env=env)

        popen = guarded_launch(argv, devroot, ports["channel_port"], ports["dir_port"], repo, start_player,
                               allowed_keys=cfg.keys or None)
        player = session.track(Child("播放器", popen), GRACE_PLAYER_SECONDS)
        say("  护栏自检通过,播放器窗口已启动(进程组 %d)。万一本脚本被强杀,可按 groups.txt 里的组号 kill -KILL -<组号> 收拾。" % player.pgid)
        pump = _Pump(popen.stdout)
        pump.start()
        outcome, player_rc = supervise(cfg, session, player, server)
        pump.join(timeout=5)
        log, shots_dir = launcher_artifacts(pump.lines, repo)
        info = summarize_log(log.read_text(encoding="utf-8", errors="replace")) if log is not None and log.is_file() else summarize_log("")
        netfake_log = os.path.join(tmp, "netfake.log")
        netfake_text = Path(netfake_log).read_text(encoding="utf-8", errors="replace") if os.path.isfile(netfake_log) else ""
        summary = format_summary(info, count_shots(shots_dir), player_rc, outcome, count_exceptions(netfake_text),
                                 keys_items=cfg.keys_items)
        for line in summary:
            say(line)
        if cfg.save_dir:
            save_artifacts(cfg.save_dir, log, shots_dir, tmp, pump.lines, summary)  # 假服日志在临时目录里,必须在清理前存
            say("  产物已存到 --save-dir 指定的目录(shots/、player.log、netfake.log、launcher.out、summary.txt)")
        exit_code = EXIT_OK if (outcome == "播放器自己退出" and player_rc == 0 and keys_receipt_ok(info, cfg.keys_items)) else EXIT_FAIL
    except RunError as exc:
        say("错误: %s" % exc)
        exit_code = exc.code
    except (KeyboardInterrupt, Interrupted):
        say("被中断,正在清理自己启动的进程与临时目录 ……")
        exit_code = EXIT_INTERRUPTED
    except Exception as exc:  # 兜底;只报类型名,消息里可能带夹具参数
        say("内部错误: %s(详情被省略,以免回显夹具参数)" % type(exc).__name__)
        exit_code = EXIT_FAIL
    finally:
        cleanup_problems = session.cleanup()
    if cleanup_problems:
        for p in cleanup_problems:
            say("清理问题: " + p)
        if exit_code == EXIT_OK:
            exit_code = EXIT_FAIL
    else:
        say("  清理完成:自己启动的进程组都已结束,临时目录已删除。")
    return exit_code


def supervise(cfg: Config, session: Session, player: Child, server: Child) -> Tuple[str, Optional[int]]:
    """盯着播放器(启动器)与假服,直到有一方退出或(auto)超时。返回 (结束方式, 播放器退出码)。"""
    deadline = (time.monotonic() + cfg.quit_after + 120) if cfg.mode == "auto" else None
    while True:
        snap = session.snapshot_fn()
        if leader_exited(player, snap):
            try:
                return "播放器自己退出", player.popen.wait(timeout=20)
            except subprocess.TimeoutExpired:
                return "播放器自己退出", None
        if leader_exited(server, snap):
            return "假服提前退出", None
        if deadline is not None and time.monotonic() > deadline:
            return "超时被脚本结束", None
        time.sleep(1.0)


def _install_signal_handlers() -> None:
    def handler(signum, frame):
        raise Interrupted(signum)

    for sig in (signal.SIGTERM, signal.SIGHUP):
        try:
            signal.signal(sig, handler)
        except ValueError:
            pass


def main(argv: Optional[Sequence[str]] = None) -> int:
    args = list(sys.argv[1:] if argv is None else argv)
    if args and args[0] in ("-h", "--help"):
        print(USAGE_TEXT, end="")
        return EXIT_OK
    if "--selftest" in args:
        if len(args) != 1:
            print("错误: --selftest 不能与其它选项同用", file=sys.stderr)
            return EXIT_USAGE
        import gunner_loopback_selftest  # 同目录;自测的实现单独放,正常运行不加载

        return gunner_loopback_selftest.run_selftest(sys.modules[__name__])
    try:
        cfg = parse_cli(args)
    except UsageError as exc:
        print("错误: %s\n(用法见 tools/play-gunner-loopback.sh --help)" % exc, file=sys.stderr)
        return EXIT_USAGE
    _install_signal_handlers()
    return run(cfg)


if __name__ == "__main__":
    sys.exit(main())
