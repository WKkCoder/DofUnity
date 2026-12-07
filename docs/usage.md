# 使用手册

> 原 README 的「使用」与「测试策略」两节,2026-11-09 整理时迁到这里,**原文保留**。
> 仓库概览与最短的上手步骤见 [README](../README.md)。下面的命令都在**仓库根目录**执行。

## 使用

1. 复制 `local.env.example` 为 `local.env`,把 `DNF_DIR` 改成你自己的游戏目录(里面应有 `Script.pvf` 与 `ImagePacks2/`)。
2. 安装提交守卫:`sh tools/guard/install-hooks.sh`
3. 跑参考实现(只读):

```sh
python3 tools/py/manifest.py    # PVF 文件清单与聚合哈希,期望 cb377e11…1154
python3 tools/py/scan_imgs.py   # 全量扫描 IMG v2
python3 tools/py/tag_catalog.py # tag 目录与覆盖率
python3 tools/py/ani_spec.py    # 二进制 .ani 全库验证
python3 tools/py/pe_probe.py    # DNF.exe 静态探查
python3 tools/py/pvf_crc_probe.py # PVF 每个文件与目录树的 CRC-32 校验(客户端自己的规则,E-011)
```

4. 一条命令验收 P1(单元测试 + C# 全库对拍 + 客户端校验规则,约 30 秒;参考输出缺失时会先用上面的脚本生成):

```sh
tools/verify-p1.sh
```

需要用户级 .NET SDK(`tools/env.sh` 会把 `~/.dotnet` 加进当前 shell 的 PATH)。报告写到 `out/p1_verification_all.json`。

全部对拍(P1、`.atk`、`.act`、怪物数值、伤害公式、Squirrel 加载链、整条流程)一条命令:`tools/verify-all.sh`(约 65 秒,结果写到 `out/verify-all.json`);再 `python3 tools/py/coverage.py --write-doc docs/coverage.md` 重写覆盖率表(M11,E-098)。

5. 在 Unity 里跑测试(批处理模式,不需要登录):`tools/unity-test.sh`。结果在 `out/unity-EditMode-results.xml`。
   只想快速确认宿主层还能不能编译(几秒、不启动编辑器、不占授权):`tools/typecheck-client.sh`(默认启用 `DisableTransitiveProjectReferences=true` 严格传递引用检查,防止 Client 间接依赖 `Dnf.Game`;加 `--selftest` 同时做 `CS0029` 与严格模式专属 `CS0012` 负对照;退出码 0 无错、1 有错、2 环境问题;不定义 UNITY_EDITOR,编辑器条件编译块不在检查范围;E-413、E-457)。
   静态校验 `tools/unity-build-town.sh` 的时间放大运行与 262 行通过判据:`python3 tools/check-unity-chain.py`(加 `--selftest` 跑 1 正 4 负整脚本对照,另加 1102 条细粒度对照,E-457、E-471、E-477)。
   并发抢核压测单个测试工程(排查偶发失败):`tools/test-stress.sh --project src/Dnf.Net.Tests/Dnf.Net.Tests.csproj --parallel 4 --rounds 10 --timeout 240`(支持 `--filter`、`--exclude-list`、`--selftest`,E-460)。
   加 `UNITY_GRAPHICS=1` 会去掉 `-nographics`,让 GPU 与 CPU 合成器的对照真正运行(需要 GPU);`UNITY_GRAPHICS=1 tools/unity-build-smoke.sh macos` 在 macOS 播放器里再做一遍;`UNITY_TEST_TARGET=Android` 让编辑器按移动端精度编译着色器再做一遍(默认目标是 StandaloneOSX,E-031)。

6. 对照原版画面(需要一张原版客户端的 800×600 截图,窗口内容 1:1,放在 `re/` 下;截图不入库):

```sh
# 在全部 IMG 帧里找"不透明像素与截图完全相同"的帧,并给出它们在截图里的位置(约 20 秒)
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll locate --shot <截图.png> --min-ratio 0.99 --json out/locate.json
# 用 Python 参考实现独立复核,同时比较 1555 的两种展开规则
python3 tools/py/screen_match_check.py --shot <截图.png> --locate out/locate.json
```

7. 用我们自己的合成器画城镇里的 NPC,并与同一张原版截图逐像素对照(约 1 秒;`--png` 输出 左=我们、中=原版、右=对照 的三联图):

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll render-town --shot <截图.png> --best-frame --png re/notes/town/render_town.png
```

8. 合成整个城镇场景(地图图层、叠加光效、NPC)并与同一张截图整屏对照(光效区域逐字节一致,整屏约 65%;`--eval` 统计任意矩形;`--time` 是动画时间,光效的相位 545 与 1455 毫秒对得上,证据 E-030):

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll render-town --scene --shot <截图.png> --time 545 --eval 340,30,600,180 --png re/notes/town/scene.png
# 不带截图:只输出 800×600 的 CPU 合成结果
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll render-town --scene --png out/town-cpu-545.png --time 545
```

9. 在 Unity 里实时看这个城镇(运行时读取你自备的数据,不复制、不分发任何原版内容):

```sh
tools/unity-build-town.sh macos      # 构建 macOS 播放器;DNF_DIR 有效时还会离屏渲染一帧并与 CPU 合成器逐字节比较,再实时跑 4 秒
open unity/DnfUnity/Builds/macos/DnfTownDemo.app --args -dnfdir "<含 Script.pvf 与 ImagePacks2 的目录>"
```

   不带参数启动时窗口里有输入框,路径会记在 PlayerPrefs 里。按键:方向键 让赛丽亚房间里的鬼剑士走动(按住)、空格 暂停/继续(暂停时左右方向键按 50 毫秒步进动画时间)、H 隐藏文字、Esc 退出;窗口默认 1280×960、可以拖大或全屏,画面按窗口等比填满并居中(倍数不一定是整数;`-dnfscale int` 改成只取整数倍,与原版 800×600 像素一一对应,对拍与截图用)。`windows`、`android` 也能构建(没有运行过);Android 把数据放在应用的持久数据目录下的 `DNF/` 文件夹。目前只有赛丽亚房间(`map/elvengard/(r)gate.map`)有主角,没有名牌与界面。
   触屏:`-dnftouch` 打开触屏操作层(鼠标左键模拟一根手指),`-dnftouchscript "0.5:stick=left+run,3:stick=none"` 按时间表替手指操作,详见 [docs/mobile.md](mobile.md)。
   无人值守的开关:`-dnfautowalk 0.5:left,3:none`(按"秒:方向"的时间表替主角按键)、`-dnfhero x,y,left|right,rest|move,毫秒`(离屏渲染一帧时摆放主角)、`-dnfnohero`、`-dnfquitafter <墙钟秒>`、`-dnfquitaftersim <游戏秒>`(按模拟时钟退出,与墙钟兜底或自动机收尾先到者触发,并在 `DNF_TOWN_DEMO ran` 行尾输出 `simMs=... quitBy=<sim|wall|bot>`,E-457)。
   副本房间与整座副本(证据 E-067 到 E-074;奔跑与跳跃的数值来自客户端代码,E-073;进门的落点规则也来自客户端代码,E-074):`-dnfmap map/lorien/s2.map` 播单个房间(X 键普攻);`-dnfdungeon dungeon/act1/lorien.dgn` 玩整座洛兰(构建好之后直接运行 `tools/play-dungeon.sh [explore|bot]` 就行):方向键走(左或右连按两下 = 奔跑,奔跑中按 X = 奔跑攻击)、X 键普攻、C 键跳跃(空中按 X = 跳跃攻击),怪物清完出口门洞打开,朝打开的门洞顶进去(门体是实心的,关着的门和墙只挡路)换到相邻房间,画面先淡出变黑再淡入(新房间里主角落在进来那一侧出口的识别矩形里:按客户端的规则在矩形里取随机点,种子 = 主角对象编号 × 地图编号,所以同一个人进同一张图落点固定,站不下就挪到最近的可站点;主角对象编号的来源没有查明,用了一个拟合值,`dnf arrival-check` 能列出每个出口的落点),右上角是占位小地图,首领房清空后出 CLEAR。A、S、D 三个技能快捷键能放了(E-076;对应关系是把基线 HUD 的图标逐像素比对出来的,更正了 E-075 里把 S、D 当成刀魂之卡赞与上挑的错):A = 鬼斩(原地出剑,有自己的攻击框、击倒与伤害数字、两层斩击光影)、S = 上挑(连招第三段整段重打)、D = 后跳(向后一跳,不能打人),各有冷却,屏幕上有技能冷却的文字;命中停顿也做了(E-077,静态读码,没有运行时验证:一次命中里攻击方与被打的怪物各定住同样的毫秒数,毫秒数取 `.atk` 的 `[hit info]`、没写就取角色 `.chr` 里这件武器的 `[weapon hit info]`;受击方的硬直时长仍是占位);魔法值(放技能耗蓝、不够放不出来、按 `.chr` 的速度回蓝,E-087)与原版底栏(E-088,见 [docs/hud.md](hud.md))也做了;没做:音效与语音、↓+C 与 ↑+技能键 的组合键。Z 与空格在原版热键表里是技能槽、技能栏上却没有对应的格子,不确定绑什么,所以按了没反应(空格是暂停);鬼剑士的技能没有 Squirrel 脚本,行为在客户端内置代码里(E-075、E-076)。`-dnfexplore`(逛遍所有房间再打首领)或 `-dnfbot`(直奔首领)让自动机替你打,`-dnfseed <整数>` 与 `-dnfrandomlayout` 指定战斗种子与随机选房。时间表也能按键:`-dnfautowalk "0.2:left,0.3:none,0.4:left,0.9:left+attack,2:jump"`(`attack`、`jump` 各按一下)。伤害是占位值;怪物会还手(E-086:主角有生命条与魔法条、受击硬直与击退,血量归零显示 DEAD、没有复活;`tools/play-dungeon.sh nodamage` 可以关掉还手,关掉后也就没有魔法值与底栏),没有结算界面。

10. 检查脚本引擎(需要 DNF_DIR;预编译的 macOS 与 Android 插件已在 `packages/com.dnfunity.squirrel/Plugins/`,别的平台或改了 `native/` 后用 `tools/build-squirrel.sh` 重建):

```sh
# 212 个 .nut 逐个编译,再按原版的加载约定运行入口脚本,统计登记的状态、回调与缺少的接口(约 0.3 秒;证据 E-033、E-035)
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll sq-check --json out/sq_check.json
# 用上游 Squirrel 3.2 命令行独立复核语法(第一次会检出并编译上游源码)
tools/sq-compile-check.sh
# 脚本需要哪些原生接口、各被调用多少次(证据 E-034)
python3 tools/py/sq_inventory.py --top 40
```

11. 在最小游戏世界里跑原版技能脚本(需要 DNF_DIR;约 1 到 10 秒;证据 E-037、E-038):

```sh
# IceCrash 切片:回调序列、接口调用序列、没实现的接口与接口覆盖率
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll game-check
# 逐技能扫描:对每个登记了技能的状态在假人前跑一遍,列出结果、缺的接口与只占位的接口
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll game-check --sweep --json out/game_check.json
# 只看某一个技能(状态后缀,不分大小写)的接口调用序列与回调序列
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll game-check --sweep --only frozenland
```

12. 联网(P7,2026-11-10 新增;证据 E-357 至 E-387):探针与联网宿主。**只对作者自己搭的服务器有意义**:服务器地址、账号与口令只从本机未入库的配置文件读取,
    日志一律脱敏——只报状态、长度、计数与失败码,不报地址、账号、令牌与载荷内容。

```sh
# 联网探针(命令行;在仓库根目录或带 local.env 的工作树根目录下运行;不在测试的构建范围里,第一次先构建)
dotnet build src/Dnf.NetProbe -c Release
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe offline <首包文件>               # 不联网:把保存下来的频道首包喂给会话层,验证解码与频道信息解析
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe live [--register] [--seconds N]  # 网关健康检查 → 登录(或先注册测试号)→ 取游戏服地址 → 连频道 → 收首包 → 登录 → 收集 N 秒回包
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe orchestrated [仓库根] [--stay N] [--client-version V] [--server-group G] [--slot K]  # 与 Unity 宿主同一条编排:网关登录 → 取游戏服地址 → 连频道 → 游戏登录 → 逐槽选角 → 进城,进城成功后依次打印三条脱敏计数行 PROBE_ITEMS(E-454)、PROBE_SKILLS(技能树与快捷键表)与 PROBE_LOOK(外观相关个数)(E-486,只含个数、0/1 标志与指令字节取值直方图),物品快照里有被整包拒绝的帧时再多一行 PROBE_ITEMS_REJECT(逐帧给包类别与包号、载荷长度、拒绝原因、空间号、条目故障名与读取偏移,零载荷内容;没有被拒帧时不打印这一行,前三行与以前逐字节一致;E-490);--stay N 进城后再挂 N 秒(心跳保活);V 是登录请求里的客户端版本号(0 到 4294967295,缺省 0),G 是服务器组(0 到 17,0 = 由会话按频道目录解),K(0 到 5)只选 K 号槽进城、进不去就是失败、不顺延到别的槽,不给则照旧从 0 号起逐槽试到第一个能进的
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe fight [仓库根] --dungeon <副本号 0–65535> <模式 0–4> [--pace-ms N] [--clear-wait S] [--settle-wait S] [--continue-on-refuse] [--stay S] [--min-clear-seconds S] [--after-settle] [--menu-choice town] [--give-up-on-failure] [--frame-log]  # 无头:进城 → 进副本 → 对起始地图的怪逐只发击杀 → 等清图通知 → 等两段结算;只打脱敏的 PROBE_FIGHT 行,退出码 0 才是收齐;认证失败退出码 5 且绝不重试(E-416)。可选 --min-clear-seconds S(1..3600) 在 N>=2 怪时拉长首末击杀间隔避开通关过快计数;--after-settle [--menu-choice town] 在结算收齐后单次顺序发 1/72..1/75 并等回城信号(退出码 16..23,不带时与 E-416 逐字一致,E-455);--give-up-on-failure(默认关闭)在异常收场且会话还活着时,断开前先发一次放弃命令 1/45 并在有上限的时间内(缺省 15 秒)等回城信号,结果行末尾追加 giveUp=<returned、timeout、closed、sendfailed、skipped、cancelled、faulted 或 ->,不改退出码(E-475、E-479);--frame-log(默认关闭,与 --permits-only 互斥,给两次是用法错误)每帧与每个 561 信封各打一行,只含序号、包类、包号、整帧总长与信封结果、没有载荷,前 400 帧封顶(E-479)
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe fight [仓库根] --permits-only  # 进城后只打副本许可表(副本号与档位,只给你自己的终端看、不落库)就退出,不进副本;用来挑单房间副本
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe channel [仓库根] [--channel-port N] [--version V]  # 只读:网关健康检查 → 登录 → 取目录服务地址 → 连选频道目录服务走四步 → 只打组数、频道总数、推荐规则数、有效端口数与各档位计数;每次运行是一次网关登录;这个子命令本身还没有联网跑过,但同一个目录读取已由下面的 `switch --list` 在真服上只读读通一次(E-450)
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe switch [仓库根] --to-index K [--client-version V] [--server-group G]  # 只读的换频道验证(E-448):一条会话、网关只登录一次 → 读频道目录 → 连第一个频道 → 换到目录里第 K 个候选频道(端口有效且不是第一个频道,按目录顺序从 0 起)→ 断开;不选角、不进城、不发命令包
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe switch [仓库根] --to-port N [--client-version V] [--server-group G]  # 同上,目标改为同一主机上的指定端口
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe switch [仓库根] --list  # 只读的目录摘要:只做网关登录与读目录,逐条目打一行(序号、端口是否有效、是否第一个频道、候选序号、会写的服务器组、频道种类)加一行汇总;不连任何频道、不做游戏登录;与目标和两个开关互斥
src/Dnf.NetProbe/bin/Release/net10.0/dnf-netprobe client-version <客户端程序文件>  # 只读、不联网:读你自己的原版客户端程序文件里的版本资源,按 E-451 的算式折出登录请求里的客户端版本号;只打两行(文件版本四段、折算值)到终端,不回显路径、不写文件(E-453)
```

    探针的几个开关与 `switch`(E-448,flow.md §140)只改登录请求里写什么、换频道怎么验证,缺省时与此前字节级一致。`--client-version`、`--server-group` 与 `--slot` 的值不合规(不是纯十进制数字、越界、缺值、同一个选项出现两次)、`--list` 与目标或开关同时给、`--to-index` 与 `--to-port` 同时给或都不给,都只打一行用法并以退出码 64 结束,**不读本机配置、不联网**;想核对这类参数,请用一个空目录当仓库根,这样既读不到任何凭据,也不会联网。`switch` 的输出行都以 `PROBE_SWITCH` 开头,只含阶段名、结局枚举名、登录失败码、角色列表状态与条数、游戏登录次数、实际写进请求的服务器组与客户端版本号、耗时毫秒,不含账号、口令、令牌、主机、端口号、频道名与角色名;退出码:0 成功、2 读本机配置失败、3 第一个频道没连成、4 换频道没成、5 网关认证失败(绝不重试)、6 读目录失败、7 选不出目标(此时没有连任何频道)、15 被取消、64 用法错误、70 流程自己没料到的异常(`--list` 只用 0、2、5、6、15、64、70)。`switch` 与 `switch --list` 每次运行都是一次真实的网关登录,**只对自己的服务器、一次一个会话地运行**,并且要先写好这次运行的假设与登录次数预算;`switch --list` 已在真服只读跑过一次(E-450:一次网关登录读目录,这台服务器的目录里没有第二个普通频道);换频道本身还没有对真服跑过;`orchestrated --client-version` 带原版取值的一次真服运行已通过(E-452),服务器组取非零值与别的非零版本号的服务端反应没验证。

    客户端版本号从哪来(E-453,flow.md §144):登录请求里的客户端版本号现在可以从本机配置带进联网宿主与探针——开发版宿主与探针读 `local.env` 里的 `DNF_CLIENT_VERSION=<0 到 4294967295 的十进制整数>`(不写或留空就是 0),正式分发读 `dnf-online.conf` 里的 `client_version = <整数>`(可选);写了但不合规时不会悄悄当成 0:联网外壳的登录界面提示「未配置连接」并点名那一项(不带值),探针读本机配置失败(只点名那一项,`orchestrated` 与 `switch` 退出码 2)。探针的 `--client-version V` 仍只在给了的时候覆盖配置;不配置时登录请求与此前字节级一致。原版客户端实际会发的值,可以用 `dnf-netprobe client-version <客户端程序文件>` 从**你自己的**原版客户端程序文件里折出来(只读、不联网、不写文件;打两行——`文件版本 A.B.C.D` 与 `客户端版本号 N`,四段数应与选服务器页右下角的版本标签一致,可借此核对读对了文件,折出的 N 写进上面的配置项即可;折算超出 32 位时多一行回绕说明;退出码 0 成功、64 用法错、65 读不出版本资源、66 文件读不了或大于 256 MiB)。**这两个数只给你自己的终端看,不要贴进仓库、日志或文档**;另外 `switch` 的输出行会回显实际写进请求的客户端版本号,把那一行给别人之前先看一眼。

    Unity 开发版宿主(第 9 条的播放器)加联网参数:`-dnfnet` 先在后台把上面那条编排跑完、再进入城镇(`-dnfnetroot <仓库根>` 指定读本地凭据的位置,`-dnfnetport <端口>` 改频道端口);
    再加 `-dnfnetdungeon <副本编号 0–65535> <模式 0–4>`(必须同时带 `-dnfnet`)时,进城后在同一条会话上接着走完进副本五步(开始游戏 → 装载通知 → 选副本 → 副本信息 → 起始地图),
    有了结局再接上心跳;不带时联网进城的行为一字不变,参数不合规只打一行说明并忽略。进图后宿主还会按起始地图的怪物记录在房间里摆出同数目、同顺序的本地怪,本地击杀经联网战斗状态机上报,两段结算通知收齐后自动回城(E-403,flow.md §110)。多房间副本现在会逐房间打通(E-428,flow.md §124):杀光本房间后走进出口门、排换房请求、按服务端的新起始地图造新房间,一直到最后一间的清图通知;迷宫对不上本地副本定义、起始房造不出或副本只有一间时退回只打起始地图一张图的单房间路径,任何一步走不通都写一行 `stage=room abort` 日志并回城;换房、装载握手与击杀、结算的真服回包都还没亲见(第一次真服核对建议先挑单房间副本、预注册后再做)。再加 `-dnfnetbot`(要同时带 `-dnfbot`、`-dnfnet`、`-dnfnetdungeon`,缺一项只打一行写明缺哪项的忽略日志)时,联网房间里由自动机替你打(清房后会自己走到出口门换房),带整段超时与无进展上限,停手时写一行状态日志(E-407,flow.md §114;多房间时日志行末多写房间序号、进过几间、换房次数与被拒次数);批量跑务必带 `-dnfquitafter <秒>` 且大于整段上限(缺省 600 秒),否则进程不会自行退出。

    Unity 开发版宿主还有一套**联网外壳**(E-427,flow.md §123):带 `-dnfonline` 启动先进中文登录界面,登录成功后走 选服务器 → 选频道 → 选角 → 进游戏(选角画服务端给的真名册,E-429;建角/删角面板默认关闭,仅开发构建额外传入 `-dnfallowcharwrite` 才开放 `1/5`/`1/6` 写操作,模态版式未对拍原版,E-459;选服务器与选频道默认仍是占位自动通过,再带 `-dnfserverui` 才换成真界面并读选频道目录服务,E-430(选频道页里 `[granfloris]` 频道第二行的固定文字取自 `-dnfdir` 目录里 `DNF.exe` 内嵌的文字表,E-445;目录里没有这个文件或读不出来时画数值区间);进游戏后的英雄带服务端角色的名字、职业与等级,并同步内存中的物品、装备与金币,零写存档,技能与装扮外观仍未同步,E-432、E-458);`-dnfonlineuser <账号>` 预填账号;独立播放器需要用 `tools/unity-build-town.sh macos-dev`(或设 `DNF_DEV_BUILD=1`)打出开发构建(`Debug.isDebugBuild == true`)并带 `-dnfnetroot <仓库根>` 才读本地凭据并预填口令,`-dnfnetport <端口>` 改频道端口,`-dnfdirport <端口>` 改目录服端口(仅开发构建生效,供回环假服务端使用,E-461);正式分发(`tools/unity-build-town.sh macos`)忽略 `-dnfnetroot`、`-dnfdirport` 与 `-dnfallowcharwrite`,只读持久数据目录下的 `dnf-online.conf`(每行 `键 = 值`,`server_url`、`aes_key`、`mouse_cipher` 必填,`data_version`、`channel_port`、`client_version` 可选;没有这个文件时登录界面提示「未配置连接」且不发任何请求)。不带 `-dnfonline` 时一切不变。离屏看登录界面版式:`dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll login-shot --png <输出.png>`(命令行没有汉字字体,出的是英文点阵占位版,版式与中文版相同)。离屏看选服务器与选频道界面:`dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll serverselect-shot --png <输出.png> [--screen server|channel] [--servers n] [--channels n] [--state ready|loading|empty|failed|connecting|refreshing]`(合成目录,不连网);离屏看联网选角界面:`dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll charselect-shot --png <输出.png> --online [--text] [--chars n] [--select i] [--first-row r]`(合成名册;`--text` 另外打印每个文字精灵的位置);离屏看建角/删角自设计模态面板:`dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll charcreate-shot --png <输出.png> [--mode create|delete] [--no-art]`(E-459)。

```sh
tools/unity-build-town.sh macos-dev
open unity/DnfUnity/Builds/macos/DnfTownDemo.app --args -dnfdir "<含 Script.pvf 与 ImagePacks2 的目录>" -dnfonline -dnfserverui -dnfnetroot "<仓库根>"
```

    **手动试玩的启动器**(2026-11-27,不进台账:只是把上面那条命令包起来):`tools/play-online-mac.sh` 读 `local.env` 的 `DNF_DIR`(不把它整个导出进环境)、做 5 秒的读目录预检(被 macOS「文件与文件夹」隐私设置挡住时退出码 67,不启动)、检查没有别的 `DnfTownDemo` 在跑(同一账号同时只有一个会话),再以窗口 1200x900、真界面选服务器与选频道、日志写进 `out/playtest/` 的方式启动开发构建;口令不读不打印。`--follow` 把 `DNF_ONLINE` / `DNF_NET` 脱敏行同步打印在终端;`--fullscreen` 按工程默认(全屏窗口);`--window WxH` 改窗口大小;`--charwrite` 开放创建/删除角色(会在真服写数据,默认关,每次操作都由你在界面里确认);`--shots` / `--shots-auto` 开窗口内截图(游戏里按 F10 或 Ctrl+Shift+O 把整个窗口存成 PNG,后者再在新阶段出现时自动拍;目录 `out/playtest/shots-<时间戳>/`,细节见下一段);`--shots-every <秒>` 再每隔这么多秒(1 到 3600)定时拍一张(新阶段截图拍在阶段出现约 0.5 秒后,常常还停在加载界面,定时的用来拍加载完之后的城镇与副本画面);`--hud` 打开游戏内左上角的调试文字层(联网下默认关,窗口里按 F1 随时开关,E-489);`--no-jobcombat` 关掉“联网神枪手与女神枪手进副本按自己的职业档案打近战普攻”(启动器默认给播放器传 `-dnfjobcombat`,E-495);`--frame-log` 给播放器多带 `-dnfframelog`,打开逐帧诊断日志(默认关,E-501);`--app <路径>` 用拷出来的快照(重新构建不会覆盖);`--dry-run` 只检查不启动;`--netroot/--netport/--dirport` 连本地回环假服务端;`--` 之后的参数原样交给播放器(例如 `-- -dnfonlineareas off` 关闭城镇换区请求)。直接用终端或 T3 Code 启动时,读文档文件夹用的是它们已有的授权,不会再为播放器单独弹窗。

    **窗口内截图**(2026-11-27,仅开发构建与编辑器,不进台账):播放器带 `-dnfshotdir <目录>` 时,在游戏里按 **F10** 或 **Ctrl+Shift+O**(Mac 的功能键默认是媒体键,要按 Fn+F10,所以另给一个不依赖功能键的组合键)把当前整帧(含 OnGUI 画的界面)存成 `shot-<序号4位>-<阶段>-<时分秒>.png`,目录不存在就创建(只在给了这个参数时才建);`<阶段>` 取最近一条 `DNF_ONLINE` 日志里 `stage=` 的值(只留 `[a-z0-9_-]`、最长 32 个字符,取不到就是 `app`)。再带 `-dnfshotauto`(必须同时带 `-dnfshotdir`,否则打一行 `DNF_SHOT ignored reason=auto_needs_dir` 并忽略)则每出现新阶段约 0.5 秒后自动拍一张,同一阶段标签 2 秒内不重复。再带 `-dnfshotevery <秒>`(1 到 3600 的纯数字,同样必须带 `-dnfshotdir`;给了它就等于开了自动)则在阶段截图之外每隔这么多秒再拍一张:第一次见到阶段时起算,之后每张(阶段截图或定时截图)重新起算,定时的不受上面 2 秒同标签窗口约束,占用自动的 100 张配额;写坏时打一行 `DNF_SHOT ignored reason=bad_every` 并整体忽略,启动说明行行尾多一段 `every=<秒>`。每次运行手动加自动最多 300 张、其中自动最多 100 张;超出时只打一行 `DNF_SHOT limit` 并忽略(自动的 100 与总数的 300 两种上限各报一次,之后不再打)。日志行里只有文件名、尺寸与阶段,不带目录:`DNF_SHOT saved=<文件名> w=<宽> h=<高> stage=<阶段>`;失败是 `DNF_SHOT result=fail reason=<短英文>`(不抛异常、不影响游戏)。发布构建完全无视这两个参数:不建目录、不响应按键、不打日志。启动器用 `--shots`(只手动)或 `--shots-auto`(再加自动),目录是 `out/playtest/shots-<与默认日志同一个时间戳>/`(自定义了 `--log` 时取启动时间),`--follow` 会把 `DNF_SHOT` 行一并打在终端,退出时汇总张数。键位为什么不是 F12 与 Ctrl+Shift+S:F12 已是结算页的『返回城镇』热键(F13 或 1 重来、F11 或 2 选副本、F12 或 3 回城,见 `docs/settlement.md`),S 是技能键且游戏不看修饰键,Ctrl+Shift+S 会同时放一次技能;F10 与 O 在代码与文档里都没人用,游戏也不读 Ctrl。实现上,纯逻辑(文件名与标签清洗、阶段提取、配额与频控、「新阶段」判定)在 `DevShot*.cs` 里有单测,抓屏胶水只有 `DevShotCapture.cs`,「最新阶段」来自进程内的日志回调,不解析日志文件;抓屏在 `WaitForEndOfFrame` 之后调 `ScreenCapture.CaptureScreenshotAsTexture` 再编码 PNG、销毁贴图。**已验证**(2026-11-27,macOS 开发构建、1200x900 窗口、回环假服务端,不连真服):`-dnfshotdir` 加 `-dnfshotauto` 跑完一整局,loading、town、dungeon、settle 四个阶段各自动存下一张,PNG 都是 1200x900 的 8 位 RGBA(与窗口点数一致,播放器是低分辨率模式)、alpha 逐像素全为 255、画面含 OnGUI 控件(文字层与『Development Build』水印)。**仍未验证**:按 F10 与 Ctrl+Shift+O 的手动热键(自动路径与手动路径共用同一段抓屏,但按键本身没在真窗口里按过)、登录页文字框会不会把功能键当字符读进去(登录界面读 `Input.inputString`;遇到就改用组合键)、开了高分辨率标志之后图的像素尺寸与窗口点数的关系。另注意:自动截图以日志里的阶段名命名,而不是以当时画面命名——联网壳在阶段切换后约 0.5 秒时画面可能还停在加载画面。

    **神枪手窗口验证台**(2026-12-06,E-564、E-565、E-587、E-588、E-592,flow.md §210、§216;只连本机回环,不连真服):`bash tools/play-gunner-loopback.sh --mode manual|auto [--job 2|5] [--gun K] [--batch 1|2] [--shots-every N] [--keys "时间表" | --keys-preset jump-shot|buffs-1|buffs-2|aim] [--quit-after S] [--save-dir 目录] [--no-build] [--app 快照.app] [--dry-run]`——从本机游戏数据挑一套枪手夹具(`dnf gunner-fixture`:一把枪、十条技能,`--batch 1|2` 分两批覆盖增益九条)→ 起回环假服 `dnf-netfake`(第一个角色就是夹具)→ 经 `tools/play-online-mac.sh` 开发播放器窗口;`--mode manual` 是手动试玩(F10 或 Ctrl+Shift+O 截图),`--mode auto` 是无人值守(`-dnfonlineauto`)加定时截图;`--job 2` 男神枪手、`5` 女神枪手;`--gun K` 枪的种类;`--app` 用拷出来的只读快照(窗口运行用快照,免得重新构建覆盖);`--selftest` 离线自测(1,122 项,约 18 秒,不起播放器、不读游戏数据);`--dry-run` 只检查并打印命令。前提:`local.env` 在(只取 `DNF_DIR` 一项,不导出环境)、macOS“文档文件夹”授权(预检不过退出码 67)、机器上没有 `DnfTownDemo` / `dnf-netprobe`(退出码 3)、1 分钟负载建议 ≤ 6(窗口会真的弹到桌面,截图依赖显示器没睡眠);必须带 `--netroot / --netport / --dirport`(编排器自己拼并自检,缺一不启动),`--force`、`--charwrite`、`--live` 一律拒绝。坑:**不要带 `--no-damage` 看枪手**(枪手会退化成赤手占位,没有枪、没有技能栏、没有底栏;脚本默认不带);auto 机器人只走地面攻击键(不跳、不放技能),贴身后子弹几乎不命中,所以要看自动瞄准、跳射与增益九条的施法,用 `--keys` 或 `--keys-preset` 给一张按键时间表(宿主选项 `-dnfonlineauto-keys`,flow.md §209;V2b 起编排器透传,flow.md §216):写法 `秒:动作+动作,秒:动作`,动作词只有 none、left、right、up、down、attack、jump、a 至 h、holda 至 holdh、holdx,z、buff、holdz 一律拒,总长 ≤ 512、项数 1 至 64、时刻 0 至 3600 秒;时钟是机器人的心跳钟(第 0 秒 = 副本场景真正开始,比回执晚约 4 至 5 秒),方向键与按住的键保持到下一项,攻击 / 跳跃 / 技能的边沿每项只给一个心跳(没有缓冲),起跳键只在站、走、跑的那一拍被认(链里、施法中、受击时按跳被吃掉),窗口之外机器人自己玩;预设 `jump-shot`(站定、跳起空中开火两轮)、`buffs-1` / `buffs-2`(必须分别配 `--batch 1` / `--batch 2`:A S D F G 五键各一次,紧接着起跳、空中开火,落地接地面连发;第六个键夹具主角的蓝不够)、`aim`(站定、按住攻击键看自动瞄准);校验与宿主同一套规则,不合格只报类别、不回显内容,终端与摘要只出现项数;`--keys` 与 `--keys-preset` 二选一,只在 `--mode auto`;给了时间表而日志里没有回执 `DNF_ONLINE_AUTO keys items=<n>`(播放器是不认新旗标的旧快照)或项数不符,这一轮按失败算(退出码 1);窗口运行要用带 V2a 的播放器快照,要看增益图标栏与 S21 的射击数上限则要用带 M4X 的快照;`--rooms ≥ 2` 与宿主迷宫规划不兼容;夹具没穿时装;假服不推翻牌通知,结算页每局多等 5 秒;结算页“特权附加经验”在合并前的版本里是乱数(假服字节布局,已修)。产物在 `--save-dir` 下:`shots/`、`player.log`、`netfake.log`、`launcher.out`、`summary.txt`(只有个数与枚举词)、`groups.txt`(进程组号;编排器被 SIGKILL 时给人工收尾用,没有看门狗)。窗口运行前后各看一眼 `ps -Ao pid,ppid,pgid,state,etime,comm`,别让残留的播放器或假服占着屏幕与端口。

```sh
open unity/DnfUnity/Builds/macos/DnfTownDemo.app --args -dnfdir "<含 Script.pvf 与 ImagePacks2 的目录>" -dnfnet
open unity/DnfUnity/Builds/macos/DnfTownDemo.app --args -dnfdir "<同上>" -dnfnet -dnfnetdungeon <副本编号> <模式>
```

    联网进城(E-432、E-458,flow.md §128、§149):`-dnfonline` 选角成功后,主角带着服务端角色的名字、职业与等级进城,头顶名牌用服务端角色名;本地存档不读不写,背包、快捷栏(`3..8`)、身上装备(`10..21`)与金币现已同步到内存中的联网主角,并在城镇期间通过主线程排空队列实时响应服务端 `NOTI/13` 与 `NOTI/14` 增量(E-458),**技能栏已同步**(E-493,flow.md §175):城镇底栏取进城时服务端下发的技能树(PvE 树的主行六格、等级与剩余技能点;鬼剑士落进主技能簿,其它职业落进只用于显示的视图),没收到或读不通时保持留空,**扩展行已画**(E-494,flow.md §176):主行正上方再画一排六格(热键 Q W E R T Y,服务端槽 198..203),格里是服务端放的技能(技能号在目录里认得才画图标与等级小字,六格都不认得或没有技能数据时整排不画),联网非鬼剑士按 K 不打开技能窗口;**副本底栏同样取服务端技能摆放**(E-496,flow.md §178):联网鬼剑士的副本底栏主行不变、只多画这一排扩展行;带 `-dnfjobcombat` 的神枪手与女神枪手在技能树已落下时,主行六格按服务端摆放、等级与剩余技能点取服务端,主行上方同样画扩展行,没有放法的格(目前放得出的有后跳、倒地起身与三个基类增益五个共享技能,加上增益九条〔五条限时增益、四条弹药制增益,E-545 至 E-548,flow.md §205〕)图标与等级小字画灰、按键没有反应;技能树没收到或读不通时仍是初始技能栏、不画扩展行;扩展行在城镇与副本里都只显示、没有键;**外观已同步**(E-488,flow.md §171):主角按服务端职业画(11 个职业),穿上服务端下发的武器与时装(服务端画不出的部件整件跳过,灵气与称号不画),选角头像也穿装备;非鬼剑士的成长与副本里的战斗、技能仍按鬼剑士(技能树已落下且外观按职业显示时,状态条写“外观与城镇技能栏按职业显示,副本战斗暂按鬼剑士”——带 `-dnfjobcombat` 的神枪手与女神枪手改写“外观与城镇技能栏按职业显示,副本战斗按枪手射击”(E-496 起写的是“近战占位”,神枪手线 M1 至 M4W 之后 2026-12-06 改为现说法,E-572;没穿枪或子弹配方读不出的那一局仍是近战,状态条预知不了、不单列)——没落下时仍是“外观按职业显示,副本战斗与技能暂按鬼剑士”;副本里常驻“战斗暂按鬼剑士”,按职业档案战斗的神枪手除外),左上角状态条会动态列出剩余未同步项。**例外**(E-495,flow.md §177):带 `-dnfjobcombat`(默认关;试玩启动器默认传)且服务端职业是神枪手或女神枪手时,进副本改用这个职业自己的角色脚本、基础外观与两段近身普攻,并穿上服务端下发的武器与时装(副本动作上画不全的整件跳过、保持基础外观;E-499,flow.md §181),副本里不再出现“战斗暂按鬼剑士”;手感是占位:地面普攻按原版 5 步链开枪(挥击 1 → 连发 → 挥击 2 → 终结弹 → 换弹,攻击动画倍率取攻速属性 S,E-532,flow.md §198;没穿枪或子弹配方读不出时仍是近战占位;子弹会弯向最近的敌对怪物——自动瞄准:地面连发与终结弹进步时选姿势并存两个修正、开火读存值,跳射放行时现算,E-544,flow.md §204;怪物到目标的映射与取整是占位),空中攻击按原版规则开枪(要按住攻击键才连射,E-521,flow.md §194;G-2 的最小子弹见 E-518),子弹带原版的圆形散布、枪口有火光(火枪另有两团烟)、挥枪 / 抓枪 / 起手 / 收枪有固定标签声(E-543,flow.md §203;火光位置与速率、图形选项名等是推断或占位),放得出的有后跳、倒地起身与三个增益五个共享技能,加上增益九条(五条限时增益、四条弹药制增益,E-545 至 E-551,flow.md §205、§206;已接进射击链:开枪耗弹、命中结算带上下文,增益放大本机伤害,技能放出的子弹与元素变体等没做),生命、魔法、攻防与回复速度的成长取自这个职业自己的角色脚本(E-522,flow.md §195),没穿武器的枪手攻击面板的装备加成补上鬼剑士起手武器的四个数(E-497,flow.md §179:否则每击只有 1 点;穿上武器后让位——带服务端外观时只看装备栏武器格,E-499;背包窗口显示的实际穿戴数值不含它);读不出基础外观时写一行 `DNF_ONLINE stage=dungeon event=jobcombat … profile=off` 并退回鬼剑士路径;没有真服验证,窗口里没看过,状态条文案见上(E-496)。城镇里走进非世界地图的出口时,客户端先把(城镇、区)映射成服务端的(村、区),发一条换区请求,等服务端的两条下行通知到齐才切图;被拒绝或 5 秒没有回应就退回出口前的位置,并在 400 毫秒内屏蔽弹跳。启动参数 `-dnfonlineareas off`(也认 `0`、`false`;`on`、`1`、`true` 是默认行为,其它取值被忽略)是应急开关:不发换区请求,走离线式的换区。踢线与连接断开回登录界面且不自动重连;系统菜单的“回选角”对当前频道重连并刷新角色列表,退出(系统菜单“退出游戏”、Cmd+Q、窗口红叉、编辑器停止播放、`-dnfquitafter` 到点、无人值守联网自测收尾)时,如果人在联网副本战斗、结算页或进图握手里,客户端先按“玩家离开”收尾再断开:战斗中发一次放弃(1/45);结算页与结算后菜单选一次“返回城镇”(1/72 到 1/75 每条只发一次);进图握手中先等握手结束(进图后立即放弃);然后等联网副本控制器回到空闲,最多等 15 秒,再关闭频道的 TCP 连接(E-484,flow.md §167)。收尾期间画面顶部显示“正在退出…”,键盘鼠标不再响应、暂停自动解除;再按一次 Cmd+Q(或再点红叉)立即强制断开。城镇、选角、登录界面与连接已断开时不收尾,照旧直接断开;不发 1/3。日志里多几行 `DNF_ONLINE stage=quit`(`begin`、`giveup`、`choose`、`done reason=…`),不含角色名、编号与地址;该路径在真服上的表现尚未验证。联网进城的日志只有以 `DNF_ONLINE stage=town` 开头的几行,不含角色名、编号、坐标与地址。换区与实时物品流的真服表现尚未验证。

    **神枪手副本战斗的本机数据检查**(E-495,flow.md §177;只读本机游戏数据、不连网,只打个数与毫秒):`profile` 核对职业档案与数据(角色脚本、基础外观、语音标签、放行策略前后的一击时长、宿主选择函数真值表,以及联网枪手的成长来源:E-522,flow.md §195,取自己职业的角色脚本而不是鬼剑士的,含屏蔽自己职业脚本时能退回的检查),`combat` 在无头房间里用自动机跑一段时间并做动作巡礼与两种致死,再做占位攻击对照(E-497,flow.md §179:没武器的枪手面板带的占位数值与同级鬼剑士起手武器持平,比第 1 段普攻的公式伤害之比,并各数打死一只真怪要几击;这一项用离线主角的进度,联网枪手的成长见 `profile` 的成长来源一节),`look` 核对副本里穿服务端武器与时装(E-499,flow.md §181:按本机装备目录统计副本动作覆盖,再让每职业三套“1 把武器加 9 件时装”各打一段无头战斗:套里没有武器的与空手基线逐项相同,有武器的与“只穿这把武器”的基线逐项相同——E-532 起穿枪的枪手地面普攻走开枪链,战斗与空手本来就不同——并核对穿枪整局至少开过一枪、空手一枪没开,flow.md §198);可选 `--only-job 2|5`(只测神枪手或女神枪手)、`--seconds N`、`--seed N`、`--dungeon <副本路径>`、`--no-damage`、`--no-exp`。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check profile
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check combat --only-job 2 --seconds 60
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check look
```

    **神枪手跳跃射击的本机数据检查**(E-518、E-521,flow.md §192、§194;只读本机游戏数据、不连网,只打个数、毫秒与枚举词):`gunner-check shoot` 对枪资料表里的每种枪,各取这个职业能穿、副本动作画得全的一把武器,经联网主角进度穿上、造副本房间会话,核对子弹配方读得出;空房间里起跳后一直按着攻击键、按这把枪的发数上限开满,并逐项核对放行步号、手交替、枪口、垂直速度、反冲与收枪(七项序列核对)、每步位移与配方一致、到寿命或落地消失;怪物在前方时每个种子(从 `--seed` 起共 3 个)都有一组位置打得中,打中那一步怪物挨一击、放出伤害数字、打中的那颗子弹同一步消失、每颗子弹只记一次命中;任何一项不满足退出码为 1。可选 `--only-job 2|5`、`--seed N`、`--dungeon <副本路径>`、`--no-damage`;给 `--play "秒:动作,…"`(动作写法同 `combat-check`,另有 `jump`)改为每种枪按时间表跑一段、打印开枪与命中过程,`--shots-at 秒,秒,… --png <前缀>` 在这些时刻各写一张 800×600 的样张(文件名 `前缀-j职业-g枪-秒.png`)。速度、俯仰与寿命来自本机数据,只在终端看,不要抄进入库的文件;子弹的手感参数全是占位,这里不验证手感。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check shoot
```

    **神枪手地面普攻的本机数据检查**(E-532,flow.md §198;只读本机游戏数据、不连网,只打个数、毫秒与枚举词):`gunner-check ground` 对枪资料表里的每种枪,各取这个职业能穿、副本动作画得全的一把武器,经联网主角进度穿上、造副本房间会话,核对门控(五个动作读得到、上下射两份子弹配方读得出、节奏方案算得出);空房间里按住攻击键(上射朝右、下射朝右、上射朝左各一遍)打印整轮时间轴,并核对步序列与计数器、每一步的时长对节奏方案、放行次数与时刻、放行时射击动画离开首帧、子弹出生点(性别 × 姿势的枪口偏移,终结弹再加一份)与配方、枪声 A / B、链里不挪位不转身、子弹每步位移与配方一致;只点一下恰好开一枪、等到连发的 tEnd 回站立、子弹到寿命就消失、日志行 `air=0`;怪物在前方时每个种子(从 `--seed` 起共 3 个)都有一组位置打得中;女性的两个节奏系数在本机数据里读得到(只打印通过与否);任何一项不满足退出码为 1。可选 `--only-job 2|5`、`--seed N`、`--dungeon <副本路径>`、`--no-damage`。速度、时间轴与伤害来自本机数据,只在终端看,不要抄进入库的文件;弹道与命中后的手感全是占位,这里不验证手感。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check ground
```

    **神枪手开枪“手感层”的本机数据检查**(E-543,flow.md §203;只读本机游戏数据、不连网,只打个数、毫秒与有 / 没有):`gunner-check feel` 静态一节:对枪资料表里种类 0 到 4 的每种枪,核对三个姿势(上射、下射、跳射)的火光动画读得到且有时长、火枪的小烟与大烟动画读得到,挥枪 / 抓枪 / 起手 / 收枪四个固定标签在 `audio.xml` 里都有、各展开出至少一条声音事件且文件存在,三份 `.ptl` 各有没有圆形散布项(只打有或没有),带圆形项的用固定种子抽 2000 次核对偏角与偏移不超过一半直径、不是全 0、随机数调用次数;会话一节:每个职业(2 与 5)× 每种枪,在空房间里按住攻击键走完地面上射与下射各一轮、空中起跳后按到落地,核对每发恰好一个火光(路径、位置、朝向、速率)、火枪每发另有小烟与大烟各一个(关掉附加特效闸门则没有)、散布随机源被问的次数与偏移合格、固定声的触发与次数(地面挥枪与抓枪、空中起手与收枪各一次、没有串进别的枪种的标签);任何一项不满足退出码为 1。可选 `--only-job 2|5`、`--seed N`、`--dungeon <副本路径>`。`ground` 与 `shoot` 的命中探测把圆形散布的随机源换成恒 0(轨迹与 M3a 逐步一致、判据一条没放宽)。火光与声音的细节只在终端看,不要抄进入库的文件;手感(散布观感、火光大小与位置、固定声时序)没有在 Unity 窗口里看过。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check feel
```

    **神枪手自动瞄准接线的本机数据检查**(E-544,flow.md §204;只读本机游戏数据、不连网,只打个数、毫秒与有 / 没有):`gunner-check aim` 先对本机全部怪物定义各过一遍“怪物 → 候选目标”的映射(不抛、半宽半深不为负且就是定义里 `[width]` 两个数各一半、高度不为负、刚造出来是敌对且没死,只打个数,含高度退化成 0 与半宽半深为 0 的个数);再对每个职业(2 与 5)× 每种枪(各取能穿、副本动作画得全的一把)造副本房间会话,把两个换件口外面各包一层间谍,每次被问都用本检查自己组装的目标表与纯函数重算一遍并逐个对,覆盖五组场景:同深度前方几个距离各站一只怪物;怪物在深度上错开(偏航符号与深度差同号、有偏航的子弹有深度速度、整把枪至少一组偏航不为零且打中,另跑不瞄准的对照);按住 ↓ 恒下姿势与按住前进键恒上姿势(有怪物与没怪物);终结弹前把近的怪改成同队改选远的(每一发读自己那次选择的值);跳射(空房间修正恒为 0;怪物在前方时每个修正与重算一致、每发子弹带的是自己那次放行问的值、查询点就是子弹的出生点、俯仰修正符合“目标仰角减基准俯仰、夹在 ±4”的规则)。任何一项不满足退出码为 1。可选 `--only-job 2|5`、`--seed N`、`--dungeon <副本路径>`、`--no-damage`。只在终端看个数与有 / 没有,不打印怪物编号与名字、`[width]`、受击框与资料表里的整数;映射与取整仍是占位,子弹弯向怪物的幅度与观感没有在 Unity 窗口里看过。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check aim
```

    **神枪手增益九条的本机数据检查**(E-545 至 E-548,flow.md §205;只读本机游戏数据、不连网,只打个数、毫秒与枚举词):`gunner-check buffs`(无选项)对两个枪手职业各核对:九条增益登记各恰一条、不跨“限时增益 / 弹药制”两族撞号;技能脚本读得到且是主动技能;`[level info]` 自洽(行数不少于最高可学等级,列数等于登记引用的最大列号加一,“数据比登记多出列”与越界分开报);引用的 `[static data]` 下标在范围内;限时增益的时长列逐级为正;弹药制增益有施法时间数据、弹药数列逐级为正、两个附加列非负、阶段 1 时长位非负;被动读得到、是被动且被引用的列逐级非负;`[buff motion]`(有帧、无攻击框)与 `[throw motion 1-1]`、`[1-2]`(有帧)读得到。输出只有计数行、小结与“已落表、未接线”清单(只写匿名标签、序号与类别词;MS-1 把 S05 的冰冻三列接了线,本机数据下清单 11 → 8 项、有消费者的项 18 → 21,E-611),任何一项不满足退出码为 1。本命令只证明“登记与本机数据对得上”,不证明规则对;射击链的接线由下一条的 `gunner-check wire` 核对;没有在 Unity 窗口里看过、没连真服。`skill-check` 的跨职业部分认识“持有物配方”,`skill-census` 里两个枪手职业“已有配方已能施放”各 5 → 14。神枪手线 M4X 起(E-584 至 E-586,flow.md §215)另核对 S21 的五个“跳跃射击发射数上限”项成套(含这类项的限时增益恰好五项、五个枪种各一项、取数列按枪种顺序连续、加和、只在跳射生效),它们从“已落表、未接线”清单移到有消费者的项里(本机数据两个职业共 246 项核对、失败 0);枪手副本会话的屏幕左上角多一排增益图标栏(E-585:限时增益的剩余比例遮罩、弹药制的剩余发数;版式是本工程自己的设计,没有对过原版界面、也没有在窗口里看过)。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check buffs
```

    **神枪手增益接线的本机数据检查**(E-549 至 E-551,flow.md §206;只读本机游戏数据、不连网、不写文件,只打个数、匿名号与枚举词):`gunner-check wire [--only-job 2 或 5] [--seed N] [--dungeon <副本路径>]` 对每个枪手职业 × 枪资料表里的每种枪,各取这个职业能穿、副本里每个动作都画得全的一把武器,每把枪跑 4 个种子(主角固定取等级上限,命令行的 `--level` 对本检查不起作用;不能带 `--no-damage`),**走真实链路**(按键放技能 → 施法动作 → 增益登记或持有物装载 → 射击链放行 → 命中结算,不直接塞子弹),做三类核对:(a) 放行耗弹——弹药制增益装载后在空房间里地面链与空中跳射各对空开枪:每颗子弹恰扣一发、总数不超初始弹药、子弹出身(跳射与否、枪种、技能号、持有物)与场景一致,打光后进淡出窗口、走完摘掉、之后再开的枪不耗弹且不带持有物;(b) 命中放大——同一会话种子、同一套动作,有持有物与没有增益的基线成对比第一击:空中与地面子弹命中每一对不小于基线、至少一对严格更大,近战挥击与基线逐对相等,持有物打光淡出后回到基线逐对相等;(c) 限时增益——逐条列出“空中 / 地面 / 近战哪类命中会变”,与登记的条件逐格对账(仅跳射只改空中、仅左轮只在穿左轮系时改、没有攻击力项的不变、技能白名单为空表永不变;暴击伤害加成只改暴击的那一击,基线不暴击的格降级为只核对“不变”并打印“降级”)。判据(`CheckConsumption` 等七个函数)是不依赖游戏数据的纯函数,有合成数据测试逐类驱动。任何一项不满足退出码为 1;整跑约 320 到 570 秒,接线被改坏时可能要跑到约 15 分钟才失败(位置候选逐个试)。本命令只证明“接线与登记、本机数据对得上”,不证明规则对,也不核对目标类型的具体口径(占位)。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check wire
```

    **神枪手主动技能第一批的本机数据检查**(E-590、E-591,flow.md §217;只读本机游戏数据、不连网、不写文件,只打个数、匿名号与通过 / 失败词):`gunner-check attack [--only-job 2 或 5] [--seed N] [--dungeon <副本路径>]` 对每个枪手职业 × 枪资料表里的每种枪,各取这个职业能穿、副本里每个动作都画得全的一把武器,经联网主角进度穿上、造副本房间会话(圆形散布换成恒为 0 的随机源,命中只由位置决定;主角固定取等级上限),**走真实链路**(按键放技能 → 起手 → 对象 / 身体命中 → 命中结算;开枪链 → 取消闸门 → 技能),对 M5a 登记的三条主动技能(S58 定点放对象、S33 与 S30 身体命中)做六类核对:(a) 登记——本批登记的集合恰等于预期(多一条、少一条都红)、带匿名号、别的职业与不带职业的查询查不到枪手的配方;(b) 放出——放得出、耗蓝恰一次、冷却启动,冷却内再按与蓝不足都返回对应结果且不动冷却与魔法值;(c) 对象——S58 放出的对象个数恰为 1(S33 与 S30 为 0),创建时刻、前向偏移的符号随朝向、大小与高度按职业;(d) 命中——前方范围内的怪每次施放只挨一下,身后与范围之外的一次都不挨;(e) 时长——S58 的状态结束时刻 = 对象帧开头的墙钟毫秒 + 恢复值 × 1000 ÷ 收枪速度千分,差在一步之内;(f) 取消——开枪链五步每一步按成员技能键:放出、链作废、耗蓝一次,技能结束后攻击键从第 1 步重新起手;按非成员(限时增益 S21 与弹药制增益 S04)被挡、蓝不变、链继续;成员冷却内或蓝不足被挡时链继续。判据(`CheckRegistration`、`CheckCast`、`CheckRefusal`、`CheckObjects`、`CheckHits`、`CheckDuration`、`CheckCancelAllowed`、`CheckCancelDenied`)是不依赖游戏数据的纯函数,有合成数据测试逐类驱动,每个比较位置两侧各有失败样例。末尾打“未接线数据项 N 个(击退、僵直……)”:已落表、还没有消费者的数据位,只计数不取数(本机数据下 10 个;MS-1 把 S33 的眩晕三列接了线,E-611,此前是 16 个)。任何一项不满足退出码为 1;整跑约 40 秒。本命令只证明“登记、接线与本机数据对得上”,不证明规则对(S58 的变速口径、取消只放宽技能起手一个入口都是推)。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check attack
```

    **神枪手怪物侧受控状态的本机数据检查**(E-611、E-612,flow.md §222;只读本机游戏数据、不连网、不写文件,只打个数、匿名号与通过 / 失败词):`gunner-check status [--only-job 2 或 5] [--seed N] [--dungeon <副本路径>]` 对每个枪手职业核对 MS-1 的怪物侧受控状态(S05 弹药持有物的冰冻、S33 身体命中的眩晕)五类:(a) 登记——每个职业各恰有一条 S05 与一条 S33 的载荷来源;每条的类别词与状态族对得上(各恰一项、都是 `[level info]` 的列、没有另一族的词),用互不相同的合成值折一遍,种类与几率 / 等级 / 持续各落在自己的字段;已接线的类别词集合恰为六个;(b) 施加——在检查自己造的合成状态表上直接对怪物施加(掷骰序列自己给):几率 0 恒不挂、必中恒挂、中间值逐样本等于掷骰比较结果且比例在容差内;等级差修正的方向(高于升高、低于降低、相等或 0 级不改);持续(槽里写了原样用、不折半,没写取表里默认再按怪物折半);同种不叠加(更久的刷新、更短与一样久的保持);两种并存;带火的一击打碎冰冻而眩晕不被任何命中解除;(c) 行为——真实会话里的怪物做孪生对比(同种子同摆法,一个自由、一个被挂上状态):受控期间位置、阶段与计时、AI 时钟、动画帧与出招序号逐步一个不变,到期那一步恢复、进度不丢(受控孪生错开受控步数后与自由孪生逐步相同),旁观的怪物不受影响,受控期间仍挨得到打、被打死后不再受控;(d) 载荷与默认路径——S33 的身体命中与 S05 持有物的子弹命中才掷骰,没有载荷的命中不掷骰、不建状态集,装不装状态表整段逐步指纹相同;(e) 隔离——怪物被打死与清空会话的怪物状态之后不再受控。判据(`CheckSources`、`CheckPayloadSource`、`CheckWiredSet`、`CheckChance`、`CheckLevelDirection`、`CheckDuration`、`CheckStacking`、`CheckKinds`、`CheckShatter`、`CheckControlled`、`CheckTimeShift`、`CheckBystander`、`CheckHittable`、`CheckPayloadFlow`、`CheckDefaultPath`、`CheckDeath`、`CheckClear`)共 17 个,是不依赖游戏数据的纯函数,有合成数据测试逐类驱动、每个比较位置两侧各有失败样例,采样加判据另在测试的合成世界里整条跑通。本机数据上取样怪一击即死,“命中 → 掷骰 → 挂上”的正面证据由合成世界守,本机数据守登记、折叠、技能槽载荷、受控行为、隔离与“致命一击不掷骰、不挂状态”。输出里另有“量纲抽查”(占位、不计失败:本机数据的几率读数是否都在百分数范围内、持续读数是否为正)、“未接线项 N 个(击退比率)”与“占位项 N 个”。任何一项不满足退出码为 1;整跑约 30 秒。本命令只证明“登记、折叠、接线与本机数据对得上、受控行为自洽”,不证明规则对(受控期间怪物时钟整段停、首领抗性、几率量纲都是占位或推断)。

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll gunner-check status
```

    **技能普查与分状态明细**(E-437、E-516,flow.md §190;只读本机脚本库与客户端的前三个常规代码节,不连网):`skill-census` 按职业打印技能数、起手路径与原生状态集合(职业用匿名编号);加 `--detail`(默认关,不带时输出逐字节不变)在末尾追加“三、单职业分状态明细(严格匿名编号)”,只看枪手两个职业:每个职业一行总括(主动、有指令、已能施放、不同状态号各几个,以及只落基类共享状态、含类专属状态、没有入口的技能各几个,三类互斥、合计等于主动技能数),再按状态号升序一张表(状态号、主动技能数、带指令数、已能施放数、作用域);只打状态号与个数,不打技能号、技能名、职业名与素材路径。(聚合口径:同一张循环表里的技能共用调用点追到的状态并集,同一族的技能在同一状态下各计一次,与逐技能一对一读码的口径不同;起手点回看窗口与下标步进循环表项数的读法见 E-541、flow.md §201。)

```sh
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll skill-census
dotnet src/Dnf.Cli/bin/Release/net10.0/dnf.dll skill-census --detail
```

    联网下的人手路径(E-489,flow.md §172;都还没有在窗口里验证):加载画面(过场与握手进行中)里 Esc 不退出、空格不暂停,城镇与副本里 Esc 仍开系统菜单;鼠标点空白处不再暂停,暂停靠空格(城镇)或 P(副本),暂停时画面上方居中显示“已暂停”(没有字体表时是 `PAUSED`),手动暂停后开系统菜单并选定一项会同时解除暂停。调试文字层联网下默认关,`tools/play-online-mac.sh --hud`(即 `-dnfhud`)开启,F1 随时切换,`-dnfnohud` 仍然最优先关。提示:握手拖过过场时长(约 2.7 秒)后出现“正在连接副本…”;在“副本中”以外的阶段选“放弃回城”会出现“当前阶段不能放弃回城”(约 4 秒);被别处登录挤下线时登录页提示“账号在别处登录”,保活超时与网络断开仍是“与服务器的连接已断开”。输入:登录框、创建角色的名字框、删除确认框不接收控制字符与私用区字符(登录框另外不收代理项);联网外壳关闭输入法组字,所以中文输入法在这些框里不可用(创建角色要输中文名时需要重新评估)。失败:联网下失败屏只显示“出错了:请关闭窗口重试,详情见玩家日志”,不再显示英文异常文本与“游戏数据目录”输入框;玩家日志里的异常只写“类型名 at 抛出处”,不含消息与路径。

    联网进副本打通关之后,宿主接着画**联网结算界面**(E-449、E-456,flow.md §141、§147;只在 `-dnfonline` 且已进联网城镇时生效,离线副本与 `-dnfnetdungeon` 脚本路径不变):两层压暗、营火、服务端给的战果明细(服务端数据优先,字段按把握程度取舍,不确定的不画)与本地算出的评分字母,右上角是结算后菜单。结算画面出现期间已冻结主角移动与技能输入(进入首帧释放触屏并清空按住的技能键,已出招自然收招,E-456)。进入结算后宿主按序自动发 1/72、1/73、1/74 三条推进命令(选牌是占位:取第一个有权的槽位,没有就不发),随后菜单可用热键或点击选「再来一次」「选择其他副本」「返回城镇」(快速组队与神秘商店灰显禁用);50 秒倒计时(上限 59 秒,服务端回城定时器是 60 秒)到点默认返回城镇;选择发出后等服务端的回城信号(0/2,或 0/23 加 0/24 到齐),按服务端给的位置落点,没给就回进副本前所在的城镇区。每一步都有超时与降级(推进命令 5 秒没回包就直接开放菜单,选择命令 5 秒没回包就回城镇),同一条命令绝不自动重发;断线回登录界面。**已知限制**:副本掉落物与结算金币不同步到背包与存档,只把服务端给的基础经验与评分加成经验加到内存里的英雄进度上一次;选牌是占位决定;真服对这几条命令的回包、结算页与原版画面的像素对拍都没验证。日志是脱敏的 `DNF_ONLINE stage=settle event=…` 单行,不含任何数值、地址与账号。

    **联网全流程无人值守与回环验收(E-461,flow.md §152)**:播放器新增 `-dnfonlineauto` 开关族(不带时既有行为不变,凭据仍只走原有配置、不进命令行也不进日志,任一阶段出错立即非 0 退出绝不重试):

| 开关 | 说明 |
|---|---|
| `-dnfonlineauto` | 开启联网全流程无人值守驱动(**必须同时带 `-dnfonline`**,否则记 `DNF_TOWN_DEMO online auto ignored reason=NeedsDnfonline` 并忽略):自动走完登录 → 选服 → 选频道 → 选角 → 进城 → 选副本 → 进图 → `HostedRoomBot` 清怪 → 结算菜单选择 → 回城退出,结束打印 `DNF_ONLINE result=<ok\|fail> stage=... elapsedMs=...`。自 E-502 起,没给 `-dnfonlinemaxdungeonseconds` 时每局缺省 90 秒到点离开副本(见下面 E-502 的几行开关)。 |
| `-dnfonlineauto-char <序号>` | 选角槽位(非负整数,默认 `0`;不可进入时回退到第一个可进入角色)。 |
| `-dnfonlineauto-dungeon <编号> <模式>` | 可选。指定世界地图副本编号(`0..65535`)与模式(`0..4`);缺省自动选首个可用副本模式 `0`。 |
| `-dnfonlineauto-settle <序列>` | 结算后菜单逐局选择序列(逗号分隔 `retry`/`select`/`town`,默认 `town`;序列耗尽默认 `town`,如 `retry,town` 表示连打两局再回城)。 |
| `-dnfonlineauto-mincleartime <秒>` | 末房最短清图时间(`0..3600`,默认 `0`):为正数时在最终房未满该秒数前压制致命出手并刷新无进展计时基线,避免触发真服通关过快计数(E-414)。 |
| `-dnfonlineauto-maxlevel <N>` | 角色门(E-502,flow.md §184;`1..99`,缺省不启用):选角阶段、按回车之前,角色等级高于 N 就拒绝进游戏(等级恰等于 N 通过),记 `DNF_ONLINE_AUTO gate=reject reason=level job=<n> level=<n>` 与 `DNF_ONLINE result=gate-reject stage=charselect elapsedMs=<n>`,播放器退出码 3。 |
| `-dnfonlineauto-requireslayer` | 角色门:职业不是鬼剑士就拒绝进游戏(原因 `job`;与 `-dnfonlineauto-maxlevel` 都不合格先报 `job`;缺省关)。 |
| `-dnfonlinemaxdungeonseconds <秒>` | 每局时限(E-502;`1..3600`;**宿主级**,不带 `-dnfonlineauto` 的手动游玩也生效):从请求进图起算,只在副本战斗阶段检查,到点走统一离开回城镇,时限大于 60 秒时到点前 60 秒在线状态行出一次提示。不给:手动游玩不限时,带 `-dnfonlineauto` 的无人值守缺省 **90 秒**。 |
| `-dnfonlineauto-killlimit <N>` | 每局击杀数上限(`1..9999`,缺省不启用):整局击杀数(`Reported + Dropped`)达到 N 就离开副本,算预期内的收场,记 `DNF_ONLINE_AUTO bound=kill-limit`(退出码 0)。 |
| `-dnfonlineauto-startroomonly` | 只清起始房(缺省关):起始房的怪全灭就离开副本(`bound=start-room-done`);与击杀上限并用谁先到谁走。最后一间(没有下一间出口)里怪全死时让位给服务端的通关结算,本局按普通通关收场、没有 `bound=` 行。 |
| `-dnfonlineauto-townonly` | 只进城(缺省关):进城后停留 `-dnfonlineauto-townsec` 秒就成功收场,不选图、不进副本;与 `killlimit`/`startroomonly` 同用报 `BadCombo`。 |
| `-dnfonlineauto-townsec <秒>` | 只进城的停留秒数(`0..300`,缺省 `3`;0 = 第一帧城镇就收场);须与 `townonly` 同用。 |
| `-dnfonlineauto-townreselect` | 只进城:停留之后再走一次“回选角”(同系统菜单的入口),等回到选角界面算通过,不再按回车(这一段真服上没验证过);须与 `townonly` 同用。 |
| `-dnfonlineauto-selectsec <秒>` | 选角界面停留(`0..60`,缺省关,0 与不给相同):光标移到要进的角色上之后,停留这么多秒再按回车,让真服上逐帧截图能截到选角画面;角色门先判(被拒绝立刻收场、不停留);只作用于第一次进选角(`townreselect` 回选角那次不停留);停留期间不按任何键;日志两行 `DNF_ONLINE_AUTO selectdwell=begin sec=<n>`(光标到位那一帧)与 `DNF_ONLINE_AUTO selectdwell=end`(按回车的同一帧、在回车之前);可与其它开关任意并用,值不是 `0..60` 的整数报 `BadSelectSeconds`;自己加了 `-dnfquitafter` 时要把停留秒数算进去(`tools/online-e2e-mac.sh` 不转发本参数)。 |
| `-dnfonlineauto-keys <时间表>` | 按键时间表(V2a,缺省关;给了才生效,没给时机器人的行为与日志一字不变):语法同 `CombatScript`——`秒:动作,秒:动作`,例 `6:none,6.4:jump,6.8:attack,8:none`;动作限 none、left、right、up、down、attack、jump、技能键 a s d f g h、按住 holda 至 holdh、按住攻击键 holdx(用 + 连起来),**不收** z、buff、holdz;总长 ≤ 512 字符、项数 1 至 64、每项时刻 0 至 3600 秒且有限;时间表覆盖的那段心跳里主角听时间表的(机器人自己的决策丢弃、窗口内不走出口、不压制出手),窗口 = 读到第一项的心跳到读到最后一项的心跳(含两端),时间基准是机器人的心跳钟(不是墙钟);窗口外照常打;每进一个新房间从该房间第 0 拍重新起算;回执 `DNF_ONLINE_AUTO keys items=<n>`(只有项数);与 `-dnfonlineauto-townonly` 同用报 `BadCombo`,值写坏、过长、越界或含被拒动作报 `BadKeys`(不回显内容);自己加了 `-dnfquitafter` 时要把时间表末项的时刻算进去(`tools/online-e2e-mac.sh` 不转发本参数)。开着 `-dnfjobcombat` 的联网枪手副本里,开枪日志泵另打枪口火光计数行 `DNF_ONLINE stage=dungeon event=muzzle flashes=<n> extras=<n> missing=<n>`(累计整数,有变化才打)。窗口验证台 `tools/play-gunner-loopback.sh` 的 `--keys` / `--keys-preset` 从 V2b 起透传本选项并核对回执(flow.md §216,E-587)。 |
| `-dnfdirport <端口>` | 仅开发构建生效(`1..65535`):覆盖频道目录服 TCP 端口(默认 `7001`),供本地回环假服务端使用。 |

    本地回环假服务端(`src/Dnf.NetFake`,纯合成凭据与 127.0.0.1 零端口,真 AES-GCM 网关 + AES-ECB/zlib 目录服 + 14 槽密码与 561 信封频道服,支持 `--fault none|auth_fail|select_refused|mid_disconnect|settle_incomplete|malformed_reply`)与 macOS 一键端到端脚本(`tools/online-e2e-mac.sh`):

```sh
# 1. 离线自测日志断言器(1 正例 + 6 负对照,无需 Unity)
tools/online-e2e-mac.sh --selftest

# 2. 本地回环 --dry:自动构建 macos-dev(可用 DNF_SKIP_BUILD=1 复用),拉起 dnf-netfake 无窗口跑完 9 阶段 + 重试闭环
tools/online-e2e-mac.sh --dry
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --settle retry,town

# 2b. 门、每局上限与只进城(E-502,flow.md §184;--dry 假服第一个角色是等级 15 的鬼剑士)
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --maxlevel 15 --requireslayer          # 角色门放行
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --maxlevel 14                          # 角色门拒绝:退出 64,打 DNF_E2E_GATE reject reason=level
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --run-cap 1                            # 每局时限到点,有界收场 bound=run-cap
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --kill-limit 1 --monsters 6            # 击杀上限,bound=kill-limit
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --dry --townonly --town-seconds 5 --town-reselect   # 只进城并回选角

# 3. --live(仅由集成者按预注册执行;脚本强制要求存在的非空 --prereg 与 --mincleartime >= 60)
DNF_SKIP_BUILD=1 tools/online-e2e-mac.sh --live --prereg <预注册文件> --mincleartime 65 --settle town
```

    回环假服的**严格模式(默认关)**(E-485,flow.md §168):`dnf-netfake --strict`(或环境变量 `DNF_NETFAKE_STRICT=1`,取值恰为 `1` 才算;让 `tools/online-e2e-mac.sh --dry` 不改脚本就能打开)。不带它时假服的帧字节与以前逐字节相同(有金标摘要测试钉住)。严格模式下假服更像真服:用户状态机(1/15 要状态 3、1/16 只认 5 或 13、1/38 只认 3、1/45 只认 5/0xa/0xc/0xd,不符静默忽略);放弃回城按真服串回 0/9、0/24、0/3、0/36、0/2(无 0/23);装载超时踢人(`--load-timeout-seconds N`,1 到 86400,缺省 120;宿主缺省不发起始房 1/40,所以一局超过这个时长会被踢);1/48 的回绝码 19/20/1/18/21 与越界、短载荷断线;重复登录双踢;保活(`--keepalive-seconds N`,缺省 300;连续 3 次没回 1/0 则 0/199 原因 8 断线);0/27、0/28、0/29 载荷末尾补 4 字节。可观测:每个事件一行 `DNF_NETFAKE strict event=<名> [from=<旧状态>] state=<新状态>`(只有状态编号与事件名,不含账号、地址、端口),进程内可查当前用户状态。依据与猜测见各规则的注释(猜测都标明);严格模式与真服的对应没有连真服验证过。严格模式另有两个故障旋钮(都只在严格模式下生效,没开严格模式时被接受但不生效):`--eplp-reject-code <1..255>`(结算菜单命令 1/75 被拒:不动状态、不推回城信号,回 3 字节失败应答 `[0, 错误码, 命令]`,事件 `eplp_rejected`)与 `--withhold-return-string`(回城命令 1/45 与执行型 1/75 照常受理、用户状态回城镇,但不推回城通知,事件 `return_withheld`),用来造“服务端拒绝返回”与“回城串迟迟不来”;不带它们时严格启动行与帧字节不变(E-498,flow.md §180)。 严格模式另有一个翻牌等待旋钮(S-6,E-507,flow.md §188):`--card-reveal-ms <0..60000>`(缺省 4000,按真服读数;0 = 不等,保持旋钮出现之前的行为;没开严格模式时被接受但不生效):严格假服收到 1/74 就起一个定时器,到点之前到的 1/75 被静默忽略(不回包、不改状态,事件 `eplp_ignored_early`),到点之后照旧受理;没收到过 1/74 就到的 1/75(`card_skip` 路径)不受影响;假服不回 1/74 的应答、也不推翻牌结束的 NOTI/14 与 NOTI/260(真服那几帧的载荷没读通,不照形状造);给了这个旋钮才在严格启动行末尾追加 `card_reveal_ms=<毫秒>`。注意:`tools/online-e2e-mac.sh --dry` 默认起的假服不带 `--strict`、不模拟翻牌,而客户端的结算在 1/74 发完后要等 5 秒,所以 `--dry` 每次结算多约 5 秒(整局仍远低于缺省 120 秒上限)。

    回环假服的**装备与技能夹具(默认关)**(E-500,flow.md §182):`dnf-netfake` 另有五个只作用于第一个角色的选项,用来不连真服就验证联网外观与技能栏:`--job <0..10>`(职业号;`2` 枪手、`5` 女枪手)、`--level <1..99>`、`--equip <槽 0..21>=<物品号>`(可重复;槽号是物品部位号:0..9 时装、10 武器、11..21 其余装备栏;同槽给两次是用法错误)、`--skill <槽 0..255>=<技能号 1..255>:<等级 0..255>`(可重复;槽 0..5 技能栏主行、198..203 扩展行、6..197 只进已学、204 起只被计数,等级 0 占格不算已学;同槽两次是用法错误;给了才发技能包 0/19,并自带一棵固定的 PvP 干扰树)、`--sp <0..65535>`(PvE 剩余点,必须与 `--skill` 同给)。默认模式与 `--strict` 都能用,与既有选项自由组合,没有环境变量旋钮;一个都不给时帧字节、日志、就绪文件与启动行与以前逐字节相同。字节落点:角色列表里该角色的职业、等级与紧凑装备(槽 ≤ 11);进城后多发技能包 0/19 与自己的详细视图(0/2 模式 1,槽 0..21),顶替选角窗口尾部的填充帧,窗口总数仍是 64;选角成功回包(1/4)不变。假服不读游戏数据:号码是不是本机数据里的、是不是本职业的,看播放器的 `DNF_ONLINE stage=town event=look` 与 `event=skills` 两行。`tools/online-e2e-mac.sh --dry` 里假服的参数是写死的,要用夹具得手动起假服,再用 `tools/play-online-mac.sh --netroot <开发根目录> --netport <channel_port> --dirport <dir_port>` 接上。

    联网诊断日志与校准日志(E-501,flow.md §183):宿主 `-dnfframelog`(无值,默认关,只对 `-dnfonline` 联网外壳有效)把联网会话收发的每一帧写成一行 `DNF_FRAME dir=in 或 out cls= id= len= env= t=`,只有方向、类号、包号、整帧长度、信封结果与毫秒数,没有载荷内容;每个会话最多 20000 行,超出只留一行 `DNF_FRAME summary`(进程被杀会丢);`tools/play-online-mac.sh --frame-log` 与 `tools/online-e2e-mac.sh --frame-log`(`--dry` 与 `--live` 都可带)给播放器带上它;`--follow` 不滚动这些行,事后看日志文件;e2e 校验器整行忽略它们。另有六项真服校准日志(新增的 `calib` 行:起始格与地图池、怪记录 16 字节步长、切区前后的 `townfallback`、结算两段到达的毫秒、回城串收齐情况),宿主在真服运行路径上恒开,不需要开关;`RoomEntered` 行的 `trailing=` 改打 `tail=`(0 就是健康),放弃回城后的 `event=return area=` 改用 0/24 核对,单格副本写 `align status=SingleRoom`。各行怎么读见 flow.md §183。

    自动驱动的**角色门、每局上限与只进城开关**(E-502,flow.md §184):`tools/online-e2e-mac.sh` 新增 `--maxlevel <1..99>`、`--requireslayer`、`--townonly`、`--town-reselect`、`--town-seconds <0..300>`、`--kill-limit <1..9999>`、`--start-room-only`、`--run-cap <1..3600>`,分别映射到宿主的 `-dnfonlineauto-maxlevel` 等参数(见上面的宿主参数表);缺值、越界或互斥(`--townonly` 与 `--start-room-only`、`--kill-limit`;`--town-reselect`、`--town-seconds` 缺 `--townonly`)退出 2。**`--live` 守卫**:没有 `--townonly` 时 `--maxlevel` 缺省 10(显式只许 1..10)、`--requireslayer` 与 `--start-room-only` 一律带上(关不掉)、`--run-cap` 缺省 100(显式只许 1..110 且必须大于 `--mincleartime`)、`--kill-limit` 缺省 8(显式只许 1..30);`--townonly` 时不强制这些,显式带上照常生效;`--dry` 不强制任何一项。`--live --check-guards` 只判守卫(通过打印 `DNF_E2E_GUARDS ok`,不通过退出 2 并给原因行),绝不走到数据目录、构建、播放器与凭据。**退出码 64** 表示角色门拒绝(播放器退出码 3):脚本打印 `DNF_E2E_GATE reject reason=<job|level>`,既不是通过也不是失败(没进游戏,日志里没有失败标记)。有界收场(`DNF_ONLINE_AUTO bound=…`)与只进城的 `--dry` 检查行分别是 `DNF_E2E_CHECK ok stages=8 retries=0 … bound=<短码>` 与 `DNF_E2E_CHECK ok stages=7 retries=0 … shape=<town|town-reselect>`。`--selftest` 现在含 166 条日志校验器对照与 288 条护栏、收尾与集成对照。

    `DNF_ONLINE` 脱敏日志词表速查:外壳 `stage=<login|server|channel|charselect|loading|ingame> event=<enter|ok|fail> reason=...`;城镇 `stage=town event=<enter|areachange|disconnect|exit|look|combatfallback|skills|skillwindow>`(`skills` 进城后一行:`outcome=<applied|notapplied|notreceived|parsefailed> mode=<main|view|none> learned= quick= ext= unknown= clamped= dropped=`,只含结局词与计数;`skillwindow` 是联网非鬼剑士按 K 被拒时每次一行);副本 `stage=dungeon event=<select|enter|room|leave|return|fail|perms>`(`leave` 行是统一离开过程的收场时行尾带 `confirmed=<true|false|na> belief=<none|maybe|in>`,没走离开计划的收场不带);结算 `stage=settle event=<show|diff|advance|choose|retry|town|leave|fail>`(`leave` 同样带这两项;离开没得到服务端确认而回登录页时另有 `stage=ingame event=fail reason=leave_unconfirmed`);无人值守结局 `DNF_ONLINE result=<ok|fail> stage=<阶段或 done> elapsedMs=<总毫秒>`(E-502 起另有第三种 `result=gate-reject stage=charselect`,角色门拒绝,播放器退出码 3;并多两类 `DNF_ONLINE_AUTO gate=reject reason=<job|level> job= level=` 与 `DNF_ONLINE_AUTO bound=<run-cap|kill-limit|start-room-done>` 行,`event=leave reason=` 多这三个短码)。常见问题:忘带 `-dnfonline` 会打 `ignored reason=NeedsDnfonline`;参数非法立即退出码 `1` 并打 `result=fail stage=args`;Unity 离线授权过期退出码 `198`;`--live` 缺非空 `--prereg` 或 `--mincleartime < 60` 直接退出码 `2`;`--dry` 必须跑在 `macos-dev` 开发构建上(正式包会忽略 `-dnfnetroot` 与 `-dnfdirport`)。

## 测试策略

- **合成数据测试**(可提交):测试里自己构造最小的 PVF、NPK、IMG,验证解析器。
- **全库对拍**(只在本机跑,数据不提交):C# 实现与 Python 参考实现、PVF 文件清单逐项比较;随机抽 1000 帧逐像素比较。
- **差分测试**(P3 以后):同样输入在原版客户端(Wine)与 Unity 里各跑一遍再比较。

## 看门狗:定期清理 agent 残留的孤儿进程、僵尸进程和垃圾资源(2026-11-11 新增)

多个 agent、多个 worktree 并行开发时会留下几类东西:agent 退出后没人收的 `dotnet` / MSBuild 节点与脚本驱动、僵尸进程、
.NET 运行时的 IPC 残留文件、闲置多日的 worktree 里的构建产物。`tools/watchdog/` 是一个只用 Python 标准库的 launchd 定时任务
(默认每 20 分钟一轮,低优先级),**只清理"能证明属于本工程、并且已经闲置"的东西,拿不准的一律不动**。

```sh
sh tools/watchdog/install.sh                              # 安装(或升级)并立即生效
python3 tools/watchdog/watchdog.py scan                   # 只看不动:现在跑一轮会做什么(不改任何东西,包括观察记录)
python3 tools/watchdog/watchdog.py scan --deep            # 同上,连平时每 2 小时才做一次的重活(构建产物、worktree 清点)也预演
python3 tools/watchdog/watchdog.py status                 # 安装状态、上一轮的结果、日志位置
python3 tools/watchdog/watchdog.py pause                  # 暂停(定时任务照常触发但立刻退出);resume 恢复
python3 tools/watchdog/watchdog.py uninstall [--purge]    # 卸载(--purge 连安装目录、配置、日志一起删)
python3 -m unittest discover -s tools/watchdog -p 'test_*.py'    # 自测:会起真实进程、真实 git 仓库,约半分钟
```

### 清什么

| 对象 | 判断依据 | 处理 |
|---|---|---|
| 孤儿进程树 | 见下一节的六道关口 | SIGTERM → 等 10 秒 → 仍活着再 SIGKILL |
| 僵尸进程 | 父进程属于工程范围、有 agent 出身证明,或是受保护的程序(如 Cursor);与本工程无关的父进程不管 | 僵尸本身杀不掉(只是进程表里的一个条目)。5 分钟没被收尸就给父进程发一次 SIGCHLD;仍不收就在报告里点名。**从不杀父进程** |
| .NET IPC 残留 | `clr-debug-pipe-<pid>-<key>-in/out`、`dotnet-diagnostic-<pid>-<key>-socket`、`/tmp/MSBuild<pid>`:属主进程确认已不存在(或 pid 已被复用),类型与属主正确,存在满 2 分钟 | 删除 |
| 空的 `MSBuildTemp*` | 空目录且超过 6 小时 | `rmdir` |
| 过期的重活锁 | 名为 `locks` 的目录下的 `*.lock*.d`:持有者进程已死或已不是 `heavy.sh`,且存在满 2 分钟 | 删除 |
| git 锁 | 只认白名单:`index.lock`、`HEAD.lock`、`packed-refs.lock`、`config.lock`、`shallow.lock`、`refs/**/*.lock`、各 worktree 下的 `index.lock` / `HEAD.lock`;超过 15 分钟,且工程里当前没有任何 git 进程。**不碰 `.git/cursor/` 下的任何东西** | 删除 |
| 失效的 worktree 登记 | 目录已经不存在(`git worktree prune --expire 6.hours.ago`) | 清登记 |
| 闲置 worktree / 草稿克隆里的 `bin/` | 整棵树 ≥ 48 小时没动(根目录、`index`、`HEAD` 的修改时间),没有进程在用,`bin` 是真目录(不是符号链接)、紧挨着 csproj / fsproj / vbproj、且被 git 忽略;`obj/` 默认保留 | 删除(构建会再生;`--deep` 之外每 2 小时才扫一次) |

**绝不碰**:Cursor 本体与它的辅助进程、`cursor-dispatch` / `cursor-agent`、tmux / screen / zellij、ssh-agent / gpg-agent、系统进程、
Xcode / Unity Hub、看门狗自己;共享的编译服务器(VBCSCompiler 等,即使挂在被清理的树下);Wine / CrossOver 的游戏进程(只报告);
主工作区的构建产物;任何 worktree 本身(默认不自动删除,见下面的开关)。

### 孤儿进程怎么判断(宁可漏杀,不可错杀)

父进程是 launchd(PPID=1)本身说明不了任何事——`nohup` 起的分片驱动、图形界面的 Unity、共享的编译服务器也是 PPID=1。
一棵进程树要被清理,必须依次过完这六道关口:

1. 树根的父进程是 launchd;
2. 不在保护名单里;
3. 属于本工程:树里有进程的工作目录在主工作区 / 任一 worktree / 同源的草稿克隆里,或命令行按路径边界提到了它们(含 `/tmp/xxx` 这类符号链接别名),或环境里的工作区标签就是本工程;
4. 有出身证明:`dotnet`、Unity 批处理、Ghidra 无头这三类"一看就是开发工具"的可以豁免;脚本(python / bash / node / ssh …)和未知进程要求树里有进程的环境带 `CURSOR_AGENT`(证明是 agent 启动的)。
   纯 `sh` + `sleep` 的树读不到环境(系统二进制受 SIP 保护),拿不到证明就不动——这是有意的保守;
5. 整棵树持续闲置:看门狗自己连续观察,**连续 60 分钟**(用"醒着的时钟",机器睡眠不计时)里 CPU(含已回收的子进程)、磁盘 I/O、网络收发都没有进展,
   成员也没有变动(`sleep` 的出现与消失不算)。任何一种仪表读不到(`nettop` 失败、进程活着却读不到资源用量)都按"有进展"处理——没有证据就不是闲置;
6. 动手前复核:重新取快照,确认根进程没变、树里没有新冒出来的成员,再按"pid + 启动时刻"逐个发信号(防 PID 复用),不按进程组发信号;每轮最多处理 10 棵树。

只有"跑一次就该结束"的 `dotnet` 与 Unity 批处理另有存活上限:孤儿状态累计观察满 180 分钟,即使还在吃 CPU 也清(死循环、失控的构建)。
**刚安装时没有任何观察记录,第一轮只开始计时,不会杀任何进程**;换了一次开机、或隔了 3 小时以上没跑,旧记录作废、重新计时。

### 配置

默认值在 `tools/watchdog/wd_config.py` 的 `DEFAULTS`。要改哪项,就在覆盖文件 `~/Library/Application Support/dnf-unity-watchdog/config.json` 里只写哪项:

```json
{
  "processes": {"idle_minutes": 90, "unknown_orphans": "report"},
  "garbage": {"build_outputs": {"enabled": false}}
}
```

| 键 | 默认 | 含义 |
|---|---|---|
| `interval_minutes` | 20 | 每隔多少分钟跑一轮(`install` 时写进 launchd 的 plist,改了要重新执行 `install.sh`;也可以 `install.sh --interval N` 临时指定) |
| `processes.idle_minutes` | 60 | 整棵树连续闲置多久才清(闲置是在每一轮观察时判断的,所以实际动手在满 60 分钟之后的下一轮,最多再晚一个运行间隔) |
| `processes.unknown_orphans` | `"kill"` | 签名未知的孤儿(同样要过范围 + 出身证明 + 闲置):`"kill"` 清理,`"report"` 只报告 |
| `processes.extra_scope_roots` | `[]` | 额外算"本工程"的目录 |
| `processes.extra_protected` | `[]` | 额外的保护名单(正则,匹配完整命令行) |
| `processes.extra_signatures` | `[]` | 追加进程签名:`name`、`args`(正则)、`trusted`、`action`(`kill` / `report` / `ignore`)、`max_age_minutes` |
| `zombies.nudge_after_minutes` | 5 | 僵尸多久没被收尸就催父进程 |
| `garbage.build_outputs.enabled` / `idle_hours` / `purge_obj` | `true` / 48 / `false` | 闲置树里的 `bin/`;`purge_obj` 打开才连 `obj/` 一起清 |
| `garbage.worktrees.remove_merged_clean` | `false` | 打开后才会自动删 worktree 与草稿克隆,且要求:已并入主干、`git status` 干净、没有 `HANDOFF.json` / `re` / `out`、没人在用、闲置满 `idle_hours`、未加锁;用不带 `--force` 的 `git worktree remove` |
| `garbage.heavy_interval_minutes` | 120 | 构建产物、worktree 清点这类重活的最短间隔 |

配置有任何问题(JSON 写坏、键名拼错、类型或取值越界、正则不合法),**整轮自动降级为只报告**,不杀进程、不删文件,日志与 `status` 里会点明哪一项有问题。

### 文件位置

- 代码副本:`~/Library/Application Support/dnf-unity-watchdog/bin/`。定时任务跑的是这份副本,不是仓库里的文件
  (agent 们会在仓库里 `git clean`、切分支,直接跑仓库文件随时可能被弄坏)。升级 = 重新执行 `install.sh`。
- 同一目录下:`config.json`(覆盖配置)、`state.json`(观察记录)、`last-run.json`(上一轮结果)、`paused`(暂停标记)。
- 日志:`~/Library/Logs/dnf-unity-watchdog/watchdog.log`(自动轮转),另有 `launchd.out.log` / `launchd.err.log`。
- launchd 任务:`~/Library/LaunchAgents/com.dnfunity.watchdog.plist`(安装时生成,不入库)。
- 首次安装时 macOS 可能弹出「后台项目已添加」的通知,这是系统对新增登录项的正常提醒。

以上都在仓库之外;仓库里不含任何本机路径或凭据(`tools/watchdog/test_watchdog.py` 里有一项检查专门盯着这一点)。
源码分工:`watchdog.py` 入口与 launchd 安装、`wd_config.py` 默认值与校验、`wd_core.py` 进程快照与范围判断、
`wd_procs.py` 孤儿与僵尸、`wd_garbage.py` 垃圾资源、`wd_util.py` 通用工具。

### 局限

- 僵尸进程杀不掉,只能等父进程收尸;父进程是长期运行的正常程序时,只会被点名,不会被动。
- "闲置"靠看门狗自己连续观察得出,所以关机、长时间休眠之后要重新计时,多等一会儿才会清理;这是用延迟换安全。
- 依赖 macOS 的 launchd、`proc_pid_rusage`、`nettop`、`lsof`;其中 `nettop`、`proc_pid_rusage` 不可用时,进程不会因闲置被清理(垃圾清理不受影响)。

## 发布到 GitHub(2026-11-09 新增;2026-11-10 起发布全部分支与标签)

**不要直接 `git push`,更不要 `git push --all` / `--mirror`。** 历史里有几个旧提交的 `tools/baseline/tool.sh` 带着真实的游戏账号名
(只是名字,不是口令;当前版本早已改掉),本地还留着 `refs/original` 这类脱敏前的备份引用。仓库是公开的,推上去就收不回来,
所以统一用脚本发布:

```sh
tools/publish-github.sh --dry-run          # 先演练:审计 + 脱敏 + 全部校验,打印发布计划,不推送
tools/publish-github.sh --ssh              # 走 SSH 发布(需先把公钥登记到 GitHub)
tools/publish-github.sh --url ssh://git@ssh.github.com:443/WKkCoder/DofUnity.git   # SSH 的 443 入口:`github.com:22` 连不上时用(见「授权」)
tools/publish-github.sh                    # 走 https(推送时终端里会提示授权)
tools/publish-github.sh --twice            # 再把重写做一遍并比对全部提交号,验证确定性(排错用)
tools/publish-github.sh --force-branches   # 允许覆盖远端上被改写过的普通分支(见下)
tools/publish-github.sh --main-only        # 只发布 main 与标签:有任务分支正在进行、还没验收时用它(见下)
```

### 发布什么、不发什么

- **发布**:本地全部分支(`refs/heads/*`)与标签(`refs/tags/*`),保留开发过程。任务分支名里的轮次(`r7-…`、`r14-…`)本身就是过程记录。
- **`--main-only`(2026-12-04 新增)**:只发布 `main` 与标签。其余本地分支不进快照、不审计、不改写、不推送;远端已有的其余引用原样不动(脚本只打个数)。
  用在"有任务分支正在进行、还没验收"的时候(每完成一项任务就推一次时就是这种情形):分支里的内容在验收之前不该上公开仓库。
  脱敏、审计、树哈希与提交数校验、对照远端、原子推送与不强推 `main` 的规则与整体发布完全一样;`main` 的提交号与整体发布时相同(重写是确定性的)。
- **永远不发布**:`refs/original`(`git filter-branch` 留下的脱敏前备份)、`refs/stash`、远程跟踪分支;
  以及 worktree 里没提交的改动与被忽略的文件(`local.secrets.env`、`HANDOFF.json` ……)。
- 一个引用能不能发,只看**它自己的整段历史**能不能通过审计。不合格的引用被跳过并写明原因,不拖累别的引用;`main` 不合格则整次中止、什么都不推。

### 审计看什么

`tools/guard/audit_refs.py` 对每个引用的每一个历史文件版本(含后来被删掉的)逐个检查:

1. **提交守卫的全部规则**:路径(`re/`、`out/`、`local.env`、凭据文件)、原版扩展名、单文件 1 MiB、原版容器魔数、反编译器输出特征,以及 `.sh` 里 `$变量名` 紧跟非 ASCII 字符(bash 3.2 在 UTF-8 下会把它并进变量名,E-478)。
2. **`local.secrets.env` 里的取值,以及它们的编码写法**:十六进制字节串(大小写、空格、逗号、`0x`、`\x` 分隔均可)、Base64、
   UTF-16、十进制字节列表、MD5 / SHA 摘要、IP 的数值写法、十六进制密钥的片段 / 反序 / 整数形式。测试向量与十六进制转储正是取值最容易"编码后漏进去"的地方。
3. **本机绝对路径**(`/Users/名字` 等)、私钥块、常见访问令牌。
4. **提交信息与作者字段**、引用名本身、子模块。

每个文件内容读出来后都按对象号重新哈希核对,证明扫描器读到的就是历史里的那份字节。报告只含路径、短对象号、变量名与写法名,**不含取值**。
结论三种:`PASS` 可以发;`SCRUB` 只在允许改写的文件(`tools/baseline/tool.sh`)里有**原样**取值,脱敏后可以发;`FAIL` 不发。
编码写法的命中脱敏替换不了,一律 `FAIL`。

### 脱敏与校验

脚本在**临时克隆**里工作(本地仓库、分支、worktree 与未提交的改动一概不动):

1. 取快照 → 审计 → 把不合格的引用从快照里剔除;
2. `git filter-branch --index-filter` 一次改写全部待发布引用,只动 `tools/baseline/tool.sh`(取值换成 `example`),
   其余内容、作者、时间、提交信息逐字不变;
3. 脱敏后**重新审计**,必须全部 `PASS`;每个引用的最新树哈希与提交数必须与脱敏前一致;
4. 对照远端:新引用直接创建;远端是本次结果的祖先则快进;**绝不强推 `main` 与标签**;远端多出来的引用不会删除;
5. 一次**原子**推送(要么全成功,要么远端不变),推完再核对远端。

所以 **GitHub 上的提交号与本地不同**,最新版本的内容完全相同(树哈希一致)。重写是确定性的,以后每次发布都是对远端的快进。

### 本地分支被改写(rebase、amend)之后

远端已有的旧版本不是新版本的祖先,脚本会**跳过**这个分支并说明,其余照常发布。确认要用新版本覆盖时加 `--force-branches`:
只对普通分支生效,用 `--force-with-lease` 并以刚才看到的远端值为准,不会误伤别人刚推上去的东西;`main` 与标签永远不覆盖。
正在进行中的任务分支(例如 `r14-*`)可能在合并前被改写,所以它们在 GitHub 上是"发布当时的快照"。

### 守卫与自测

提交守卫(`tools/guard/precommit.py`)与审计共用一套取值识别(`tools/guard/secretscan.py`),口径永远一致。
取值文件的查找顺序:环境变量 `DNF_SECRETS_FILE` → 当前工作区根目录 → 主工作区(各 worktree 里没有这个被忽略的文件,
2026-11-10 之前它们的提交实际上没有凭据检查)。全都找不到时守卫会提示,发布脚本则拒绝发布。

自测全部用合成取值与临时仓库,不需要任何游戏数据:

```sh
python3 -m unittest discover -s tools/guard -p 'test_*.py'
```

### 审计记录

2026-11-10 对全部 47 个引用(45 个分支、1 个新建分支、1 个标签)、276 个提交、3783 个文件版本做了完整审计:
**唯一的命中**是早期 `tools/baseline/tool.sh` 里的账号名(已脱敏);没有原版容器、扩展名、超大文件、反编译器输出、编码后的取值、本机路径、
私钥或令牌;3 个自编译的原生插件库按字节检查过,不含路径与取值;提交者只有一个身份,`Co-authored-by` 只有公开的 Cursor 地址。
45 个分支里 43 个已完整并入 `main`,发布它们只多出几个指针;其余两个(`int7`、`r14-skillstates`)的独有内容也通过了审计。

2026-11-27 对全部 135 个引用(134 个分支、1 个标签)、752 个提交、4,907 个目录、5,638 个文件版本做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 135 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `0e5f182` 快进到 `42b6aab`,另新建 23 个分支(8 个 `r20-*`、15 个 `t3/*` 任务分支),一次原子推送,推完核对 24 个引用与预期一致。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):135 个引用、752 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部引用,零未通过;原版客户端版本值(各种写法)在 5,637 个历史文件版本(约 255 MB)、752 个提交的消息与作者字段、引用名里命中为 0。

2026-12-03 对全部 156 个引用(155 个分支、1 个标签)、1,080 个提交、6,431 个目录、6,578 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 156 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `d82f267` 快进到 `1a18daa`,另新建 22 个 `t3/*` 任务分支(其中 3 条是当时还在进行中的任务分支,发布的是当时的快照),一次原子推送,推完核对 23 个引用与预期一致;远端另有 1 个本地已经清掉的任务分支(内容早已并入主干),发布脚本按设计不删它。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):157 个引用、1,082 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部引用,零未通过;原版客户端版本值(各种写法)在 6,578 个历史文件版本(约 304 MB)、1,082 个提交的消息与作者字段、引用名里命中为 0。

2026-12-03 同日第二次发布(神枪手线的原生代码读码结论入账之后),对全部 153 个引用(152 个分支、1 个标签)、1,091 个提交、6,461 个目录、6,627 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 153 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `1a18daa` 快进到 `e319f97`,另新建 1 个 `t3/*` 任务分支(当时还在进行中的任务分支,发布的是当时的快照),一次原子推送,推完核对 2 个引用与预期一致;远端另有 5 个本地已经清掉的任务分支,发布脚本按设计不删它们。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):158 个引用、1,099 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部引用,零未通过;原版客户端版本值(各种写法)在 6,627 个历史文件版本(约 312 MB)、1,099 个提交的消息与作者字段、引用名里命中为 0。

2026-12-04 发布(神枪手线 G-2b 入账之后;这一批工作 12-03 傍晚备好,推送在 12-04 早晨完成),对全部 154 个引用(153 个分支、1 个标签)、1,105 个提交、6,515 个目录、6,702 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 154 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `e319f97` 快进到 `ca28ef1`,另新建 2 个 `t3/*` 任务分支(刚派出的两条任务,还没有自己的提交,指向的就是发布时 `main` 的上一个提交),一次原子推送,推完核对 3 个引用与预期一致;远端另有 6 个本地已经清掉的任务分支,发布脚本按设计不删它们。
第一次发布尝试在审计阶段被机器重启打断,**没有推送任何东西**(重启后先核对:远端 `main` 仍是 `e319f97`、两个新分支在远端都不存在),确认之后才重新运行。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,113 个提交;`main` 的最新树哈希与本地相同;两个新分支的树哈希也与本地相同;
用仓库自己的审计器扫全部引用,零未通过;原版客户端版本值(各种写法)在 6,702 个历史文件版本(约 319 MB)、1,113 个提交的消息与作者字段、引用名里命中为 0。

2026-12-04 第二次发布(新增 `--main-only` 之后的第一次;补推早晨发布之后本地入账的提交),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,137 个提交、6,669 个目录、6,838 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `ca28ef1` 快进到 `2d3a83e`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用(任务分支与已清掉分支的旧快照)不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,152 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 6,844 个历史文件版本(约 334 MB)、1,152 个提交的消息与作者字段、引用名里命中为 0。

2026-12-04 第三次发布(神枪手线 M3b-2a 合并与入账之后;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,144 个提交、6,693 个目录、6,850 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `2d3a83e` 快进到 `dc4082b`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,159 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 6,856 个历史文件版本(约 336 MB)、1,159 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第四次发布(补推 M3b-2a 入账之后的三个台账与复跑记录提交,以及两条给后续会话看的协作约定;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,149 个提交、6,701 个目录、6,855 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `dc4082b` 快进到 `1238820`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,164 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 6,861 个历史文件版本(约 337 MB)、1,164 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第五次发布(神枪手线 M3b-1 合并与入账之后;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,163 个提交、6,763 个目录、6,918 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `1238820` 快进到 `fe6c03d`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,178 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 6,924 个历史文件版本(约 341 MB)、1,178 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第六次发布(神枪手线 M3b-2b 合并与入账之后;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,185 个提交、6,836 个目录、6,971 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `9ac2ac3` 快进到 `1a75fcd`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,200 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 6,977 个历史文件版本(约 345 MB)、1,200 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第七次发布(神枪手线 M4 合并与入账之后;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,201 个提交、6,905 个目录、7,038 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `1a75fcd` 快进到 `e4c94f9`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,216 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,044 个历史文件版本(约 349 MB)、1,216 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第八次发布(神枪手线 M4W 与补修一合并与入账之后;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,216 个提交、6,955 个目录、7,089 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `e4c94f9` 快进到 `ab705a6`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
第一次发布尝试因为后台任务写成了命令里的 `&`、外壳退出时被一并收掉,停在审计阶段,**没有推送任何东西**(随后核对:远端 `main` 仍是 `e4c94f9`;残留的临时快照目录已删),确认之后改由外壳托管的后台方式重新运行。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,231 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,095 个历史文件版本(约 352 MB)、1,231 个提交的消息与作者字段、引用名里命中为 0。

2026-12-05 第九次发布(神枪手线 N-7 入账之后,同批带上第八次发布的审计记录、`AGENTS.md` 的接力补充与枪手尾巴段文档更新;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,220 个提交、6,964 个目录、7,098 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `ab705a6` 快进到 `1a99565`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,235 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,104 个历史文件版本(约 354 MB)、1,235 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十次发布(神枪手线 N-8 入账之后,同批带上第九次发布的审计记录与 `AGENTS.md` 的四条新增纪律;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,224 个提交、6,971 个目录、7,105 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `1a99565` 快进到 `044dc81`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,239 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,111 个历史文件版本(约 356 MB)、1,239 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十一次发布(神枪手线 V2a 合并与入账之后,同批带上第十次发布的审计记录与 README 发布前核对;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,235 个提交、7,014 个目录、7,128 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `044dc81` 快进到 `e4e2506`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,250 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,134 个历史文件版本(约 358 MB)、1,250 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十二次发布(神枪手线 V1 合并与入账之后,同批带上第十一次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,247 个提交、7,052 个目录、7,156 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `e4e2506` 快进到 `26a41d1`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,262 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,162 个历史文件版本(约 361 MB)、1,262 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十三次发布(神枪手线 N-8b、卫生批 H1、神枪手线 N-9 合并与入账之后,同批带上第十二次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,262 个提交、7,107 个目录、7,191 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `26a41d1` 快进到 `2d0dbe3`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,277 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,197 个历史文件版本(约 367 MB)、1,277 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十四次发布(神枪手线 N-8r 入账之后,同批带上第十三次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,264 个提交、7,112 个目录、7,196 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `2d0dbe3` 快进到 `5fe9fb1`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,279 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,202 个历史文件版本(约 369 MB)、1,279 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十五次发布(神枪手线 M4X 合并与入账之后,同批带上第十四次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,271 个提交、7,145 个目录、7,230 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `5fe9fb1` 快进到 `f97e50c`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,286 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,236 个历史文件版本(约 371 MB)、1,286 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十六次发布(神枪手线 V2b 合并与入账之后,同批带上第十五次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,279 个提交、7,166 个目录、7,247 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `f97e50c` 快进到 `aee4eb2`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,294 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,253 个历史文件版本(约 374 MB)、1,294 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十七次发布(神枪手线 M5a 合并与入账之后,同批带上第十六次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,296 个提交、7,240 个目录、7,318 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `aee4eb2` 快进到 `2c1321d`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,311 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,324 个历史文件版本(约 378 MB)、1,311 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十八次发布(神枪手线 V2b-F1 合并与入账之后,同批带上第十七次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,301 个提交、7,252 个目录、7,326 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `2c1321d` 快进到 `8b2abbd`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,316 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,332 个历史文件版本(约 381 MB)、1,316 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第十九次发布(神枪手线 N-10 入账之后,同批带上第十八次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,305 个提交、7,259 个目录、7,333 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `8b2abbd` 快进到 `9a0c33c`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,320 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,339 个历史文件版本(约 383 MB)、1,320 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十次发布(神枪手线 N-11 入账之后,同批带上第十九次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,307 个提交、7,264 个目录、7,338 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `9a0c33c` 快进到 `b00893a`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,322 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,344 个历史文件版本(约 384 MB)、1,322 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十一次发布(神枪手线 M5a-F1 验收合并与入账之后,同批带上第二十次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,324 个提交、7,316 个目录、7,361 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `b00893a` 快进到 `491a922`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,339 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,367 个历史文件版本(约 387 MB)、1,339 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十二次发布(神枪手线 N-12 入账之后,同批带上第二十一次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,326 个提交、7,321 个目录、7,366 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `491a922` 快进到 `788626f`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,341 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,372 个历史文件版本(约 389 MB)、1,341 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十三次发布(神枪手线 MS-1 验收合并与入账之后,同批带上第二十二次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,338 个提交、7,379 个目录、7,427 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `788626f` 快进到 `d14aa3d`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,353 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,433 个历史文件版本(约 392 MB)、1,353 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十四次发布(神枪手线 N-14 只读调研验收与入账之后,同批带上第二十三次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,340 个提交、7,384 个目录、7,432 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `d14aa3d` 快进到 `78427ea`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,355 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,438 个历史文件版本(约 394 MB)、1,355 个提交的消息与作者字段、引用名里命中为 0。

2026-12-06 第二十五次发布(神枪手线 N-13 研究件验收与入账之后,同批带上第二十四次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,342 个提交、7,389 个目录、7,437 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `78427ea` 快进到 `5e9827d`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,357 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,443 个历史文件版本(约 396 MB)、1,357 个提交的消息与作者字段、引用名里命中为 0。

2026-12-07 第二十六次发布(神枪手线 M5c-1 验收与入账之后,同批带上第二十五次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,361 个提交、7,478 个目录、7,544 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `5e9827d` 快进到 `9895981`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,376 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,550 个历史文件版本(约 402 MB)、1,376 个提交的消息与作者字段、引用名里命中为 0。

2026-12-07 第二十七次发布(神枪手线 MS-1-F2 验收、合并与入账之后,同批带上第二十六次发布的审计记录;`--main-only`),只发布 `main` 与标签:对 2 个引用(1 个分支、1 个标签)、1,385 个提交、7,590 个目录、7,635 个文件内容做了完整审计并发布:
**唯一的命中**仍是早期 `tools/baseline/tool.sh` 里的账号名(发布副本里已脱敏),脱敏后 2 个引用全部 `PASS`、每个引用的最新树哈希与提交数不变。
这一次 `main` 从 `9895981` 快进到 `79c8ae9`(脱敏改写后的提交号),一次原子推送,推完核对 1 个引用与预期一致;远端另有 158 个引用不在本次范围内,原样不动。
发布之后另从 GitHub 匿名拉了一份**独立核对**(不经过发布脚本):160 个引用、1,400 个提交;`main` 的最新树哈希与本地相同;
用仓库自己的审计器扫全部 160 个引用,零未通过;原版客户端版本值(各种写法)在 7,641 个历史文件版本(约 407 MB)、1,400 个提交的消息与作者字段、引用名里命中为 0。

### 授权

推送需要 GitHub 授权,在**终端**里运行脚本,git 会自己提示:

- https:用户名填 GitHub 用户名,密码填**个人访问令牌**([新建](https://github.com/settings/tokens),经典令牌勾 `repo`;
  细粒度令牌给这个仓库的 Contents 读写),macOS 钥匙串会记住;
- SSH:把 `~/.ssh/id_ed25519.pub` 的内容贴到 [GitHub 的 SSH 密钥页](https://github.com/settings/ssh/new),再运行 `tools/publish-github.sh --ssh`。
- 本机(macOS,系统代理 + 国内 DNS)的实测:`github.com` 会被本机 DNS 解析成 `127.0.0.1`,所以 `--ssh`(`git@github.com:…`)连的是本机 22 端口、被拒;
  `ssh.github.com` 解析正常、443 端口可连。这时改用 GitHub 的 443 入口,并让 ssh 拿 `known_hosts` 里已有的 `github.com` 条目校验主机密钥
  (443 入口给的是同一组主机密钥;不新增条目、不放宽校验):

  ```sh
  export GIT_SSH_COMMAND='ssh -o BatchMode=yes -o ConnectTimeout=20 -o StrictHostKeyChecking=yes -o HostKeyAlias=github.com' GIT_TERMINAL_PROMPT=0
  ssh -T -p 443 -o BatchMode=yes -o StrictHostKeyChecking=yes -o HostKeyAlias=github.com git@ssh.github.com   # 只读验证,应返回 "Hi <用户名>!"
  tools/publish-github.sh --url ssh://git@ssh.github.com:443/WKkCoder/DofUnity.git
  ```

  直连 443 收不到 SSH 横幅时,再在 `GIT_SSH_COMMAND` 里加 `-o 'ProxyCommand=nc -X connect -x 127.0.0.1:7890 %h %p'`,经本机代理的 HTTP CONNECT 转(必须是 `-X connect`,SOCKS5 方式不通)。
  HTTPS 的只读操作(`git ls-remote`、匿名拉取)走 `~/.gitconfig` 里配好的代理,不受这个解析问题影响。
