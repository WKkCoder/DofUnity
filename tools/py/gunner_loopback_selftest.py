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
from typing import Callable, List, Optional, Tuple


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


# --------------------------------------------------------------------------- 源码与包装脚本的静态检查


# 扫描用的词都拆开写,免得本文件自己命中自己
_NAME_KILLERS = ("pk" + "ill", "kill" + "all", "pg" + "rep")
_SECRETS_WORD = "sec" + "rets"


def _scan_kill_by_name(text: str) -> List[str]:
    return re.findall(r"\b(?:%s)\b" % "|".join(_NAME_KILLERS), text)


def _scan_open_secrets(text: str) -> List[str]:
    return re.findall(r"op" + r"en\([^)\n]*" + _SECRETS_WORD, text)


def _t_sources(t: _T, m) -> None:
    t.check("扫描器有效:能发现按名字杀进程", _scan_kill_by_name(_NAME_KILLERS[0] + " -f foo") != [] and _scan_kill_by_name(_NAME_KILLERS[1] + " x") != [])
    t.check("扫描器有效:能发现读 secrets 文件", _scan_open_secrets("op" + "en('local." + _SECRETS_WORD + ".env')") != [])
    t.check("扫描器有效:普通文本不会误报", _scan_kill_by_name("kill -TERM 123") == [] and _scan_open_secrets("open('config.toml')") == [])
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
    wrapper = files[2]
    if wrapper.is_file():
        rc, _ = m.run_capture(["bash", "-n", str(wrapper)], 30.0)
        text = wrapper.read_text(encoding="utf-8")
        t.check("包装脚本语法检查通过", rc == 0)
        t.check("包装脚本不 source tools/env.sh、不提 secrets 文件", "env.sh" not in text and _SECRETS_WORD not in text)
        t.check("包装脚本设置了 DOTNET_ROOT 并 exec python3", "DOTNET_ROOT" in text and "exec python3 tools/py/gunner_loopback.py" in text)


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
        ("干跑与产物保存", _t_dry_run),
        ("源码与包装脚本的静态检查", _t_sources),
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
