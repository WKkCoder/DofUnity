#!/usr/bin/env python3
"""tools/play-gunner-loopback.sh --selftest 的实现:离线自测。

不启动播放器、不读游戏数据、不联网。只在系统临时目录里造假的仓库骨架,并起几个 sleep / sh 子进程来验证
进程组清理(每个子进程都放在自己的进程组里,按记下的组号结束)。由 gunner_loopback.main 在 --selftest 时导入;
所有被测函数从传进来的模块对象 m 上取,不直接 import 被测模块。

约定:每组既有"应当通过"的例子,也有"应当被拒/被发现"的例子(成对出现),这样检查本身不会空转。
"""
from __future__ import annotations

import builtins
import contextlib
import errno
import io
import itertools
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import traceback
from pathlib import Path
from types import SimpleNamespace
from typing import Callable, Dict, List, Optional, Sequence, Tuple


class _T:
    def __init__(self) -> None:
        self.n = 0
        self.failed: List[str] = []

    def check(self, name: str, cond: bool, detail: str = "") -> None:
        self.n += 1
        if not cond:
            self.failed.append(name)
            print("    失败: %s%s" % (name, (" —— " + detail) if detail else ""), flush=True)


def _raises(exc_type, fn, *args, **kw):
    try:
        fn(*args, **kw)
    except exc_type as exc:
        return exc
    return None


def _capture(fn: Callable[[], object]) -> Tuple[object, str]:
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf):
        rv = fn()
    return rv, buf.getvalue()


@contextlib.contextmanager
def _tmpdir():
    base = os.path.realpath(tempfile.mkdtemp(prefix="dnf-gloop-selftest-"))
    try:
        yield Path(base)
    finally:
        shutil.rmtree(base, ignore_errors=True)


def _fake_repo(base: Path) -> Tuple[Path, Path]:
    """造一个只够预检用的仓库骨架:启动器占位、local.env(指向假数据目录)、默认 .app 位置;
    另放一个 local.secrets.env 占位,用来证明脚本从不去读它。"""
    repo = base / "repo"
    (repo / "tools").mkdir(parents=True)
    (repo / "tools" / "play-online-mac.sh").write_text("#!/bin/sh\n")
    data = base / "data"
    data.mkdir(parents=True)
    (data / "Config.toml").write_text("x\n")
    (repo / "local.env").write_text("DNF_DIR=%s\n" % data)
    (repo / "local.secrets.env").write_text("SELFTEST_MARKER=1\n")
    (repo / "unity/DnfUnity/Builds/macos/DnfTownDemo.app/Contents/MacOS").mkdir(parents=True)
    return repo, data


def _deps(m, procs=None, probe: str = "ok", dotnet: Optional[str] = "/usr/bin/true", platform: str = "darwin"):
    table = list(procs or [])
    return m.Deps(snapshot=lambda: list(table), probe=lambda path, timeout: probe, dotnet=lambda: dotnet, platform=platform)


def _alive(m, pid: int) -> bool:
    return any(p.pid == pid and not m._is_zombie(p) for p in m.ps_snapshot())


def _wait_until(pred: Callable[[], bool], timeout: float = 30.0, step: float = 0.2) -> bool:
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if pred():
            return True
        time.sleep(step)
    return pred()


@contextlib.contextmanager
def _patched(obj, **replacements):
    """临时换掉 obj(被测模块)上的名字,退出时一定还原,不泄漏到别的测试组。名字必须本来就存在(拼错了当场报错,不会悄悄新增一个)。"""
    saved: Dict[str, object] = {}
    try:
        for name, value in replacements.items():
            saved[name] = getattr(obj, name)
            setattr(obj, name, value)
        yield
    finally:
        for name, value in saved.items():
            setattr(obj, name, value)


class _FakePopen:
    """替身 Popen:只有 pid、stdout(读完即空)、returncode 与 wait / poll,不起任何进程。pid 取合成值(超过 macOS 的 99999 与 Linux 的 4194304
    两个上限,真实进程不可能用到),万一有代码对它们发信号也只会得到 ESRCH。"""

    def __init__(self, pid: int, returncode: Optional[int] = 0, lines: Sequence[str] = ()) -> None:
        self.pid = pid
        self.returncode = returncode
        self.stdout = io.StringIO("".join(line + "\n" for line in lines))
        self.wait_raises = False

    def wait(self, timeout=None):
        if self.wait_raises:
            raise subprocess.TimeoutExpired("player", timeout)
        return self.returncode

    def poll(self):
        return self.returncode


_FAKE_SERVER_PID = 4999001
_FAKE_PLAYER_PID = 4999002
# 进程表替身里的其它合成号(同样超过真实 pid 上限):组里不是领头的成员、别的任务的进程(自己一个组)、与领头 pid 拉开的组号
_FAKE_MEMBER_PID = 4999003
_FAKE_MEMBER2_PID = 4999004
_FAKE_OTHER_PID = 4999005
_FAKE_ALT_PGID = 4999006


class _ClockRunaway(Exception):
    """假时钟走过了上限还没结束:被测的循环没有按预期收住。"""


class _FakeClock:
    """假时钟:sleep 只把读数往前拨、不真睡;拨过上限就抛 _ClockRunaway,让一个跑飞的循环在测试里也能收场。
    换进被测模块时是整个替换它的 time 名字(模块级重新绑定),不是去改真正的 time 模块,所以不会影响进程里别的代码。"""

    def __init__(self, ceiling: float, start: float = 1000.0, max_sleeps: int = 20000) -> None:
        self.start = start
        self.now = start
        self.ceiling = ceiling
        self.sleeps = 0
        self.max_sleeps = max_sleeps

    def monotonic(self) -> float:
        return self.now

    def sleep(self, seconds: float) -> None:
        self.sleeps += 1
        if self.sleeps > self.max_sleeps:  # 睡了零秒的空转循环(时钟不前进)也要能收场
            raise _ClockRunaway()
        self.now += seconds
        if self.now - self.start > self.ceiling:
            raise _ClockRunaway()

    @property
    def elapsed(self) -> float:
        return self.now - self.start


# --------------------------------------------------------------------------- 命令行解析


def _t_parse(t: _T, m) -> None:
    def bad(args: List[str]) -> bool:
        return _raises(m.UsageError, m.parse_cli, args) is not None

    def good(args: List[str]):
        try:
            return m.parse_cli(args)
        except m.UsageError as exc:
            t.check("应当通过却被拒:%s" % " ".join(args), False, str(exc))
            return None

    c = good([])
    t.check("默认值", c is not None and (c.mode, c.job, c.window, c.rooms, c.monsters, c.damage, c.shots_every, c.town_only,
                                         c.gun, c.batch, c.level, c.settle, c.serverui)
            == ("manual", 2, "960x720", 1, 10, True, 0, False, 0, 1, 0, "retry,town", False))
    c = good(["--mode", "auto"])
    t.check("auto 默认值", c is not None and (c.shots_every, c.quit_after, c.run_cap, c.town_sec, c.kill_limit, c.settle)
            == (2, 100, 90, 30, 0, "retry,town"))
    c = good(["--mode=auto"])
    t.check("--mode=auto 等号写法", c is not None and c.mode == "auto")
    c = good(["--mode", "auto", "--job", "5", "--level", "60", "--gun", "3", "--batch", "2", "--rooms", "2", "--monsters", "16",
              "--window", "800x600", "--shots-every", "5", "--quit-after", "180", "--run-cap", "30", "--kill-limit", "20",
              "--start-room-only", "--settle", "Town", "--hud", "--no-build", "--dry-run", "--app", "x.app", "--save-dir", "d",
              "--ready-timeout", "120", "--no-damage"])
    t.check("auto 全选项", c is not None and (c.job, c.level, c.gun, c.batch, c.rooms, c.monsters, c.window, c.shots_every, c.quit_after,
                                              c.run_cap, c.kill_limit, c.start_room_only, c.settle, c.hud, c.no_build, c.dry_run,
                                              c.app, c.save_dir, c.ready_timeout, c.damage)
            == (5, 60, 3, 2, 2, 16, "800x600", 5, 180, 30, 20, True, "town", True, True, True, "x.app", "d", 120, False))
    c = good(["--mode", "auto", "--town-only", "--town-sec", "0"])
    t.check("只进城", c is not None and c.town_only and c.town_sec == 0)
    t.check("--damage 显式写法", (good(["--damage"]) or m.Config(damage=False)).damage is True)
    t.check("--no-damage", (good(["--no-damage"]) or m.Config()).damage is False)
    c = good(["--shots-every", "3", "--serverui", "--hud"])
    t.check("手动模式的可选项", c is not None and (c.shots_every, c.serverui, c.hud) == (3, True, True))
    for args in (["--job", "5"], ["--rooms", "8"], ["--monsters", "16"], ["--level", "85"], ["--level", "1"],
                 ["--shots-every", "3600"], ["--window", "320x240"], ["--window", "7680x4320"], ["--ready-timeout", "5"],
                 ["--ready-timeout", "600"], ["--mode", "auto", "--quit-after", "180"], ["--mode", "auto", "--run-cap", "180"],
                 ["--mode", "auto", "--kill-limit", "9999"], ["--mode", "auto", "--kill-limit", "1"],
                 ["--mode", "auto", "--town-only", "--town-sec", "300"], ["--gun", "99"], ["--batch", "2"]):
        good(args)  # 边界内的值都得通过
    t.check("边界内的值都能解析", True)

    negatives = [
        ["--job", "3"], ["--job", "0"], ["--job", "x"], ["--job"], ["--level", "0"], ["--level", "86"], ["--gun", "100"],
        ["--batch", "3"], ["--batch", "0"], ["--rooms", "0"], ["--rooms", "9"], ["--monsters", "0"], ["--monsters", "17"],
        ["--window", "960"], ["--window", "100x100"], ["--window", "960x720x1"], ["--window", "99999x720"],
        ["--window", "319x240"], ["--window", "320x239"], ["--window", "7681x4320"], ["--window"],
        ["--shots-every", "0"], ["--shots-every", "3601"], ["--shots-every", "-1"], ["--shots-every", "1.5"],
        ["--mode", "x"], ["--mode", "auto", "--quit-after", "181"], ["--mode", "auto", "--quit-after", "0"],
        ["--mode", "auto", "--run-cap", "181"], ["--mode", "auto", "--kill-limit", "0"], ["--mode", "auto", "--kill-limit", "10000"],
        ["--mode", "auto", "--town-only", "--kill-limit", "5"], ["--mode", "auto", "--town-only", "--start-room-only"],
        ["--mode", "auto", "--town-only", "--run-cap", "10"], ["--mode", "auto", "--town-only", "--settle", "town"],
        ["--mode", "auto", "--town-sec", "5"], ["--mode", "auto", "--town-only", "--town-sec", "301"],
        ["--quit-after", "50"], ["--town-only"], ["--kill-limit", "3"], ["--run-cap", "30"], ["--start-room-only"],
        ["--settle", "town"], ["--town-sec", "5"], ["--mode", "auto", "--serverui"], ["--damage", "--no-damage"],
        ["--settle", "bogus"], ["--mode", "auto", "--settle", "retry,,town"], ["--bogus"], ["--ready-timeout", "4"],
        ["--ready-timeout", "601"], ["--app", ""], ["--save-dir", ""], ["--mod", "auto"], ["foo"], ["--mode", "auto", "extra"],
    ]
    for args in negatives:
        t.check("应当被拒:%s" % " ".join(args), bad(args))
    err = _raises(m.UsageError, m.parse_cli, ["--job", "3", "--rooms", "9"])
    t.check("多个问题逐行列出", err is not None and len(str(err).splitlines()) == 2)
    # 没有任何办法把角色闸门类参数塞进命令行(这些选项根本不存在)
    for args in (["--requireslayer"], ["--maxlevel", "20"], ["--netroot", "x"], ["--force"], ["--charwrite"], ["--live"]):
        t.check("没有这个选项:%s" % args[0], bad(args))
    t.check("--help 不走 parse_cli", bad(["--help"]))


# --------------------------------------------------------------------------- 参数映射


def _t_mapping(t: _T, m) -> None:
    pt = m.player_passthru
    auto = m.parse_cli(["--mode", "auto"])
    t.check("auto 默认透传参数", pt(auto) == ["-dnfonlineauto", "-dnfonlineauto-char", "0", "-dnfonlineauto-settle", "retry,town",
                                         "-dnfonlinemaxdungeonseconds", "90", "-dnfquitafter", "100"])
    full = m.parse_cli(["--mode", "auto", "--kill-limit", "5", "--start-room-only", "--run-cap", "45", "--quit-after", "120",
                        "--settle", "town", "--no-damage"])
    t.check("auto 带上限与只清起始房", pt(full) == [
        "-dnfonlineauto", "-dnfonlineauto-char", "0", "-dnfonlineauto-settle", "town", "-dnfonlinemaxdungeonseconds", "45",
        "-dnfonlineauto-killlimit", "5", "-dnfonlineauto-startroomonly", "-dnfquitafter", "120", "-dnfnodamage"])
    town = m.parse_cli(["--mode", "auto", "--town-only", "--town-sec", "12", "--quit-after", "60"])
    t.check("只进城透传参数", pt(town) == ["-dnfonlineauto", "-dnfonlineauto-char", "0", "-dnfonlineauto-settle", "retry,town",
                                       "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "12", "-dnfquitafter", "60"])
    t.check("只进城没有副本时长参数", "-dnfonlinemaxdungeonseconds" not in pt(town))
    t.check("手动默认没有透传参数", pt(m.parse_cli([])) == [])
    t.check("手动 --no-damage 只带 -dnfnodamage", pt(m.parse_cli(["--no-damage"])) == ["-dnfnodamage"])
    t.check("默认伤害开:没有 -dnfnodamage", "-dnfnodamage" not in pt(auto))

    repo = Path("/R")
    la = m.launcher_argv
    t.check("手动默认的启动器命令", la(m.parse_cli([]), repo, "/D", 111, 222, "") == [
        "bash", "/R/tools/play-online-mac.sh", "--netroot", "/D", "--netport", "111", "--dirport", "222",
        "--window", "960x720", "--no-serverui", "--shots"])
    t.check("手动 + 真界面 + 定时截图 + HUD", la(m.parse_cli(["--serverui", "--shots-every", "3", "--hud"]), repo, "/D", 1, 2, "") == [
        "bash", "/R/tools/play-online-mac.sh", "--netroot", "/D", "--netport", "1", "--dirport", "2", "--window", "960x720",
        "--shots", "--shots-every", "3", "--hud"])
    a = la(auto, repo, "/D", 1, 2, "x.app")
    t.check("auto 的启动器命令", a[:4] == ["bash", "/R/tools/play-online-mac.sh", "--app", "x.app"] and "--shots-every" in a
            and a[a.index("--shots-every") + 1] == "2" and "--no-serverui" in a and "--" in a and a[a.index("--") + 1:] == pt(auto))
    t.check("没给 --app 就不带 --app", "--app" not in la(auto, repo, "/D", 1, 2, ""))

    # 矩阵:所有合法的选项组合,启动器命令都过自检,且不含任何被禁止的参数
    forbidden_words = ("maxlevel", "requireslayer")
    valid = 0
    with _tmpdir() as base:
        repo2, _ = _fake_repo(base)
        devroot = base / "devroot"
        devroot.mkdir()
        for mode, town, kill, room, nodmg, hud, sui, job in itertools.product(
                ("manual", "auto"), (False, True), (0, 7), (False, True), (False, True), (False, True), (False, True), (2, 5)):
            args = ["--job", str(job)]
            if mode == "auto":
                args += ["--mode", "auto"]
            if town:
                args += ["--town-only"]
            if kill:
                args += ["--kill-limit", str(kill)]
            if room:
                args += ["--start-room-only"]
            if nodmg:
                args += ["--no-damage"]
            if hud:
                args += ["--hud"]
            if sui:
                args += ["--serverui"]
            try:
                cfg = m.parse_cli(args)
            except m.UsageError:
                continue
            valid += 1
            argv = m.launcher_argv(cfg, repo2, str(devroot), 4001, 4002, "")
            problems = m.check_launcher_argv(argv, str(devroot), 4001, 4002, repo2)
            ok = (not problems and not any(x in m.FORBIDDEN_LAUNCHER_OPTIONS for x in argv)
                  and not any(w in " ".join(argv) for w in forbidden_words)
                  and "--netroot" in argv and "--netport" in argv and "--dirport" in argv)
            t.check("组合通过自检:%s" % " ".join(args), ok, ";".join(problems))
    t.check("矩阵里有足够多的合法组合", valid >= 20, "只有 %d 个" % valid)


# --------------------------------------------------------------------------- 启动器命令自检(护栏)


def _without(argv: List[str], flag: str) -> List[str]:
    i = argv.index(flag)
    return argv[:i] + argv[i + 2:]


def _t_guard(t: _T, m) -> None:
    with _tmpdir() as base:
        repo, _ = _fake_repo(base)
        devroot = base / "devroot"
        devroot.mkdir()
        argv = m.launcher_argv(m.parse_cli(["--mode", "auto"]), repo, str(devroot), 5001, 5002, "")

        def chk(a, root=None, netport=5001, dirport=5002, **kw):
            return m.check_launcher_argv(a, str(root or devroot), netport, dirport, repo, **kw)

        def flagged(a, word, **kw) -> bool:
            return any(word in p for p in chk(a, **kw))

        t.check("合格的命令没有违规", chk(argv) == [])
        for flag in ("--netroot", "--netport", "--dirport"):
            t.check("缺 %s 被拒" % flag, flagged(_without(argv, flag), flag))
        dup = list(argv)
        dup[2:2] = ["--netroot", str(devroot)]
        t.check("重复 --netroot 被拒", flagged(dup, "--netroot"))
        t.check("--netroot 指向别处被拒", flagged(argv[:argv.index("--netroot") + 1] + [str(repo)] + argv[argv.index("--netroot") + 2:], "临时开发根"))
        # 开发根本身不合格
        to_repo = argv[:argv.index("--netroot") + 1] + [str(repo)] + argv[argv.index("--netroot") + 2:]
        t.check("开发根 = 仓库根被拒", flagged(to_repo, "仓库", root=repo))
        to_base = argv[:argv.index("--netroot") + 1] + [str(base)] + argv[argv.index("--netroot") + 2:]
        t.check("开发根是仓库的上级被拒", flagged(to_base, "仓库", root=base))
        inner = repo / "dev"
        inner.mkdir()
        to_inner = argv[:argv.index("--netroot") + 1] + [str(inner)] + argv[argv.index("--netroot") + 2:]
        t.check("开发根在仓库里面被拒", flagged(to_inner, "仓库", root=inner))
        elsewhere = base / "elsewhere"
        elsewhere.mkdir()
        t.check("开发根不在临时目录里被拒", flagged(argv, "系统临时目录", tmp_base=str(elsewhere)))
        t.check("开发根在指定的临时目录里则通过", chk(argv, tmp_base=str(base)) == [])
        # "在之内"必须是真包含:目录不在自己之内、名字前缀相同的兄弟目录也不算在内
        t.check("_inside(x, x) 为假:目录不在它自己之内", m._inside(str(base), str(base)) is False and m._inside(str(devroot), str(devroot)) is False)
        t.check("_inside:真子目录为真,反过来为假", m._inside(str(devroot), str(base)) is True and m._inside(str(base), str(devroot)) is False)
        t.check("_inside:只是名字前缀相同的兄弟目录不算在内", m._inside(str(base / "devroot2"), str(devroot)) is False)
        t.check("开发根恰好就是临时目录本身:被拒,原因是'临时开发根不在系统临时目录之内'",
                "临时开发根不在系统临时目录之内" in chk(argv, tmp_base=str(devroot)))
        t.check("开发根目录不存在被拒", flagged(argv[:argv.index("--netroot") + 1] + [str(base / "nope")] + argv[argv.index("--netroot") + 2:],
                                          "已存在的目录", root=base / "nope"))
        # 端口
        t.check("频道端口对不上被拒", flagged(argv, "--netport", netport=5999))
        t.check("目录端口对不上被拒", flagged(argv, "--dirport", dirport=5999))
        for port, expect in ((1, True), (65535, True), (0, False), (65536, False)):
            a = m.launcher_argv(m.parse_cli([]), repo, str(devroot), port, 5002, "")
            t.check("端口 %d %s" % (port, "通过" if expect else "被拒"), (chk(a, netport=port) == []) == expect)
        # 被禁止的启动器选项
        for opt in m.FORBIDDEN_LAUNCHER_OPTIONS:
            t.check("带 %s 被拒" % opt, flagged(argv[:2] + [opt] + argv[2:], opt))
        # 被禁止的播放器参数:无论在 -- 前后、是否带等号
        for bad in m.FORBIDDEN_PASSTHRU:
            t.check("末尾追加 %s 被拒" % bad, flagged(argv + [bad, "1"], bad))
            t.check("-- 之前插入 %s 被拒" % bad, flagged(argv[:2] + [bad] + argv[2:], bad))
            t.check("%s=1 写法被拒" % bad, flagged(argv + [bad + "=1"], bad))
        t.check("角色闸门参数名都在禁止表里", all(w in m.FORBIDDEN_PASSTHRU for w in ("-dnfonlineauto-maxlevel", "-dnfonlineauto-requireslayer")))
        # 上面的循环都是"对表里现有的每一项各测一遍":表缩小了,循环跟着缩小,少一项也发现不了。所以把表的内容字面钉在这里。
        t.check("FORBIDDEN_LAUNCHER_OPTIONS 恰好是 --force、--charwrite、--live 三项(改禁止表要有意识地同步改这里)",
                set(m.FORBIDDEN_LAUNCHER_OPTIONS) == {"--force", "--charwrite", "--live"})
        t.check("FORBIDDEN_PASSTHRU 恰好是九项:角色闸门两个、联网目标四个(-dnfnetroot、-dnfnetport、-dnfdirport、-dnfdir)、允许写角色、日志重定向、"
                "按键时间表(只有 check_launcher_argv 的 allowed_keys 例外放行)(改禁止表要有意识地同步改这里)",
                set(m.FORBIDDEN_PASSTHRU) == {"-dnfonlineauto-maxlevel", "-dnfonlineauto-requireslayer", "-dnfnetroot", "-dnfnetport",
                                              "-dnfdirport", "-dnfdir", "-dnfallowcharwrite", "-logFile", "-dnfonlineauto-keys"}
                and len(m.FORBIDDEN_PASSTHRU) == 9)
        # 命令本身
        t.check("换了启动器路径被拒", flagged(argv[:1] + [str(repo / "tools" / "other.sh")] + argv[2:], "play-online-mac.sh"))
        t.check("不是 bash 被拒", flagged(["sh"] + argv[1:], "play-online-mac.sh"))
        t.check("空命令被拒", len(chk([])) > 0)

        # guarded_launch:不合格时 spawn 一次都不调用,退出码是 2;合格时恰好调用一次
        calls: List[object] = []

        def stub(a):
            calls.append(a)
            return "PLAYER"

        t.check("合格时启动一次并返回启动结果", m.guarded_launch(argv, str(devroot), 5001, 5002, repo, stub) == "PLAYER" and len(calls) == 1)
        before = len(calls)
        err = _raises(m.RunError, m.guarded_launch, _without(argv, "--netroot"), str(devroot), 5001, 5002, repo, stub)
        t.check("缺 --netroot:拒绝启动、退出码 2、没调用 spawn", err is not None and err.code == m.EXIT_USAGE == 2 and len(calls) == before)
        err = _raises(m.RunError, m.guarded_launch, argv + ["-dnfonlineauto-maxlevel", "20"], str(devroot), 5001, 5002, repo, stub)
        t.check("带角色闸门参数:拒绝启动、退出码 2、没调用 spawn", err is not None and err.code == 2 and len(calls) == before)


# --------------------------------------------------------------------------- 进程表与预检


_PS_SAMPLE = """\
  PID  PPID  PGID STAT     ELAPSED COMM
    1     0     1 Ss    10-02:03:04 /sbin/launchd
 4242     1  4242 S+         00:10 /Applications/Some App/DnfTownDemo.app/Contents/MacOS/DnfTownDemo
 4300  4242  4242 Z          00:09 (dnf-netprobe)
garbage line
 7 8 9 S 00:01
"""


def _t_process_table(t: _T, m) -> None:
    P = m.Proc
    procs = m.parse_ps(_PS_SAMPLE)
    t.check("ps 解析:表头与坏行被跳过、路径里的空格保留", [p.pid for p in procs] == [1, 4242, 4300]
            and procs[1].comm.endswith("Some App/DnfTownDemo.app/Contents/MacOS/DnfTownDemo") and procs[1].etime == "00:10"
            and procs[0].etime == "10-02:03:04" and procs[1].pgid == 4242 and procs[2].state == "Z")
    live = m.ps_snapshot()
    me = [p for p in live if p.pid == os.getpid()]
    t.check("真实 ps 能解析出自己", len(me) == 1 and me[0].pgid == os.getpgrp() and not m._is_zombie(me[0]))

    hit = P(4242, 1, 4242, "S+", "00:10", "/Applications/Some App/DnfTownDemo.app/Contents/MacOS/DnfTownDemo")
    table = [
        P(1, 0, 1, "Ss", "1-00:00", "/sbin/launchd"),
        hit,
        P(4300, 1, 4300, "Z", "00:09", "DnfTownDemo"),
        P(4400, 1, 4400, "S", "00:09", "DnfTownDemoHelper"),
        P(4401, 1, 4401, "S", "00:09", "xdnf-netprobe"),
        P(4403, 1, 4403, "S", "00:09", "dotnet"),
    ]
    t.check("只有进程名完全相等的活进程算命中", [p.pid for p in m.find_forbidden(table)] == [4242])
    t.check("dnf-netprobe(带路径)也算命中", [p.pid for p in m.find_forbidden(table + [P(4402, 1, 4402, "S", "00:01", "/usr/local/bin/dnf-netprobe")])] == [4242, 4402])
    t.check("没有命中时是空表", m.find_forbidden(table[:1] + table[3:]) == [])

    # 进程守卫:有就拒绝(退出码 3、只打印 pid 与名字),没有就放行;任何情况下都不发信号
    sent: List[tuple] = []
    real_kill, real_killpg = os.kill, os.killpg
    os.kill = lambda *a, **k: sent.append(("kill", a))  # type: ignore[assignment]
    os.killpg = lambda *a, **k: sent.append(("killpg", a))  # type: ignore[assignment]
    try:
        rc, out = _capture(lambda: m.process_guard(_deps(m, table)))
        t.check("机器上有 DnfTownDemo:退出码 3", rc == 3 == m.EXIT_PLAYER_RUNNING)
        t.check("提示里有 pid 与进程名,没有路径", "4242" in out and "DnfTownDemo" in out and "Some App" not in out and "Contents/MacOS" not in out)
        rc, out = _capture(lambda: m.process_guard(_deps(m, table[:1])))
        t.check("没有时放行", rc == 0 and out == "")
        with _tmpdir() as base:
            repo, _ = _fake_repo(base)
            cfg = m.parse_cli([])
            rc, out = _capture(lambda: m.preflight(cfg, repo, _deps(m, table)))
            t.check("预检:有播放器 → 3", rc == 3)
    finally:
        os.kill, os.killpg = real_kill, real_killpg
    t.check("进程守卫与预检期间没有发出任何信号", sent == [], str(sent))

    # 预检的各个出口
    with _tmpdir() as base:
        repo, data = _fake_repo(base)
        cfg = m.parse_cli([])

        def pre(deps=None, cfg_=None, repo_=None):
            rc_, out_ = _capture(lambda: m.preflight(cfg_ or cfg, repo_ or repo, deps or _deps(m)))
            return rc_, out_

        rc, out = pre()
        t.check("预检全部通过 → 0", rc == 0 and "预检" in out)
        t.check("预检输出不含临时路径", str(base) not in out)
        rc, out = pre(_deps(m, probe="blocked"))
        t.check("读数据被挡 → 67", rc == 67 == m.EXIT_DOCS_BLOCKED and "隐私" in out and str(base) not in out)
        rc, _ = pre(_deps(m, probe="unreadable"))
        t.check("读不到数据 → 2", rc == 2)
        rc, _ = pre(_deps(m, platform="linux"))
        t.check("非 macOS → 2", rc == 2)
        rc, _ = pre(_deps(m, dotnet=None))
        t.check("没有 dotnet → 2", rc == 2)
        rc, _ = pre(cfg_=m.parse_cli(["--app", str(base / "nope.app")]))
        t.check("--app 指到不存在的地方 → 2", rc == 2)
        good_app = base / "ok.app"
        (good_app / "Contents" / "MacOS").mkdir(parents=True)
        rc, _ = pre(cfg_=m.parse_cli(["--app", str(good_app)]))
        t.check("--app 指到有效的 .app → 0", rc == 0)
        rc, _ = pre(_deps(m, table), cfg_=m.parse_cli(["--app", str(good_app)]))
        t.check("有播放器时即使参数都对也是 3", rc == 3)
        (repo / "local.env").write_text("OTHER=1\n")
        rc, _ = pre()
        t.check("local.env 里没有 DNF_DIR → 2", rc == 2)
        (repo / "local.env").unlink()
        rc, _ = pre()
        t.check("没有 local.env → 2", rc == 2)
        (repo / "local.env").write_text("DNF_DIR=%s\n" % (base / "emptydata"))
        (base / "emptydata").mkdir()
        rc, _ = pre()
        t.check("数据目录里没有 Config.toml 也没有 Script.pvf → 2", rc == 2)
        (repo / "local.env").write_text("DNF_DIR=%s\n" % data)
        (repo / "tools" / "play-online-mac.sh").unlink()
        rc, _ = pre()
        t.check("找不到启动器 → 2", rc == 2)

        # 读取 local.env:只取 DNF_DIR 的值
        env_file = base / "e.env"
        for text, expect in (("DNF_DIR=/a/b\n", "/a/b"), ('export DNF_DIR="/a b"\n', "/a b"), ("DNF_DIR='/x'\n", "/x"),
                             ("# DNF_DIR=/no\nOTHER=2\n", None), ("DNF_DIRX=/no\n", None), ("", None)):
            env_file.write_text(text)
            t.check("read_dnf_dir %r" % text, m.read_dnf_dir(env_file) == expect)
        t.check("read_dnf_dir 文件不存在 → None", m.read_dnf_dir(base / "missing.env") is None)

        # 环境变量清洗
        scrubbed = m.scrub_env({"PATH": "/bin", "HOME": "/h", "TMPDIR": "/t", "LANG": "C", "DOTNET_ROOT": "/d", "USER": "u",
                                "FOO_API_KEY": "1", "MY_TOKEN": "1", "SECRET_X": "1", "DB_PASSWORD": "1", "SSH_AUTH_SOCK": "1",
                                "CURSOR_THING": "1", "T3_THING": "1", "GITHUB_CREDENTIALS": "1"})
        t.check("环境变量清洗:敏感名字被去掉", not any(k in scrubbed for k in (
            "FOO_API_KEY", "MY_TOKEN", "SECRET_X", "DB_PASSWORD", "SSH_AUTH_SOCK", "CURSOR_THING", "T3_THING", "GITHUB_CREDENTIALS")))
        t.check("环境变量清洗:必要的变量保留并补上 dotnet 开关", all(k in scrubbed for k in ("PATH", "HOME", "TMPDIR", "LANG", "DOTNET_ROOT", "USER"))
                and scrubbed.get("DOTNET_NOLOGO") == "1")


# --------------------------------------------------------------------------- 夹具参数、就绪文件、回环核对


def _t_fixture_ready(t: _T, m) -> None:
    base_tokens = ["--job", "2", "--level", "85", "--equip", "10=1", "--skill", "0=1:1", "--skill", "1=2:3", "--sp", "1234"]
    v = m.validate_fixture_tokens
    t.check("合成的合格参数", v(base_tokens) == [])
    t.check("不带 --level/--sp 也合格", v(["--job", "5", "--equip", "10=1", "--skill", "0=1:1"]) == [])
    t.check("空参数被拒", v([]) != [])
    t.check("不认识的项被拒(例如 --write-dev-root)", v(base_tokens + ["--write-dev-root", "x"]) != [])
    t.check("--skill 格式不对被拒", v(["--job", "2", "--equip", "10=1", "--skill", "0=1"]) != [])
    t.check("--equip 格式不对被拒", v(["--job", "2", "--equip", "10", "--skill", "0=1:1"]) != [])
    t.check("缺 --skill 被拒", v(["--job", "2", "--equip", "10=1"]) != [])
    t.check("缺 --equip 被拒", v(["--job", "2", "--skill", "0=1:1"]) != [])
    t.check("缺 --job 被拒", v(["--equip", "10=1", "--skill", "0=1:1"]) != [])
    t.check("重复 --job 被拒", v(base_tokens + ["--job", "5"]) != [])
    t.check("旗标缺值被拒", v(base_tokens + ["--sp"]) != [])
    t.check("取值不是数字被拒", v(["--job", "x", "--equip", "10=1", "--skill", "0=1:1"]) != [])
    many = ["--job", "2", "--equip", "10=1"] + ["--skill", "0=1:1"] * 255
    t.check("255 个技能项合格", v(many) == [])
    t.check("256 个技能项被拒", v(many + ["--skill", "0=1:1"]) != [])

    p = m.parse_ready
    ok, why = p("gateway_port=1\nchannel_port=5001\ndir_port=5002\nextra=zzz\n")
    t.check("就绪文件合格", ok == {"channel_port": 5001, "dir_port": 5002} and why == "")
    t.check("就绪文件缺 dir_port", p("channel_port=5001\n")[0] is None)
    t.check("就绪文件缺 channel_port", p("dir_port=5001\n")[0] is None)
    t.check("端口不是整数", p("channel_port=abc\ndir_port=1\n")[0] is None)
    t.check("端口 0 被拒", p("channel_port=0\ndir_port=1\n")[0] is None)
    t.check("端口 65536 被拒", p("channel_port=65536\ndir_port=1\n")[0] is None)
    t.check("端口边界 1 与 65535 合格", p("channel_port=1\ndir_port=65535\n")[0] == {"channel_port": 1, "dir_port": 65535})
    t.check("空文件被拒", p("")[0] is None)

    sample = "p123\nf5\nn127.0.0.1:5000\nf6\nn[::1]:5001\nf7\nn*:5002\nf8\nn127.0.0.1:5003 (LISTEN)\nxjunk\n"
    listeners = m.parse_lsof(sample)
    t.check("lsof 解析", listeners == [("127.0.0.1", 5000), ("::1", 5001), ("*", 5002), ("127.0.0.1", 5003)])
    t.check("回环地址全部合格", m.verify_loopback([("127.0.0.1", 5000), ("::1", 5001), ("127.0.0.2", 5002)], [5000, 5001]) == [])
    t.check("通配地址被拒", m.verify_loopback(listeners, [5000]) != [])
    t.check("0.0.0.0 被拒", m.verify_loopback([("0.0.0.0", 5000)], [5000]) != [])
    t.check("局域网地址被拒", m.verify_loopback([("192.168.1.5", 5000)], [5000]) != [])
    t.check("没有查到监听口按不合格处理", m.verify_loopback([], [5000]) != [])
    t.check("预期的端口没在监听被拒", m.verify_loopback([("127.0.0.1", 5000)], [5000, 5001]) != [])
    t.check("lsof 输出里没有监听行得到空表", m.parse_lsof("p1\nf2\n") == [])


# --------------------------------------------------------------------------- 日志摘要


_LOG_SAMPLE = """\
DNF_ONLINE stage=login
DNF_ONLINE stage=town
DNF_HUD town ready skills=3
DNF_ONLINE stage=dungeon event=jobcombat job=2 profile=on
DNF_ONLINE stage=dungeon event=jobcombat job=5 profile=off reason=NoProfile
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=7 hit=1 air=0
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=7 hit=0 air=1
DNF_ONLINE stage=dungeon status kills=3
DNF_ONLINE stage=dungeon status kills=12
Foo.BarException at Baz
 Exception at nothing
kills=99
DNF_ONLINE result=ok stage=settle elapsedMs=1234
DNF_ONLINE_AUTO bound=killlimit
"""

# 联网房间击杀行的真实形状(逐字照真实日志的行格式,数字是虚构的):三局——第一局打完走了离开,第二局被总时限截断
# (有未计数),第三局日志就停在半路(没有离开行)。local= 是怪的本地编号,不是计数。
_KILL_LOG = """\
DNF_NET stage=combat begin monsters=3 duplicateNumbers=0
DNF_NET stage=combat event=KillSent local=2 sent=1 confirmed=0 total=3
Dnf.Net.Session.OnlineDungeonCombat/<ReportKillAsync>d__147:MoveNext () (at x.cs:908)
DNF_NET stage=combat event=KillConfirmed local=2 sent=1 confirmed=1 total=3
DNF_NET stage=combat event=KillSent local=0 sent=2 confirmed=1 total=3
DNF_NET stage=combat event=KillSent local=1 sent=3 confirmed=1 total=3
DNF_NET stage=combat event=KillConfirmed local=0 sent=3 confirmed=2 total=3
DNF_NET stage=combat event=KillConfirmed local=1 sent=3 confirmed=3 total=3
DNF_NET stage=combat event=MapCleared sent=3 confirmed=3 total=3
DNF_NET stage=combat done outcome=ReturnReady phase=Settled monsters=3 sent=3 confirmed=3 refused=0 blocked=0 outOfOrder=0 duplicate=0 unknownNumber=0 malformed=0 passthrough=0 heartbeats=0 envelopes=0/0 innerSkipped=0 frames=13 passIds=-
DNF_ONLINE stage=dungeon event=leave reason=ReturnReady reported=3 dropped=0 rooms=1 result=Succeeded reward=Succeeded
DNF_NET stage=combat begin monsters=2 duplicateNumbers=0
DNF_NET stage=combat event=KillSent local=9 sent=1 confirmed=0 total=2
DNF_NET stage=combat event=KillConfirmed local=9 sent=1 confirmed=1 total=2
DNF_NET stage=combat done outcome=Timeout phase=Fighting monsters=2 sent=1 confirmed=1 refused=0
DNF_ONLINE stage=dungeon event=leave reason=RunCap reported=1 dropped=1 rooms=1
DNF_NET stage=combat begin monsters=4 duplicateNumbers=0
DNF_NET stage=combat event=KillSent local=3 sent=1 confirmed=0 total=4
DNF_NET stage=combat event=KillSent local=0 sent=2 confirmed=0 total=4
"""


def _run_tuple(r) -> tuple:
    return (r["monsters"], r["sent"], r["confirmed"], r["reported"], r["dropped"], r["reason"], r["outcome"])


def _t_logs(t: _T, m) -> None:
    info = m.summarize_log(_LOG_SAMPLE)
    t.check("阶段先后", info["stages"] == ["login", "town", "dungeon"])
    t.check("结局词与结束原因词", info["result"] == ("ok", "settle") and info["bound"] == "killlimit")
    t.check("profile on/off 与原因词", (info["profile_on"], info["profile_off"], info["profile_off_reasons"]) == (1, 1, {"NoProfile": 1}))
    t.check("枪弹条数", (info["gunshots"], info["gunshot_hits"], info["gunshot_ground"], info["gunshot_air"]) == (2, 1, 1, 1))
    t.check("kills= 字样不再当击杀数(V1-b 之前取它的最大值,真实日志里没有这种行,摘要恒为 0)",
            info["runs"] == [] and info["kills_total"] == 0)
    t.check("DNF_HUD 的 skills=3 里含 kills= 四个字母,不会被当成击杀", m.summarize_log("DNF_HUD town ready skills=3\n")["runs"] == [])
    t.check("降级异常只数 Foo.BarException at 这一行", info["exceptions"] == 1)
    empty = m.summarize_log("")
    t.check("空日志全是零", (empty["stages"], empty["result"], empty["gunshots"], empty["runs"], empty["kills_total"], empty["exceptions"])
            == ([], None, 0, [], 0, 0))
    lines = m.format_summary(info, 47, 0, "播放器自己退出", 0)
    text = "\n".join(lines)
    t.check("摘要内容", "截图: 47 张" in text and "profile=on 1 次,profile=off 1 次(原因词 NoProfile×1)" in text
            and "共 2 条(命中 1、地面连段 1、跳射 1)" in text and "login → town → dungeon" in text and "result=ok stage=settle" in text)
    t.check("没有战斗行时摘要明说", "击杀: 日志里没有战斗行" in text)
    t.check("摘要里没有路径", "/" not in text.replace("→", ""))
    t.check("异常类型只取类型名、不带消息", m.exception_types("System.InvalidOperationException: bad 12345678\nplain\n") == ["System.InvalidOperationException"])
    t.check("没有异常时是空表", m.exception_types("nothing here") == [])
    t.check("假服日志异常关键词计数", m.count_exceptions("a\nSystem.XException: m\nUnhandled stuff\nfine\n") == 2)

    sample = ["== 联网手动试玩 ==", "  日志: out/playtest/player-20260101-000000.log",
              "  截图: out/playtest/shots-20260101-000000/(游戏里按 F10 或 Ctrl+Shift+O 截图)",
              "截图:已保存 5 张,目录 out/playtest/shots-99/;最后几条 DNF_SHOT 行"]
    log, shots = m.launcher_artifacts(sample, Path("/R"))
    t.check("从启动器输出取日志与截图目录", str(log) == "/R/out/playtest/player-20260101-000000.log"
            and str(shots) == "/R/out/playtest/shots-20260101-000000")
    t.check("收尾的『截图:已保存』行不会被当成截图目录", m.launcher_artifacts(sample[3:], Path("/R")) == (None, None))
    t.check("没有相关行时得到 (None, None)", m.launcher_artifacts(["x"], Path("/R")) == (None, None))
    with _tmpdir() as base:
        (base / "a.png").write_bytes(b"x")
        (base / "b.PNG").write_bytes(b"x")
        (base / "c.png").write_bytes(b"x")
        (base / "d.txt").write_text("x")
        t.check("数截图只数 png", m.count_shots(base) == 3)
        t.check("截图目录不存在得 0", m.count_shots(base / "nope") == 0 and m.count_shots(None) == 0)


# --------------------------------------------------------------------------- 击杀数摘要(V1-b:改读真实来源)


def _t_kills(t: _T, m) -> None:
    info = m.summarize_log(_KILL_LOG)
    runs = info["runs"]
    t.check("三局都认出来了", len(runs) == 3)
    if len(runs) == 3:
        t.check("第一局:打完离开,上报 3、确认 3、怪 3、未计 0、离开原因 ReturnReady",
                _run_tuple(runs[0]) == (3, 3, 3, 3, 0, "ReturnReady", "ReturnReady"))
        t.check("第二局:被截断,上报 1、未计 1;local=9 是怪的本地编号,不是计数",
                _run_tuple(runs[1]) == (2, 1, 1, 1, 1, "RunCap", "Timeout"))
        t.check("第三局:日志停在半路,没有离开行,reported 为 None、取已上报的 sent=2",
                _run_tuple(runs[2]) == (4, 2, 0, None, 0, None, None) and m.run_kills(runs[2]) == 2)
        t.check("合计 = 3 + 1 + 2", info["kills_total"] == 6)
        t.check("击杀数不取 local= 的值(local=9 的那一局只有 1 个)", m.run_kills(runs[1]) == 1)
    kill_lines = m.format_kill_lines(info)
    text = "\n".join(kill_lines)
    t.check("击杀摘要只有一行", len(kill_lines) == 1)
    t.check("击杀摘要:共 3 局、合计 6", "共 3 局,合计 6" in text)
    t.check("击杀摘要:第一局写法", "第 1 局 3(怪 3、确认 3、离开原因 ReturnReady)" in text)
    t.check("击杀摘要:第二局写出未计数与离开原因", "第 2 局 1(怪 2、确认 1、未计 1、离开原因 RunCap)" in text)
    t.check("击杀摘要:没走到离开的局明说", "第 3 局 2(怪 4、确认 0;没走到离开副本,取已上报数)" in text)
    t.check("击杀摘要里没有路径", "/" not in text)
    full = "\n".join(m.format_summary(info, 5, 0, "播放器自己退出", 0))
    t.check("完整摘要里带着击杀行、旧的『日志里出现的最大值』写法没了", "击杀(上报给服务端的只数" in full and "最大值" not in full)

    # 缺 combat begin(日志从中间开始):只有击杀行也要新开一局,不丢数
    only = m.summarize_log("DNF_NET stage=combat event=KillSent local=4 sent=1 confirmed=0 total=10\n"
                           "DNF_NET stage=combat event=KillConfirmed local=4 sent=1 confirmed=1 total=10\n")
    t.check("没有 begin 行也记一局", len(only["runs"]) == 1 and _run_tuple(only["runs"][0]) == (10, 1, 1, None, 0, None, None))
    # 只有离开行(没有任何战斗行):也是一局,数取 reported
    leave_only = m.summarize_log("DNF_ONLINE stage=dungeon event=leave reason=Quit reported=0 dropped=0 rooms=1\n")
    t.check("只有离开行也记一局(0 个击杀)", len(leave_only["runs"]) == 1 and m.run_kills(leave_only["runs"][0]) == 0
            and leave_only["runs"][0]["reason"] == "Quit")
    # 离开之后的新击杀行属于下一局,不会改写已经离开的那一局
    after = m.summarize_log("DNF_NET stage=combat begin monsters=2\n"
                            "DNF_NET stage=combat event=KillSent local=0 sent=2 confirmed=2 total=2\n"
                            "DNF_ONLINE stage=dungeon event=leave reason=ReturnReady reported=2 dropped=0 rooms=1\n"
                            "DNF_NET stage=combat event=KillSent local=1 sent=1 confirmed=0 total=2\n")
    t.check("离开之后的击杀行另起一局", len(after["runs"]) == 2 and m.run_kills(after["runs"][0]) == 2 and m.run_kills(after["runs"][1]) == 1)
    # 反例:形状不对的行不会被数进去、也不会让解析器出错
    junk = m.summarize_log("DNF_NET stage=combat event=KillSent local=1 sent=x confirmed=0 total=2\n"
                           "DNF_NET stage=combat event=KillSent local=1 sent=1 confirmed=0\n"
                           "stage=combat event=KillSent sent=1 confirmed=0 total=2\n"
                           "stage=combat event=KillSent local=1 sent=1 confirmed=0 total=2\n"
                           "DNF_ONLINE stage=dungeon event=leave reason=X reported=-1 dropped=0\n"
                           "DNF_NET stage=room bot state=stopped reason=x kills=7\n")
    t.check("形状不对的行不记数", junk["runs"] == [] and junk["kills_total"] == 0)
    # 一局里 sent / confirmed 只增不减(两条行到达的先后可能交错)
    inter = m.summarize_log("DNF_NET stage=combat begin monsters=3\n"
                            "DNF_NET stage=combat event=KillConfirmed local=1 sent=3 confirmed=3 total=3\n"
                            "DNF_NET stage=combat event=KillSent local=0 sent=2 confirmed=2 total=3\n")
    t.check("sent / confirmed 取各自的最大值(后到的行数字更小也不回退)", _run_tuple(inter["runs"][0])[:3] == (3, 3, 3))
    # 走到离开的局取 reported(= 结算页的"击杀 N"),不取最后一条击杀行的 sent:这里 sent=3、reported=2、未计 1
    pref = m.summarize_log("DNF_NET stage=combat begin monsters=3\n"
                           "DNF_NET stage=combat event=KillSent local=0 sent=3 confirmed=1 total=3\n"
                           "DNF_ONLINE stage=dungeon event=leave reason=RunCap reported=2 dropped=1 rooms=1\n")
    t.check("走到离开的局取 reported,不取 sent", len(pref["runs"]) == 1 and m.run_kills(pref["runs"][0]) == 2 and pref["kills_total"] == 2)
    # 缺离开行时,新的 begin 照样另起一局(不把两局的击杀混在一起)
    cut = m.summarize_log("DNF_NET stage=combat begin monsters=3\n"
                          "DNF_NET stage=combat event=KillSent local=0 sent=1 confirmed=0 total=3\n"
                          "DNF_NET stage=combat begin monsters=5\n"
                          "DNF_NET stage=combat event=KillSent local=2 sent=1 confirmed=0 total=5\n")
    t.check("没有离开行时,新的 begin 也另起一局", [(r["monsters"], r["sent"]) for r in cut["runs"]] == [(3, 1), (5, 1)])
    # 离开原因词只允许枚举字符(夹具参数之类不会混进摘要)
    odd = m.summarize_log("DNF_ONLINE stage=dungeon event=leave reason=Re/turn reported=1 dropped=0\n")
    t.check("离开原因里有斜杠的行不记数(摘要里不会出现路径形状)", odd["runs"] == [])
    # 摘要写法对"没有战斗"与"有战斗"两侧对称:空表一行明说,有数据时不再出现那句话
    t.check("没有战斗行的写法", m.format_kill_lines(m.summarize_log("")) == ["  击杀: 日志里没有战斗行(没进副本,或日志不全)"])


# --------------------------------------------------------------------------- 读取预检(真实子进程)


def _t_probe(t: _T, m) -> None:
    with _tmpdir() as base:
        f = base / "Config.toml"
        f.write_text("x\n")
        t.check("普通文件:ok", m.probe_open(str(f), 5.0) == "ok")
        t.check("不存在的文件:unreadable", m.probe_open(str(base / "nope"), 5.0) == "unreadable")
        fifo = base / "fifo"
        os.mkfifo(str(fifo))
        t0 = time.monotonic()
        status = m.probe_open(str(fifo), 1.0)
        elapsed = time.monotonic() - t0
        t.check("open 卡住:blocked", status == "blocked", status)
        t.check("卡住的探针在超时后很快返回", elapsed < 60, "%.1f 秒" % elapsed)
        # 卡在 open 上的读端必须真的被杀掉:没有读端时,非阻塞写开 FIFO 会得到 ENXIO
        try:
            fd = os.open(str(fifo), os.O_WRONLY | os.O_NONBLOCK)
            os.close(fd)
            t.check("卡住的探针已被杀掉", False, "FIFO 上仍有读端")
        except OSError as exc:
            t.check("卡住的探针已被杀掉", exc.errno == errno.ENXIO, str(exc))

        # docs_precheck 的状态映射与"说明里不含路径"
        repo, data = _fake_repo(base / "r")  # 另起一层,避免和上面的文件混在一起
        for probe_status, expect in (("ok", "ok"), ("blocked", "blocked"), ("unreadable", "unreadable")):
            status, message = m.docs_precheck(repo, lambda path, timeout, s=probe_status: s)
            t.check("docs_precheck 映射 %s" % probe_status, status == expect and str(base) not in message)
        status, _ = m.docs_precheck(repo)  # 真探针读真的小文件
        t.check("docs_precheck 用真探针读假数据目录", status == "ok")
        (repo / "local.env").unlink()
        t.check("没有 local.env → config", m.docs_precheck(repo)[0] == "config")

        # 脚本从不读 local.secrets.env,而读得到 local.env(证明监视本身有效)
        opened: List[str] = []
        real_open = io.open

        def spy(file, *a, **k):
            if isinstance(file, (str, bytes, os.PathLike)):
                opened.append(os.fsdecode(file))
            return real_open(file, *a, **k)

        (repo / "local.env").write_text("DNF_DIR=%s\n" % data)
        builtins.open = spy  # type: ignore[assignment]
        io.open = spy  # type: ignore[assignment]
        try:
            m.docs_precheck(repo, lambda path, timeout: "ok")
            _capture(lambda: m.preflight(m.parse_cli([]), repo, _deps(m)))
            _capture(lambda: m.run(m.parse_cli(["--dry-run"]), repo, _deps(m)))
        finally:
            builtins.open = real_open
            io.open = real_open
        t.check("监视有效:读过 local.env", any(p.endswith("local.env") for p in opened))
        t.check("从不读 local.secrets.env", not any("secrets" in p for p in opened), str([p for p in opened if "secrets" in p]))


# --------------------------------------------------------------------------- 进程组清理(真实子进程)


def _sp(m, label: str, script: str):
    return m.spawn(label, ["sh", "-c", script])


def _members(m, child) -> List[int]:
    return [p.pid for p in m.members_of(child.pgid, m.ps_snapshot())]


def _t_groups(t: _T, m) -> None:
    # A. 忽略 SIGTERM 的整组(领头 + 两个孙子):SIGTERM 之后升级成 SIGKILL,最后组里一个成员都不剩
    child = _sp(m, "顽固组", 'trap "" TERM; sleep 120 & sleep 120 & wait')
    t.check("顽固组已起来(至少 2 个成员)", _wait_until(lambda: len(_members(m, child)) >= 2))
    t0 = time.monotonic()
    ok = m.kill_group(child, m.ps_snapshot, grace=1.5, kill_wait=30.0)
    dt = time.monotonic() - t0
    t.check("顽固组被清干净", ok and _members(m, child) == [], str(_members(m, child)))
    t.check("先 SIGTERM 等满宽限期、再 SIGKILL(顽固组忽略了 SIGTERM)", dt >= 1.4, "%.2f 秒" % dt)
    child.popen.wait(timeout=30)

    # B. 旁观者:另一个进程组里同名(sleep)的进程不受影响
    bystander = m.spawn("旁观者", ["sleep", "120"])
    target = _sp(m, "目标", "sleep 120 & wait")
    t.check("旁观者与目标都起来了", _wait_until(lambda: _alive(m, bystander.pid) and len(_members(m, target)) >= 2))
    t.check("旁观者与目标不在同一个进程组", bystander.pgid != target.pgid)
    ok = m.kill_group(target, m.ps_snapshot, grace=3.0, kill_wait=30.0)
    t.check("目标组被清干净", ok and _members(m, target) == [])
    t.check("同名旁观者还活着", _alive(m, bystander.pid))
    t.check("旁观者所在的组只被它自己的清理结束", m.kill_group(bystander, m.ps_snapshot, grace=3.0, kill_wait=30.0) and not _alive(m, bystander.pid))
    target.popen.wait(timeout=30)
    bystander.popen.wait(timeout=30)

    # C. 空组:领头已退出(僵尸)时不发任何信号
    gone = _sp(m, "空组", "exit 0")
    t.check("空组的领头进程已退出", _wait_until(lambda: m.leader_exited(gone, m.ps_snapshot())))
    sent: List[tuple] = []
    ok = m.kill_group(gone, m.ps_snapshot, grace=1.0, killpg=lambda pg, sig: sent.append((pg, sig)))
    t.check("空组直接返回 True、没发任何信号", ok and sent == [], str(sent))
    gone.popen.wait(timeout=30)
    # 对称的例子:组里还有活成员时,先发 SIGTERM、发给记下的组号
    live = _sp(m, "活组", "sleep 120 & wait")
    t.check("活组已起来", _wait_until(lambda: len(_members(m, live)) >= 2))
    sent = []
    real = os.killpg

    def recording(pg, sig):
        sent.append((pg, sig))
        real(pg, sig)

    ok = m.kill_group(live, m.ps_snapshot, grace=10.0, killpg=recording, kill_wait=30.0)
    t.check("活组:第一个信号是 SIGTERM、发给记下的组号", ok and sent and sent[0] == (live.pgid, signal.SIGTERM), str(sent))
    live.popen.wait(timeout=30)

    # D. Session:两个进程组 + 临时目录,清理后都没了;再清理一次是幂等的
    session = m.Session()
    tmp = session.make_tmp()
    t.check("临时目录权限 0700 且在系统临时目录之内", (os.stat(tmp).st_mode & 0o777) == 0o700 and tmp.startswith(os.path.realpath(tempfile.gettempdir())))
    s1 = session.track(_sp(m, "假服", "sleep 120 & wait"), 3.0)
    s2 = session.track(_sp(m, "播放器", "sleep 120 & wait"), 3.0)
    t.check("groups.txt 记下了两个组号", _wait_until(lambda: os.path.isfile(os.path.join(tmp, "groups.txt")))
            and Path(tmp, "groups.txt").read_text().split() == ["假服", str(s1.pgid), "播放器", str(s2.pgid)])
    t.check("两个组都起来了", _wait_until(lambda: len(_members(m, s1)) >= 2 and len(_members(m, s2)) >= 2))
    problems = session.cleanup()
    t.check("Session 清理:没有问题、两个组都没了、临时目录删了", problems == [] and _members(m, s1) == [] and _members(m, s2) == []
            and not os.path.exists(tmp), str(problems))
    t.check("再清理一次是幂等的", session.cleanup() == [])

    # E. 清理失败要如实报告:进程表(假的)一直说组里还有成员
    session = m.Session(snapshot_fn=lambda: [])
    tmp = session.make_tmp()
    stuck = m.spawn("粘住的", ["sleep", "120"])
    session.track(stuck, 0.3)
    session.kill_wait = 0.5
    session.snapshot_fn = lambda: [m.Proc(stuck.pid, 1, stuck.pgid, "S", "00:01", "sleep")]  # 永远显示还活着
    problems = session.cleanup()
    t.check("清理没清干净会被报告", any("没有清干净" in p for p in problems) or any("还有成员" in p for p in problems), str(problems))
    t.check("即使没清干净也删了临时目录", not os.path.exists(tmp))
    if stuck.popen.poll() is None:  # 这是自测自己造的进程,只按自己记下的组号收拾
        os.killpg(stuck.pgid, signal.SIGKILL)
        stuck.popen.wait(timeout=30)

    # F. run_capture 超时时按组杀:孙子进程也得死(subprocess.run 只杀直接子进程)
    with _tmpdir() as base:
        pidfile = base / "gc.pid"
        script = 'sleep 120 & echo $! > "%s"; wait' % pidfile
        err = _raises(subprocess.TimeoutExpired, m.run_capture, ["sh", "-c", script], 6.0)
        t.check("run_capture 超时抛 TimeoutExpired", err is not None)
        gc = int(pidfile.read_text().strip()) if pidfile.exists() else 0
        t.check("超时后孙子进程也被杀掉", gc > 0 and _wait_until(lambda: not _alive(m, gc), 20.0), "孙子 pid %d" % gc)
        rc, out = m.run_capture(["sh", "-c", "echo hi"], 30.0)
        t.check("没超时时正常返回(对称例子)", rc == 0 and out == "hi\n")

        # G. run_capture 被 Ctrl+C 打断时同样按组杀
        pidfile2 = base / "gc2.pid"
        script2 = 'sleep 120 & echo $! > "%s"; wait' % pidfile2

        def raise_interrupt(signum, frame):
            raise KeyboardInterrupt

        old = signal.signal(signal.SIGALRM, raise_interrupt)
        try:
            signal.setitimer(signal.ITIMER_REAL, 6.0)
            err = _raises(KeyboardInterrupt, m.run_capture, ["sh", "-c", script2], 60.0)
        finally:
            signal.setitimer(signal.ITIMER_REAL, 0)
            signal.signal(signal.SIGALRM, old)
        t.check("被中断时 run_capture 把 KeyboardInterrupt 原样抛出", err is not None)
        gc2 = int(pidfile2.read_text().strip()) if pidfile2.exists() else 0
        t.check("被中断后孙子进程也被杀掉", gc2 > 0 and _wait_until(lambda: not _alive(m, gc2), 20.0), "孙子 pid %d" % gc2)

    # H. 清理期间信号被忽略,结束后恢复
    before = signal.getsignal(signal.SIGINT)
    with m._SignalsIgnored():
        inside = signal.getsignal(signal.SIGINT)
    t.check("清理期间忽略 SIGINT,结束后恢复", inside == signal.SIG_IGN and signal.getsignal(signal.SIGINT) == before)

    # I. members_of 只认指定的组号
    procs = [m.Proc(10, 1, 10, "S", "0", "a"), m.Proc(11, 10, 10, "Z", "0", "b"), m.Proc(12, 1, 12, "S", "0", "c")]
    t.check("members_of 只认指定组号的活成员", [p.pid for p in m.members_of(10, procs)] == [10])
    child_like = type("C", (), {"pid": 10})()
    t.check("leader_exited:僵尸领头算已退出", m.leader_exited(child_like, [m.Proc(10, 1, 10, "Z", "0", "a")]) is True)
    t.check("leader_exited:领头还活着", m.leader_exited(child_like, procs) is False)
    t.check("leader_exited:不在进程表里算已退出", m.leader_exited(child_like, procs[2:]) is True)


# --------------------------------------------------------------------------- 临时目录前缀、清理顺序(替身,不起真进程)


def _t_tmp_hygiene(t: _T, m) -> None:
    """临时目录的前缀、权限与位置。前缀是本脚本专属的 dnf-gloop-;别的线的测试用 dnf-gunner-test-<GUID> 这类临时根,
    2026-12-05 的事故就是有人按 dnf-gunner-* 通配清扫系统临时目录、连带删了别人正在用的目录。前缀不能撞,清理也只能删自己记下的那一个。"""
    session = m.Session(snapshot_fn=lambda: [])
    tmp = ""
    try:
        tmp = session.make_tmp()
        name = os.path.basename(tmp)
        t.check("make_tmp:目录名以 dnf-gloop- 开头", name.startswith("dnf-gloop-"))
        t.check("make_tmp:目录名不以 dnf-gunner- 开头(那是别线测试临时根的前缀,撞了前缀就会被别人的通配清扫误伤)", not name.startswith("dnf-gunner-"))
        t.check("make_tmp:权限恰好 0700", (os.stat(tmp).st_mode & 0o777) == 0o700)
        t.check("make_tmp:直接建在系统临时目录之内", os.path.dirname(tmp) == os.path.realpath(tempfile.gettempdir())
                and m._inside(tmp, tempfile.gettempdir()))
        t.check("make_tmp:是已存在的目录", os.path.isdir(tmp))
    finally:
        problems = session.cleanup()
    t.check("make_tmp 建的目录被 cleanup 删掉、没有问题", problems == [] and tmp != "" and not os.path.exists(tmp))

    # cleanup 只删自己记下的那一个目录:把"系统临时目录"指到一个私有目录(tempfile.tempdir),里面放几个别人的目录当诱饵,
    # 清理之后它们必须原封不动——不管是别线测试的 dnf-gunner-test-<GUID>、同前缀的另一个会话,还是不相干的目录。
    with _tmpdir() as base:
        saved_tempdir = tempfile.tempdir
        tempfile.tempdir = str(base)
        try:
            decoys = [base / ("dnf-gunner-test-" + "0123456789abcdef"), base / "dnf-gunner-other", base / "dnf-gloop-another-session", base / "unrelated"]
            for d in decoys:
                d.mkdir()
                (d / "keep.txt").write_text("keep")
            first = m.Session(snapshot_fn=lambda: [])
            second = m.Session(snapshot_fn=lambda: [])
            tmp1, tmp2 = first.make_tmp(), second.make_tmp()
            (Path(tmp2) / "marker.txt").write_text("marker")
            t.check("两个会话各建各的临时目录(都在私有的'系统临时目录'里)", tmp1 != tmp2 and os.path.dirname(tmp1) == os.path.dirname(tmp2) == os.path.realpath(str(base)))
            problems = first.cleanup()
            t.check("cleanup:自己的临时目录被删、没有问题", problems == [] and not os.path.exists(tmp1), str(problems))
            def kept(path: Path, text: str) -> bool:  # 被删了就是 False,不抛异常(让失败落在这条检查上)
                try:
                    return path.read_text() == text
                except OSError:
                    return False

            t.check("cleanup:别线的 dnf-gunner-* 目录、同前缀的另一个会话目录、不相干的目录原封不动", all(kept(d / "keep.txt", "keep") for d in decoys))
            t.check("cleanup:同时存在的另一个 Session 实例的目录与里面的文件原封不动", kept(Path(tmp2, "marker.txt"), "marker"))
            t.check("另一个会话自己清理也正常", second.cleanup() == [] and not os.path.exists(tmp2) and all(d.is_dir() for d in decoys))
        finally:
            tempfile.tempdir = saved_tempdir
    t.check("tempfile.tempdir 已还原", tempfile.tempdir == saved_tempdir)


def _t_cleanup_order(t: _T, m) -> None:
    """Session.cleanup 的处理顺序与容错:把 kill_group 换成记录用的替身(不发任何真信号),看它先处理谁。"""
    real_kill_group = m.kill_group
    handled: List[Tuple[str, Optional[float]]] = []

    def recording(child, snapshot_fn=None, grace=None, **kw):
        handled.append((child.label, grace))
        return True

    def raising_on_player(child, snapshot_fn=None, grace=None, **kw):
        handled.append((child.label, grace))
        if child.label == "播放器":
            raise RuntimeError("SYNTHETIC-DETAIL")
        return True

    def one_round(stub) -> Tuple[List[str], str, Optional[BaseException]]:
        session = m.Session(snapshot_fn=lambda: [])  # 进程表恒为空:就算真的 kill_group 被调用,也发不出任何信号
        tmp = ""
        problems: List[str] = []
        leaked: Optional[BaseException] = None
        try:
            with _patched(m, kill_group=stub):
                tmp = session.make_tmp()
                session.track(m.Child("假服", _FakePopen(_FAKE_SERVER_PID)), m.GRACE_SERVER_SECONDS)  # 先起的假服
                session.track(m.Child("播放器", _FakePopen(_FAKE_PLAYER_PID)), m.GRACE_PLAYER_SECONDS)  # 后起的播放器
                try:
                    problems = session.cleanup()
                except Exception as exc:  # cleanup 不该把清理中的异常往外抛;抛了就记下来,让失败落在检查上
                    leaked = exc
        finally:
            session.cleanup()  # 保险:幂等,抛了也把临时目录收拾掉
        return problems, tmp, leaked

    problems, tmp, leaked = one_round(recording)
    t.check("替身已还原:m.kill_group 又是原来的函数", m.kill_group is real_kill_group)
    t.check("清理处理了两个进程组、各一次", sorted(h[0] for h in handled) == ["假服", "播放器"] and len(handled) == 2, str([h[0] for h in handled]))
    t.check("清理顺序:先播放器、后假服(播放器连着假服,先停假服会让播放器弹出连接错误)", [h[0] for h in handled] == ["播放器", "假服"],
            str([h[0] for h in handled]))
    t.check("各用各的宽限期:播放器 GRACE_PLAYER_SECONDS、假服 GRACE_SERVER_SECONDS",
            dict(handled) == {"播放器": m.GRACE_PLAYER_SECONDS, "假服": m.GRACE_SERVER_SECONDS}, str(handled))
    t.check("两个组都处理完之后临时目录被删、没有问题", problems == [] and tmp != "" and not os.path.exists(tmp), str(problems))

    handled.clear()
    problems, tmp, leaked = one_round(raising_on_player)
    t.check("清理没有把 kill_group 的异常往外抛(cleanup 自己兜住并报告)", leaked is None, type(leaked).__name__)
    t.check("先处理的播放器清理时抛了异常:假服照样被处理", [h[0] for h in handled] == ["播放器", "假服"], str([h[0] for h in handled]))
    t.check("……临时目录照样被删", tmp != "" and not os.path.exists(tmp))
    t.check("……异常如实报告成'清理时出错',只带异常类型名、不带异常消息",
            any("播放器" in p and "清理时出错" in p and "RuntimeError" in p for p in problems) and not any("SYNTHETIC-DETAIL" in p for p in problems),
            str(problems))
    t.check("替身已还原(异常那一轮之后)", m.kill_group is real_kill_group)


@contextlib.contextmanager
def _cleanup_rig(m, rows: Sequence = (), *, raises: Optional[BaseException] = None, kill_result: bool = True,
                 with_tmp: bool = True, with_children: bool = True, popen_factory: Callable = _FakePopen,
                 on_call: Optional[Callable[[str], None]] = None):
    """Session.cleanup 的替身级装置(不起真进程、不发真信号):模块级 kill_group 换成固定返回 kill_result 的替身,Session 的 snapshot_fn
    换成返回合成进程表 rows(或抛 raises)的替身。两个替身把调用依次记进同一份事件日志 events("kill:<标签>:<组号>" 与 "look"),
    所以既能数次数、也能看先后。先 make_tmp,再 track 假服与播放器(合成 pid,不对应任何真实进程;popen 替身由 popen_factory(pid) 造)。
    on_call(tag) 在每次 kill_group 替身("kill")与进程表替身("look")被调用的那一刻回调,测试用它记下当时的现场(例如信号处理器)。
    退出时保险再清理一次(进程表换成空表,只为收拾临时目录),替身一定还原。yield (session, events)。"""
    events: List[str] = []

    def stub(child, snapshot_fn=None, grace=None, **kw):
        events.append("kill:%s:%d" % (child.label, child.pgid))
        if on_call is not None:
            on_call("kill")
        return kill_result

    def table() -> List:
        events.append("look")
        if on_call is not None:
            on_call("look")
        if raises is not None:
            raise raises
        return list(rows)

    session = m.Session(snapshot_fn=table)
    with _patched(m, kill_group=stub):
        try:
            if with_tmp:
                session.make_tmp()
            if with_children:
                session.track(m.Child("假服", popen_factory(_FAKE_SERVER_PID)), m.GRACE_SERVER_SECONDS)  # 先起的假服
                session.track(m.Child("播放器", popen_factory(_FAKE_PLAYER_PID)), m.GRACE_PLAYER_SECONDS)  # 后起的播放器
            yield session, events
        finally:
            session.snapshot_fn = lambda: []
            session.cleanup()


def _kills(events: Sequence[str]) -> List[str]:
    return [e for e in events if e.startswith("kill:")]


def _labels(children: Sequence) -> List[str]:
    return [c.label for c in children]  # 失败明细里只写标签,不打印对象的内存地址


class _WaitRecorder(_FakePopen):
    """收尸用的 popen 替身:记下每次 wait 带的 timeout;fail 不为空时 wait 抛它(cleanup 要兜住,不能让它从里面漏出去)。"""

    def __init__(self, pid: int, fail: Optional[BaseException] = None) -> None:
        super().__init__(pid)
        self.waits: List[object] = []
        self.fail = fail

    def wait(self, timeout=None):
        self.waits.append(timeout)
        if self.fail is not None:
            raise self.fail
        return self.returncode


def _t_cleanup_twice(t: _T, m) -> None:
    """Session.cleanup 清理之后要把 children 清空:第二次清理(finally 里的保险调用、信号处理里再进一次)不能对已经清理过的组号再发一轮信号。
    进程组号在内核里会被回收复用,第二轮可能打到别的任务的进程组上("只杀自己记下的组"——而且只杀一次)。
    替身级:数 kill_group 与 snapshot_fn 被调用的次数、看先后。有临时目录与没有临时目录各来一遍(清空不能只在删目录的分支里做)。"""
    real_kill_group = m.kill_group
    S, P = _FAKE_SERVER_PID, _FAKE_PLAYER_PID
    for with_tmp in (True, False):
        tag = "有临时目录" if with_tmp else "没有临时目录"
        with _cleanup_rig(m, with_tmp=with_tmp) as (session, events):
            tmp = session.tmp
            first = session.cleanup()
            kills = _kills(events)
            last_kill = max([i for i, e in enumerate(events) if e.startswith("kill:")], default=-1)
            looks = [i for i, e in enumerate(events) if e == "look"]
            t.check("[%s]第一次清理:先播放器、后假服各一次(组号是 track 时记下的),复核看进程表在两次清理之后" % tag,
                    kills == ["kill:播放器:%d" % P, "kill:假服:%d" % S] and looks != [] and looks[0] > last_kill, str(events))
            t.check("[%s]第一次清理:没有问题、children 已清空%s" % (tag, "、临时目录删了" if with_tmp else ""),
                    first == [] and session.children == [] and (not with_tmp or (tmp is not None and not os.path.exists(tmp))),
                    "%s %s" % (first, _labels(session.children)))
            before = list(events)
            second = session.cleanup()
            t.check("[%s]第二次清理:返回 [],children 仍是空的" % tag, second == [] and session.children == [], "%s %s" % (second, _labels(session.children)))
            t.check("[%s]第二次清理:没有对记下的组号再发一轮(kill_group 总共仍是两次、各一个组)" % tag, _kills(events) == kills, str(events))
            t.check("[%s]第二次清理:没有再看进程表(snapshot_fn 的调用次数没增加)" % tag, events.count("look") == before.count("look"), str(events))
            # 清理之后的会话还能再用:新 track 的组下一次清理只处理它,旧组号不会被重放;然后又清空
            session.track(m.Child("播放器", _FakePopen(_FAKE_MEMBER_PID)), m.GRACE_PLAYER_SECONDS)
            third = session.cleanup()
            t.check("[%s]清理之后新 track 一个组:下一次清理只处理新组(旧组号不重放),随后又清空" % tag,
                    third == [] and events[len(before):] == ["kill:播放器:%d" % _FAKE_MEMBER_PID, "look"] and session.children == [], str(events))
    t.check("替身已还原:m.kill_group 又是原来的函数", m.kill_group is real_kill_group)


def _t_cleanup_review(t: _T, m) -> None:
    """Session.cleanup 末尾"再对一遍进程表"的复核,以及 kill_group 返回值的报告。kill_group 的替身一律说"清干净了"(或一律说"没清干净"),
    进程表替身才是唯一会说话的:所以每一条"还有成员"都只可能来自复核本身。替身级,不起真进程、不发真信号。"""
    real_kill_group = m.kill_group
    S, P = _FAKE_SERVER_PID, _FAKE_PLAYER_PID
    X1, X2, B = _FAKE_MEMBER_PID, _FAKE_MEMBER2_PID, _FAKE_OTHER_PID

    def row(pid: int, ppid: int, pgid: int, state: str = "S"):
        return m.Proc(pid, ppid, pgid, state, "00:01", "synthetic")

    def one(rows, prep: Optional[Callable] = None, **rig):
        with _cleanup_rig(m, rows, **rig) as (session, events):
            tmp = session.tmp
            if prep is not None:
                prep(session)
            problems: List[str] = []
            leaked: Optional[BaseException] = None
            try:
                problems = session.cleanup()
            except Exception as exc:  # cleanup 不该把清理中的异常往外抛;抛了就记下来,让失败落在检查上
                leaked = exc
            return SimpleNamespace(problems=problems, events=list(events), leaked=leaked, children=list(session.children),
                                   tmp_gone=(tmp is None or not os.path.exists(tmp)))

    def groups(problems: Sequence[str]) -> List[int]:
        return sorted(int(g) for p in problems for g in re.findall(r"进程组 ([0-9]+)", p))

    def killed(r) -> List[int]:
        return sorted(int(e.rsplit(":", 1)[1]) for e in _kills(r.events))

    # 对照:进程表里只有别的任务的进程 → 复核看过表、什么都不报
    r = one([row(B, 1, B)])
    t.check("复核(对照):进程表里只有别的任务的进程 → 没有问题、复核看过进程表、临时目录删了", r.problems == [] and "look" in r.events and r.tmp_gone,
            str(r.problems))

    # (a) 播放器的组里还有一个活成员:报"播放器进程组还有成员",假服的组没有被误报
    for state in ("S", "R"):
        r = one([row(X1, P, P, state), row(B, 1, B)])
        t.check("复核[%s]:恰有一条问题,指出播放器进程组还有成员(带组号与漏网成员的 pid)" % state,
                len(r.problems) == 1 and "播放器" in r.problems[0] and "还有成员" in r.problems[0] and str(P) in r.problems[0] and str(X1) in r.problems[0],
                str(r.problems))
        t.check("复核[%s]:假服那个组与别的任务的进程都没有被误报" % state,
                not any("假服" in p or str(S) in p or str(B) in p for p in r.problems), str(r.problems))
        t.check("复核[%s]:报告里的组号就是 kill_group 刚处理的那批组号里的一个(不是别的号)" % state,
                killed(r) == [S, P] and groups(r.problems) == [P], "%s %s" % (killed(r), r.problems))
    # 两个组都有漏网成员 → 两条、各带各的组号;只有假服组有 → 只有一条、只指假服(不是只查第一个或只查最后一个组)
    r = one([row(X1, P, P), row(X2, S, S)])
    t.check("复核:两个组各有一个漏网成员 → 两条,组号恰是 kill_group 处理过的两个",
            len(r.problems) == 2 and groups(r.problems) == killed(r) == [S, P]
            and any("播放器" in p and str(X1) in p for p in r.problems) and any("假服" in p and str(X2) in p for p in r.problems), str(r.problems))
    r = one([row(X2, S, S)])
    t.check("复核:只有假服组有漏网成员 → 一条、只指假服", len(r.problems) == 1 and "假服" in r.problems[0] and "还有成员" in r.problems[0]
            and str(X2) in r.problems[0] and not any("播放器" in p for p in r.problems), str(r.problems))
    # 复核按记下的组号 child.pgid 找成员,不是按 child.pid:生产里领头 pid == 组号(start_new_session),所以这一例人为拉开(只在这里)
    r = one([row(X1, P, _FAKE_ALT_PGID), row(X2, 1, P)], prep=lambda s: setattr(s.children[1], "pgid", _FAKE_ALT_PGID))
    t.check("复核按记下的组号找成员:组号与 pid 拉开时,只算 pgid 相符的成员(pid 恰等于旧值的别组进程不算)",
            len(r.problems) == 1 and str(_FAKE_ALT_PGID) in r.problems[0] and str(X1) in r.problems[0] and str(X2) not in r.problems[0]
            and groups(r.problems) == [_FAKE_ALT_PGID], str(r.problems))

    # (b) 复核时读进程表失败:cleanup 自己兜住、报"没能核对进程残留"(不带异常消息),清理照常做完
    for exc in (m.RunError("SYNTHETIC-DETAIL"), subprocess.TimeoutExpired("ps", 60), OSError("SYNTHETIC-DETAIL"), ValueError("SYNTHETIC-DETAIL")):
        name = type(exc).__name__
        r = one((), raises=exc)
        t.check("复核读进程表抛 %s:cleanup 兜住、没往外抛" % name, r.leaked is None, type(r.leaked).__name__)
        t.check("……只报一条'没能核对进程残留',不带异常消息", len(r.problems) == 1 and "没能核对进程残留" in r.problems[0]
                and "SYNTHETIC-DETAIL" not in r.problems[0], str(r.problems))
        t.check("……清理照常做完:先播放器后假服各一次、children 清空、临时目录照样删",
                _kills(r.events) == ["kill:播放器:%d" % P, "kill:假服:%d" % S] and r.children == [] and r.tmp_gone, str(r.events))

    # (c) 没有任何 child:根本不看进程表(也不调用 kill_group),返回 []
    for with_tmp in (True, False):
        r = one([row(X1, P, P)], with_children=False, with_tmp=with_tmp)
        t.check("没有 track 过任何进程组(%s):不调用 kill_group、不看进程表,没有问题" % ("有临时目录" if with_tmp else "没有临时目录"),
                r.events == [] and r.problems == [] and r.tmp_gone, "%s %s" % (r.events, r.problems))

    # (d) 僵尸不算残留(members_of 只认活成员):只剩僵尸 → 不报;僵尸与活成员并存 → 只报活的
    for state in ("Z", "Z+"):
        r = one([row(X2, P, P, state), row(B, 1, B)])
        t.check("复核:播放器的组里只剩一个僵尸成员(%s)→ 不算残留,但复核确实看过进程表" % state, r.problems == [] and "look" in r.events, str(r.problems))
    r = one([row(X2, P, P, "Z"), row(X1, P, P)])
    t.check("复核:僵尸与活成员并存 → 只报活的那个", len(r.problems) == 1 and str(X1) in r.problems[0] and str(X2) not in r.problems[0], str(r.problems))

    # kill_group 说没清干净(与复核无关,进程表是空的):各报一条"没有清干净",没有"还有成员"
    r = one((), kill_result=False)
    t.check("kill_group 一律说没清干净、进程表又是空的:各报一条'没有清干净'(带各自的组号),没有'还有成员'",
            sorted(r.problems) == sorted(["播放器进程组 %d 没有清干净" % P, "假服进程组 %d 没有清干净" % S]), str(r.problems))
    t.check("替身已还原:m.kill_group 又是原来的函数", m.kill_group is real_kill_group)


def _t_cleanup_guards(t: _T, m) -> None:
    """Session.cleanup 里两处"清理不能被带停"的防御(以前没有测试钉住):
    (1) 清理期间忽略 SIGINT / SIGTERM / SIGHUP——第二次 Ctrl+C 不能把清理打断,否则进程组会漏杀;
    (2) 每个组杀完之后 popen.wait 带超时地收一次尸,等不到(超时、OSError ……)也只是继续,不能让异常从 cleanup 里漏出去、把后面的组与临时目录扔着不管。
    替身级:不起真进程、不发真信号(信号这边只读处理器的状态)。"""
    real_kill_group = m.kill_group

    # (1) 信号。三个信号写死在这里(不读被测类自己的清单,清单被改短了也要被发现)。先把它们设成一个"不是忽略"的替身处理器,
    # "清理期间是忽略"的结论才不会因为自测恰好跑在忽略 SIGINT 的环境(后台作业)里而空转;结束时无论如何都还原。
    sigs = (signal.SIGINT, signal.SIGTERM, signal.SIGHUP)

    def handlers() -> Tuple[object, ...]:
        return tuple(signal.getsignal(s) for s in sigs)

    def sentinel(signum, frame) -> None:
        return None

    seen: List[Tuple[str, Tuple[object, ...]]] = []
    saved = [(s, signal.getsignal(s)) for s in sigs]
    try:
        for s in sigs:
            signal.signal(s, sentinel)
        with _cleanup_rig(m, on_call=lambda tag: seen.append((tag, handlers()))) as (session, events):
            before = handlers()
            problems = session.cleanup()
            after = handlers()
    finally:
        for s, h in saved:
            if h is not None:
                signal.signal(s, h)
    shown = ["%s:%s" % (tag, "".join("i" if h == signal.SIG_IGN else "-" for h in hs)) for tag, hs in seen]  # i = 被忽略
    t.check("信号:清理之前三个信号的处理器是一个不被忽略的替身(下面'忽略'的结论才不会空转)", before == (sentinel,) * 3)
    t.check("信号:每次 kill_group、以及末尾复核看进程表的那一刻,SIGINT / SIGTERM / SIGHUP 都是被忽略的",
            [tag for tag, _ in seen] == ["kill", "kill", "look"] and all(hs == (signal.SIG_IGN,) * 3 for _, hs in seen), str(shown))
    t.check("信号:清理之后三个信号的处理器恢复成清理之前的样子(清理本身没有问题)", after == before and problems == [], "%s %s" % (shown, problems))

    # (2) 收尸:popen.wait 抛什么都兜住,而且每个组都等一次、带有限的超时
    S, P = _FAKE_SERVER_PID, _FAKE_PLAYER_PID
    for fail in (None, subprocess.TimeoutExpired("player", 15), OSError("SYNTHETIC-DETAIL"), ValueError("SYNTHETIC-DETAIL")):
        tag = "wait 正常" if fail is None else "wait 抛 %s" % type(fail).__name__
        with _cleanup_rig(m, popen_factory=lambda pid, f=fail: _WaitRecorder(pid, f)) as (session, events):
            tmp = session.tmp
            popens = [c.popen for c in session.children]
            leaked: Optional[BaseException] = None
            problems = []
            try:
                problems = session.cleanup()
            except Exception as exc:  # cleanup 不该把收尸时的异常往外抛;抛了就记下来,让失败落在检查上
                leaked = exc
            for p in popens:
                p.fail = None  # 之后保险清理那一遍不再抛
            waits = [list(p.waits) for p in popens]
            t.check("[%s]收尸:cleanup 没有往外抛、报告里没有问题(等不到只是继续)" % tag, leaked is None and problems == [],
                    "%s %s" % (type(leaked).__name__ if leaked is not None else None, problems))
            t.check("[%s]收尸:每个组杀完之后各等一次、都带有限的超时" % tag,
                    len(waits) == 2 and all(len(w) == 1 and isinstance(w[0], (int, float)) and 0 < w[0] <= 60 for w in waits), str(waits))
            t.check("[%s]收尸等不到也照常做完:先播放器后假服各一次、children 清空、临时目录删了" % tag,
                    _kills(events) == ["kill:播放器:%d" % P, "kill:假服:%d" % S] and session.children == [] and tmp is not None and not os.path.exists(tmp),
                    str(events))
    t.check("替身已还原:m.kill_group 又是原来的函数", m.kill_group is real_kill_group)


class _RmtreeStub:
    """shutil.rmtree 的替身:记下每次被调用的路径;exc 不为空就抛它(什么也没删),为空就悄悄返回(也什么都没删)。"""

    def __init__(self, exc: Optional[BaseException] = None) -> None:
        self.exc = exc
        self.calls: List[str] = []

    def __call__(self, path, *args, **kwargs) -> None:
        self.calls.append(str(path))
        if self.exc is not None:
            raise self.exc


def _t_cleanup_rmtree_failure(t: _T, m) -> None:
    """Session.cleanup 里"删临时目录"那一步的失败处理(V1 验收的变异 N21 曾经存活:把"删完之后路径仍在就报'临时目录仍然存在'"那个判断改成 if False,
    自测照样全绿——没有任何一条让 rmtree 失败的测试)。注入:被测模块里的 shutil 这个名字临时换成只有 rmtree 的替身(真正的 shutil 模块不动),
    替身抛 PermissionError / 另一种 OSError、或悄悄什么也不删;try/finally 还原。要看的:
    (1) 删不掉(抛异常):第一次 cleanup 的问题清单里恰好有"临时目录没删掉(<异常类型名>)"与"临时目录仍然存在"两条(只带类型名、不带异常消息),
        目录还在、session.tmp 仍然记着同一个路径(留给下一次重试);还原真的 rmtree 之后第二次 cleanup 返回 [],目录没了、session.tmp 变 None,第三次仍是 []、不再删;
    (2) 悄悄没删(不抛异常):只有"临时目录仍然存在"一条(各条消息各自单独被钉住),tmp 仍记着,还原之后第二次 cleanup 清干净;
    (3) 成功的一侧:清单里一条都没有,目录没了、tmp 为 None。替身级:不起真进程、不发真信号。"""
    gone, kept = "临时目录没删掉", "临时目录仍然存在"
    real_shutil = m.shutil

    def first_cleanup(stub: _RmtreeStub, rig_kw: Optional[dict] = None):
        """在注入了 stub 的模块里跑第一次 cleanup,再在还原之后跑第二次与第三次;返回现场记录。"""
        with _cleanup_rig(m, **(rig_kw or {})) as (session, events):
            tmp = session.tmp
            with _patched(m, shutil=SimpleNamespace(rmtree=stub)):
                first = session.cleanup()
                after_first = SimpleNamespace(tmp=session.tmp, exists=tmp is not None and os.path.isdir(tmp), calls=len(stub.calls))
            restored = m.shutil is real_shutil
            second = session.cleanup()
            after_second = SimpleNamespace(tmp=session.tmp, exists=tmp is not None and os.path.exists(tmp))
            third = session.cleanup()
            return SimpleNamespace(tmp=tmp, first=first, after_first=after_first, second=second, after_second=after_second, third=third,
                                   restored=restored, calls=list(stub.calls), kills=len(_kills(events)))

    for exc, type_name in ((PermissionError(errno.EACCES, "SYNTHETIC-DETAIL"), "PermissionError"),
                           (OSError(errno.ENOTEMPTY, "SYNTHETIC-DETAIL"), "OSError")):
        stub = _RmtreeStub(exc)
        r = first_cleanup(stub)
        tag = "rmtree 抛 %s" % type_name
        t.check("[%s]第一次清理的问题清单里同时有'%s(%s)'与'%s',恰好这两条" % (tag, gone, type_name, kept),
                sorted(r.first) == sorted(["%s(%s)" % (gone, type_name), kept]), str(r.first))
        t.check("[%s]……异常消息没有被回显(只带异常类型名)" % tag, not any("SYNTHETIC-DETAIL" in p for p in r.first), str(r.first))
        t.check("[%s]……rmtree 恰好只被调用一次、对象就是 Session 记下的那个临时目录" % tag, r.tmp is not None and r.calls == [r.tmp] and r.after_first.calls == 1,
                "%s" % (r.calls,))
        t.check("[%s]……目录还在、session.tmp 仍然记着同一个路径(留给下一次重试)" % tag, r.after_first.exists and r.after_first.tmp == r.tmp and r.tmp is not None)
        t.check("[%s]替身已还原:被测模块里的 shutil 又是真的那个模块" % tag, r.restored and m.shutil is real_shutil)
        t.check("[%s]还原之后第二次清理返回 []、目录删掉了、session.tmp 变 None" % tag,
                r.second == [] and not r.after_second.exists and r.after_second.tmp is None, "%s %s" % (r.second, r.after_second.tmp))
        t.check("[%s]第三次清理仍是 []、没有再去删(替身只被调用过那一次)、没有对进程组再发信号(两个组一共只处理过第一次那两个)" % tag,
                r.third == [] and r.calls == [r.tmp] and r.kills == 2, "%s %d" % (r.third, r.kills))

    # (2) 不抛异常、悄悄什么也没删:只有"仍然存在"一条;没有"没删掉"(那一条只在 rmtree 抛 OSError 时才有)
    silent = _RmtreeStub()
    r = first_cleanup(silent)
    t.check("[rmtree 悄悄没删]第一次清理只有'%s'一条、没有'%s'" % (kept, gone), r.first == [kept], str(r.first))
    t.check("[rmtree 悄悄没删]……目录还在、session.tmp 仍然记着、rmtree 被调用过一次", r.after_first.exists and r.after_first.tmp == r.tmp and r.calls == [r.tmp])
    t.check("[rmtree 悄悄没删]还原之后第二次清理返回 []、目录没了、session.tmp 变 None",
            r.second == [] and not r.after_second.exists and r.after_second.tmp is None and r.third == [], "%s %s" % (r.second, r.third))

    # (3) 成功的一侧:真 rmtree(不注入)——清单里没有这两条消息,目录没了、tmp 为 None
    with _cleanup_rig(m) as (session, events):
        tmp = session.tmp
        existed = tmp is not None and os.path.isdir(tmp)
        problems = session.cleanup()
        t.check("[rmtree 成功]清单是空的:既没有'%s'、也没有'%s'" % (gone, kept), existed and problems == [], str(problems))
        t.check("[rmtree 成功]目录没了、session.tmp 变 None", tmp is not None and not os.path.exists(tmp) and session.tmp is None)
    t.check("被测模块里的 shutil 没被换掉:仍是真的那个模块", m.shutil is real_shutil)


# --------------------------------------------------------------------------- 监督与看门狗(假时钟、假进程表)


def _supervise_case(m, args: Sequence[str], *, ceiling: float, player_gone_at: Optional[float] = None,
                    server_gone_at: Optional[float] = None, player_rc: Optional[int] = 0, wait_raises: bool = False):
    """用假时钟与假进程表跑一次 supervise:两个进程在 *_gone_at 秒(假时钟)之后从进程表里消失,None = 一直都在。
    返回 (supervise 的结果, 假时钟, 假时钟是否走过上限仍没结束)。不起任何进程、不真睡。"""
    cfg = m.parse_cli(list(args))
    clock = _FakeClock(ceiling)
    player = m.Child("播放器", _FakePopen(_FAKE_PLAYER_PID, player_rc))
    player.popen.wait_raises = wait_raises
    server = m.Child("假服", _FakePopen(_FAKE_SERVER_PID))

    looks = [0]

    def table() -> List:
        looks[0] += 1
        if looks[0] > 50000:  # 不再睡觉也不推进时钟的空转循环:读进程表的次数超限就收场
            raise _ClockRunaway()
        now = clock.elapsed
        rows = []
        if player_gone_at is None or now < player_gone_at:
            rows.append(m.Proc(player.pid, 1, player.pgid, "S", "00:01", "launcher"))
        if server_gone_at is None or now < server_gone_at:
            rows.append(m.Proc(server.pid, 1, server.pgid, "S", "00:01", "server"))
        return rows

    session = m.Session(snapshot_fn=table)
    result = None
    runaway = False
    with _patched(m, time=clock):  # 只换被测模块里的 time 名字,不碰真正的 time 模块
        try:
            result = m.supervise(cfg, session, player, server)
        except _ClockRunaway:
            runaway = True
    return result, clock, runaway


def _t_supervise(t: _T, m) -> None:
    real_time = m.time
    # auto:到点(--quit-after + 120 秒)被脚本结束,绝不会无限等;绝对上限 180 + 120 = 300 秒,远小于 600
    for quit_after in (60, 100, 180):
        deadline = quit_after + 120
        result, clock, runaway = _supervise_case(m, ["--mode", "auto", "--quit-after", str(quit_after)], ceiling=600.0)
        t.check("auto 看门狗(--quit-after %d):约 %d 秒时返回'超时被脚本结束'" % (quit_after, deadline),
                not runaway and result == ("超时被脚本结束", None) and deadline <= clock.elapsed <= deadline + 2,
                "返回 %r、假时钟走了 %.0f 秒、跑飞=%s" % (result, clock.elapsed, runaway))
        t.check("auto 看门狗(--quit-after %d):没有走到 600 秒" % quit_after, clock.elapsed < 600.0)
    # manual:没有看门狗(人在窗口里玩,想玩多久玩多久):假时钟走过 600 秒也不超时,播放器自己退出才结束
    result, clock, runaway = _supervise_case(m, ["--mode", "manual"], ceiling=5000.0, player_gone_at=1500.0)
    t.check("manual 没有看门狗:假时钟走过 600 秒也不超时,播放器自己退出才结束",
            not runaway and result == ("播放器自己退出", 0) and 1500.0 <= clock.elapsed <= 1502.0,
            "返回 %r、假时钟走了 %.0f 秒、跑飞=%s" % (result, clock.elapsed, runaway))
    t.check("manual 的进程表每秒看一次(没有被跳过)", clock.sleeps >= 1490, "sleep %d 次" % clock.sleeps)
    # 时限之前的几种自然结束:结束方式与退出码原样带出,不被看门狗抢走
    result, clock, runaway = _supervise_case(m, ["--mode", "auto"], ceiling=600.0, player_gone_at=30.0, player_rc=7)
    t.check("auto:播放器在时限之前自己退出 → '播放器自己退出' 与它的退出码", not runaway and result == ("播放器自己退出", 7)
            and 30.0 <= clock.elapsed <= 32.0, "返回 %r、假时钟走了 %.0f 秒" % (result, clock.elapsed))
    result, clock, runaway = _supervise_case(m, ["--mode", "auto"], ceiling=600.0, server_gone_at=20.0)
    t.check("auto:假服先退出 → '假服提前退出'、没有退出码", not runaway and result == ("假服提前退出", None)
            and 20.0 <= clock.elapsed <= 22.0, "返回 %r、假时钟走了 %.0f 秒" % (result, clock.elapsed))
    result, _, runaway = _supervise_case(m, ["--mode", "auto"], ceiling=600.0, player_gone_at=10.0, server_gone_at=10.0)
    t.check("两个同时退出:先认播放器(它是主角)", not runaway and result == ("播放器自己退出", 0), repr(result))
    result, _, runaway = _supervise_case(m, ["--mode", "auto"], ceiling=600.0, player_gone_at=10.0, wait_raises=True)
    t.check("播放器领头进程已不在、但 wait 超时:退出码记为无(None),结束方式仍是'播放器自己退出'",
            not runaway and result == ("播放器自己退出", None), repr(result))
    t.check("假时钟已还原:m.time 又是真正的 time 模块", m.time is real_time and m.time is time)


# --------------------------------------------------------------------------- run() 的编排(协作者换成替身,不起真进程)


def _run_rig(m, base: Path, case: str, args: Sequence[str] = (), *, guard: Sequence[int] = (0, 0), public_listener: bool = False,
             supervise_result: Tuple[str, Optional[int]] = ("播放器自己退出", 0), supervise_exc: Optional[BaseException] = None,
             pick_exc: Optional[BaseException] = None, cleanup_extra: Sequence[str] = (), platform: str = "darwin",
             player_log: Optional[str] = None):
    """在进程内跑一次真正的 run():它的协作者(构建、挑夹具、起假服、lsof、进程复查、监督、保存产物、kill_group)换成记录调用的替身,
    共享一份调用日志 log;播放器用的 subprocess.Popen 也换成替身(所以 guarded_launch 与 start_player 都是真的,只是不起进程)。
    临时目录是真的(真 Session 建、真 cleanup 删),用来核对"不管怎么结束都被删掉"。所有替身在 finally 里还原。
    返回一个记录对象:rc、out、log(阶段名顺序)、tmps、kill_order、guarded、popen_calls、supervised、saved、signals ……"""
    sub = base / case
    sub.mkdir()
    repo, _ = _fake_repo(sub)
    app = sub / "ok.app"
    (app / "Contents" / "MacOS").mkdir(parents=True)
    cfg = m.parse_cli(list(args) + ["--app", str(app)])
    log: List[str] = []
    rec = SimpleNamespace(log=log, tmps=[], kill_order=[], envs={}, popen_calls=[], guarded=[], supervised=[], saved=[], signals=[],
                          verify_calls=[], devroot="", repo=repo, app=str(app), rc=None, out="", leaked="", case=case, allowed_keys=[])
    launcher_lines: List[str] = []
    if player_log is not None:  # 给启动器输出一行"日志: <相对路径>",并真写出这份播放器日志,让 run() 照真实路径读它做摘要
        (repo / "out").mkdir()
        (repo / "out" / "player.log").write_text(player_log, encoding="utf-8")
        launcher_lines.append("  日志: out/player.log")
    script = list(guard)
    real_session, real_guarded, real_verify = m.Session, m.guarded_launch, m.verify_loopback

    class RecordingSession(real_session):  # type: ignore[misc, valid-type]
        def make_tmp(self):
            log.append("make_tmp")
            path = super().make_tmp()
            rec.tmps.append(path)
            return path

        def cleanup(self):
            log.append("cleanup")
            return super().cleanup() + list(cleanup_extra)

    def stub_build(cfg_, repo_, tmp, env, dotnet):
        log.append("build_projects")
        rec.envs["build"] = env

    def stub_pick(cfg_, repo_, tmp, env, dotnet):
        log.append("pick_fixture")
        rec.envs["pick"] = env
        if pick_exc is not None:
            raise pick_exc
        return ["--job", "2", "--equip", "1=1", "--skill", "0=1:1"]  # 合成的夹具参数

    def stub_server(cfg_, repo_, tmp, tokens, env, dotnet, session):
        log.append("start_fake_server")
        rec.envs["server"] = env
        devroot = os.path.join(tmp, "devroot")
        os.mkdir(devroot)
        rec.devroot = devroot
        child = session.track(m.Child("假服", _FakePopen(_FAKE_SERVER_PID)), m.GRACE_SERVER_SECONDS)
        return child, {"channel_port": 41001, "dir_port": 41002}, devroot

    def stub_lsof(pid):
        log.append("lsof_listeners")
        return [("0.0.0.0" if public_listener else "127.0.0.1", 41001), ("127.0.0.1", 41002)]

    def spy_verify(listeners, expected):
        log.append("verify_loopback")
        rec.verify_calls.append((list(listeners), list(expected)))
        return real_verify(listeners, expected)

    def stub_guard(deps_):
        log.append("process_guard")
        return script.pop(0) if script else 0

    def spy_guarded(argv, devroot, netport, dirport, repo_, spawn_fn, tmp_base=None, allowed_keys=None):
        log.append("guarded_launch")
        rec.guarded.append((list(argv), devroot, netport, dirport))
        rec.allowed_keys.append(allowed_keys)
        return real_guarded(argv, devroot, netport, dirport, repo_, spawn_fn, tmp_base, allowed_keys)

    def stub_supervise(cfg_, session, player, server):
        log.append("supervise")
        rec.supervised.append(SimpleNamespace(player=player, server=server, labels=[c.label for c in session.children],
                                              grace=dict(session.grace), tmp_exists=os.path.isdir(session.tmp or "")))
        if supervise_exc is not None:
            raise supervise_exc
        return supervise_result

    def stub_save(save_dir, log_, shots, tmp, launcher_lines, summary):
        log.append("save_artifacts")
        rec.saved.append(SimpleNamespace(save_dir=save_dir, tmp_exists=os.path.isdir(tmp)))

    def stub_kill_group(child, snapshot_fn=None, grace=None, **kw):
        rec.kill_order.append(child.label)
        return True

    def fake_popen(argv, **kw):
        rec.popen_calls.append(SimpleNamespace(argv=list(argv), kw=kw))
        return _FakePopen(_FAKE_PLAYER_PID, lines=launcher_lines)

    def spy_kill(pid, sig):  # 安全网:这一轮里谁要发真信号都被记下、不会真发
        rec.signals.append(("kill", pid, sig))

    def spy_killpg(pgid, sig):
        rec.signals.append(("killpg", pgid, sig))

    sentinels = {"GLOOP_SELFTEST_FAKE_TOKEN": "x", "CURSOR_GLOOP_SELFTEST": "x", "T3_GLOOP_SELFTEST": "x", "GLOOP_SELFTEST_PLAIN": "keep"}
    before_env = {k: os.environ.get(k) for k in sentinels}
    os.environ.update(sentinels)
    try:
        with _patched(m, Session=RecordingSession, build_projects=stub_build, pick_fixture=stub_pick, start_fake_server=stub_server,
                      lsof_listeners=stub_lsof, verify_loopback=spy_verify, process_guard=stub_guard, guarded_launch=spy_guarded,
                      supervise=stub_supervise, save_artifacts=stub_save, kill_group=stub_kill_group):
            with _patched(subprocess, Popen=fake_popen), _patched(os, kill=spy_kill, killpg=spy_killpg):
                try:
                    rec.rc, rec.out = _capture(lambda: m.run(cfg, repo, _deps(m, platform=platform)))
                except Exception as exc:  # run() 不该把异常抛给调用者;抛了就记下类型,让失败落在检查上(rc 留 None)
                    rec.leaked = type(exc).__name__
    finally:
        for key, old in before_env.items():
            if old is None:
                os.environ.pop(key, None)
            else:
                os.environ[key] = old
    return rec


def _t_run(t: _T, m) -> None:
    saved_names = {n: getattr(m, n) for n in ("Session", "build_projects", "pick_fixture", "start_fake_server", "lsof_listeners", "verify_loopback",
                                               "process_guard", "guarded_launch", "supervise", "save_artifacts", "kill_group")}
    real_popen, real_os_kill, real_os_killpg = subprocess.Popen, os.kill, os.killpg

    def at(log: List[str], name: str, nth: int = 0) -> int:
        hits = [i for i, n in enumerate(log) if n == name]
        return hits[nth] if len(hits) > nth else -1

    def tmp_gone(rec) -> bool:
        return len(rec.tmps) == 1 and not os.path.exists(rec.tmps[0])

    recs: List = []

    with _tmpdir() as base:
        def run_case(*a, **k):
            rec = _run_rig(m, base, *a, **k)
            recs.append(rec)
            return rec

        # --- 正常的一轮(无人值守、指定 --app):顺序、次数、传给播放器的东西
        ok = run_case("ok", ["--mode", "auto"])
        expect = ["process_guard", "make_tmp", "build_projects", "pick_fixture", "start_fake_server", "lsof_listeners", "verify_loopback",
                  "process_guard", "guarded_launch", "supervise", "cleanup"]
        t.check("正常一轮:退出码 0", ok.rc == 0, str(ok.rc))
        t.check("正常一轮:预检→建临时目录→构建→挑夹具→起假服→查监听口→核对→复查进程→护栏启动→监督→清理,每段各一次", ok.log == expect, str(ok.log))
        t.check("process_guard 恰好两次:预检一次、启动前复查一次", ok.log.count("process_guard") == 2)
        t.check("启动前复查在监听口核对之后、guarded_launch 之前",
                -1 < at(ok.log, "verify_loopback") < at(ok.log, "process_guard", 1) < at(ok.log, "guarded_launch"), str(ok.log))
        t.check("guarded_launch 恰好一次;cleanup 恰好一次且排在最后", ok.log.count("guarded_launch") == 1 and ok.log.count("cleanup") == 1
                and ok.log[-1:] == ["cleanup"], str(ok.log))
        t.check("临时目录:只建一个、前缀 dnf-gloop-、监督期间在、结束后被删", len(ok.tmps) == 1 and os.path.basename(ok.tmps[0]).startswith("dnf-gloop-")
                and ok.supervised[0].tmp_exists and tmp_gone(ok))
        t.check("清理先播放器、后假服,两个都处理了", ok.kill_order == ["播放器", "假服"], str(ok.kill_order))
        t.check("清理完成的提示、没有清理问题", "清理完成" in ok.out and "清理问题" not in ok.out)
        t.check("这一轮没有发出任何真信号", ok.signals == [], str(ok.signals))
        t.check("核对监听口时传的是假服的两个口(频道、目录)", ok.verify_calls and ok.verify_calls[0][1] == [41001, 41002], str(ok.verify_calls))
        t.check("监督的结束方式写进了摘要", "结束方式: 播放器自己退出" in ok.out and "播放器退出码: 0" in ok.out)
        gl = ok.guarded[0] if ok.guarded else ([], "", 0, 0)
        argv = gl[0]

        def opt(flag: str) -> str:
            return argv[argv.index(flag) + 1] if flag in argv and argv.index(flag) + 1 < len(argv) else ""

        t.check("护栏收到的是假服的临时开发根与两个端口", gl[1:] == (ok.devroot, 41001, 41002) and ok.devroot != "")  # 不带详情:里面有临时路径
        t.check("播放器命令里 --netroot / --netport / --dirport / --app 就是假服的开发根、两个端口与指定的 .app",
                opt("--netroot") == ok.devroot and opt("--netport") == "41001" and opt("--dirport") == "41002" and opt("--app") == ok.app)
        t.check("无人值守模式带了 -dnfonlineauto", "-dnfonlineauto" in argv)
        pc = ok.popen_calls[0] if len(ok.popen_calls) == 1 else None
        t.check("播放器只起一次(Popen 一次)、命令正是通过护栏的那一条", pc is not None and pc.argv == argv)
        kw = pc.kw if pc is not None else {}
        t.check("播放器放在自己的会话/进程组里(start_new_session)——否则按组清理会杀到编排器自己", kw.get("start_new_session") is True)
        t.check("播放器的工作目录是仓库根、stdin 接空、输出合并成一路", kw.get("cwd") == str(ok.repo) and kw.get("stdin") == subprocess.DEVNULL
                and kw.get("stdout") == subprocess.PIPE and kw.get("stderr") == subprocess.STDOUT)
        env_names = ("GLOOP_SELFTEST_FAKE_TOKEN", "CURSOR_GLOOP_SELFTEST", "T3_GLOOP_SELFTEST")
        for who, env in (("构建", ok.envs.get("build")), ("挑夹具", ok.envs.get("pick")), ("假服", ok.envs.get("server")), ("播放器", kw.get("env"))):
            clean = isinstance(env, dict) and not any(n in env for n in env_names) and env.get("GLOOP_SELFTEST_PLAIN") == "keep" and "DOTNET_ROOT" in env
            t.check("给%s的环境:去掉了带凭据字样与 CURSOR_ / T3_ 前缀的变量、保留普通变量、设了 DOTNET_ROOT" % who, clean)
        sup = ok.supervised[0]
        t.check("监督的是(播放器, 假服),组号取自各自的进程", sup.player.label == "播放器" and sup.player.pgid == _FAKE_PLAYER_PID
                and sup.server.label == "假服" and sup.server.pgid == _FAKE_SERVER_PID)
        t.check("进程组按 假服、播放器 的先后记下,播放器的宽限期是 GRACE_PLAYER_SECONDS", sup.labels == ["假服", "播放器"]
                and sup.grace.get(_FAKE_PLAYER_PID) == m.GRACE_PLAYER_SECONDS and sup.grace.get(_FAKE_SERVER_PID) == m.GRACE_SERVER_SECONDS)
        t.check("没带 --save-dir 就不保存产物", "save_artifacts" not in ok.log and ok.saved == [])

        # --- (a) 假服监听了非回环地址:退出码 1、绝不启动播放器、清理照做
        pub = run_case("public", public_listener=True)
        t.check("(a)非回环监听:退出码 1", pub.rc == 1, str(pub.rc))
        t.check("(a)……guarded_launch 与播放器 Popen 一次都没有调用,也没进监督", "guarded_launch" not in pub.log and pub.popen_calls == [] and "supervise" not in pub.log,
                str(pub.log))
        t.check("(a)……没走到启动前复查(process_guard 只有预检那一次)", pub.log.count("process_guard") == 1)
        t.check("(a)……报告了监听口自检不合格", "监听口自检不合格" in pub.out)
        t.check("(a)……清理照做:cleanup 在最后、假服被处理、临时目录已删", pub.log[-1:] == ["cleanup"] and pub.kill_order == ["假服"] and tmp_gone(pub),
                str(pub.log))

        # --- (b) 启动前复查发现别的播放器:退出码 3、不启动播放器、清理照做
        late = run_case("late", guard=(0, 3))
        t.check("(b)启动前复查失败:退出码 3(原样用复查的退出码)", late.rc == 3, str(late.rc))
        t.check("(b)……复查前后 process_guard 恰好两次、guarded_launch 没调用、播放器没起、没进监督",
                late.log.count("process_guard") == 2 and "guarded_launch" not in late.log and late.popen_calls == [] and "supervise" not in late.log,
                str(late.log))
        t.check("(b)……清理照做:cleanup 在最后、假服被处理、临时目录已删", late.log[-1:] == ["cleanup"] and late.kill_order == ["假服"] and tmp_gone(late),
                str(late.log))
        first = run_case("first", guard=(3,))
        t.check("预检就发现别的播放器:退出码 3、什么都没建没起", first.rc == 3 and first.log == ["process_guard"] and first.tmps == [], str(first.log))
        other = run_case("linux", platform="linux")
        t.check("非 macOS:退出码 2、同样什么都没建没起", other.rc == 2 and other.log == [] and other.tmps == [], str(other.rc))
        # (b)的变体:复查失败并且清理也有问题——退出码仍是复查给的 3,不被改成 1
        late2 = run_case("late2", guard=(0, 3), cleanup_extra=("合成的清理问题",))
        t.check("复查失败又有清理问题:退出码保持 3(只有'本来是 0'才会被改成 1)", late2.rc == 3 and "清理问题: 合成的清理问题" in late2.out, str(late2.rc))

        # --- (c) 监督结果 → 退出码
        table = ((("播放器自己退出", 0), 0), (("播放器自己退出", 1), 1), (("播放器自己退出", None), 1), (("超时被脚本结束", None), 1),
                 (("假服提前退出", None), 1), (("假服提前退出", 0), 1))
        for i, (result, want) in enumerate(table):
            r = run_case("sup%d" % i, supervise_result=result)
            t.check("(c)监督结果 %s / 播放器退出码 %s → 退出码 %d" % (result[0], result[1], want), r.rc == want, str(r.rc))
            t.check("(c)……摘要里写着'结束方式: %s'" % result[0], ("结束方式: " + result[0]) in r.out and tmp_gone(r))

        # --- (d) 清理有问题:正常结束也要变成失败,并把问题打印出来
        dirty = run_case("dirty", cleanup_extra=("合成的清理问题",))
        t.check("(d)清理有问题:本来成功的一轮退出码变成 1", dirty.rc == 1, str(dirty.rc))
        t.check("(d)……打印了'清理问题:'那一行、没有打印'清理完成'", "清理问题: 合成的清理问题" in dirty.out and "清理完成" not in dirty.out)

        # --- 中断与意外
        intr = run_case("intr", supervise_exc=KeyboardInterrupt())
        t.check("Ctrl+C:退出码 130、提示正在清理、清理照做", intr.rc == m.EXIT_INTERRUPTED == 130 and "被中断" in intr.out and intr.log[-1:] == ["cleanup"]
                and intr.kill_order == ["播放器", "假服"] and tmp_gone(intr), str(intr.rc))
        term = run_case("term", supervise_exc=m.Interrupted(15))
        t.check("收到终止信号(Interrupted):同样退出码 130、清理照做", term.rc == 130 and term.kill_order == ["播放器", "假服"] and tmp_gone(term))
        boom = run_case("boom", pick_exc=RuntimeError("SYNTHETIC-DETAIL-424242"))
        t.check("意外异常:退出码 1、只报类型名、不回显消息(消息里可能带夹具参数)", boom.rc == 1 and "内部错误: RuntimeError" in boom.out
                and "SYNTHETIC-DETAIL" not in boom.out and "424242" not in boom.out, str(boom.rc))
        t.check("……没起假服、没起播放器,清理照做", "start_fake_server" not in boom.log and boom.popen_calls == [] and boom.log[-1:] == ["cleanup"] and tmp_gone(boom))
        runerr = run_case("runerr", pick_exc=m.RunError("合成的运行错误", 7))
        t.check("RunError:退出码取它自带的(7)、原样报它的消息", runerr.rc == 7 and "错误: 合成的运行错误" in runerr.out and tmp_gone(runerr), str(runerr.rc))

        # --- --save-dir:产物在清理之前保存
        target = base / "saved-out"
        sv = run_case("save", ["--save-dir", str(target)])
        t.check("--save-dir:退出码 0、保存产物恰好一次、排在监督之后、清理之前", sv.rc == 0 and sv.log[-3:] == ["supervise", "save_artifacts", "cleanup"]
                and sv.log.count("save_artifacts") == 1, str(sv.log))
        t.check("--save-dir:保存时临时目录还在(假服日志在里面)、目标目录是指定的那个", len(sv.saved) == 1 and sv.saved[0].tmp_exists
                and sv.saved[0].save_dir == str(target) and "产物已存到" in sv.out and tmp_gone(sv))

    t.check("run() 在所有情形下都没有把异常抛给调用者(该报告的都在输出和退出码里报告了)", all(r.leaked == "" for r in recs) and len(recs) >= 18,
            str([(r.case, r.leaked) for r in recs if r.leaked]))
    # 所有替身都还原了(没泄漏到别的测试组)
    t.check("run() 的替身全部还原", all(getattr(m, n) is v for n, v in saved_names.items()) and subprocess.Popen is real_popen
            and os.kill is real_os_kill and os.killpg is real_os_killpg)
    t.check("环境变量没有留下自测的合成变量", not any(k.startswith("GLOOP_SELFTEST") or k.endswith("_GLOOP_SELFTEST") for k in os.environ))


# --------------------------------------------------------------------------- 干跑

def _t_dry_run(t: _T, m) -> None:
    real_popen = subprocess.Popen
    real_mkdtemp = tempfile.mkdtemp
    popen_calls: List[int] = []
    made: List[str] = []

    def no_popen(*a, **k):
        popen_calls.append(1)
        raise AssertionError("干跑不该启动任何进程")

    def rec_mkdtemp(*a, **k):
        p = real_mkdtemp(*a, **k)
        made.append(p)
        return p

    with _tmpdir() as base:
        repo, _ = _fake_repo(base)
        app = base / "ok.app"
        (app / "Contents" / "MacOS").mkdir(parents=True)
        subprocess.Popen = no_popen  # type: ignore[assignment]
        tempfile.mkdtemp = rec_mkdtemp  # type: ignore[assignment]
        try:
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--mode", "auto", "--app", str(app)]), repo, _deps(m)))
            t.check("干跑通过", rc == 0)
            t.check("干跑打印了命令形状(带 --netroot / --netport / --dirport 占位)", "命令形状(播放器)" in out and "--netroot <临时开发根>" in out
                    and "--netport <频道回环端口>" in out and "--dirport <目录回环端口>" in out and "命令形状(假服)" in out)
            t.check("干跑打印了无人值守参数", "-dnfonlineauto" in out and "-dnfquitafter 100" in out and "-dnfonlinemaxdungeonseconds 90" in out)
            t.check("干跑输出里没有本机路径、没有角色闸门参数", str(base) not in out and "maxlevel" not in out and "requireslayer" not in out)
            t.check("干跑说明没有启动任何东西", "没有启动任何东西" in out and "护栏自检通过" in out)
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run"]), repo, _deps(m)))
            t.check("手动模式的干跑(默认 .app 位置)", rc == 0 and "--shots" in out and "-dnfonlineauto" not in out)
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--mode", "auto", "--town-only"]), repo, _deps(m)))
            t.check("只进城的干跑", rc == 0 and "-dnfonlineauto-townonly" in out)
            P = m.Proc
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run"]), repo, _deps(m, [P(9, 1, 9, "S", "0:1", "/x/DnfTownDemo")])))
            t.check("干跑遇到已有播放器:退出码 3、不继续", rc == 3 and "命令形状" not in out)
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run"]), repo, _deps(m, probe="blocked")))
            t.check("干跑遇到读数据被挡:退出码 67、不继续", rc == 67 and "命令形状" not in out)
            (repo / "local.env").unlink()
            rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run"]), repo, _deps(m)))
            t.check("干跑缺 local.env:退出码 2", rc == 2)
        finally:
            subprocess.Popen = real_popen  # type: ignore[assignment]
            tempfile.mkdtemp = real_mkdtemp  # type: ignore[assignment]
        t.check("干跑期间没有启动任何进程", popen_calls == [])
        t.check("干跑建的临时目录都已删除", len(made) >= 3 and not any(os.path.exists(p) for p in made), str(made))
        # --save-dir 的前置检查
        (repo / "local.env").write_text("DNF_DIR=%s\n" % (base / "data"))
        not_empty = base / "notempty"
        not_empty.mkdir()
        (not_empty / "x").write_text("x")
        rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--save-dir", str(not_empty)]), repo, _deps(m)))
        t.check("--save-dir 指到非空目录被拒(退出码 2)", rc == 2)
        rc, _ = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--save-dir", str(base / "no" / "such" / "dir")]), repo, _deps(m)))
        t.check("--save-dir 的上级不存在被拒(退出码 2)", rc == 2)
        rc, _ = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--save-dir", str(base / "fresh")]), repo, _deps(m)))
        t.check("--save-dir 指到新目录通过", rc == 0)
        empty_dir = base / "emptydir"
        empty_dir.mkdir()
        rc, _ = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--save-dir", str(empty_dir)]), repo, _deps(m)))
        t.check("--save-dir 指到空目录通过", rc == 0)
        # save_artifacts:把产物存进去
        shots = base / "shots-x"
        shots.mkdir()
        (shots / "a.png").write_bytes(b"x")
        log = base / "p.log"
        log.write_text("l")
        tmp = base / "tmpx"
        tmp.mkdir()
        (tmp / "netfake.log").write_text("n")
        out_dir = base / "saved"
        m.save_artifacts(str(out_dir), log, shots, str(tmp), ["l1", "l2"], ["s1"])
        t.check("save_artifacts 存下截图、日志、假服日志、启动器输出与摘要", (out_dir / "shots" / "a.png").exists()
                and (out_dir / "player.log").read_text() == "l" and (out_dir / "netfake.log").read_text() == "n"
                and (out_dir / "launcher.out").read_text() == "l1\nl2\n" and (out_dir / "summary.txt").read_text() == "s1\n")

    # 帮助文本与入口
    t.check("--help 文本列出了主要选项", all(w in m.USAGE_TEXT for w in ("--mode", "--job", "--town-only", "--dry-run", "--selftest", "--save-dir")))
    rc, out = _capture(lambda: m.main(["--help"]))
    t.check("main --help 退出码 0", rc == 0 and "用法" in out)
    err = io.StringIO()
    with contextlib.redirect_stderr(err):
        rc = m.main(["--job", "9"])
    t.check("main 写错选项退出码 2、提示在 stderr", rc == 2 and "错误" in err.getvalue())
    with contextlib.redirect_stderr(err):
        rc = m.main(["--selftest", "--dry-run"])
    t.check("--selftest 不能与其它选项同用", rc == 2)


# --------------------------------------------------------------------------- 按键时间表(V2b)

# 样本表与 C# 测试(src/Dnf.Client.Tests 里的 OnlineAutoOptionsKeysTests)里的逐字相同;下面的类别词是本脚本自己的(宿主那边只有一个 BadKeys)。
# "宿主边界样本"另外用真宿主代码(OnlineAutoOptions.TryParse)逐条核对过,并与六千多条种子固定的模糊样本做过差分:接受与否、项数全部一致。
# 数据驱动的循环会随数据一起缩水,所以每张表的条数也钉在测试里;禁止表、白名单这类集合另外钉成字面集合。
_KEYS_SAMPLE = "6:none,6.4:jump,6.8:attack,8:none"
_KEYS_ACCEPT = (
    (_KEYS_SAMPLE, 4), ("0:none", 1), ("0:jump", 1), ("3600:jump", 1), ("0:none,3600:none", 2),
    ("0.5:left+attack,1:right+jump,1.5:up+down", 3), ("1:a,2:s,3:d,4:f,5:g,6:h", 6),
    ("1:holda,2:holds,3:holdd,4:holdf,5:holdg,6:holdh,7:none", 7), ("0.5:holdx,1:attack+holdx,2:none", 3),
    ("1:holda+holdx+left", 1), ("2:jump,1:none", 2), ("1:none,,2:jump,", 2),
)
# 宿主边界样本里接受的:十进制写法的各种形态、前后空白、负零、下溢成 0、恰在 3600 秒上、空项被丢掉
_KEYS_ACCEPT_EDGE = (
    (".5:none", 1), ("5.:none", 1), ("+5:none", 1), ("5e0:none", 1), ("5E0:none", 1), ("1e1:none", 1), ("1e-1:none", 1), ("1E+1:none", 1),
    (" 1:none", 1), ("1 :none", 1), ("\t1\n:none", 1), ("\v1:none", 1), ("\f1:none", 1), ("\r1:none", 1), (" \t 1 \n :none", 1),
    ("1\t:none", 1), ("1\n:none", 1), ("1\v:none", 1), ("1\f:none", 1), ("1\r:none", 1),  # 尾随的六种空白各一个(NumberStyles.Float 的 AllowTrailingWhite)
    ("-0:none", 1), ("-0.0:none", 1), ("1e-400:none", 1), ("1e-5:none", 1), ("3600.0:none", 1), ("3600e0:none", 1), ("0e0:none", 1),
    ("00:none", 1), ("007:none", 1), ("3599.9999999999995:none", 1), ("3600.0000000000001:none", 1),
    ("1:none, 2:jump", 2), ("1:none,1:none,1:none,", 3), (",,1:none,,", 1), ("1:left+right", 1),
    ("1:left+right+up+down+attack+jump+a+s+d+f+g+h+none+holda+holds+holdd+holdf+holdg+holdh+holdx", 1),
)
# (类别, 样本们):宿主一律 BadKeys;类别按"宿主的检查顺序里哪一道先拒"来分
_KEYS_REJECT = (
    ("COMMAND", ("1:z", "1:buff", "1:holdz", "1:attack+z", "1:z+attack", "1:holda+holdz", "1:jump+buff+left", "1:none,2:a,3:holdz",
                 "1:holdx+z", "1:bogus,2:z", "7.31:holdz+secretmarker")),
    ("FORMAT", ("abc", "1", ":jump", "x:jump", "1:jump:2", "1:jump;2:attack", "1,2,3", "1:none 2:jump",
                "z", ": z", "z:1", "1:z:2", "abc,1:fire", "1:none,   ,2:none", "1:none, ,2:none",
                "0x5:none", "1_0:none", "\u0661:none", "\uff15:none", "1.2.3:none", "1e:none", "e1:none", ".:none", "+:none", "-:none", "1e+:none",
                "\xa01:none", "\u30001:none", "\u20001:none", "1\xa0:none", "\x1c1:none", "\x851:none", "1,5:none", "1:none,\xa0",
                "\x1c", "\x1c\x1c",
                # 第二个冒号之后才出现出招指令的键:宿主按第一个冒号切词(IndexOf),词是 "a:z" 不是 "z",不归"出招指令"、归格式
                "1:a:z", "1:holdx:holdz", "1:none:buff", "1:a+b:z",
                # NaN / 无穷大:宿主归在"越界"、这里归在"格式"(都是拒绝,只是类别词不同)
                "NaN:jump", "Infinity:jump", "-Infinity:jump", "1:none,NaN:jump", "nan:none", "infinity:none", "+Infinity:none", "\u221e:none")),
    ("WORD", ("1:", "1:fire", "1:Jump", "1:A", "1:b", "1:c", "1:e", "1:holdb", "1:holdi", "1:jump+", "1:+jump", "1:fire,abc",
              "1:a ,2:b", "1: a", "1:a, 2:b", "1:left++right", "1:+", "1:++", "+1:+jump", "1:zz", "1:buffs", "1:Z", "1:BUFF", "1:HoldZ")),
    ("RANGE", ("-0.001:none", "-1:jump", "3600.001:jump", "3601:none", "99999:jump", "1e400:jump", "1:none,3601:jump", "-1:none,5:jump",
               "-1e400:none", "1e308:none", "3600.0000000000005:none", "-0.0000000000000001:none")),
    ("BLANK", ("", " ", "   ", "\xa0", "\u3000", " \t\n\v\f\r", "\x85", " " * 600)),
    ("ITEMS", (",", ",,,")),
)


def _keys_of_length(n: int) -> str:
    """一项 "1.000…0:none"(值仍是 1 秒),整串恰好 n 个字符。"""
    return "1." + "0" * (n - len("1.:none")) + ":none"


def _t_keys_validate(t: _T, m) -> None:
    v = m.validate_keys
    reasons = {name: getattr(m, "KEYS_REASON_" + name) for name in ("BLANK", "LONG", "COMMAND", "FORMAT", "WORD", "ITEMS", "RANGE")}
    t.check("上限是文档里的字面值:512 个字符、64 项、3600 秒", (m.KEYS_MAX_LENGTH, m.KEYS_MAX_ITEMS, m.KEYS_MAX_SECONDS) == (512, 64, 3600))
    t.check("动作词白名单恰好是这 20 个(改表要有意识地同步改这里)",
            set(m.KEYS_ACTION_WORDS) == {"left", "right", "up", "down", "attack", "jump", "a", "s", "d", "f", "g", "h", "none",
                                         "holda", "holds", "holdd", "holdf", "holdg", "holdh", "holdx"} and len(m.KEYS_ACTION_WORDS) == 20)
    t.check("出招指令的键恰好是 z、buff、holdz 三个,与白名单没有交集",
            set(m.KEYS_COMMAND_WORDS) == {"z", "buff", "holdz"} and len(m.KEYS_COMMAND_WORDS) == 3
            and not (set(m.KEYS_ACTION_WORDS) & set(m.KEYS_COMMAND_WORDS)))
    t.check("透传旗标的名字", m.KEYS_FLAG == "-dnfonlineauto-keys")
    t.check("七个类别词互不相同、都不是空串", len(set(reasons.values())) == 7 and all(reasons.values()))
    t.check("样本表的条数(表缩了要有意识地改这里)", (len(_KEYS_ACCEPT), len(_KEYS_ACCEPT_EDGE), [len(s) for _, s in _KEYS_REJECT]) == (12, 36, [11, 48, 24, 12, 8, 2]))

    for text, items in _KEYS_ACCEPT + _KEYS_ACCEPT_EDGE:
        got = v(text)
        t.check("接受:%s" % text.encode("unicode_escape").decode()[:70], got == (items, ""), str(got))
    for name, samples in _KEYS_REJECT:
        for text in samples:
            got = v(text)
            t.check("拒绝(%s):%s" % (name, text.encode("unicode_escape").decode()[:70]), got == (0, reasons[name]), str(got))
    for word in m.KEYS_ACTION_WORDS:
        t.check("白名单里的 %s 单独成项也被接受" % word, v("1:" + word) == (1, ""))
    for word in ("Left", "LEFT", "up2", "attack1", "hold", "holdc", "holdb", "buffs", "zz", "Z", "jump ", " jump", "none\n"):
        t.check("近似的词 %r 被拒(只认白名单里的原样)" % word, v("1:" + word) == (0, reasons["WORD"]))

    # 长度与项数的边界(按 UTF-16 单元数算,与 string.Length 一致)
    t.check("恰好 512 个字符被接受", len(_keys_of_length(512)) == 512 and v(_keys_of_length(512)) == (1, ""))
    for n in (513, 600, 2000):
        t.check("%d 个字符被拒:太长" % n, len(_keys_of_length(n)) == n and v(_keys_of_length(n)) == (0, reasons["LONG"]))
    sixty_four = ",".join(["0:none"] * 64)
    t.check("恰好 64 项被接受(靠项数拦、不靠长度拦)", len(sixty_four) <= 512 and v(sixty_four) == (64, ""))
    t.check("65 项被拒:项数", len(sixty_four + ",0:none") <= 512 and v(sixty_four + ",0:none") == (0, reasons["ITEMS"]))
    t.check("UTF-16 单元数算长度:253 个非 BMP 字符(260 个字符、513 个单元)被拒:太长", v("1:none," + "\U0001F600" * 253) == (0, reasons["LONG"]))
    t.check("……252 个(259 个字符、511 个单元)不算太长(拒在格式上)", v("1:none," + "\U0001F600" * 252) == (0, reasons["FORMAT"]))
    t.check("BMP 内的字符按个数算:505 个 é 不算太长、506 个太长", v("1:none," + "\u00e9" * 505) == (0, reasons["FORMAT"])
            and v("1:none," + "\u00e9" * 506) == (0, reasons["LONG"]))

    # 检查的先后顺序(与宿主一致):空白 → 长度 → 出招指令键 → 逐项解析(格式、动作词按项的先后) → 项数 → 时刻范围
    t.check("顺序:空白先于太长(600 个空格是'空白')", v(" " * 600) == (0, reasons["BLANK"]))
    t.check("顺序:太长先于出招指令键", v("1:z" + "," * 600) == (0, reasons["LONG"]))
    t.check("顺序:出招指令键先于逐项解析(前一项有不认识的词、后一项有 z,报指令键)", v("1:bogus,2:z") == (0, reasons["COMMAND"]))
    t.check("顺序:逐项解析按项的先后(第一个坏项决定类别)", v("abc,1:fire") == (0, reasons["FORMAT"]) and v("1:fire,abc") == (0, reasons["WORD"]))
    t.check("顺序:逐项解析先于项数(64 项加一个坏词的项,报动作词)", v(sixty_four + ",1:fire") == (0, reasons["WORD"]))
    t.check("顺序:项数先于时刻范围(65 项、最后一项越界,报项数)", v(sixty_four + ",3601:none") == (0, reasons["ITEMS"]))
    t.check("时刻范围看所有项:最早的越界与最晚的越界各自被发现", v("-1:none,5:jump") == (0, reasons["RANGE"]) and v("1:none,3601:jump") == (0, reasons["RANGE"]))
    t.check("时刻恰在 0 与 3600 的接受、3600 之外被拒", v("0:none,3600:none") == (2, "") and v("0:none,3600.0000000000005:none") == (0, reasons["RANGE"]))
    t.check("出招指令键只看第一个冒号之后用 + 拆出的词:1:z:2 不是指令键(拒在格式),z:1 也不是", v("1:z:2")[1] == reasons["FORMAT"] and v("z:1")[1] == reasons["FORMAT"])

    # .NET 的 char.IsWhiteSpace 全集(string.IsNullOrWhiteSpace 用它):下面 25 个码点是拿真 .NET 枚举全部 65536 个 char 核对出来的,
    # 不能靠 Python 的 isspace 推(它多认 U+001C..U+001F)。表是数据,必须钉成字面集合,否则删一项测试跟着少一项。
    net_ws = (0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x20, 0x85, 0xA0, 0x1680, 0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007,
              0x2008, 0x2009, 0x200A, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000)
    t.check(".NET 空白集恰好是这 25 个码点", len(net_ws) == 25 and sorted(ord(c) for c in m._NET_WHITESPACE) == list(net_ws)
            and len(m._NET_WHITESPACE) == 25)
    for cp in net_ws:
        t.check("空白:U+%04X 单独成串被当作'空白'" % cp, v(chr(cp)) == (0, reasons["BLANK"]))
        t.check("空白:U+%04X 重复成串仍是'空白'" % cp, v(chr(cp) * 3) == (0, reasons["BLANK"]))
    for cp in (0x1C, 0x1D, 0x1E, 0x1F, 0x08, 0x0E, 0x7F, 0x84, 0x86, 0xA1, 0x180E, 0x1FFF, 0x200B, 0x200C, 0x200D, 0x2010, 0x2027, 0x202A,
               0x202E, 0x2030, 0x205E, 0x2060, 0x2FFF, 0x3001, 0xFEFF):
        t.check("非空白:U+%04X 单独成串不是'空白'(拒在格式上)" % cp, v(chr(cp)) == (0, reasons["FORMAT"]))

    # 回显:返回值要么是 "" 要么是上面七个固定类别词之一;任何一条的类别词里都没有样本文本
    every = [s for _, ss in _KEYS_REJECT for s in ss] + [s for s, _ in _KEYS_ACCEPT + _KEYS_ACCEPT_EDGE]
    t.check("返回的原因只会是七个固定类别词或空串(绝不带样本里的文字)", all(v(s)[1] in set(reasons.values()) | {""} for s in every))
    t.check("类别词里没有 secretmarker 这样的样本文字", all("secretmarker" not in r for r in reasons.values()))


# 多处错误并存时先报哪一类:类别词由"哪一道检查先拒"决定(上面的样本表都只有单一错误,管不到这个)。顺序与宿主、与 validate_keys 的文档一致:
#   空白 → 长度 → 出招指令的键 → 逐项解析 → 项数 1..64 → 时刻 0..3600 秒。
# 其中"出招指令的键"是对每一项各做一次:取第一个冒号之后、用 + 拆词,有 z / buff / holdz 就拒;**没有冒号的项对这一道没有意义,只是跳过、接着查后面的项**
# (宿主写的是 continue,不是就此结束);"逐项解析"按项的先后一项一项来,同一项里先看"恰好一个冒号且时刻是十进制数"(格式)、再看动作词(词),
# 第一个坏项决定类别,所以前面的项先于后面的项;项数与时刻范围是整张表读完之后才查的。
# 下面每一行的期望都是从这个顺序手推出来的,第三列写明为什么,不是抄的运行结果;表的条数与类别覆盖另外钉住(数据驱动的循环会随数据一起缩水)。
_KEYS_SIXTY_FOUR = ",".join(["0:none"] * 64)  # 64 个合法项、447 个字符:项数与长度都没超
_KEYS_ORDER = (
    # ---- 出招指令键 对 没有冒号的项:没有冒号的项只是被跳过。(把 continue 换成"就此结束"后,它后面的 z / buff / holdz 就查不到了)
    ("abc,1:z", "COMMAND", "没有冒号的项在前:指令键检查对 abc 只是跳过,接着查到 1:z → 指令键;若在 abc 就停了,会落到逐项解析里 abc 的'格式'"),
    ("abc,1:buff", "COMMAND", "同上,第二个指令键 buff"),
    ("abc,1:holdz", "COMMAND", "同上,第三个指令键 holdz"),
    ("1:z,abc", "COMMAND", "没有冒号的项在后:1:z 先被查到 → 指令键;逐项解析里 abc 的'格式'错根本没轮到"),
    ("1:buff,abc", "COMMAND", "同上,buff"),
    ("1:holdz,abc", "COMMAND", "同上,holdz"),
    ("1:none,abc,2:z", "COMMAND", "没有冒号的项夹在中间:跳过它,继续查到 2:z → 指令键"),
    ("1:none,abc,2:holdz", "COMMAND", "同上,holdz"),
    ("abc,def,1:buff", "COMMAND", "前面连着两个没有冒号的项:都只是跳过,查到后面的 1:buff → 指令键"),
    # ---- 光秃秃的指令键词(自己成项、没有冒号)不是"第一个冒号之后的词":指令键检查不认,逐项解析时它因没有冒号落到格式
    ("z,1:none", "FORMAT", "z 单独成项、没有冒号:指令键检查跳过它;逐项解析里它没有冒号 → 格式"),
    ("buff,1:none", "FORMAT", "同上,buff"),
    ("1:none,holdz", "FORMAT", "同上,holdz 在后面(前一项合法,轮到 holdz 才拒:格式)"),
    ("a+z,1:none", "FORMAT", "没有冒号的项里有 + 拆出来的指令键词(a+z):指令键只看'第一个冒号之后',没有冒号就没有'之后',整项跳过;逐项解析里它没有冒号 → 格式"),
    # ---- 冒号在第一位(时刻是空的):"第一个冒号之后"仍然有词;只有找不到冒号才算没有冒号
    (":z", "COMMAND", "第一个冒号在开头(下标 0,不算'没有冒号'):它之后是 z → 指令键,先于逐项解析里'时刻是空的'的格式错"),
    (":jump", "FORMAT", "对照:冒号在开头但之后没有指令键:逐项解析里时刻是空的(不是十进制数) → 格式"),
    # ---- 指令键只认原样的词(宿主是 word == "z" 的逐字比较,不剥空白):带空白的 " z" 不是 z,指令键检查放过它,逐项解析里它不在白名单 → 动作词
    ("1: z", "WORD", "冒号之后是 ' z'(前面一个空格),不是指令键 z:指令键检查放过;逐项解析里 ' z' 不在白名单 → 动作词"),
    ("1:z ", "WORD", "冒号之后是 'z '(后面一个空格):同上 → 动作词"),
    ("1:attack+ buff", "WORD", "+ 拆出来的第二个词是 ' buff'(带空格),不是 buff:指令键检查放过;逐项解析 → 动作词"),
    # ---- 指令键先于逐项解析里的格式错与动作词错,更先于项数与时刻范围
    ("1:fire,2:z", "COMMAND", "前一项动作词不认识(逐项解析里算'动作词'),后一项有 z:指令键检查在逐项解析之前 → 指令键"),
    ("1:jump:2,3:z", "COMMAND", "前一项有两个冒号(逐项解析里算'格式'),后一项有 z → 指令键"),
    ("x:z", "COMMAND", "时刻不是数(逐项解析里算'格式'),但第一个冒号之后是 z:指令键检查不看时刻部分 → 指令键"),
    (_KEYS_SIXTY_FOUR + ",1:z", "COMMAND", "65 项(项数是更后面才查的),最后一项有 z → 指令键"),
    ("3601:z", "COMMAND", "时刻越界(时刻范围是最后一道),但有 z → 指令键"),
    # ---- 逐项解析:按项的先后;同一项里先格式、后动作词;第一个坏项决定类别
    ("abc,1:fire", "FORMAT", "第一个坏项是 abc(没有冒号 → 格式);后面 1:fire 的动作词错没轮到"),
    ("1:fire,abc", "WORD", "第一个坏项是 1:fire(动作词);后面 abc 的格式错没轮到——先出错的那一项决定类别"),
    ("1:none,abc,2:fire", "FORMAT", "第一项合法、第二项 abc 先出错 → 格式;第三项的动作词错没轮到"),
    ("x:fire", "FORMAT", "同一项里两种错:时刻不是数(格式)先于动作词"),
    ("1:jump:fire", "FORMAT", "同一项里两种错:两个冒号(格式)先于动作词"),
    # ---- 逐项解析先于项数
    (_KEYS_SIXTY_FOUR + ",1:fire", "WORD", "65 项且最后一项动作词错:逐项解析先于项数检查 → 动作词"),
    (_KEYS_SIXTY_FOUR + ",abc", "FORMAT", "65 项且最后一项格式错:逐项解析先于项数检查 → 格式"),
    (_KEYS_SIXTY_FOUR + ",0:none", "ITEMS", "对照:65 项、每项都对,没有更前面的错 → 项数"),
    # ---- 逐项解析先于时刻范围
    ("3601:none,1:fire", "WORD", "前一项时刻越界(范围是最后一道),后一项动作词错 → 动作词"),
    ("1:fire,3601:none", "WORD", "前一项动作词错、后一项越界:先出错的是动作词"),
    ("-1:none,1:fire", "WORD", "负时刻同样是'越界'(最后一道),后一项动作词错 → 动作词"),
    ("3601:none,abc", "FORMAT", "前一项时刻越界,后一项格式错 → 格式"),
    ("3601:none", "RANGE", "对照:只有越界,没有更前面的错 → 时刻范围"),
    # ---- 项数先于时刻范围
    (_KEYS_SIXTY_FOUR + ",3601:none", "ITEMS", "65 项且最后一项越界:项数先于时刻范围 → 项数"),
    # ---- 长度先于其后的一切(长度按整串算)
    ("abc,1:z," + "," * 600, "LONG", "整串 608 个字符 > 512:长度先于指令键与格式(600 个逗号只是撑长度,空项被丢掉)"),
    (",".join(["0:none"] * 100), "LONG", "100 个合法项、699 个字符 > 512:长度先于项数"),
    ("3601:none" + "," * 600, "LONG", "越界项加 600 个逗号共 609 个字符:长度先于时刻范围"),
    (_keys_of_length(513) + ",1:z", "LONG", "517 个字符(含 z):长度先于指令键"),
    (_keys_of_length(508) + ",1:z", "COMMAND", "对照:恰好 512 个字符(没超长)且含 z → 指令键,不是'太长'"),
    # ---- 空白先于一切
    (" " * 600, "BLANK", "又是空白又太长(600 个字符):空白先于长度"),
    ("\u3000" * 513, "BLANK", "513 个全角空格(.NET 认的空白,也超长):空白先于长度"),
    (" ", "BLANK", "只有一个空格:先判空白;没有这一道的话,这个空白项(只有空串才被丢掉)会落到逐项解析的格式"),
    ("", "BLANK", "空串:先判空白;没有这一道的话,0 项会落到项数"),
    (" , ", "FORMAT", "对照:逗号不是空白,整串不算空白;两个只有空白的项不会被丢(只丢空串),没有冒号 → 格式"),
    (",", "ITEMS", "对照:只有逗号也不是空白;空项全被丢掉、0 项 → 项数"),
)


def _t_keys_order(t: _T, m) -> None:
    v = m.validate_keys
    reasons = {name: getattr(m, "KEYS_REASON_" + name) for name in ("BLANK", "LONG", "COMMAND", "FORMAT", "WORD", "ITEMS", "RANGE")}
    t.check("顺序表的条数(表缩了要有意识地改这里)", len(_KEYS_ORDER) == 48, str(len(_KEYS_ORDER)))
    t.check("顺序表里七个类别词各至少出现一次(每一类都在'冲突时胜出'的位置上被钉过)", {cat for _, cat, _ in _KEYS_ORDER} == set(reasons))
    t.check("顺序表里没有重复的输入、每一行都写了为什么", len({text for text, _, _ in _KEYS_ORDER}) == len(_KEYS_ORDER)
            and all(why.strip() for _, _, why in _KEYS_ORDER))
    for text, cat, why in _KEYS_ORDER:
        got = v(text)
        t.check("顺序:%s → %s(%s)" % (text.encode("unicode_escape").decode()[:50], cat, why), got == (0, reasons[cat]), str(got))


def _t_keys_presets(t: _T, m) -> None:
    P = m.KEYS_PRESETS
    t.check("预设名恰好是四个(改预设表要有意识地同步改这里)", set(P) == {"jump-shot", "buffs-1", "buffs-2", "aim"} and len(P) == 4)
    t.check("预设要求的技能栏批次:buffs-1 = 1、buffs-2 = 2、其余不限",
            {k: v.batch for k, v in P.items()} == {"jump-shot": None, "buffs-1": 1, "buffs-2": 2, "aim": None})
    for name, p in sorted(P.items()):
        items, reason = m.validate_keys(p.text)
        t.check("预设 %s 通过宿主同一套校验" % name, reason == "" and items >= 1, reason)
        parts = p.text.split(",")
        times = [float(x.split(":")[0]) for x in parts]
        words = [x.split(":")[1].split("+") for x in parts]
        t.check("预设 %s:项数在 1..64、文本 ≤ 512 字符" % name, items == len(parts) and 1 <= items <= m.KEYS_MAX_ITEMS and len(p.text) <= m.KEYS_MAX_LENGTH)
        t.check("预设 %s:时刻严格递增、都在 0..3600 秒" % name, all(a < b for a, b in zip(times, times[1:])) and times[0] >= 0 and times[-1] <= 3600)
        t.check("预设 %s:第一项是 none(站定)、最后一项是 none(松开所有键)" % name, words[0] == ["none"] and words[-1] == ["none"])
        t.check("预设 %s:只用白名单里的词、没有出招指令键" % name, all(w in m.KEYS_ACTION_WORDS for ws in words for w in ws))
        t.check("预设 %s:有说明文字" % name, isinstance(p.what, str) and p.what.strip() != "")
    # 各预设的形状(设想的场景;时刻只管相对关系,不钉绝对数值——绝对文本在下面逐字钉住)
    skill_words = ("a", "s", "d", "f", "g", "h")
    for name in ("buffs-1", "buffs-2"):
        parts = [x.split(":") for x in P[name].text.split(",")]
        times = [float(a) for a, _ in parts]
        flat = [b.split("+")[0] for _, b in parts]               # 每一项的第一个词
        every = [w for _, b in parts for w in b.split("+")]      # 每一项的全部词
        idx_skill = [i for i, w in enumerate(flat) if w in skill_words]
        idx_jump = [i for i, w in enumerate(flat) if w == "jump"]
        idx_attack = [i for i, w in enumerate(flat) if w == "attack"]
        t.check("预设 %s:技能栏主行 a s d f g 各按一次、按这个顺序;h 不按(夹具主角的蓝不够,放不出)" % name,
                [flat[i] for i in idx_skill] == ["a", "s", "d", "f", "g"] and "h" not in every)
        t.check("预设 %s:相邻两个技能键至少隔 1.2 秒(留够施法动作)" % name,
                len(idx_skill) == 5 and all(times[b] - times[a] >= 1.2 - 1e-9 for a, b in zip(idx_skill, idx_skill[1:])))
        t.check("预设 %s:只有一对起跳(两个 jump,间隔 ≤ 0.3 秒,第二个是冗余拍),在最后一个技能键之后" % name,
                len(idx_jump) == 2 and 0 < times[idx_jump[1]] - times[idx_jump[0]] <= 0.3 + 1e-9
                and len(idx_skill) == 5 and idx_skill[-1] < idx_jump[0])
        t.check("预设 %s:起跳比最后一个技能键晚 1.2 秒以上(施法放完才跳:施法中按跳会被吃掉)、不拖过 3 秒(要赶在怪贴身之前)" % name,
                len(idx_jump) == 2 and len(idx_skill) == 5
                and 1.2 - 1e-9 <= times[idx_jump[0]] - times[idx_skill[-1]] <= 3.0 + 1e-9)
        t.check("预设 %s:攻击边沿也是一对(两个 attack+holdx,间隔 ≤ 0.5 秒),都在起跳之后;不夹带别的攻击写法" % name,
                [b for _, b in parts if "attack" in b.split("+")] == ["attack+holdx", "attack+holdx"]
                and len(idx_attack) == 2 and len(idx_jump) == 2 and idx_jump[-1] < idx_attack[0]
                and 0 < times[idx_attack[1]] - times[idx_attack[0]] <= 0.5 + 1e-9)
        t.check("预设 %s:第一个攻击边沿比第一个起跳晚 0.3 到 0.6 秒(蹲姿过后、落地之前;蹲姿里的攻击边沿不认)" % name,
                len(idx_jump) == 2 and len(idx_attack) == 2
                and 0.3 - 1e-9 <= times[idx_attack[0]] - times[idx_jump[0]] <= 0.6 + 1e-9)
        t.check("预设 %s:最后一项 none 比最后一个攻击边沿晚 1.5 秒以上(空中序列与落地的连发都在时间表里)" % name,
                len(idx_attack) == 2 and times[-1] - times[idx_attack[-1]] >= 1.5 - 1e-9)
        t.check("预设 %s:不走位(没有 left right up down),只用 none a s d f g jump attack holdx" % name,
                all(w in ("none", "a", "s", "d", "f", "g", "jump", "attack", "holdx") for w in every))
    flat = [x.split(":")[1] for x in P["jump-shot"].text.split(",")]
    t.check("预设 jump-shot:有跳、跳之后紧跟 attack+holdx(空中序列靠攻击键按住才会续发,只给边沿会停在第一发),没有技能键",
            "jump" in flat and all(flat[i + 1] == "attack+holdx" for i, w in enumerate(flat) if w == "jump")
            and not any(w in ("a", "s", "d", "f", "g", "h") for ws in flat for w in ws.split("+")))
    # 起跳前主角必须是闲着的(站、走、跑):地面连发链进行中或收尾时、施法中、受击时按跳,边沿都会被吃掉(实跑 R1 的 9.0 项、R2 的 10.2 项、R3 的 12.0 项都是这样没跳成)。
    # jump-shot:每个 jump 前一项必须是 none;而且除了紧跟在开头那个 none 之后的第一跳(那时还什么都没做过),两项之间至少隔 2 秒(链松开攻击键之后还要收尾)。
    # buffs 预设的起跳排在最后一次施法之后、怪贴身之前,形状在上面的循环里钉(施法之后 1.2 秒以上、起跳与攻击各一对冗余拍)。
    for name in ("jump-shot",):
        items = [x.split(":") for x in P[name].text.split(",")]
        gaps_ok = all(items[i - 1][1] == "none" and (i == 1 or float(items[i][0]) - float(items[i - 1][0]) >= 2.0)
                      for i, (_, w) in enumerate(items) if w == "jump" and i >= 1)
        t.check("预设 %s:每个 jump 的前一项是 none、且(开头那一跳之外)隔 2 秒以上(主角闲着才起跳)" % name,
                gaps_ok and any(w == "jump" for _, w in items) and items[0][1] != "jump")
    # 字面钉住四个预设的原文与批次(改预设要有意识地同步改这里;数据驱动的循环会随预设表一起缩水,所以不能只靠上面的逐项循环)
    t.check("四个预设的文本逐字钉住", {k: v.text for k, v in P.items()} == {
        "jump-shot": "0.3:none,0.6:jump,0.9:attack+holdx,2.9:none,5:jump,5.3:attack+holdx,7.3:none",
        "buffs-1": "0.4:none,0.6:a,1.8:s,3:d,4.2:f,5.4:g,6.6:jump,6.75:jump,6.9:attack+holdx,7.2:attack+holdx,9.2:none",
        "buffs-2": "0.4:none,0.6:a,1.8:s,3:d,4.2:f,5.4:g,6.6:jump,6.75:jump,6.9:attack+holdx,7.2:attack+holdx,9.2:none",
        "aim": "0.3:none,0.5:attack+holdx,10:none",
    })
    flat = [x.split(":")[1] for x in P["aim"].text.split(",")]
    t.check("预设 aim:站定后按住攻击(attack+holdx),没有跳、没有技能键、没有走位",
            "attack+holdx" in flat and not any(w in ("jump", "left", "right", "up", "down", "a", "s", "d", "f", "g", "h") for ws in flat for w in ws.split("+")))
    t.check("说明文字(一行):预设名列在帮助文本里", all(name in m.USAGE_TEXT for name in P) and "--keys-preset" in m.USAGE_TEXT and "--keys " in m.USAGE_TEXT
            and "心跳钟" in m.USAGE_TEXT)
    # 帮助文本里这两个选项的整条写法(按行首的完整选项名钉住,不是子串:--keys-presets 这样的错写不能蒙混过去)
    lines = m.USAGE_TEXT.splitlines()
    t.check("帮助文本里 --keys 与 --keys-preset 各有一条以完整选项名开头的行(选项名后面跟空格)",
            sum(1 for ln in lines if ln.startswith('  --keys "')) == 1 and sum(1 for ln in lines if ln.startswith("  --keys-preset NAME ")) == 1)
    t.check("帮助文本里提到 4 个预设名、与预设表一一对应、没有多出来的 -- 名字",
            all(("--keys-preset NAME" in m.USAGE_TEXT) and name in m.USAGE_TEXT for name in P)
            and "--keys-presets" not in m.USAGE_TEXT and "--key " not in m.USAGE_TEXT)


def _t_keys_parse(t: _T, m) -> None:
    def good(args: List[str]):
        try:
            return m.parse_cli(args)
        except m.UsageError as exc:
            t.check("应当通过却被拒:%s" % " ".join(args)[:70], False, str(exc))
            return None

    def err(args: List[str]):
        return _raises(m.UsageError, m.parse_cli, args)

    auto = ["--mode", "auto"]
    base_pt = ["-dnfonlineauto-char", "0", "-dnfonlineauto-settle", "retry,town", "-dnfonlinemaxdungeonseconds", "90", "-dnfquitafter", "100"]
    c = good(auto)
    t.check("没给按键时间表:keys、keys_items、keys_preset 都是缺省值,透传里没有旗标",
            c is not None and (c.keys, c.keys_items, c.keys_preset) == ("", 0, "") and m.KEYS_FLAG not in m.player_passthru(c)
            and m.player_passthru(c) == ["-dnfonlineauto"] + base_pt)
    t.check("Config 的缺省值", (m.Config().keys, m.Config().keys_items, m.Config().keys_preset) == ("", 0, ""))
    c = good(auto + ["--keys", _KEYS_SAMPLE])
    t.check("--keys:原文原样存下、项数 4、没有预设名", c is not None and c.keys == _KEYS_SAMPLE and c.keys_items == 4 and c.keys_preset == "")
    pt = m.player_passthru(c) if c is not None else []
    t.check("透传:-dnfonlineauto 之后紧跟旗标与时间表(单独一个参数),整条与字面期望一致",
            pt == ["-dnfonlineauto", "-dnfonlineauto-keys", _KEYS_SAMPLE] + base_pt, str(pt))
    t.check("透传里旗标恰好一次、没有带 = 的写法、时间表文本恰好出现一次",
            pt.count("-dnfonlineauto-keys") == 1 and not any(x.startswith("-dnfonlineauto-keys=") for x in pt) and pt.count(_KEYS_SAMPLE) == 1)
    t.check("--keys=… 的等号写法同样可用(含以负零开头的)", (good(auto + ["--keys=" + _KEYS_SAMPLE]) or m.Config()).keys == _KEYS_SAMPLE
            and (good(auto + ["--keys=-0:none"]) or m.Config()).keys == "-0:none")
    t.check("--keys 写了两遍:取最后一个(并且按最后一个校验)",
            (good(auto + ["--keys", "1:z", "--keys", "0:none"]) or m.Config()).keys == "0:none" and err(auto + ["--keys", "0:none", "--keys", "1:z"]) is not None)
    c = good(auto + ["--keys", "1:none", "--settle", "town", "--run-cap", "30", "--kill-limit", "3", "--start-room-only", "--no-damage"])
    t.check("与别的无人值守选项同用:旗标仍紧跟 -dnfonlineauto、整条顺序不变",
            c is not None and m.player_passthru(c) == [
                "-dnfonlineauto", "-dnfonlineauto-keys", "1:none", "-dnfonlineauto-char", "0", "-dnfonlineauto-settle", "town",
                "-dnfonlinemaxdungeonseconds", "30", "-dnfonlineauto-killlimit", "3", "-dnfonlineauto-startroomonly", "-dnfquitafter", "100",
                "-dnfnodamage"])

    # 预设
    for name, p in sorted(m.KEYS_PRESETS.items()):
        batch_args = ["--batch", str(p.batch)] if p.batch else []
        c = good(auto + ["--keys-preset", name] + batch_args)
        t.check("预设 %s:keys 就是预设表里的文本、项数对、记下预设名" % name,
                c is not None and c.keys == p.text and c.keys_items == len(p.text.split(",")) and c.keys_preset == name)
        t.check("预设 %s:透传里旗标恰好一次、值就是预设文本" % name,
                c is not None and m.player_passthru(c)[:3] == ["-dnfonlineauto", "-dnfonlineauto-keys", p.text] and m.player_passthru(c).count("-dnfonlineauto-keys") == 1)
    t.check("buffs-1 不写 --batch(默认 1)可用", good(auto + ["--keys-preset", "buffs-1"]) is not None)
    t.check("buffs-1 配 --batch 1 可用", good(auto + ["--keys-preset", "buffs-1", "--batch", "1"]) is not None)
    t.check("buffs-1 配 --batch 2 被拒", err(auto + ["--keys-preset", "buffs-1", "--batch", "2"]) is not None)
    t.check("buffs-2 不写 --batch(默认 1)被拒", err(auto + ["--keys-preset", "buffs-2"]) is not None)
    t.check("buffs-2 配 --batch 1 被拒", err(auto + ["--keys-preset", "buffs-2", "--batch", "1"]) is not None)
    t.check("buffs-2 配 --batch 2 可用", good(auto + ["--keys-preset", "buffs-2", "--batch", "2"]) is not None)
    t.check("jump-shot、aim 配哪个批次都可用", all(good(auto + ["--keys-preset", n, "--batch", b]) is not None
                                             for n in ("jump-shot", "aim") for b in ("1", "2")))
    e = err(auto + ["--keys-preset", "buffs-2"])
    t.check("批次对不上的提示里写明该配 --batch 2", e is not None and "--batch 2" in str(e) and "buffs-2" in str(e))

    def batch_of(args):
        c = good(args)
        return None if c is None else c.batch
    t.check("预设不改技能栏批次:不限批次的预设不写 --batch 是 1、写 --batch 2 是 2;buffs-1 是 1、buffs-2 配 --batch 2 是 2",
            batch_of(auto + ["--keys-preset", "jump-shot"]) == 1 and batch_of(auto + ["--keys-preset", "jump-shot", "--batch", "2"]) == 2
            and batch_of(auto + ["--keys-preset", "aim"]) == 1 and batch_of(auto + ["--keys-preset", "aim", "--batch", "2"]) == 2
            and batch_of(auto + ["--keys-preset", "buffs-1"]) == 1 and batch_of(auto + ["--keys-preset", "buffs-2", "--batch", "2"]) == 2)

    # 互斥、模式
    t.check("--keys 与 --keys-preset 不能同用(即便两个都合格)", err(auto + ["--keys", _KEYS_SAMPLE, "--keys-preset", "aim"]) is not None)
    t.check("手动模式没有 --keys / --keys-preset", err(["--keys", _KEYS_SAMPLE]) is not None and err(["--keys-preset", "aim"]) is not None)
    e = err(["--keys", _KEYS_SAMPLE])
    t.check("手动模式的提示点名 --keys 且不回显时间表", e is not None and "--keys" in str(e) and _KEYS_SAMPLE not in str(e))
    t.check("--town-only 不能同用 --keys / --keys-preset(宿主也是 BadCombo)",
            err(auto + ["--town-only", "--keys", _KEYS_SAMPLE]) is not None and err(auto + ["--town-only", "--keys-preset", "aim"]) is not None)
    t.check("--town-only 单独、--keys 单独都可以", good(auto + ["--town-only"]) is not None and good(auto + ["--keys", _KEYS_SAMPLE]) is not None)

    # 报错不回显
    marker = "7.31:holdz+secretmarker"
    for label, args in (("出招指令键", auto + ["--keys", marker]), ("空串", auto + ["--keys", ""]), ("太长", auto + ["--keys", _keys_of_length(600)]),
                        ("格式不对", auto + ["--keys", "xsecretmarkerx"]), ("不认识的词", auto + ["--keys", "5:secretmarker"]),
                        ("越界", auto + ["--keys", "99999:none"]), ("手动模式", ["--keys", marker])):
        e = err(args)
        t.check("--keys 报错(%s):退出走用法错误、消息里没有样本文字" % label, e is not None and "secretmarker" not in str(e) and marker not in str(e), str(e)[:100])
    e = err(auto + ["--keys", marker])
    t.check("--keys 报错:消息里是类别词(出招指令的键)", e is not None and m.KEYS_REASON_COMMAND in str(e))
    e = err(auto + ["--keys", _keys_of_length(600)])
    t.check("--keys 报错:太长、消息里没有那一长串", e is not None and m.KEYS_REASON_LONG in str(e) and "0000000000" not in str(e))
    e = err(auto + ["--keys-preset", "no-such-preset-zzz"])
    t.check("--keys-preset 未知名字:列出可用的预设名、不回显写错的名字", e is not None and all(n in str(e) for n in m.KEYS_PRESETS) and "no-such-preset-zzz" not in str(e))
    t.check("--keys-preset 空串被拒", err(auto + ["--keys-preset", ""]) is not None)
    with _patched(m, KEYS_PRESETS={"aim": m.KeyPreset(None, "1:z", "写坏的预设")}):
        e = err(auto + ["--keys-preset", "aim"])
        t.check("预设表写坏了(含指令键)也会被同一道校验挡住、不回显文本", e is not None and "没通过校验" in str(e) and m.KEYS_REASON_COMMAND in str(e) and "1:z" not in str(e))
    # 经 main:退出码 2、提示在 stderr、不回显
    es = io.StringIO()
    so = io.StringIO()
    with contextlib.redirect_stderr(es), contextlib.redirect_stdout(so):
        rc = m.main(auto + ["--keys", marker, "--dry-run"])
    t.check("main:--keys 不合格 → 退出码 2、stderr 有提示、stdout 与 stderr 都没有样本文字",
            rc == 2 and "错误" in es.getvalue() and "secretmarker" not in es.getvalue() + so.getvalue() and so.getvalue() == "")


def _t_keys_guard(t: _T, m) -> None:
    text = _KEYS_SAMPLE
    with _tmpdir() as base:
        repo, _ = _fake_repo(base)
        devroot = base / "devroot"
        devroot.mkdir()
        cfg = m.parse_cli(["--mode", "auto", "--keys", text])
        argv = m.launcher_argv(cfg, repo, str(devroot), 5001, 5002, "")
        plain = m.launcher_argv(m.parse_cli(["--mode", "auto"]), repo, str(devroot), 5001, 5002, "")

        def chk(a, **kw):
            return m.check_launcher_argv(a, str(devroot), 5001, 5002, repo, **kw)

        def hits(a, **kw) -> List[str]:
            return [p for p in chk(a, **kw) if "-dnfonlineauto-keys" in p]

        sep = argv.index("--")
        flag = argv.index("-dnfonlineauto-keys")
        t.check("夹具:命令里 -- 之后 -dnfonlineauto、旗标、时间表依次相邻", argv[sep + 1:sep + 4] == ["-dnfonlineauto", "-dnfonlineauto-keys", text] and flag == sep + 2)
        t.check("放行:allowed_keys 就是命令里那份时间表 → 没有任何违规", chk(argv, allowed_keys=text) == [])
        t.check("keys_exemption 返回的恰是旗标那一个下标", m.keys_exemption(argv, text) == frozenset({flag}))
        got = hits(argv)
        t.check("不放行:没给 allowed_keys → 违规里有旗标这一条(恰好一条)、消息里没有时间表文本", len(got) == 1 and text not in got[0] and chk(argv) == got, str(got))
        t.check("不放行:allowed_keys 与命令里的值不同", len(hits(argv, allowed_keys="5:none")) == 1 and m.keys_exemption(argv, "5:none") == frozenset())
        bad_argv = argv[:flag + 1] + ["1:z"] + argv[flag + 2:]
        t.check("不放行:allowed_keys 自己不过校验(命令里也是同一份坏文本)", len(hits(bad_argv, allowed_keys="1:z")) == 1 and m.keys_exemption(bad_argv, "1:z") == frozenset())
        t.check("不放行:allowed_keys 是空串", len(hits(argv, allowed_keys="")) == 1)
        t.check("不放行:重复出现(再追加一对)——两处都不放行", len(hits(argv + ["-dnfonlineauto-keys", text], allowed_keys=text)) == 2
                and m.keys_exemption(argv + ["-dnfonlineauto-keys", text], text) == frozenset())
        t.check("不放行:另有一处带 = 的写法", len(hits(argv + ["-dnfonlineauto-keys=" + text], allowed_keys=text)) >= 1
                and m.keys_exemption(argv + ["-dnfonlineauto-keys=" + text], text) == frozenset())
        eq_only = argv[:flag] + ["-dnfonlineauto-keys=" + text] + argv[flag + 2:]
        t.check("不放行:只有带 = 的写法(即便值对)", len(hits(eq_only, allowed_keys=text)) == 1 and m.keys_exemption(eq_only, text) == frozenset())
        eq_then_text = argv[:flag] + ["-dnfonlineauto-keys=" + text, text] + argv[flag + 2:]  # 带 = 的写法,后面又跟着一个恰好等于时间表的 token
        t.check("不放行:带 = 的写法后面紧跟着恰好等于时间表的 token(前面是 -dnfonlineauto、在 -- 之后、只出现一次)",
                eq_then_text.count("-dnfonlineauto-keys") == 0 and sum(1 for x in eq_then_text if x.startswith("-dnfonlineauto-keys=")) == 1
                and len(hits(eq_then_text, allowed_keys=text)) == 1 and m.keys_exemption(eq_then_text, text) == frozenset())
        end = argv[:flag] + argv[flag + 2:] + ["-dnfonlineauto-keys", text]  # 旗标对挪到了末尾:它前面不是 -dnfonlineauto
        t.check("不放行:旗标没有紧跟在 -dnfonlineauto 后面(挪到了末尾)", len(hits(end, allowed_keys=text)) == 1 and m.keys_exemption(end, text) == frozenset())
        before_sep = argv[:sep] + ["-dnfonlineauto", "-dnfonlineauto-keys", text, "--"] + argv[sep + 1:flag] + argv[flag + 2:]  # 旗标对只在 -- 之前
        t.check("不放行:旗标在 -- 之前(前面仍是 -dnfonlineauto、值也对)", before_sep.count("-dnfonlineauto-keys") == 1 and before_sep.index("-dnfonlineauto-keys") < before_sep.index("--")
                and len(hits(before_sep, allowed_keys=text)) == 1 and m.keys_exemption(before_sep, text) == frozenset())
        no_sep = argv[:sep] + ["-dnfonlineauto", "-dnfonlineauto-keys", text]  # 没有 --
        t.check("不放行:命令里没有 --", "--" not in no_sep and len(hits(no_sep, allowed_keys=text)) == 1 and m.keys_exemption(no_sep, text) == frozenset())
        no_value = argv[:flag + 1]
        t.check("不放行:旗标后面没有值(旗标是最后一个 token)", len(hits(no_value, allowed_keys=text)) == 1 and m.keys_exemption(no_value, text) == frozenset())
        after_char = argv[:sep + 1] + ["-dnfonlineauto", "-dnfonlineauto-char", "0", "-dnfonlineauto-keys", text]
        t.check("不放行:前一个 token 是别的参数(-dnfonlineauto-char 的值 0)", len(hits(after_char, allowed_keys=text)) == 1)
        t.check("放行只对那一个下标:别的被禁止的参数照样被拒", any("-dnfdir" in p for p in chk(argv + ["-dnfdir", "/x"], allowed_keys=text))
                and not hits(argv + ["-dnfdir", "/x"], allowed_keys=text))
        t.check("命令里没有旗标时,给了 allowed_keys 也不添乱", chk(plain, allowed_keys=text) == [] and m.keys_exemption(plain, text) == frozenset())
        t.check("没有 -- 时 keys_exemption 不出错", m.keys_exemption(["bash", "x"], text) == frozenset() and m.keys_exemption(argv, None) == frozenset())

        calls: List[object] = []

        def stub(a):
            calls.append(a)
            return "PLAYER"

        t.check("guarded_launch 带 allowed_keys:合格,启动一次", m.guarded_launch(argv, str(devroot), 5001, 5002, repo, stub, allowed_keys=text) == "PLAYER"
                and len(calls) == 1)
        before = len(calls)
        e = _raises(m.RunError, m.guarded_launch, argv, str(devroot), 5001, 5002, repo, stub)
        t.check("guarded_launch 没给 allowed_keys:拒绝启动、退出码 2、没调用 spawn、消息里没有时间表", e is not None and e.code == 2 and len(calls) == before
                and "-dnfonlineauto-keys" in str(e) and text not in str(e))
        e = _raises(m.RunError, m.guarded_launch, argv, str(devroot), 5001, 5002, repo, stub, allowed_keys="5:none")
        t.check("guarded_launch 的 allowed_keys 对不上:同样拒绝", e is not None and e.code == 2 and len(calls) == before)
        e = _raises(m.RunError, m.guarded_launch, _without(argv, "--netroot"), str(devroot), 5001, 5002, repo, stub, allowed_keys=text)
        t.check("放行时间表不影响别的护栏:缺 --netroot 仍被拒", e is not None and e.code == 2 and len(calls) == before)


_KEYS_LOG = """\
DNF_ONLINE stage=town event=ready
DNF_ONLINE_AUTO keys items=4
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=0
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=1 air=1
DNF_ONLINE stage=dungeon event=muzzle flashes=1 extras=0 missing=0
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1
DNF_ONLINE stage=dungeon event=muzzle flashes=3 extras=2 missing=1
DNF_ONLINE_AUTO keys items=4
"""

# 不该被数的:缺前缀、缺字段、数字写成字母、别的阶段
_KEYS_NOISE = """\
keys items=3
DNF_ONLINE_AUTO keys items=
DNF_ONLINE_AUTO keys items=x
DNF_ONLINE_AUTO keys=3
event=muzzle flashes=1 extras=0 missing=0
DNF_ONLINE stage=dungeon event=muzzle flashes=1 extras=0
DNF_ONLINE stage=dungeon event=muzzle flashes=a extras=0 missing=0
DNF_ONLINE stage=town event=muzzle flashes=9 extras=9 missing=9
DNF_ONLINE stage=dungeon event=muzzle flashes=1 missing=0 extras=0
DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=1 air=2
"""


def _muzzle_text(rows: Sequence[Tuple[int, int, int]]) -> str:
    return "".join("DNF_ONLINE stage=dungeon event=muzzle flashes=%d extras=%d missing=%d\n" % r for r in rows)


def _t_keys_summary(t: _T, m) -> None:
    info = m.summarize_log(_KEYS_LOG)
    t.check("日志摘要:两条回执、项数都是 4", info["keys_receipts"] == [4, 4], str(info["keys_receipts"]))
    t.check("日志摘要:枪弹 4 条(命中 1、地面 1、跳射 3)", (info["gunshots"], info["gunshot_hits"], info["gunshot_ground"], info["gunshot_air"]) == (4, 1, 1, 3))
    t.check("日志摘要:枪口火光行 2 条、最后一条是 (3, 2, 1)、累计数单调不减", info["muzzle_lines"] == 2 and info["muzzle_last"] == (3, 2, 1)
            and info["muzzle_monotonic"] is True)
    noise = m.summarize_log(_KEYS_NOISE)
    t.check("日志摘要:缺前缀、缺字段、写成字母、别的阶段的行都不被数(回执 0、火光 0 条、没有最后一条)",
            noise["keys_receipts"] == [] and noise["muzzle_lines"] == 0 and noise["muzzle_last"] is None and noise["gunshots"] == 0, str(noise))
    empty = m.summarize_log("")
    t.check("空日志:没有回执、没有火光行、单调(空真)", empty["keys_receipts"] == [] and empty["muzzle_lines"] == 0 and empty["muzzle_last"] is None
            and empty["muzzle_monotonic"] is True)
    one = m.summarize_log(_muzzle_text([(2, 1, 1)]))
    t.check("只有一条火光行:最后一条就是它、单调", one["muzzle_lines"] == 1 and one["muzzle_last"] == (2, 1, 1) and one["muzzle_monotonic"] is True)
    big = m.summarize_log(_muzzle_text([(9, 99, 999), (10, 100, 1000), (12, 345, 6789)]))
    t.check("火光行的数字不止一位:三个数各自取全,9→10 按数值比较不算下降", big["muzzle_lines"] == 3 and big["muzzle_last"] == (12, 345, 6789)
            and big["muzzle_monotonic"] is True, str(big))
    for field, rows in (("flashes", [(12, 0, 0)]), ("extras", [(0, 345, 0)]), ("missing", [(0, 0, 6789)])):
        r = m.summarize_log(_muzzle_text(rows))
        t.check("火光行的 %s 是多位数:整条被认出、数取全" % field, r["muzzle_lines"] == 1 and r["muzzle_last"] == rows[0], str(r))
    bigdown = m.summarize_log(_muzzle_text([(10, 100, 1000), (9, 99, 999)]))
    t.check("火光行的数字不止一位:10→9 算下降(按数值,不是按字符串)", bigdown["muzzle_monotonic"] is False and bigdown["muzzle_last"] == (9, 99, 999), str(bigdown))
    big_fmt = m.format_summary(big, 0, 0, "播放器自己退出", 0)
    t.check("摘要:多位数的三个累计数原样写出", any(l == "  枪口火光计数行(event=muzzle): 3 条;最后一条 flashes=12 extras=345 missing=6789;累计数单调不减" for l in big_fmt),
            "\n".join(big_fmt))
    for label, rows, mono in (("三个数都上升", [(1, 0, 0), (2, 1, 0), (2, 1, 3)], True), ("原样重复", [(1, 0, 0), (1, 0, 0)], True),
                              ("flashes 下降", [(2, 0, 0), (1, 0, 0)], False), ("extras 下降", [(1, 2, 0), (1, 1, 0)], False),
                              ("missing 下降", [(1, 0, 2), (1, 0, 1)], False), ("先升后降(最后一条不是最大)", [(5, 0, 0), (3, 0, 0)], False),
                              ("中间降一下又回升", [(3, 0, 0), (2, 0, 0), (4, 0, 0)], False)):
        r = m.summarize_log(_muzzle_text(rows))
        t.check("火光累计数单调性:%s → %s" % (label, "单调" if mono else "有下降"), r["muzzle_monotonic"] is mono and r["muzzle_last"] == rows[-1]
                and r["muzzle_lines"] == len(rows))

    lines = m.format_summary(info, 7, 0, "播放器自己退出", 0, keys_items=4)
    joined = "\n".join(lines)
    t.check("摘要:按键时间表一行——给了 4 项、回执 2 次、与给的一致",
            any(l.startswith("  按键时间表: 给了 4 项,回执 2 次(每次 items=4,与给的一致)") for l in lines), joined)
    t.check("摘要:枪口火光行——2 条、最后一条三个累计数、单调不减",
            any(l == "  枪口火光计数行(event=muzzle): 2 条;最后一条 flashes=3 extras=2 missing=1;累计数单调不减" for l in lines), joined)
    t.check("摘要:枪弹日志行里的跳射数是 air=1 的行数(3)", any("枪弹日志: 共 4 条(命中 1、地面连段 1、跳射 3)" in l for l in lines), joined)
    t.check("摘要:时间表的文字不会出现(只有项数)", "none" not in "\n".join(l for l in lines if "按键时间表" in l))
    down = m.format_summary(m.summarize_log(_muzzle_text([(2, 0, 0), (1, 0, 0)])), 0, 0, "播放器自己退出", 0)
    t.check("摘要:火光累计数下降时明确标出", any("出现过下降(不该有)" in l and "flashes=1" in l for l in down), "\n".join(down))
    none_muzzle = m.format_summary(m.summarize_log(""), 0, 0, "播放器自己退出", 0)
    t.check("摘要:没有火光行时写明'没有'", any(l == "  枪口火光计数行(event=muzzle): 没有(没开过火,或这版播放器没有这条日志)" for l in none_muzzle), "\n".join(none_muzzle))
    no_muzzle_text = "  枪口火光计数行(event=muzzle): 没有(没开过火,或这版播放器没有这条日志)"
    t.check("火光行摘要的两道防护:条数为 0、或没有最后一条,都写'没有'(不抛异常);键缺失也一样",
            m.format_muzzle_line({"muzzle_lines": 0, "muzzle_last": (1, 2, 3)}) == no_muzzle_text
            and m.format_muzzle_line({"muzzle_lines": 2, "muzzle_last": None}) == no_muzzle_text
            and m.format_muzzle_line({}) == no_muzzle_text)
    t.check("摘要:没给时间表又没有回执 → 没有'按键时间表'这一行(与没有这个功能时一样)", not any("按键时间表" in l for l in none_muzzle))
    no_receipt = m.format_summary(m.summarize_log(_muzzle_text([(1, 0, 0)])), 0, 0, "播放器自己退出", 0, keys_items=4)
    t.check("摘要:给了时间表却没有回执 → 明确标出'没有回执'、'旧快照'、'按失败算'",
            any("给了 4 项,但日志里没有回执" in l and "旧快照" in l and "按失败算" in l for l in no_receipt), "\n".join(no_receipt))
    wrong = m.format_summary(m.summarize_log("DNF_ONLINE_AUTO keys items=3\nDNF_ONLINE_AUTO keys items=4\nDNF_ONLINE_AUTO keys items=3\n"), 0, 0,
                             "播放器自己退出", 0, keys_items=4)
    t.check("摘要:回执的项数与给的不符 → 标出不符的项数(去重)与按失败算",
            any("给了 4 项,回执 3 次,但其中有项数 3,与给的不符" in l and "按失败算" in l for l in wrong), "\n".join(wrong))
    extra = m.format_summary(info, 0, 0, "播放器自己退出", 0)
    t.check("摘要:没给时间表却有回执 → 标出'不该出现'", any("没给,但日志里有回执 2 次(不该出现)" in l for l in extra), "\n".join(extra))
    t.check("摘要:format_summary 不带 keys_items 的旧调用方式仍然可用(位置参数五个)", m.format_summary(info, 7, 0, "播放器自己退出", 0)[0] == "== 摘要(只有个数与枚举词) ==")

    ok = m.keys_receipt_ok
    for label, receipts, items, want in (("每条都对", [4, 4], 4, True), ("一条都没有", [], 4, False), ("有一条不对", [4, 3], 4, False),
                                         ("全不对", [3], 4, False), ("没给时间表、有回执", [4], 0, True), ("没给时间表、没回执", [], 0, True),
                                         ("单条正确", [4], 4, True)):
        t.check("回执核对:%s → %s" % (label, want), ok({"keys_receipts": receipts}, items) is want)
    t.check("回执核对:info 里没有 keys_receipts 键也不出错(当作没有)", ok({}, 4) is False and ok({}, 0) is True)


def _t_keys_run(t: _T, m) -> None:
    saved_names = {n: getattr(m, n) for n in ("Session", "build_projects", "pick_fixture", "start_fake_server", "lsof_listeners", "verify_loopback",
                                               "process_guard", "guarded_launch", "supervise", "save_artifacts", "kill_group")}
    items = len(_KEYS_SAMPLE.split(","))
    receipt = "DNF_ONLINE_AUTO keys items=%d\n" % items
    shots = "DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1\nDNF_ONLINE stage=dungeon event=muzzle flashes=1 extras=0 missing=0\n"
    recs: List = []
    with _tmpdir() as base:
        def run_case(*a, **k):
            rec = _run_rig(m, base, *a, **k)
            recs.append(rec)
            return rec

        def tmp_gone(rec) -> bool:
            return len(rec.tmps) == 1 and not os.path.exists(rec.tmps[0])

        ok = run_case("keys-ok", ["--mode", "auto", "--keys", _KEYS_SAMPLE], player_log=receipt + shots)
        t.check("--keys 一轮(有回执):退出码 0", ok.rc == 0, str(ok.rc))
        argv = ok.guarded[0][0] if ok.guarded else []
        sep = argv.index("--") if "--" in argv else -1
        t.check("播放器命令:-- 之后 -dnfonlineauto 紧跟旗标与时间表(单独一个参数)", sep >= 0 and argv[sep + 1:sep + 4] == ["-dnfonlineauto", "-dnfonlineauto-keys", _KEYS_SAMPLE], str(argv[-14:]))
        t.check("播放器命令里旗标恰好一次、时间表文本恰好出现一次", argv.count("-dnfonlineauto-keys") == 1 and argv.count(_KEYS_SAMPLE) == 1)
        t.check("真正起播放器的那条命令就是通过护栏的那一条(带着时间表)", len(ok.popen_calls) == 1 and ok.popen_calls[0].argv == argv)
        t.check("护栏收到的 allowed_keys 就是校验过的那份时间表", ok.allowed_keys == [_KEYS_SAMPLE], str(ok.allowed_keys))
        t.check("终端输出里没有时间表的文本、也没有它的任何一项", _KEYS_SAMPLE not in ok.out and not any(part in ok.out for part in _KEYS_SAMPLE.split(",")), ok.out[-300:])
        t.check("计划里写了项数与来源、不带内容", "按键时间表: %d 项(自己写的)" % items in ok.out and "内容不打印" in ok.out)
        t.check("摘要里有回执一行、火光一行、跳射 1", ("按键时间表: 给了 %d 项,回执 1 次(每次 items=%d,与给的一致)" % (items, items)) in ok.out
                and "枪口火光计数行(event=muzzle): 1 条;最后一条 flashes=1 extras=0 missing=0;累计数单调不减" in ok.out and "跳射 1" in ok.out)
        t.check("这一轮清理照做、没有发出真信号", ok.log[-1:] == ["cleanup"] and ok.signals == [] and tmp_gone(ok))

        nr = run_case("keys-norc", ["--mode", "auto", "--keys", _KEYS_SAMPLE], player_log=shots)
        t.check("给了 --keys 但日志里没有回执:退出码 1(按键脚本没生效,不能算成功)", nr.rc == 1, str(nr.rc))
        t.check("……摘要明确标出没有回执、旧快照、按失败算", "给了 %d 项,但日志里没有回执" % items in nr.out and "旧快照" in nr.out and "按失败算" in nr.out)
        t.check("……清理照做、播放器照常启动过一次", nr.log[-1:] == ["cleanup"] and len(nr.popen_calls) == 1 and tmp_gone(nr))
        wr = run_case("keys-wrong", ["--mode", "auto", "--keys", _KEYS_SAMPLE], player_log="DNF_ONLINE_AUTO keys items=%d\n" % (items + 1) + shots)
        t.check("回执的项数与给的不符:退出码 1、标出不符", wr.rc == 1 and "与给的不符" in wr.out, str(wr.rc))
        two = run_case("keys-two", ["--mode", "auto", "--keys", _KEYS_SAMPLE], player_log=receipt + shots + receipt)
        t.check("两局各一条回执(每局重新造机器人)、都对:退出码 0、'回执 2 次'", two.rc == 0 and "回执 2 次" in two.out, str(two.rc))
        half = run_case("keys-half", ["--mode", "auto", "--keys", _KEYS_SAMPLE], player_log=receipt + shots + "DNF_ONLINE_AUTO keys items=1\n")
        t.check("两局里有一局的回执项数不对:退出码 1", half.rc == 1 and "与给的不符" in half.out, str(half.rc))

        nokeys = run_case("nokeys-nolog", ["--mode", "auto"], player_log=shots)
        t.check("没给 --keys、日志里也没有回执:退出码 0、摘要没有'按键时间表'这一行、护栏的 allowed_keys 是 None",
                nokeys.rc == 0 and "按键时间表" not in nokeys.out and nokeys.allowed_keys == [None], str(nokeys.allowed_keys))
        t.check("没给 --keys:播放器命令里没有旗标", m.KEYS_FLAG not in nokeys.guarded[0][0])
        stray = run_case("nokeys-stray", ["--mode", "auto"], player_log=receipt + shots)
        t.check("没给 --keys 却有回执:不影响退出码(0),但摘要标出'不该出现'", stray.rc == 0 and "没给,但日志里有回执 1 次(不该出现)" in stray.out, str(stray.rc))

        pre = run_case("keys-preset", ["--mode", "auto", "--keys-preset", "jump-shot"],
                       player_log="DNF_ONLINE_AUTO keys items=%d\n" % len(m.KEYS_PRESETS["jump-shot"].text.split(",")) + shots)
        pargv = pre.guarded[0][0] if pre.guarded else []
        t.check("预设 jump-shot 一轮:退出码 0、播放器命令带的是预设文本、护栏收到同一份", pre.rc == 0 and m.KEYS_PRESETS["jump-shot"].text in pargv
                and pre.allowed_keys == [m.KEYS_PRESETS["jump-shot"].text], str(pre.rc))
        t.check("预设一轮:计划里写的是预设名与项数、不带内容", "(预设 jump-shot)" in pre.out and m.KEYS_PRESETS["jump-shot"].text not in pre.out)
        b2 = run_case("keys-buffs2", ["--mode", "auto", "--keys-preset", "buffs-2", "--batch", "2"],
                      player_log="DNF_ONLINE_AUTO keys items=%d\n" % len(m.KEYS_PRESETS["buffs-2"].text.split(",")) + shots)
        t.check("预设 buffs-2(--batch 2)一轮:退出码 0、带的是 buffs-2 的文本", b2.rc == 0 and m.KEYS_PRESETS["buffs-2"].text in (b2.guarded[0][0] if b2.guarded else []))

    t.check("按键时间表的 run() 用例在所有情形下都没有把异常抛给调用者(共 9 个用例)", all(r.leaked == "" for r in recs) and len(recs) == 9,
            "%d %s" % (len(recs), [(r.case, r.leaked) for r in recs if r.leaked]))
    t.check("按键时间表的 run() 用例之后,替身全部还原", all(getattr(m, n) is v for n, v in saved_names.items()))

    # 干跑:命令形状里旗标恰好一次、值被占位符替掉;护栏用的是同一个例外(否则干跑会被自己拒掉)
    with _tmpdir() as base:
        repo, _ = _fake_repo(base)
        app = base / "ok.app"
        (app / "Contents" / "MacOS").mkdir(parents=True)
        rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--mode", "auto", "--keys", _KEYS_SAMPLE, "--app", str(app)]), repo, _deps(m)))
        t.check("干跑 + --keys:退出码 0、护栏自检通过", rc == 0 and "护栏自检通过" in out and "没有启动任何东西" in out, str(rc))
        t.check("干跑 + --keys:命令形状里旗标恰好一次、值是占位符、紧跟 -dnfonlineauto",
                out.count("-dnfonlineauto-keys") == 1 and "-dnfonlineauto -dnfonlineauto-keys <按键时间表,内容不打印> -dnfonlineauto-char 0" in out)
        t.check("干跑 + --keys:输出里没有时间表文本、没有它的任何一项,计划里写了项数", _KEYS_SAMPLE not in out and not any(part in out for part in _KEYS_SAMPLE.split(","))
                and ("按键时间表: %d 项(自己写的)" % items) in out)
        rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--mode", "auto", "--keys-preset", "aim", "--app", str(app)]), repo, _deps(m)))
        t.check("干跑 + --keys-preset aim:退出码 0、占位符、计划里写预设名", rc == 0 and "-dnfonlineauto -dnfonlineauto-keys <按键时间表,内容不打印> -dnfonlineauto-char 0" in out
                and "(预设 aim)" in out and m.KEYS_PRESETS["aim"].text not in out)
        rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--mode", "auto", "--app", str(app)]), repo, _deps(m)))
        t.check("干跑不带 --keys:命令形状里没有旗标、没有占位符", rc == 0 and "-dnfonlineauto-keys" not in out and "<按键时间表" not in out and "按键时间表" not in out)
        rc, out = _capture(lambda: m.run(m.parse_cli(["--dry-run", "--app", str(app)]), repo, _deps(m)))
        t.check("干跑手动模式:没有旗标", rc == 0 and "-dnfonlineauto-keys" not in out)


# --------------------------------------------------------------------------- 源码与包装脚本的静态检查


# 扫描用的词都拆开写,免得本文件自己命中自己
_NAME_KILLERS = ("pk" + "ill", "kill" + "all", "pg" + "rep")
_SECRETS_WORD = "sec" + "rets"


def _scan_kill_by_name(text: str) -> List[str]:
    return re.findall(r"\b(?:%s)\b" % "|".join(_NAME_KILLERS), text)


def _scan_open_secrets(text: str) -> List[str]:
    return re.findall(r"op" + r"en\([^)\n]*" + _SECRETS_WORD, text)


# 临时目录的清扫纪律(2026-12-05 事故:有脚本按 dnf-gunner-* 通配清扫系统临时目录,删了别线测试正在用的目录)。
# 这几个扫描只用在被测源码与包装脚本上;同样把词拆开写,免得本文件自己命中自己。
_GLOB_WORDS = ("gl" + "ob", "i" + "gl" + "ob", "r" + "gl" + "ob", "fn" + "match")
_RM = "r" + "m"


def _scan_glob_sweeps(text: str) -> List[str]:
    """通配清扫的写法:glob / iglob / rglob / fnmatch 这几个词(导入或调用)。"""
    return re.findall(r"\b(?:%s)\b" % "|".join(_GLOB_WORDS), text)


def _scan_shell_deletes(text: str) -> List[str]:
    """批量删除命令:rm 带选项、xargs rm、find 的 -delete / -exec rm。"""
    return re.findall(r"\b%s\s+-|\bxargs\s+%s\b|-delete\b|-exec\s+%s\b" % (_RM, _RM, _RM), text)


def _scan_shell_exec(text: str) -> List[str]:
    """会经 shell 展开通配符的执行方式:shell=True、os.system、os.popen。"""
    return re.findall(r"shell\s*=\s*True|\bos\s*\.\s*(?:system|popen)\s*\(", text)


def _scan_rmtree_targets(text: str) -> List[str]:
    """每一处 rmtree( 调用的第一个参数(按括号配对,取到第一个顶层逗号或右括号为止)。"""
    targets: List[str] = []
    for hit in re.finditer(r"rmtree\(", text):
        depth, i, arg = 1, hit.end(), []
        while i < len(text):
            ch = text[i]
            if ch == "(":
                depth += 1
            elif ch == ")":
                depth -= 1
                if depth == 0:
                    break
            elif ch == "," and depth == 1:
                break
            arg.append(ch)
            i += 1
        targets.append("".join(arg).strip())
    return targets


def _scan_mkdtemp_calls(text: str) -> List[str]:
    """每一处 mkdtemp( 调用的参数文本。"""
    return [a.strip() for a in re.findall(r"mkdtemp\(([^)]*)\)", text)]


_STRICT_MODE = "set -euo pipefail"


def _statements(text: str) -> List[str]:
    """shell 脚本里去掉整行注释(含 shebang)与空行之后的各行(去掉首尾空白),按出现顺序。"""
    return [s for s in (line.strip() for line in text.splitlines()) if s and not s.startswith("#")]


def _scan_strict_off(text: str) -> List[str]:
    """脚本里(非注释行)关掉严格模式的语句:以 set + 开头(set +e、set +u、set +o pipefail ……)。"""
    return [s for s in _statements(text) if re.match(r"set\s+\+", s)]


def _t_sources(t: _T, m) -> None:
    t.check("扫描器有效:能发现按名字杀进程", _scan_kill_by_name(_NAME_KILLERS[0] + " -f foo") != [] and _scan_kill_by_name(_NAME_KILLERS[1] + " x") != [])
    t.check("扫描器有效:能发现读 secrets 文件", _scan_open_secrets("op" + "en('local." + _SECRETS_WORD + ".env')") != [])
    t.check("扫描器有效:普通文本不会误报", _scan_kill_by_name("kill -TERM 123") == [] and _scan_open_secrets("open('config.toml')") == [])
    sweeps = (_RM + " -rf $TMPDIR/dnf-*", "find /tmp -name 'dnf-*' -delete", "ls | xargs " + _RM + " -r", "find x -exec " + _RM + " {} +")
    t.check("扫描器有效:能发现通配清扫的写法", all(_scan_glob_sweeps(s) != [] for s in ("import " + _GLOB_WORDS[0], "for p in %s.%s(x):" % (_GLOB_WORDS[0], _GLOB_WORDS[2]),
                                                                              "from %s import x" % _GLOB_WORDS[3])))
    t.check("扫描器有效:能发现 shell 里的批量删除命令", all(_scan_shell_deletes(s) != [] for s in sweeps), str([_scan_shell_deletes(s) for s in sweeps]))
    t.check("扫描器有效:能发现 shell=True 与 os.system / os.popen", all(_scan_shell_exec(s) != [] for s in ("run(x, shell=True)", "os.system('x')", "os.popen('x')")))
    t.check("扫描器有效:能取出 rmtree 的目标与 mkdtemp 的参数", _scan_rmtree_targets("shutil.rmtree(self.tmp)") == ["self.tmp"]
            and _scan_rmtree_targets("shutil.rmtree(os.path.dirname(p), ignore_errors=True)") == ["os.path.dirname(p)"]
            and _scan_mkdtemp_calls('tempfile.mkdtemp(prefix="x-")') == ['prefix="x-"'])
    t.check("扫描器有效:普通文本不会误报(global、iterdir、norm -x、rmdir、Popen)", _scan_glob_sweeps("global x; p.iterdir()") == []
            and _scan_shell_deletes("norm -x; os." + _RM + "dir(p); " + _RM + "tree(p)") == [] and _scan_shell_exec("subprocess.Popen(argv)") == [])
    # 严格模式的扫描:取"去掉注释行与空行之后的第一条语句",而不是在全文里找子串;削弱的、挪后的、写成注释的写法都必须取不出 set -euo pipefail
    t.check("扫描器有效:能取出语句(shebang、整行注释、空行都跳过;注释里写着的 set 行不算)",
            _statements("#!/usr/bin/env bash\n# %s\n\n  %s  \ncd x\n" % (_STRICT_MODE, _STRICT_MODE)) == [_STRICT_MODE, "cd x"] and _statements("# a\n\n  # b\n") == [])
    weakened = ("set -eo pipefail", "set -uo pipefail", "set -eu", "set -euo", "set -e", "set -o pipefail", "set -euo pipefail2",
                "cd x\n" + _STRICT_MODE, "umask 077\n" + _STRICT_MODE, "# " + _STRICT_MODE + "\nset -eo pipefail", "#" + _STRICT_MODE)
    t.check("扫描器有效:去掉 -e / -u / pipefail 任意一项、挪到别的语句之后、写成注释,都取不出第一条是 set -euo pipefail",
            all(_statements("#!/usr/bin/env bash\n%s\n" % w)[:1] != [_STRICT_MODE] for w in weakened)
            and _statements("#!/usr/bin/env bash\n%s\n" % _STRICT_MODE)[:1] == [_STRICT_MODE],
            str([w for w in weakened if _statements("#!/usr/bin/env bash\n%s\n" % w)[:1] == [_STRICT_MODE]]))
    t.check("扫描器有效:能发现后来又关掉严格模式的语句,注释与 set -x 之类不误报",
            _scan_strict_off("set -euo pipefail\nset +u\n") == ["set +u"] and _scan_strict_off("set +o pipefail\n") != [] and _scan_strict_off("set  +e") != []
            and _scan_strict_off("# set +u\nset -x\nset -euo pipefail\n") == [])
    here = Path(__file__).resolve().parent
    files = [here / "gunner_loopback.py", here / "gunner_loopback_selftest.py", m.REPO_ROOT / "tools" / "play-gunner-loopback.sh"]
    for f in files:
        if not f.is_file():
            t.check("源文件在位:%s" % f.name, False)
            continue
        text = f.read_text(encoding="utf-8")
        t.check("%s:没有按名字杀进程的命令" % f.name, _scan_kill_by_name(text) == [], str(_scan_kill_by_name(text)))
        t.check("%s:没有打开 secrets 文件的代码" % f.name, _scan_open_secrets(text) == [])
        t.check("%s:没有本机绝对路径" % f.name, re.search(r"/Users/[A-Za-z0-9_.-]+|/home/[A-Za-z0-9_.-]+", text) is None)
    prod, wrapper = files[0], files[2]
    # 临时目录纪律:被测源码与包装脚本里没有通配清扫系统临时目录的写法;rmtree 只作用在 Session 自己记下的那一个路径上
    for f in (prod, wrapper):
        if not f.is_file():
            continue  # 上面已经报过"源文件在位"
        text = f.read_text(encoding="utf-8")
        t.check("%s:没有 glob / fnmatch 一类的通配写法(不按前缀清扫系统临时目录)" % f.name, _scan_glob_sweeps(text) == [], str(_scan_glob_sweeps(text)))
        t.check("%s:没有 rm 带选项、find -delete、xargs rm 之类的批量删除命令" % f.name, _scan_shell_deletes(text) == [], str(_scan_shell_deletes(text)))
        t.check("%s:没有 shell=True / os.system / os.popen(通配符会经 shell 展开)" % f.name, _scan_shell_exec(text) == [], str(_scan_shell_exec(text)))
    if prod.is_file():
        text = prod.read_text(encoding="utf-8")
        t.check("gunner_loopback.py:rmtree 只有一处,只作用在 self.tmp(Session 自己记下的那一个路径)", _scan_rmtree_targets(text) == ["self.tmp"],
                str(_scan_rmtree_targets(text)))
        t.check("gunner_loopback.py:mkdtemp 只有一处,前缀是 dnf-gloop-", _scan_mkdtemp_calls(text) == ['prefix="dnf-gloop-"'], str(_scan_mkdtemp_calls(text)))
    if wrapper.is_file():
        rc, _ = m.run_capture(["bash", "-n", str(wrapper)], 30.0)
        text = wrapper.read_text(encoding="utf-8")
        t.check("包装脚本语法检查通过", rc == 0)
        t.check("包装脚本不 source tools/env.sh、不提 secrets 文件", "env.sh" not in text and _SECRETS_WORD not in text)
        t.check("包装脚本设置了 DOTNET_ROOT 并 exec python3", "DOTNET_ROOT" in text and "exec python3 tools/py/gunner_loopback.py" in text)
        # 严格模式是这类护栏脚本的约定:以后有人在脚本里加变量时,没有 -u 会把拼写错误悄悄吞掉;所以第一条语句必须恰好是 set -euo pipefail
        statements = _statements(text)
        t.check("包装脚本:去掉注释行与空行之后的第一条语句恰好是 %s(不能被削弱、也不能被挪到别的语句之后)" % _STRICT_MODE,
                statements[:1] == [_STRICT_MODE], repr(statements[:1]))
        t.check("包装脚本:没有后来又关掉严格模式的语句(set +e / set +u / set +o pipefail)", _scan_strict_off(text) == [], str(_scan_strict_off(text)))


_WRAPPER_EXEC = 'exec python3 tools/py/gunner_loopback.py "$@"'


def _t_wrapper_cwd(t: _T, m) -> None:
    """包装脚本要能从任何目录调用:它先 cd 到仓库根,最后一行 exec 到编排器用的是相对路径(tools/py/...)。这里在自己建的一个私有空目录里、
    用绝对路径调用它(真实子进程,独立进程组,超时按组杀):--help 打印出用法、未知选项被编排器自己的解析器拒绝(退出码 2、回显那个选项),
    都说明它找到了编排器。注意"找不到文件"时 python3 的退出码也是 2,所以未知选项那一例还要看回显。
    安全闸:只有包装脚本的最后一条语句恰是预期的 exec 行(选项原样透传)才去运行它——选项一旦丢了,不带参数的包装脚本会开始一次真正的手动试玩。"""
    wrapper = m.REPO_ROOT / "tools" / "play-gunner-loopback.sh"
    if not wrapper.is_file():
        t.check("包装脚本在位", False)
        return
    statements = _statements(wrapper.read_text(encoding="utf-8"))
    t.check("包装脚本的最后一条语句是 %s(选项原样透传;不是的话不去运行它)" % _WRAPPER_EXEC, statements[-1:] == [_WRAPPER_EXEC], repr(statements[-1:]))
    if statements[-1:] != [_WRAPPER_EXEC]:
        return
    with _tmpdir() as base:  # 自己建的私有目录,只删这一个路径;里面没有 tools/,所以相对路径在这里找不到编排器
        t.check("私有目录是空的、没有 tools/(相对路径在这里找不到编排器,下面的检查才不会空转)", not any(base.iterdir()) and not (base / "tools").exists())

        def call(args: Sequence[str]) -> Tuple[Optional[int], str]:
            try:
                rc, out = m.run_capture(["bash", str(wrapper)] + list(args), 120.0, cwd=str(base), merge_stderr=True)
            except subprocess.TimeoutExpired:
                return None, "(超时,已按进程组杀掉)"
            out = out.replace(str(base), "<tmp>").replace(str(m.REPO_ROOT), "<repo>")
            return rc, re.sub(r"(?<![\w.<>-])/[^\s'\":]+", "<path>", out)  # 失败时的明细里不带路径(连解释器的位置也不留)

        rc, out = call(["--help"])
        t.check("从别的目录调用 --help:退出码 0、打印出用法(找得到编排器)", rc == 0 and all(w in out for w in ("--mode", "--dry-run", "--selftest")),
                "rc=%s %s" % (rc, out[:160]))
        rc, out = call(["--dry-run", "--bogus-option-for-selftest"])
        t.check("从别的目录调用并带一个未知选项:编排器的解析器拒绝它(退出码 2、回显了那个选项;不是'找不到文件'的那个 2)",
                rc == 2 and "--bogus-option-for-selftest" in out, "rc=%s %s" % (rc, out[:160]))


# 桩 python3:不是真的 python3,只把它收到的东西按固定的几行打印出来(环境变量没设就写 <unset>),然后以 0 退出。里面只用 shell 内建命令,不依赖 PATH。
_WRAPPER_STUB_MARK = "selftest-python3-stub"
_WRAPPER_STUB = "#!/bin/sh\nprintf 'STUB=%s\\n' '" + _WRAPPER_STUB_MARK + "'\n" + r"""printf 'DOTNET_ROOT=%s\n' "${DOTNET_ROOT-<unset>}"
printf 'PYTHONDONTWRITEBYTECODE=%s\n' "${PYTHONDONTWRITEBYTECODE-<unset>}"
printf 'PATH=%s\n' "${PATH-<unset>}"
printf 'ARGC=%s\n' "$#"
printf 'ARGV=%s\n' "$*"
exit 0
"""
_WRAPPER_STUB_KEYS = ["STUB", "DOTNET_ROOT", "PYTHONDONTWRITEBYTECODE", "PATH", "ARGC", "ARGV"]


def _t_wrapper_env(t: _T, m) -> None:
    """包装脚本交给编排器的环境,与缺 python3 时的退出码。真实子进程(独立进程组,超时按组杀),并且**PATH 里只有自己建的私有目录**:
    一个放着桩 python3(打印它收到的 DOTNET_ROOT、PYTHONDONTWRITEBYTECODE、PATH 与参数)和一个指向真实 dirname 的符号链接(包装脚本第二行要用)的目录;
    真正的 python3 与编排器在这里找不到,不会被启动;唯一的例外是第 5 例"环境里没有 PATH":bash 自己补的默认 PATH 里可能有系统的 python3,
    但包装脚本会把 DOTNET_ROOT 先排在最前面、先找到桩——它就算回归了,收到的也只是 --help(最坏打印一遍用法),不会起任何播放器或假服。
    环境字典是自己拼的最小环境(PATH、HOME 加本例要测的变量),**不继承当前进程的环境**——
    外部已设的 DOTNET_ROOT / PYTHONDONTWRITEBYTECODE 会把"包装脚本自己没设"的变异藏起来。
    桩没被调用到就判失败、不再往下跑别的子进程(后面的断言都建立在"收到的是桩的输出"之上)。
    安全闸:与 _t_wrapper_cwd 一样,最后一条语句不是预期的 exec 行就不去运行包装脚本。"""
    wrapper = m.REPO_ROOT / "tools" / "play-gunner-loopback.sh"
    if not wrapper.is_file():
        t.check("包装脚本在位", False)
        return
    statements = _statements(wrapper.read_text(encoding="utf-8"))
    gate = statements[-1:] == [_WRAPPER_EXEC]
    t.check("环境检查的安全闸:包装脚本的最后一条语句是 %s(不是的话不去运行它)" % _WRAPPER_EXEC, gate, repr(statements[-1:]))
    bash, real_dirname = shutil.which("bash"), shutil.which("dirname")
    t.check("本机找得到 bash 与 dirname(私有 PATH 里的符号链接要指向真实的 dirname)", bash is not None and real_dirname is not None)
    if not gate or bash is None or real_dirname is None:
        return
    with _tmpdir() as base:  # 自己建的私有目录,只删这一个路径
        bindir, nopy, home = base / "bin", base / "nopy", base / "home"
        for d in (bindir, nopy, home):
            d.mkdir()
        stub = bindir / "python3"
        stub.write_text(_WRAPPER_STUB, encoding="utf-8")
        stub.chmod(0o755)
        os.symlink(real_dirname, bindir / "dirname")  # bindir:桩 python3 + dirname
        os.symlink(real_dirname, nopy / "dirname")    # nopy:只有 dirname,找不到 python3
        root = base / "dotnet-root"                    # 调用者预设的 DOTNET_ROOT(不必存在;它不是 $HOME/.dotnet)
        p0 = str(bindir)

        def scrub(text: str) -> str:
            """失败时的明细里不带路径:私有目录写成 <tmp>,别的绝对路径写成 <path>。"""
            text = text.replace(str(base), "<tmp>").replace(str(m.REPO_ROOT), "<repo>")
            return re.sub(r"(?<![\w.<>-])/[^\s'\":]+", "<path>", text)

        def env_of(**extra: str) -> Dict[str, str]:
            env = {"PATH": p0, "HOME": str(home)}
            env.update(extra)
            return env

        def call(env: Dict[str, str], merge: bool = True) -> Tuple[Optional[int], str]:
            try:
                return m.run_capture([bash, str(wrapper), "--help"], 30.0, env=env, cwd=str(base), merge_stderr=merge)
            except subprocess.TimeoutExpired:
                return None, "(超时,已按进程组杀掉)"

        def stub_report(env: Dict[str, str]) -> Tuple[Optional[int], List[str], Dict[str, str]]:
            rc, out = call(env)
            lines = out.splitlines()
            return rc, lines, dict(ln.partition("=")[::2] for ln in lines if "=" in ln)

        # 1) 桩被调用到了:第一行是桩的标识词、退出码 0、桩的几行就是全部输出(包装脚本自己什么也不打印)、桩收到的参数是编排器的相对路径加 --help
        env0 = env_of()
        rc, lines, base_rep = stub_report(env0)
        t.check("桩 python3 被调用到了(退出码 0、第一行是桩的标识词;没调到就不再往下跑别的子进程)", rc == 0 and lines[:1] == ["STUB=" + _WRAPPER_STUB_MARK],
                "rc=%s %s" % (rc, scrub("\n".join(lines))[:200]))
        if rc != 0 or lines[:1] != ["STUB=" + _WRAPPER_STUB_MARK]:
            return
        t.check("包装脚本自己什么也不打印:输出恰是桩的那几行(`command -v` 的结果要丢掉)", [ln.partition("=")[0] for ln in lines] == _WRAPPER_STUB_KEYS,
                scrub("\n".join(lines))[:200])
        t.check("选项原样透传:桩收到两个参数,编排器的相对路径与 --help",
                base_rep.get("ARGC") == "2" and base_rep.get("ARGV") == "tools/py/gunner_loopback.py --help",
                str(sorted((k, v) for k, v in base_rep.items() if k.startswith("ARG"))))

        # 2) PYTHONDONTWRITEBYTECODE:包装脚本自己导出 1(调用者的环境里没有它);调用者设成空串(Python 把空串当作没设)也要盖成 1
        t.check("测试自己的前提:环境字典里没有预设 PYTHONDONTWRITEBYTECODE(否则外部的值会把'没导出'的变异藏起来)", "PYTHONDONTWRITEBYTECODE" not in env0)
        t.check("导出 PYTHONDONTWRITEBYTECODE=1(没导出或值不对,编排器就会在仓库里留下 __pycache__)", base_rep.get("PYTHONDONTWRITEBYTECODE") == "1",
                repr(base_rep.get("PYTHONDONTWRITEBYTECODE")))
        rc, _, rep = stub_report(env_of(PYTHONDONTWRITEBYTECODE=""))
        t.check("调用者把 PYTHONDONTWRITEBYTECODE 设成空串(Python 当作没设):包装脚本仍把它导出成 1(无条件导出)",
                rc == 0 and rep.get("PYTHONDONTWRITEBYTECODE") == "1", "rc=%s %r" % (rc, rep.get("PYTHONDONTWRITEBYTECODE")))
        rc, _, rep = stub_report(env_of(PYTHONDONTWRITEBYTECODE="0"))
        t.check("调用者把 PYTHONDONTWRITEBYTECODE 设成非空的 0(Python 当作已设,但值不是 1):包装脚本照样导出成 1,不是'调用者设了就尊重'",
                rc == 0 and rep.get("PYTHONDONTWRITEBYTECODE") == "1", "rc=%s %r" % (rc, rep.get("PYTHONDONTWRITEBYTECODE")))

        # 3) DOTNET_ROOT:调用者设了就尊重它;没设(或设成空串)就默认 $HOME/.dotnet
        t.check("没预设 DOTNET_ROOT:默认 $HOME/.dotnet(HOME 是私有目录)", "DOTNET_ROOT" not in env0 and base_rep.get("DOTNET_ROOT") == str(home / ".dotnet"),
                scrub(base_rep.get("DOTNET_ROOT", "<没有>")))
        rc, _, rep = stub_report(env_of(DOTNET_ROOT=str(root)))
        t.check("调用者已设 DOTNET_ROOT:原样尊重,不被 $HOME/.dotnet 盖掉", rc == 0 and rep.get("DOTNET_ROOT") == str(root) and str(root) != str(home / ".dotnet"),
                "rc=%s %s" % (rc, scrub(rep.get("DOTNET_ROOT", "<没有>"))))
        rc, _, rep = stub_report(env_of(DOTNET_ROOT=""))
        t.check("调用者把 DOTNET_ROOT 设成空串:当作没设、取默认 $HOME/.dotnet(否则 PATH 前面会多出一个空元素 = 当前目录)",
                rc == 0 and rep.get("DOTNET_ROOT") == str(home / ".dotnet"), "rc=%s %s" % (rc, scrub(rep.get("DOTNET_ROOT", "<没有>"))))

        # 4) DOTNET_ROOT 进 PATH:不在 PATH 里就排到最前面(编排器靠它找到 dotnet);已经在(开头 / 中间 / 末尾)就不重复加;只是前缀或后缀相同的条目不算"已在";
        #    比较是按字面的(DOTNET_ROOT 里有通配符 * 时,不能把"能被它当模式匹配上"的别的条目当成已在)
        groot = "%s/g*t" % base  # 含通配符的 DOTNET_ROOT(不必存在);<base>/gxt 能被它当模式匹配上,但不是同一个路径
        path_cases = (
            ("不在 PATH 里:排到最前面", root, p0, "%s:%s" % (root, p0)),
            ("已在最前面:不重复加", root, "%s:%s" % (root, p0), "%s:%s" % (root, p0)),
            ("已在中间:不重复加", root, "%s:%s:%s" % (p0, root, nopy), "%s:%s:%s" % (p0, root, nopy)),
            ("已在最后:不重复加", root, "%s:%s" % (p0, root), "%s:%s" % (p0, root)),
            ("PATH 里只有前缀相同的条目(<root>/bin):不算已在,照样排到最前面", root, "%s:%s/bin" % (p0, root), "%s:%s:%s/bin" % (root, p0, root)),
            ("PATH 里只有后缀相同的条目(/pre<root>):不算已在,照样排到最前面", root, "%s:/pre%s" % (p0, root), "%s:%s:/pre%s" % (root, p0, root)),
            ("DOTNET_ROOT 含通配符 *:按字面比较,PATH 里只有一个能被它当模式匹配上的条目(<base>/gxt),不算已在,照样排到最前面",
             groot, "%s:%s/gxt" % (p0, base), "%s:%s:%s/gxt" % (groot, p0, base)),
        )
        t.check("PATH 用例的条数(表缩了要有意识地改这里)", len(path_cases) == 7)
        for what, given_root, given, want in path_cases:
            rc, _, rep = stub_report(env_of(DOTNET_ROOT=str(given_root), PATH=given))
            t.check("PATH:%s" % what, rc == 0 and rep.get("PATH") == want, "rc=%s 收到 %s" % (rc, scrub(rep.get("PATH", "<没有>"))))

        # 5) 调用者的环境里连 PATH 都没有(bash 自己补一个默认的,但不导出):包装脚本要把"已加上 DOTNET_ROOT"的 PATH 导出给编排器,所以 export PATH 不是多余的
        #    (调用者给了 PATH 时,赋值保留导出属性、这一行才是多余的)。这里用 DOTNET_ROOT 指向 bindir,让桩在补上的 PATH 里排第一、找得到;
        #    默认 PATH 的内容随系统不同,所以只看"以 DOTNET_ROOT 打头"。
        rc, lines, rep = stub_report({"HOME": str(home), "DOTNET_ROOT": p0})
        t.check("调用者的环境里没有 PATH:包装脚本仍把 PATH 导出给编排器,且 DOTNET_ROOT 排在最前面(没导出的话编排器收到的环境里就没有 PATH)",
                rc == 0 and lines[:1] == ["STUB=" + _WRAPPER_STUB_MARK] and rep.get("PATH", "").startswith(p0 + ":"),
                "rc=%s 收到 %s" % (rc, scrub(rep.get("PATH", "<没有>"))))

        # 6) 机器上没有 python3(PATH 里只有 dirname):报"需要 python3"、退出码恰为 2(文件头注释的退出码表:2 = 用法错误或护栏拒绝)、不走到 exec
        env_nopy = {"PATH": str(nopy), "HOME": str(home)}
        rc, out = call(env_nopy)
        t.check("没有 python3:退出码恰为 2", rc == 2, "rc=%s %s" % (rc, scrub(out)[:160]))
        t.check("没有 python3:输出里有'需要 python3'、没有桩的输出(没走到 exec)", "需要 python3" in out and _WRAPPER_STUB_MARK not in out, scrub(out)[:160])
        rc, out = call(env_nopy, merge=False)
        t.check("没有 python3:提示写在 stderr、不在 stdout(只收 stdout 时什么也收不到)", rc == 2 and out == "", "rc=%s %s" % (rc, scrub(out)[:160]))


def run_selftest(m) -> int:
    t = _T()
    started = time.monotonic()
    print("== play-gunner-loopback.sh --selftest(离线,不启动播放器、不读游戏数据) ==", flush=True)
    groups = (
        ("命令行解析", _t_parse),
        ("参数映射", _t_mapping),
        ("启动器命令自检(护栏)", _t_guard),
        ("进程表与预检", _t_process_table),
        ("夹具参数、就绪文件、回环核对", _t_fixture_ready),
        ("日志摘要", _t_logs),
        ("击杀数摘要", _t_kills),
        ("读取预检(真实子进程)", _t_probe),
        ("进程组清理(真实子进程)", _t_groups),
        ("临时目录前缀与权限", _t_tmp_hygiene),
        ("清理顺序与容错(替身)", _t_cleanup_order),
        ("清理的幂等(替身)", _t_cleanup_twice),
        ("清理末尾的复核与报告(替身)", _t_cleanup_review),
        ("清理里的两处防御:忽略信号、收尸不被带停(替身)", _t_cleanup_guards),
        ("清理:临时目录删不掉时的报告与重试(注入 rmtree 失败)", _t_cleanup_rmtree_failure),
        ("监督与看门狗(假时钟)", _t_supervise),
        ("run() 的编排(替身协作者)", _t_run),
        ("干跑与产物保存", _t_dry_run),
        ("按键时间表:校验(宿主规则的移植)", _t_keys_validate),
        ("按键时间表:多处错误并存时的类别顺序", _t_keys_order),
        ("按键时间表:预设表", _t_keys_presets),
        ("按键时间表:命令行与透传", _t_keys_parse),
        ("按键时间表:护栏放行", _t_keys_guard),
        ("按键时间表:日志摘要、回执与火光行", _t_keys_summary),
        ("按键时间表:run() 与干跑", _t_keys_run),
        ("源码与包装脚本的静态检查", _t_sources),
        ("包装脚本从别的目录调用(真实子进程)", _t_wrapper_cwd),
        ("包装脚本的环境与缺 python3 的退出码(桩 python3,真实子进程)", _t_wrapper_env),
    )
    for name, fn in groups:
        before, failed_before = t.n, len(t.failed)
        try:
            fn(t, m)
        except Exception as exc:  # 自测自己出错也算失败,并给出回溯方便排查
            t.check("%s:不应抛异常" % name, False, "%s: %s" % (type(exc).__name__, exc))
            traceback.print_exc()
        print("  %s:%d 项%s" % (name, t.n - before, "" if len(t.failed) == failed_before else "(有失败)"), flush=True)
    elapsed = time.monotonic() - started
    if t.failed:
        print("自测失败:%d 项里有 %d 项没通过(用时 %.1f 秒)" % (t.n, len(t.failed), elapsed), flush=True)
        return 1
    print("自测通过:共 %d 项(用时 %.1f 秒)" % (t.n, elapsed), flush=True)
    return 0
