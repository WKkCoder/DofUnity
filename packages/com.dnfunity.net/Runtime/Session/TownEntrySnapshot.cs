namespace Dnf.Net.Session
{
    /// <summary>
    /// "登录 → 选角 → 进城"回程明文帧解析出的只读快照(E-358、E-359)。
    /// 原则:只收明文帧里确有把握的字段;没把握的保持为空(<c>null</c>),缺口逐项写在对应属性的说明里。
    /// 由 <see cref="TownEntryParser"/> 生成;这个类没有任何可写成员,也不持有帧数据。
    /// </summary>
    public sealed class TownEntrySnapshot
    {
        /// <summary>什么也没解出来的快照(没有帧、全是未知帧号或全部错位时:各字段为空/假/0)。</summary>
        public static readonly TownEntrySnapshot Empty = new TownEntrySnapshot(null, false, null, null, null, null, null, 0, 0, 0);

        internal TownEntrySnapshot(int? slot, bool enterComplete, int? level, int? job, int? growType, int? serverHour, int? serverMinute,
            int framesSeen, int framesParsed, int framesMalformed)
            : this(slot, enterComplete, level, job, growType, serverHour, serverMinute, framesSeen, framesParsed, framesMalformed, null)
        {
        }

        internal TownEntrySnapshot(int? slot, bool enterComplete, int? level, int? job, int? growType, int? serverHour, int? serverMinute,
            int framesSeen, int framesParsed, int framesMalformed, int? selectedEquipCount)
        {
            Slot = slot;
            EnterComplete = enterComplete;
            Level = level;
            Job = job;
            GrowType = growType;
            SelectedEquipCount = selectedEquipCount;
            ServerHour = serverHour;
            ServerMinute = serverMinute;
            FramesSeen = framesSeen;
            FramesParsed = framesParsed;
            FramesMalformed = framesMalformed;
        }

        // ---- 目标字段一:槽号(请求侧给定) ----

        /// <summary>
        /// 进城用的槽号。<b>不是从明文帧里解析出来的</b>:选角成功回包被封进 561 信封,明文回程里没有任何一帧回显槽号,
        /// 所以这个值就是调用方给 <see cref="TownEntryParser.Parse"/> 的选角请求槽号(没给就是 null)。
        /// 下面的等级、职业、成长类型正是用它去角色列表里挑"当前选中"的那一条。
        /// </summary>
        public int? Slot { get; }

        // ---- 目标字段二到四:用户信息通知(类 0、包号 2,模式 2 角色选择列表)里选中槽位那一条 ----

        /// <summary>
        /// 角色等级(0 到 255)。来自用户信息通知(类 0、包号 2,模式 2 的角色选择列表,见 <see cref="UserInfoParser"/>)里
        /// <b>选中槽位</b>(<see cref="Slot"/>,按条目在列表里的位置取)对应条目的 level 字节;服务端的等级是 u16,包里只写低字节。
        /// 下面三种情况保持 null,不猜:没收到这个包;没有选中槽位(<see cref="Slot"/> 为 null)或槽位不在列表里;这一帧读不通(错位,计入 <see cref="FramesMalformed"/>)。
        /// 容易读错的一处:类 0、包号 182 的条目里有形似等级、职业的 u8,但那是排行榜里别人的角色(条目名字互异),不能当本人字段。
        /// 在线流程:该包的应答在真实进城流里被封进 561 信封(E-358);<see cref="OnlineTownEntry"/> 进城后把登录回包窗口、登录后拉角色列表那一步的窗口、
        /// 选角窗口与尾窗口的帧都交给解析器,所以信封由会话层拆开、内层帧紧跟在信封帧后面交付的话,这三项会被填上。
        /// 仍可能是 null 的情形:信封没拆开;或内层的包号 2 帧仍是压缩态(会话层不解压内层,压缩字节的首字节不是模式 2,按错位计入 <see cref="FramesMalformed"/>);
        /// 或选角之前列表应答没有到达(窗口内没等到)。
        /// </summary>
        public int? Level { get; }

        /// <summary>
        /// 职业编号(角色信息偏移 0 的那一项,E-046;0 到 255)。来源、取法与保持 null 的情形同 <see cref="Level"/>。
        /// </summary>
        public int? Job { get; }

        /// <summary>
        /// 成长类型(转职方向,0 是转职前;角色信息偏移 0xc 的那一项,E-046)。来源与保持 null 的情形同 <see cref="Level"/>。
        /// 取的是条目里成长类型字节的<b>低 4 位</b>(一转),不是整个字节:客户端把这个字节拆成低 4 位与 bit4 到 bit6 两段、丢弃 bit7,
        /// 本仓库里"成长类型"一贯指转职方向(0 是转职前),对应第一段;第二段(二转)在客户端的消费者没读到,不并进这一项,
        /// 记录里保留着(<see cref="UserInfoEntry.SecondGrowType"/>、<see cref="UserInfoEntry.GrowTypeByte"/>)。依据见 <see cref="TownEntryParser"/> 的说明。
        /// </summary>
        public int? GrowType { get; }

        /// <summary>
        /// 角色选择列表里<b>选中槽位</b>那一条记录带的紧凑装备记录条数(<see cref="UserInfoEntry.Equips"/> 的个数,0 起;只是个数,不含任何装备内容)。
        /// 来源、取法与保持 null 的情形同 <see cref="Level"/>(同一条记录、同一次读通:这几项要么一起被填上,要么一起保持 null)。
        /// 给探针的外观计数行用(列表里有几件、自己的详细视图里有几件,两边对照);不参与任何业务判断。
        /// </summary>
        public int? SelectedEquipCount { get; }

        // ---- 缺口:明文里没有承载帧(恒为 null) ----

        /// <summary>
        /// 区域编号(进城落脚的村庄/区域)。<b>缺口,本版恒为 null。</b>据服务端静态读码,选角成功回包(类 1、包号 4)里有一个村庄字节,
        /// 但该回包被封进信封;区域类通知(类 0、包号 23)不在进城流内,要等客户端进区之后才下发。
        /// </summary>
        public int? AreaId => null;

        // ---- 明文里确认下来的字段 ----

        /// <summary>
        /// 是否见到进城完成通知(类 0、包号 124,空载荷;E-359)。只认包类与包号,不看载荷。
        /// </summary>
        public bool EnterComplete { get; }

        /// <summary>
        /// 服务端时间同步通知(类 0、包号 300,载荷 u16 时 + u16 分)里的"时"(0 到 23);没收到或这一帧错位为 null。
        /// 证据级别:字段序来自服务端静态读码,实测一帧的时与分都与探针落盘时刻吻合(单样本)。该通知由外部调度服务器触发(E-309),不保证出现。
        /// </summary>
        public int? ServerHour { get; }

        /// <summary>时间同步通知里的"分"(0 到 59);规则同 <see cref="ServerHour"/>。</summary>
        public int? ServerMinute { get; }

        // ---- 诊断计数(给集成方看布局是否漂移,不参与业务判断) ----

        /// <summary>解析器看过的帧数(空引用的列表项不算)。</summary>
        public int FramesSeen { get; }

        /// <summary>被认出并成功读出字段的帧数。</summary>
        public int FramesParsed { get; }

        /// <summary>
        /// 包号认得但载荷太短或取值不合(错位)、被跳过的帧数;持续非 0 说明布局与实测不一致。
        /// 用户信息通知(包号 2)在这里还包括:没有选中槽位、槽位不在列表里、模式不是 2(本版只实现模式 2)。
        /// </summary>
        public int FramesMalformed { get; }
    }
}
