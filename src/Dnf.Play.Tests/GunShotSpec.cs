namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-2(跳跃射击)的合成数据开关:交给 <see cref="GunnerShapedFixture.WithShots"/> 就在夹具里多放一整套枪手子弹数据——
/// <c>etc/gunnerdefaultguninfo.etc</c>(五把枪各一行,外加三行特殊的)、每把枪的跳射 .ptl、被动对象 .obj 与攻击信息 .atk、子弹的动画与图、八件合成武器。
/// 不给(<c>null</c>,夹具原来的用法)时夹具的数据与追加之前逐字节相同。全部是合成的:路径、编号、标签都是编的,与真实数据无关。
/// </summary>
internal sealed class GunShotSpec
{
    private GunShotSpec(bool etcFile, bool airMotions = true, bool ratesFile = true, int brokenAirMotion = -1, int attackSpeedBase = 0, bool quickGun = false,
        bool groundChain = false, int brokenGroundMotion = -1, bool feel = false, bool muzzleFlash = false, bool muzzleSmoke = false, bool aimMonsters = false,
        bool formulaBullets = false, bool seedSensitive = false, bool attackSkills = false, int attackRecoveryMs = AttackSkillData.S58RecoveryMs, int attackUnwiredFactor = 1,
        int[] attackStun = null, int attackKnockbackFactor = 1,
        bool specialShots = false, int boostCoolMs = SpecialShotData.S47CoolMs, int aliasOwnMp = 0)
    {
        AttackStun = attackStun;
        AttackKnockbackFactor = attackKnockbackFactor;
        AliasOwnMp = aliasOwnMp;
        BoostCoolMs = boostCoolMs;
        SpecialShots = specialShots;
        AttackUnwiredFactor = attackUnwiredFactor;
        AttackRecoveryMs = attackRecoveryMs;
        AttackSkills = attackSkills;
        SeedSensitive = seedSensitive;
        FormulaBullets = formulaBullets;
        AimMonsters = aimMonsters;
        EtcFile = etcFile;
        AirMotions = airMotions;
        RatesFile = ratesFile;
        BrokenAirMotion = brokenAirMotion;
        AttackSpeedBase = attackSpeedBase;
        QuickGun = quickGun;
        GroundChain = groundChain;
        BrokenGroundMotion = brokenGroundMotion;
        Feel = feel;
        MuzzleFlash = muzzleFlash;
        MuzzleSmoke = muzzleSmoke;
    }

    /// <summary>标准的一套:有 <c>etc/gunnerdefaultguninfo.etc</c>、角色脚本的跳射四个动作(G-2b)与女性系数小表(G-2b)。</summary>
    public static GunShotSpec Standard { get; } = new GunShotSpec(true);

    /// <summary>子弹数据都在,只是没有 <c>etc/gunnerdefaultguninfo.etc</c>(枪手资料表读不到:没有一把枪能射击)。</summary>
    public static GunShotSpec WithoutEtcFile { get; } = new GunShotSpec(false);

    /// <summary>G-2b:资料表与子弹都在,可是角色脚本没有 <c>[etc motion]</c>(跳射准备、右手、左手、收枪四个动作读不到):没有一把枪能走开枪序列,空中攻击只是普通的空中攻击。</summary>
    public static GunShotSpec WithoutAirMotions { get; } = new GunShotSpec(true, airMotions: false);

    /// <summary>G-2b:没有 <c>data/skill/gunner.sd</c>(女性系数读不到):按 1.0。</summary>
    public static GunShotSpec WithoutRatesFile { get; } = new GunShotSpec(true, ratesFile: false);

    /// <summary>
    /// G-2b 变异测试补的缺口:角色脚本的 <c>[etc motion]</c> 里跳射四个动作只有下标 <paramref name="etcIndex"/>(5 到 8)那一个写成读不到的路径、另外三个都读得到:
    /// 序列要四个动作齐了才走,缺任何一个都只是普通的空中攻击。
    /// </summary>
    public static GunShotSpec WithoutAirMotion(int etcIndex)
    {
        if (etcIndex < 5 || etcIndex > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(etcIndex), etcIndex, "跳射的四个动作是 [etc motion] 的下标 5 到 8");
        }
        return new GunShotSpec(true, brokenAirMotion: etcIndex);
    }

    /// <summary>是否放 <c>etc/gunnerdefaultguninfo.etc</c>。</summary>
    public bool EtcFile { get; }

    /// <summary><c>[etc motion]</c> 里被写成读不到的路径的那一个跳射动作的下标(5 到 8);-1 是四个都读得到。</summary>
    public int BrokenAirMotion { get; }

    /// <summary>是否在角色脚本里放 <c>[etc motion]</c>(含跳射四个动作的 .ani)。</summary>
    public bool AirMotions { get; }

    /// <summary>是否放 <c>data/skill/gunner.sd</c>(女性两个系数)。</summary>
    public bool RatesFile { get; }

    /// <summary>
    /// M3a(A):角色脚本里 <c>[attack speed]</c> 的整数底数(攻速属性 S 的底数);0 是不写这个标签(读不出,会话按重置缺省 1000)。
    /// 只给 <see cref="WithAttackSpeed"/> 用;其余的规格不放,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public int AttackSpeedBase { get; }

    /// <summary>M3a(A):是否另放一把"快枪"(武器 <c>[sub type]</c> <see cref="GunShots.QuickSubType"/>,.equ 里写 <c>[attack speed]</c> <see cref="GunShots.QuickAttackSpeed"/>)。</summary>
    public bool QuickGun { get; }

    /// <summary>
    /// M3a(A):标准的一套,外加角色脚本的 <c>[attack speed]</c> 底数 <paramref name="baseValue"/>(合成的随手数)与一把装备脚本带 <c>[attack speed]</c> 的快枪
    /// (资料表里它那一行与第 0 把标准枪的跳射 .ptl 同形)。
    /// </summary>
    public static GunShotSpec WithAttackSpeed(int baseValue)
    {
        if (baseValue <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(baseValue), baseValue, "底数要是正数(不写这个标签用别的规格)");
        }
        return new GunShotSpec(true, attackSpeedBase: baseValue, quickGun: true);
    }

    /// <summary>
    /// M3a(B):标准的一套,外加地面 5 步链的数据:角色脚本 <c>[etc motion]</c> 的下标 0 到 4(上/下射的连发 A、上/下射的终结弹 B、换弹)是读得到的合成动作,
    /// 资料表每行的 <c>[0]</c> 是编的连发长度(<see cref="GunShots.BurstLength"/>,不再是"看得出没有被解释"的占位),五把标准枪各有读得到的上射与下射 .ptl,
    /// 另有五把"门控缺一条"的枪(<see cref="GunShots.GroundGateSubTypes"/>)。别的规格不放这些,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithGroundChain { get; } = new GunShotSpec(true, groundChain: true);

    /// <summary>
    /// M3b-1:地面链的世界(<see cref="WithGroundChain"/>)再加上"手感层"的合成数据:五把标准枪的上射、下射、跳射 .ptl 里带圆形散布项(<see cref="GunShots.ScatterUp"/> 等,第 3 把没有),
    /// 另有四把特殊枪(范围类型是矩形、圆形直径 0、直径 1、只写了水平角)。别的规格不放这些,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithShootingFeel { get; } = new GunShotSpec(true, groundChain: true, feel: true);

    /// <summary>M3b-1:是否放"手感层"的合成数据(圆形散布项、特殊枪)。</summary>
    public bool Feel { get; }

    /// <summary>
    /// M3b-1(B):"手感层"的世界(<see cref="WithShootingFeel"/>)再加枪口火光(十二个)与火枪烟尘(四个)的合成动画:单帧、不循环,时长是编的(<see cref="GunShots.FlashMs"/>、<see cref="GunShots.SmokeMs"/>)。
    /// 别的规格不放这些,所以"读不到火光动画"的静默降级用 <see cref="WithShootingFeel"/> 测。
    /// </summary>
    public static GunShotSpec WithMuzzleEffects { get; } = new GunShotSpec(true, groundChain: true, feel: true, muzzleFlash: true, muzzleSmoke: true);

    /// <summary>M3b-1(B):只有十二个火光动画、没有烟尘(火枪的附加特效读不到,火光照放)。</summary>
    public static GunShotSpec WithMuzzleFlashOnly { get; } = new GunShotSpec(true, groundChain: true, feel: true, muzzleFlash: true);

    /// <summary>M3b-1(B):只有四个烟尘动画、没有火光(火光读不到,火枪的烟尘照放)。</summary>
    public static GunShotSpec WithMuzzleSmokeOnly { get; } = new GunShotSpec(true, groundChain: true, feel: true, muzzleSmoke: true);

    /// <summary>M3b-1(B):是否放十二个火光动画。</summary>
    public bool MuzzleFlash { get; }

    /// <summary>M3b-1(B):是否放四个烟尘动画。</summary>
    public bool MuzzleSmoke { get; }

    /// <summary>M3a(B):地面 5 步链的数据都在,只有 <c>[etc motion]</c> 的下标 <paramref name="etcIndex"/>(0 到 4)那一个动作写成读不到的路径:链要五个动作齐了才走。</summary>
    public static GunShotSpec WithoutGroundMotion(int etcIndex)
    {
        if (etcIndex < 0 || etcIndex > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(etcIndex), etcIndex, "地面链的五个动作是 [etc motion] 的下标 0 到 4");
        }
        return new GunShotSpec(true, groundChain: true, brokenGroundMotion: etcIndex);
    }

    /// <summary>M3a(B):地面链的数据都在,另有角色脚本的 <c>[attack speed]</c> 底数 <paramref name="baseValue"/> 与带 <c>[attack speed]</c> 的快枪(同 <see cref="WithAttackSpeed"/>)。</summary>
    public static GunShotSpec WithGroundChainAndAttackSpeed(int baseValue)
    {
        if (baseValue <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(baseValue), baseValue, "底数要是正数(不写这个标签用别的规格)");
        }
        return new GunShotSpec(true, attackSpeedBase: baseValue, quickGun: true, groundChain: true);
    }

    /// <summary>
    /// M3b-2b:地面链的世界(<see cref="WithGroundChain"/>)再加第二种怪物(<see cref="GunnerShapedFixture.WideMonsterCode"/>):动画与迷你怪物相同、<c>[width]</c> 写成两个奇数,
    /// 只为证明会话按怪物编号读 .mob 的 <c>[width]</c> 当自动瞄准的半宽与半深。别的规格不放它,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithAimMonsters { get; } = new GunShotSpec(true, groundChain: true, aimMonsters: true);

    /// <summary>M3b-2b:是否放第二种怪物(<c>[width]</c> 是两个奇数)。</summary>
    public bool AimMonsters { get; }

    /// <summary>
    /// M4W:地面链的世界(<see cref="WithGroundChain"/>)再加"子弹的公式伤害看得见":五份子弹攻击信息(.atk)各多写 <c>[weapon damage apply] 1</c> 与必不暴击的 <c>[critical hit]</c>,
    /// 五把标准枪的装备脚本各多写 <c>[equipment physical attack]</c>(<see cref="GunShots.FormulaGunPhysicalAttack"/>)——配合 <c>damageModel</c> 的世界,一颗子弹的公式伤害就不再落在下限 1 点,
    /// 增益与持有物的倍率才看得出来。别的规格不放这些,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithFormulaBullets { get; } = new GunShotSpec(true, groundChain: true, formulaBullets: true);

    /// <summary>M4W:子弹攻击信息带武器攻击力与必不暴击、标准枪装备脚本带物理攻击(见 <see cref="WithFormulaBullets"/>)。</summary>
    public bool FormulaBullets { get; }

    /// <summary>
    /// M4W-F1:公式子弹的世界(<see cref="WithFormulaBullets"/>)再让伤害<b>对种子敏感</b>:<c>etc/etcparameter.etc</c> 里物理与魔法的随机幅度的底与系数改成非零的虚构数
    /// (<see cref="GunShots.SeedPhysicalSpreadBase"/> 起),五份子弹攻击信息的 <c>[critical hit]</c> 从必不暴击改成中间值(<see cref="GunShots.SeedCritical"/>:暴击率 50%)。
    /// 于是同一只怪物同一颗子弹,换一个种子伤害就变、暴击与否也变,"每次命中恰抽哪个种子"才断言得出来。两段普攻的攻击信息不动(近战在竞技场里测)。
    /// 只有这个规格带这些改动,别的规格(含 <see cref="WithFormulaBullets"/>)的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithSeedSensitiveDamage { get; } = new GunShotSpec(true, groundChain: true, formulaBullets: true, seedSensitive: true);

    /// <summary>M4W-F1:伤害对种子敏感(见 <see cref="WithSeedSensitiveDamage"/>)。</summary>
    public bool SeedSensitive { get; }

    /// <summary>
    /// M5a:地面链的世界(<see cref="WithGroundChain"/>)再加枪手主动技能第一批(定点放对象的 S58、身体命中的 S33)所需的合成数据,让"联网枪手 + 服务端技能树"的真实装配路径放得出这两个技能:
    /// 战斗用的 PVF 里:角色脚本的 <c>[etc motion]</c> 追加到下标 35(两个技能各一段读得到的动画,其余下标是读不到的占位)、<c>[etc attack info]</c>(S33 用的第 3 项)、
    /// S58 放的被动对象(攻击框是一块很高的板)、普通怪物基础属性表一行(迷你怪物皮实,打不死);联网主角进度读的内存游戏数据里:角色脚本的 <c>[initial value]</c>(生命与魔法)、
    /// 两个职业各一份技能列表、两份 .skl(编号取自默认登记表,数值是编的)。别的规格不放这些,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithAttackSkills { get; } = new GunShotSpec(true, groundChain: true, attackSkills: true);

    /// <summary>M5a:同 <see cref="WithAttackSkills"/>,另有角色脚本的 <c>[attack speed]</c> 底数 <paramref name="baseValue"/> 与带 <c>[attack speed]</c> 的快枪(同 <see cref="WithAttackSpeed"/>):验"挥击倍率已含攻速、不乘两遍"。</summary>
    public static GunShotSpec WithAttackSkillsAndAttackSpeed(int baseValue)
    {
        if (baseValue <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(baseValue), baseValue, "底数要是正数(不写这个标签用别的规格)");
        }
        return new GunShotSpec(true, attackSpeedBase: baseValue, quickGun: true, groundChain: true, attackSkills: true);
    }

    /// <summary>
    /// M5a:同 <see cref="WithAttackSkills"/>,S58 的 <c>[static data]</c> 第 0 项(恢复毫秒)换成 <paramref name="recoveryMs"/>(可以是 0 或负数:验"负数当 0"的边界)。
    /// </summary>
    public static GunShotSpec WithAttackSkillsRecovery(int recoveryMs)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, attackRecoveryMs: recoveryMs);
    }

    /// <summary>
    /// M5a:同 <see cref="WithAttackSkills"/>,但"登记了没有消费者"的数据位(S58 的 [level info] 第 1 列、[static data] 第 1 与第 2 项与第 3 项的次数上限,
    /// S33 的 [level info] 第 2 到 5 列)全乘以 <paramref name="factor"/>:用来证明这些位只落表、改它们不影响任何行为(0、1、大于 1 各一份世界逐项比对)。
    /// </summary>
    public static GunShotSpec WithAttackSkillsUnwired(int factor)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, attackUnwiredFactor: factor);
    }

    /// <summary>
    /// 神枪手线 MS-1:同 <see cref="WithAttackSkills"/>,但 S33 的 [level info] 第 2、3、4 列(眩晕几率、等级、持续)在每一级上都改成给定的值
    /// (几率 1000 = 必中;等级 0 = 不做等级差修正;持续单位毫秒)。击退比率列(第 5 列)原样。用来摆"必定眩晕 / 从不眩晕 / 某个持续"的世界。
    /// </summary>
    public static GunShotSpec WithAttackSkillsStun(int chance, int level, int duration)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, attackStun: new[] { chance, level, duration });
    }

    /// <summary>
    /// 神枪手线 MS-1:同 <see cref="WithAttackSkills"/>,但只有 S33 的第 5 列(击退时间比率,仍只落表)乘以 <paramref name="factor"/>,眩晕三列原样:
    /// 用来证明这一列改了不影响任何行为。
    /// </summary>
    public static GunShotSpec WithAttackSkillsKnockback(int factor)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, attackKnockbackFactor: factor);
    }

    /// <summary>MS-1:S33 的眩晕三列(几率、等级、持续)的覆盖值;null 是用数据行里的原值(再乘 <see cref="AttackUnwiredFactor"/>)。</summary>
    public int[] AttackStun { get; }

    /// <summary>MS-1:S33 的击退比率列(第 5 列)的放大倍数,缺省 1。</summary>
    public int AttackKnockbackFactor { get; }

    /// <summary>
    /// M5c-1:枪手主动技能第一批的世界(<see cref="WithAttackSkills"/>)再加单发特殊射击(S46、S49,以及之后落地的 S48、S47)的技能目录:两个职业的技能列表多登记这些技能、各一份 .skl
    /// (编号取自默认登记表,耗蓝、冷却、[static data]、[level info] 全是编的数,见 <see cref="SpecialShotData"/>)。战斗用的 PVF 不需要新数据:特殊链用的是地面链已有的挥击与射击动作。
    /// 别的规格不放这些,夹具的数据与追加之前逐字节相同。
    /// </summary>
    public static GunShotSpec WithSpecialShots { get; } = new GunShotSpec(true, groundChain: true, attackSkills: true, specialShots: true);

    /// <summary>M5c-1:同 <see cref="WithSpecialShots"/>,另有角色脚本的 <c>[attack speed]</c> 底数 <paramref name="baseValue"/> 与带 <c>[attack speed]</c> 的快枪(同 <see cref="WithAttackSpeed"/>):验"挥击因子不乘攻击动画倍率"。</summary>
    public static GunShotSpec WithSpecialShotsAndAttackSpeed(int baseValue)
    {
        if (baseValue <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(baseValue), baseValue, "底数要是正数(不写这个标签用别的规格)");
        }
        return new GunShotSpec(true, attackSpeedBase: baseValue, quickGun: true, groundChain: true, attackSkills: true, specialShots: true);
    }

    /// <summary>
    /// M5c-1:同 <see cref="WithSpecialShots"/>,但"登记了没有消费者"的数据位(单发特殊射击各技能 [level info] 与 [static data] 里没人读的列与项)全乘以 <paramref name="factor"/>:
    /// 用来证明这些位只落表、改它们不影响任何行为(0、1、大于 1 各一份世界逐项比对)。
    /// </summary>
    public static GunShotSpec WithSpecialShotsUnwired(int factor)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, attackUnwiredFactor: factor, specialShots: true);
    }

    /// <summary>
    /// M5c-1:同 <see cref="WithSpecialShots"/>,但 S47(挥击变速)的冷却改成 <paramref name="coolMs"/> 毫秒(缺省 <see cref="SpecialShotData.S47CoolMs"/>):
    /// 验"冷却比普通链还短的技能,链的后几步按它自己的键放得出来"(<c>gunner-check special</c> 的冷却内样本只取冷却还没过的链步)。
    /// </summary>
    public static GunShotSpec WithSpecialShotsAndBoostCooldown(int coolMs)
    {
        return new GunShotSpec(true, groundChain: true, attackSkills: true, specialShots: true, boostCoolMs: coolMs);
    }

    /// <summary>
    /// M5c-1:同 <see cref="WithSpecialShots"/>,但 S48(S46 的别名入口)自己的脚本也带一个 <c>[consume MP]</c>(<paramref name="mp"/>,毫无来由的"干扰数"):
    /// 别名放出来耗的是被别名的 S46 的耗蓝(只一次),自己脚本里的耗蓝不是答案——缺省世界里 S48 自己没有耗蓝,分不出"只扣来源的"与"来源的再加自己的"。
    /// </summary>
    public static GunShotSpec WithSpecialShotsAndAnAliasOwnMp(int mp)
    {
        if (mp <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mp), mp, "干扰数要是正数(不要这个标签用别的规格)");
        }
        return new GunShotSpec(true, groundChain: true, attackSkills: true, specialShots: true, aliasOwnMp: mp);
    }

    /// <summary>M5c-1:S48 自己脚本里的耗蓝(干扰数),缺省 0 = 脚本里没有 <c>[consume MP]</c>(见 <see cref="WithSpecialShotsAndAnAliasOwnMp"/>)。</summary>
    public int AliasOwnMp { get; }

    /// <summary>M5c-1:S47 的冷却(毫秒),缺省 <see cref="SpecialShotData.S47CoolMs"/>。</summary>
    public int BoostCoolMs { get; }

    /// <summary>M5c-1:是否放单发特殊射击的技能目录(见 <see cref="WithSpecialShots"/>)。</summary>
    public bool SpecialShots { get; }

    /// <summary>M5a:是否放枪手主动技能第一批的合成数据(见 <see cref="WithAttackSkills"/>)。</summary>
    public bool AttackSkills { get; }

    /// <summary>M5a:未接线数据位的放大倍数,缺省 1(见 <see cref="WithAttackSkillsUnwired"/>)。</summary>
    public int AttackUnwiredFactor { get; }

    /// <summary>M5a:S58 的 <c>[static data]</c> 第 0 项(恢复毫秒),缺省 <see cref="AttackSkillData.S58RecoveryMs"/>。</summary>
    public int AttackRecoveryMs { get; }

    /// <summary>M3a(B):是否放地面 5 步链的数据(五个 <c>[etc motion]</c> 动作、编的连发长度、上/下射 .ptl、门控缺一条的枪)。</summary>
    public bool GroundChain { get; }

    /// <summary>M3a(B):<c>[etc motion]</c> 里被写成读不到的路径的那一个地面动作的下标(0 到 4);-1 是五个都读得到。</summary>
    public int BrokenGroundMotion { get; }
}

/// <summary>
/// 合成枪的子弹参数(手算期望值用的字面数)。五把标准枪,武器 <c>[sub type]</c> 0 到 4 各一把,每把的速度、俯仰角、寿命与伤害加成都不同,
/// 看得出"取的是哪一行":
/// <list type="table">
/// <item><description>0:速度 1000、俯仰 0、.ptl 寿命 500、落地消失、加成 10;</description></item>
/// <item><description>1:速度 800、俯仰 −30、寿命 400、落地消失、加成 20;</description></item>
/// <item><description>2:速度 600、俯仰 +30、寿命 600、没写落地方式(按穿透)、加成 30;</description></item>
/// <item><description>3:速度 500、俯仰 −45、.ptl 寿命 1000 但 .obj 的时限 700(取较短的)、没写落地方式、加成 40;</description></item>
/// <item><description>4:速度 400、俯仰 0、寿命 800、落地消失、加成 50。</description></item>
/// </list>
/// 子弹的攻击框是一块很高的板(x ∈ ±8、y ∈ ±8、z 从 −120 起高 400),不管主角发射时离地多高都够得着站在地上的怪物——命中测试不依赖跳跃的高度曲线。
/// </summary>
internal static class GunShots
{
    /// <summary>标准枪的武器 [sub type](0 到 4)。</summary>
    public static readonly int[] SubTypes = { 0, 1, 2, 3, 4 };

    public static readonly int[] Speed = { 1000, 800, 600, 500, 400 };

    public static readonly int[] PitchDegrees = { 0, -30, 30, -45, 0 };

    /// <summary>.ptl 的 [life time]。</summary>
    public static readonly int[] PtlLifeMs = { 500, 400, 600, 1000, 800 };

    /// <summary>.obj 的 [time limite];0 表示没写。</summary>
    public static readonly int[] ObjectLimitMs = { 0, 0, 0, 700, 0 };

    /// <summary>实际寿命(.ptl 与 .obj 取较短的)。</summary>
    public static readonly int[] LifeMs = { 500, 400, 600, 700, 800 };

    /// <summary>.ptl 写了 [landing type] [vanish]。</summary>
    public static readonly bool[] VanishOnGround = { true, true, false, false, true };

    /// <summary>子弹攻击信息(.atk)的 [damage bonus]。</summary>
    public static readonly int[] Bonus = { 10, 20, 30, 40, 50 };

    /// <summary>M4W(<see cref="GunShotSpec.WithFormulaBullets"/>):五把标准枪装备脚本里的 <c>[equipment physical attack]</c>(合成的随手数,与真实数据无关)。</summary>
    public const int FormulaGunPhysicalAttack = 100;

    // ---- M4W-F1(GunShotSpec.WithSeedSensitiveDamage):对种子敏感的伤害公式输入(全是虚构的小数,与真实数据无关;竞技场的种子敏感世界用同一份)。

    /// <summary>物理随机幅度 = 底 + 等级 × 系数(<c>[damage fomula constant]</c> 的第 5、6 项)。</summary>
    public const float SeedPhysicalSpreadBase = 11.35f;

    public const float SeedPhysicalSpreadRate = 0.45f;

    /// <summary>魔法随机幅度 = 底 + 等级 × 系数(第 11、12 项;与物理那一对不同,看得出取的是哪一对)。</summary>
    public const float SeedMagicalSpreadBase = 8.15f;

    public const float SeedMagicalSpreadRate = 0.35f;

    /// <summary>子弹攻击信息 <c>[critical hit]</c> 的中间值:暴击率 = 3 + 这个 + 装备暴击 − 抗性 = 50%。</summary>
    public const float SeedCritical = 47f;

    // ---- G-2b:跳射的节奏(合成,枪资料表一行十个整数里跳射用到的六个;每把枪各不相同,看得出"取的是哪一行、哪一个下标")。
    //      期望值全靠手算:男性、攻速倍率 1.0 时,起手 = 100 ÷ (挥击基数 ÷ 1000) 毫秒、tA = 开火延迟、tB = tA + 间隔、收枪 = 200 ÷ (收枪基数 ÷ 1000) 毫秒。

    /// <summary>每次起跳最多几发(整数 [1]):3、2、3、1、4。</summary>
    public static readonly int[] MaxShots = { 3, 2, 3, 1, 4 };

    /// <summary>跳射冲量(整数 [2])。</summary>
    public static readonly int[] Impulse = { 60, 30, 90, 150, 20 };

    /// <summary>开火延迟 tA(整数 [3],毫秒)。</summary>
    public static readonly int[] DelayMs = { 40, 30, 50, 60, 20 };

    /// <summary>开火后到可接下一发的间隔(整数 [4],毫秒;tB = tA + 它)。</summary>
    public static readonly int[] GapMs = { 60, 50, 70, 80, 40 };

    /// <summary>收枪动画的千分速度基数(整数 [5]):收枪 .ani 总长 200 毫秒 ÷ (基数 ÷ 1000)。</summary>
    public static readonly int[] HolsterBase = { 1000, 500, 800, 400, 1000 };

    /// <summary>挥击(起手)动画的千分速度基数(整数 [9]):起手 .ani 总长 100 毫秒 ÷ (基数 ÷ 1000)。</summary>
    public static readonly int[] SwingBase = { 1000, 500, 800, 2000, 1250 };

    /// <summary>资料表一行的十个整数:[0]、[6]、[7]、[8] 是编的(= 武器 [sub type] × 10 + 下标,看得出没有被解释),跳射用到的六个是上面的合成节奏(第 k 把标准枪各取各的;特殊的行与第 0 把一样)。</summary>
    public static int[] RowInts(int subType, bool ground = false)
    {
        int k = subType >= 0 && subType < SubTypes.Length ? subType : 0;
        var ints = new int[10];
        for (int i = 0; i < ints.Length; i++)
        {
            ints[i] = subType * 10 + i;
        }
        if (ground)
        {
            ints[0] = BurstLength[k];       // M3a:地面链的资料表带编的连发长度(别的规格 [0] 仍是占位)
        }
        ints[1] = MaxShots[k];
        ints[2] = Impulse[k];
        ints[3] = DelayMs[k];
        ints[4] = GapMs[k];
        ints[5] = HolsterBase[k];
        ints[9] = SwingBase[k];
        return ints;
    }

    // ---- M3a:地面 5 步链(合成,全是编的数)。地面链用到枪资料表一行的 [0](连发长度)、[3](tA)、[4](间隔)、[5](换弹速度基数)、[9](挥击速度基数),
    //      后四个沿用上面跳射的合成节奏(每把枪各不相同)。期望值全靠手算:男性、S = 1000(倍率 1.0)时,tA = 开火延迟、tB = tA + 间隔、换弹速度 = 换弹基数 ÷ 1000、挥击速度 = 挥击基数 ÷ 1000。

    /// <summary>连发长度(整数 [0]):5、4、6、2、7,普通发个数 = max(1, 它 − 2) = 3、2、4、1、5(第 3 把的长度不到 3,取的是"至少 1 发"的下限)。</summary>
    public static readonly int[] BurstLength = { 5, 4, 6, 2, 7 };

    /// <summary>第 k 把标准枪上射 .ptl 的速度:1000、900、800、700、600(下射的更慢,看得出取的是哪一份)。</summary>
    public static readonly int[] GroundUpSpeed = { 1000, 900, 800, 700, 600 };

    /// <summary>下射 .ptl 的速度。</summary>
    public static readonly int[] GroundDownSpeed = { 500, 450, 400, 350, 300 };

    /// <summary>上射 .ptl 的俯仰角:0、10、0、20、0。</summary>
    public static readonly int[] GroundUpPitch = { 0, 10, 0, 20, 0 };

    /// <summary>下射 .ptl 的俯仰角:−30、−40、−30、−45、−30(负为向下)。</summary>
    public static readonly int[] GroundDownPitch = { -30, -40, -30, -45, -30 };

    /// <summary>上/下射 .ptl 的寿命(毫秒),没写落地方式(按穿透)。</summary>
    public const int GroundLifeMs = 600;

    /// <summary>
    /// 地面链的五个动作(角色脚本 <c>[etc motion]</c> 的下标 0 到 4):连发 A 上射、连发 A 下射、终结弹 B 上射、终结弹 B 下射(各四帧:首帧定住、帧 1 与帧 2 是放行之后的动作、末帧定住),换弹(两帧)。
    /// 四个射击动作的首帧时长各差 1(<see cref="GroundHoldMs"/> + 1 到 + 4),用首帧时长就分得出此刻播的是哪一个;真数据的射击与换弹动作没有攻击框,这里也没有,
    /// 唯一的例外是连发 A 上射的帧 1、帧 2 各有一个虚构的宽攻击框(<see cref="GunnerShapedFixture.WideStrikeBox"/>),用来证明射击步里近战判定不看动画里的框。
    /// </summary>
    public const string ShootAUpAni = "animation/gs_ga_up.ani";

    public const string ShootADownAni = "animation/gs_ga_down.ani";

    public const string ShootBUpAni = "animation/gs_gb_up.ani";

    public const string ShootBDownAni = "animation/gs_gb_down.ani";

    public const string ReloadAni = "animation/gs_reload.ani";

    /// <summary>射击动作首帧与末帧的"定住"时长(代码不读它的长度:首帧一直停到放行,末帧停到换步)。</summary>
    public const int GroundHoldMs = 7000;

    /// <summary>射击动作放行之后的帧 1、帧 2 的时长:30、70(帧 1 在放行后 0 到 30 毫秒、帧 2 在 30 到 100 毫秒、之后是末帧)。</summary>
    public const int GroundShotFrame1Ms = 30;

    public const int GroundShotFrame2Ms = 70;

    /// <summary>换弹动作两帧的时长:90 + 130 = 220 毫秒(原速)。</summary>
    public const int ReloadFrame0Ms = 90;

    public const int ReloadFrame1Ms = 130;

    /// <summary>第 k 把标准枪的上射 / 下射 .ptl(完整的 PVF 路径;资料表里本来就写着这两个路径)。</summary>
    public static string UpPtl(int k) => "particle/gtest/up" + k + ".ptl";

    public static string DownPtl(int k) => "particle/gtest/down" + k + ".ptl";

    // ---- M3b-1:圆形散布(合成,全是编的数;只有 WithShootingFeel 的世界才有)。每份 .ptl 写 [rotation angle range type] [circle] 与 [rotation angle variable] 的第一个数 = 圆锥直径 v(度),
    //      半径上限 half = v / 2(整数除法);0 = 这份 .ptl 没有圆形项。三个槽的直径互不相同,看得出"取的是哪一份 .ptl"。

    /// <summary>第 k 把标准枪上射 .ptl 的圆锥直径:11、13、17、0、19(第 3 把没有圆形项)。半径上限 5、6、8、—、9。</summary>
    public static readonly int[] ScatterUp = { 11, 13, 17, 0, 19 };

    /// <summary>下射 .ptl 的圆锥直径:23、3、5、0、29。半径上限 11、1、2、—、14。</summary>
    public static readonly int[] ScatterDown = { 23, 3, 5, 0, 29 };

    /// <summary>跳射 .ptl 的圆锥直径:9、25、11、0、27。半径上限 4、12、5、—、13。</summary>
    public static readonly int[] ScatterJump = { 9, 25, 11, 0, 27 };

    /// <summary>特殊枪:范围类型写成 <c>[rectangle]</c>(直径 9 照样写着,可是不是圆形就不散布)。</summary>
    public const int ScatterRectangleSubType = 38;

    /// <summary>特殊枪:圆形项的直径是 0 → 不散布、不抽随机数。</summary>
    public const int ScatterZeroSubType = 39;

    /// <summary>特殊枪:圆形项的直径是 1 → 半径上限 0(整数除法):只抽方位角、不抽半径。</summary>
    public const int ScatterTinySubType = 40;

    /// <summary>特殊枪:[rotation angle] 的 x 分量(水平角)是 <see cref="YawBaseDegrees"/>,没有圆形项。</summary>
    public const int YawSubType = 41;

    public const int YawBaseDegrees = 20;

    /// <summary>四把特殊枪(行节奏与第 0 把标准枪一样,被动对象也用第 0 把的):每把的上射、下射、跳射三份 .ptl 写法相同。</summary>
    public static readonly int[] ScatterSpecialSubTypes = { ScatterRectangleSubType, ScatterZeroSubType, ScatterTinySubType, YawSubType };

    // ---- M3b-1(B):枪口火光与火枪烟尘的合成动画(只有 WithMuzzleEffects 一类的世界才有;单帧、不循环,时长是编的,与真实动画无关)。路径字面写出,不引用产品代码里的拼接:测试要验的就是那个拼接。

    /// <summary>每个合成火光动画的时长(毫秒,单帧)。</summary>
    public const int FlashMs = 70;

    /// <summary>每个合成烟尘动画的时长(毫秒,单帧)。</summary>
    public const int SmokeMs = 130;

    /// <summary>火光动画所在的目录(字面)。</summary>
    public const string FlashDirectory = "character/gunner/effect/animation/shooteffect/";

    /// <summary>烟尘动画所在的目录(字面)。</summary>
    public const string SmokeDirectory = "character/gunner/effect/animation/musketdust/";

    /// <summary>十二个火光动画的文件名(姿势前缀 up / down / jump × 枪种文件 pistol / musket / handcannon / bowgun 之中,枪种 0 到 4 实际用到的四个;去掉目录)。</summary>
    public static readonly string[] FlashFiles =
    {
        "uppistol.ani", "upmusket.ani", "uphandcannon.ani", "upbowgun.ani",
        "downpistol.ani", "downmusket.ani", "downhandcannon.ani", "downbowgun.ani",
        "jumppistol.ani", "jumpmusket.ani", "jumphandcannon.ani", "jumpbowgun.ani",
    };

    /// <summary>四个烟尘动画的文件名:小烟 1(上)、2(下)、3(跳)与大烟。</summary>
    public static readonly string[] SmokeFiles = { "musketdustsmall1.ani", "musketdustsmall2.ani", "musketdustsmall3.ani", "musketdustlarge.ani" };

    /// <summary>特殊枪(<paramref name="subType"/>)的第 <paramref name="slot"/>(<c>up</c>、<c>down</c>、<c>jump</c>)份 .ptl 的完整 PVF 路径。</summary>
    public static string ScatterSpecialPtl(int subType, string slot) => "particle/gtest/feel" + subType + slot + ".ptl";

    /// <summary>"门控缺一条"的枪(武器 [sub type]):下射 .ptl 读不到。</summary>
    public const int GroundNoDownSubType = 32;

    /// <summary>上射 .ptl 读不到。</summary>
    public const int GroundNoUpSubType = 33;

    /// <summary>整数块只有九个([9] 读不到):地面方案读不出,跳射也用不了的行。</summary>
    public const int GroundShortRowSubType = 34;

    /// <summary>上射槽是空串(读成"没有上射 .ptl")。</summary>
    public const int GroundEmptyUpSlotSubType = 35;

    /// <summary>下射槽是空串。</summary>
    public const int GroundEmptyDownSlotSubType = 36;

    /// <summary>变异补测:上射、下射 .ptl 都指向"后备"那份(<see cref="FallbackPtl"/>,被动对象没有 [attack info])的枪;地面子弹的攻击信息只能沿用空中攻击自己的。</summary>
    public const int GroundFallbackSubType = 37;

    /// <summary>上面五把"门控缺一条"的枪的武器 [sub type]。</summary>
    public static readonly int[] GroundGateSubTypes = { GroundNoDownSubType, GroundNoUpSubType, GroundShortRowSubType, GroundEmptyUpSlotSubType, GroundEmptyDownSlotSubType };

    /// <summary>女性的两个节奏系数(<c>data/skill/gunner.sd</c> 的 <c>[float]</c> 块,二进制能精确表示):开火延迟倍率 0.75、拔枪速度倍率 1.25。</summary>
    public const float FemaleShootDelayRate = 0.75f;

    public const float FemaleDrawSpeedRate = 1.25f;

    /// <summary>角色脚本 <c>[etc motion]</c> 里跳射的四个动作(下标 5 到 8):准备(单帧 10000 毫秒定住帧)、右手(2 帧各 50)、左手(2 帧各 50)、收枪(2 帧各 100);下标 0 到 4 是占位的假路径(读不到,不会被用)。</summary>
    public const string ReadyAni = "animation/gs_ready.ani";

    public const string RightAni = "animation/gs_right.ani";

    public const string LeftAni = "animation/gs_left.ani";

    public const string EndAni = "animation/gs_end.ani";

    public const int ReadyHoldMs = 10000;

    public const int HandFrameMs = 50;

    public const int EndFrameMs = 100;

    /// <summary>空中攻击自己的动画 <c>animation/jumpattack.ani</c> 的总长(夹具里一帧 100 毫秒):起手阶段播它。</summary>
    public const int OpeningAniMs = 100;

    /// <summary>被动对象编号(passiveobject.lst);第 k 把枪是 <c>ObjectIdBase + k</c>。</summary>
    public const int ObjectIdBase = 6100;

    /// <summary>"后备"枪(<see cref="FallbackSubType"/>)的被动对象没有 [attack info],用空中攻击自己的。</summary>
    public const int FallbackObjectId = 6126;

    /// <summary>行里写着 .ptl 路径、可是这个 .ptl 文件不存在的枪的 [sub type]:不射击。</summary>
    public const int MissingFileSubType = 20;

    /// <summary>被动对象没有 [attack info] 的枪的 [sub type]:能射击,伤害用空中攻击的攻击信息。</summary>
    public const int FallbackSubType = 26;

    /// <summary>M3a(A)"快枪"的武器 [sub type](只有 <see cref="GunShotSpec.WithAttackSpeed"/> 才放):行与第 0 把标准枪同形,装备脚本里写了 <c>[attack speed]</c>。</summary>
    public const int QuickSubType = 31;

    /// <summary>快枪装备脚本里的 <c>[attack speed]</c>(千分整数,随手写的数)。</summary>
    public const int QuickAttackSpeed = 120;

    /// <summary>
    /// "原地爆发"枪的武器 [sub type]:跳射 .ptl 里没有任何轴的运动(与本机数据里手炮的跳射同形:只有寿命、落地方式与一个被动对象),子弹留在枪口直到寿命到了;
    /// 被动对象用第 0 把标准枪的攻击信息(加成 <c>Bonus[0]</c>)。
    /// </summary>
    public const int StationarySubType = 27;

    public const int StationaryObjectId = 6127;

    public const int StationaryLifeMs = 360;

    public const string StationaryPtl = "particle/gtest/stationary.ptl";

    /// <summary>后备枪的速度、俯仰角、寿命(与第 0 把一样,只差攻击信息)。</summary>
    public const int FallbackSpeed = 1000;

    /// <summary>空中攻击自己的 [damage bonus](角色脚本里的 [jumpattack info]):与标准枪的加成都不同,看得出"用的是哪份攻击信息"。</summary>
    public const int JumpAttackBonus = 77;

    /// <summary>第 k 把标准枪的开枪声 A、B 标签。</summary>
    public static string FireSoundA(int k) => "gs_fire_" + k + "a";

    public static string FireSoundB(int k) => "gs_fire_" + k + "b";

    public static string HitSound(int k) => "gs_hit_" + k;

    public static string HeadHitSound(int k) => "gs_head_" + k;

    /// <summary>第 k 把标准枪的跳射 .ptl(完整的 PVF 路径)。</summary>
    public static string JumpPtl(int k) => "particle/gtest/jump" + k + ".ptl";

    public const string MissingPtl = "particle/gtest/missing.ptl";

    public const string FallbackPtl = "particle/gtest/jumpfallback.ptl";

    /// <summary>
    /// "光杆"跳射 .ptl(缺标签的退化):只有 x 轴直线、速度 <see cref="BareSpeed"/> 与 [object],没写 [rotation angle]、[life time]、[landing type];
    /// [object] 是第 k 把标准枪的被动对象(k = 0 没有时限,k = 3 的时限是 <c>ObjectLimitMs[3]</c>)。只有 k = 0 与 3 两个。
    /// </summary>
    public static string BarePtl(int k) => "particle/gtest/bare" + k + ".ptl";

    public const int BareSpeed = 900;

    // ---- 只给 HeroProjectileTemplate.Load 的单元测试用的"坏" .ptl(不挂任何武器):每一个都读不出子弹

    /// <summary>y 轴也在直线运动:不是"只沿 x 轴飞"。</summary>
    public const string NotHorizontalPtl = "particle/gtest/bad_vertical.ptl";

    /// <summary>x 轴速度是 0。</summary>
    public const string ZeroSpeedPtl = "particle/gtest/bad_zerospeed.ptl";

    /// <summary>[object type] 是动画,不是被动对象。</summary>
    public const string AnimationObjectPtl = "particle/gtest/bad_animation.ptl";

    /// <summary>没有 [object type] 与 [object]。</summary>
    public const string NoObjectPtl = "particle/gtest/bad_noobject.ptl";

    /// <summary>[object] 里写的编号不在 passiveobject.lst 里。</summary>
    public const string UnknownObjectPtl = "particle/gtest/bad_unknownid.ptl";

    /// <summary>被动对象的基础动画读不到。</summary>
    public const string NoAnimationPtl = "particle/gtest/bad_noani.ptl";

    /// <summary>被动对象没有 [basic motion]。</summary>
    public const string NoMotionPtl = "particle/gtest/bad_nomotion.ptl";

    /// <summary>被动对象的 [attack info] 指向的 .atk 不存在(用后备攻击信息)。</summary>
    public const string MissingAtkPtl = "particle/gtest/bad_noatk.ptl";

    /// <summary>[object] 里写了两对:第一对的数是 -1(动画项,不是被动对象编号,跳过),第二对才是被动对象编号(第 2 把标准枪的那个);俯仰角 +20,速度 700,寿命 300。</summary>
    public const string SecondEntryPtl = "particle/gtest/second.ptl";

    public const int SecondEntrySpeed = 700;

    public const int SecondEntryPitch = 20;

    public const int SecondEntryLifeMs = 300;

    // ---- G-2 步 6(变异测试暴露的缺口)追加的合成数据:全是新增的行、.ptl、被动对象与动画,前面那些枪的数据一个字节没动

    /// <summary>行在、可是第 3 个字符串(跳射 .ptl 的槽)是空串的枪的 [sub type]:读成"没有跳射 .ptl",不射击、也不抛异常。</summary>
    public const int NoJumpSlotSubType = 28;

    /// <summary>
    /// 武器脚本里 [equipment type] 写成大写 <c>[WEAPON]</c> 的枪的 [sub type]:行里用第 0 把标准枪的 .ptl;类型标签不分大小写(外观链各处都这样比),所以它照样是武器、照样射击。
    /// </summary>
    public const int CapitalTypeSubType = 29;

    /// <summary>只有 y 轴在直线飞、x 轴与 z 轴不动:既不是"只沿 x 轴的直线",也不是"三个轴都不动",读不出子弹。</summary>
    public const string OnlyYPtl = "particle/gtest/bad_onlyy.ptl";

    /// <summary>只有 z 轴在直线飞、x 轴与 y 轴不动:同上。</summary>
    public const string OnlyZPtl = "particle/gtest/bad_onlyz.ptl";

    /// <summary>落地方式写成 [slide]、[stop]、[pierce] 的 .ptl(<see cref="OtherLandings"/> 里的词):速度 500、俯仰 −45、寿命 500、被动对象是第 0 把标准枪的;占位都按穿透(落地不消失)。</summary>
    public static string LandingPtl(string kind) => "particle/gtest/land_" + kind + ".ptl";

    public static readonly string[] OtherLandings = { "slide", "stop", "pierce" };

    /// <summary>[object] 里有两个有效编号(第 1 把与第 4 把标准枪的被动对象):取第一个,所以伤害加成是 <c>Bonus[1]</c>。</summary>
    public const string TwoValidPtl = "particle/gtest/twovalid.ptl";

    /// <summary>被动对象的编号是 0(有效编号;只有负数才是"没有"):这个被动对象用第 0 把标准枪的攻击信息。</summary>
    public const string ZeroIdPtl = "particle/gtest/zeroid.ptl";

    public const int ZeroObjectId = 0;

    /// <summary>被动对象的基础动画读得到、可是一帧也没有。</summary>
    public const string NoFramesPtl = "particle/gtest/bad_noframes.ptl";

    public const int NoFramesObjectId = 6162;

    /// <summary>
    /// G-2b 追加:被动对象的基础动画只有一帧(循环、带攻击框):读得出、也能飞能打(G-2 变异测试里唯一没杀掉的变异体——把"一帧也没有"的判断改成"帧数不多于一"——就出在这里)。
    /// 速度 500、俯仰 0、寿命 500、落地消失,被动对象用第 0 把标准枪的攻击信息。
    /// </summary>
    public const string SingleFramePtl = "particle/gtest/oneframe.ptl";

    public const int SingleFrameObjectId = 6164;

    /// <summary>
    /// G-2b 追加:陡射枪(武器 [sub type] <see cref="SteepSubType"/>,资料表里的行节奏与第 0 把标准枪一样):速度 <see cref="SteepSpeed"/>、俯仰 <see cref="SteepPitch"/>°、
    /// 寿命 <see cref="SteepLifeMs"/>、落地消失,被动对象用第 0 把标准枪的攻击信息。子弹从离地一百多像素的枪口斜着往下打,在寿命到之前落地消失
    /// (五把标准枪里没有哪一把在寿命里落得了地,<c>gunner-check shoot</c> 的"落地"这个消失原因就靠它测)。
    /// </summary>
    public const int SteepSubType = 30;

    public const int SteepObjectId = 6165;

    public const string SteepPtl = "particle/gtest/steep.ptl";

    public const int SteepSpeed = 500;

    public const int SteepPitch = -45;

    public const int SteepLifeMs = 1000;

    /// <summary>
    /// 被动对象写了 [on end of animation]、动画是两帧各 100 毫秒不循环的(总长 200 毫秒),.ptl 寿命 <see cref="AnimEndPtlLifeMs"/>(比动画长):子弹在动画播完时(200 毫秒)消失,不等寿命。
    /// </summary>
    public const string AnimEndPtl = "particle/gtest/animend.ptl";

    public const int AnimEndObjectId = 6160;

    public const int AnimEndPtlLifeMs = 1000;

    /// <summary>同上,可是动画是循环的(永远播不完):写了 [on end of animation] 也不因此消失,一直飞到 .ptl 的寿命 <see cref="AnimEndPtlLifeMs"/>。</summary>
    public const string AnimEndLoopingPtl = "particle/gtest/animendloop.ptl";

    public const int AnimEndLoopingObjectId = 6161;

    /// <summary>
    /// 攻击框左右不对称的子弹:框 x 从 −2 起宽 24(朝右 x ∈ [x − 2, x + 22]、朝左镜像成 [x − 22, x + 2]),y 从 −8 起深 16,z 从 −120 起高 400;
    /// 速度 500、寿命 500、被动对象用第 0 把标准枪的攻击信息。
    /// </summary>
    public const string AsymPtl = "particle/gtest/asym.ptl";

    public const int AsymObjectId = 6163;

    /// <summary>
    /// 可破坏的木桶(只有 <see cref="GunnerLookWorld.CreateSessionWithCrates"/> 会把它摆进房间):打 1 下就碎,受击框 x 从 −10 起宽 40、y 从 −6 起深 12、z 从 0 起高 60,
    /// 摆在 y = 100;受击声 <see cref="CrateHitSound"/>、破坏声 <see cref="CrateCrashSound"/>。
    /// </summary>
    public const int CrateObjectId = 6170;

    public const string CrateHitSound = "gs_crate_hit";

    public const string CrateCrashSound = "gs_crate_crash";
}
