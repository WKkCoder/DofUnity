using System;
using System.Collections.Generic;
using Dnf.Data;
using Dnf.Render;

// 本项目自己的设计(G-1b,神枪手线):联网枪手进副本也要穿服务端下发的武器与时装。
// 城镇里一件装备"画得出来"只看第 0 帧(城镇主角只有站立、行走、奔跑),副本里主角还要出拳(普攻、冲刺攻击、空中攻击)、跳、受击、倒地、放增益,
// 这些动作用到的帧号比城镇的多得多;一件装备的图片帧数不够某个动作用到的帧号,画面上就会在那个动作的那几帧里缺一块。
// 所以副本换装在城镇那一关之外再加一关:这件装备对副本里用到的每个动作都画得全,才穿;否则整件跳过(保持基础外观)。规则做成可注入的 IAvatarLookRule,
// 城镇会话(AvatarSession 的 ForJob)不给规则就是原来的行为,一字不变。
namespace Dnf.Play
{
    /// <summary>
    /// 换装会话在城镇那一关(<see cref="AvatarWardrobe.CanShow"/>、<see cref="HeroLook.HasShowableLayers"/>)之外多问的一关:这件装备能不能穿。
    /// 只在联网枪手进副本的会话里给(<see cref="DungeonLookRule"/>);不给就是城镇的老行为。
    /// </summary>
    public interface IAvatarLookRule
    {
        /// <summary>这把武器能不能穿。不能就当"画不出来":整把跳过、保持空手。</summary>
        bool AllowsWeapon(AvatarItem weapon);

        /// <summary>这件时装(部位 <paramref name="part"/>)能不能穿。不能就当"画不出来":整件跳过、该部位保持基础外观。</summary>
        bool AllowsAvatar(AvatarItem avatar, int part);
    }

    /// <summary>
    /// 副本里主角用到的动作种类(每个种类对应角色脚本里的一个或几个动作标签)。数值是位号:<see cref="DungeonLookRule.MissingMotions"/> 的结果里第 n 位就是第 n 号种类缺。
    /// </summary>
    public enum DungeonMotionKind
    {
        /// <summary>[rest motion]:清场后的站立。</summary>
        Rest = 0,

        /// <summary>[waiting motion]:战斗站立(副本主角的起始动作)。</summary>
        Waiting = 1,

        /// <summary>[move motion]:行走。</summary>
        Move = 2,

        /// <summary>[dash motion]:奔跑与冲刺。</summary>
        Dash = 3,

        /// <summary>[attack motion]:普攻各段。</summary>
        Attack = 4,

        /// <summary>[dashattack motion]:冲刺攻击。</summary>
        DashAttack = 5,

        /// <summary>[jump motion]:跳跃(含后跳,后跳是跳跃状态的特殊参数)。</summary>
        Jump = 6,

        /// <summary>[jumpattack motion]:空中攻击。</summary>
        JumpAttack = 7,

        /// <summary>[damage motion 1]、[damage motion 2]:受击。</summary>
        Damage = 8,

        /// <summary>[down motion]:倒地(含倒地起身)。</summary>
        Down = 9,

        /// <summary>[buff motion]:增益施法。</summary>
        Buff = 10,
    }

    /// <summary>副本里主角的一个动作:种类、动画路径,以及这个动画用到的 IMG 帧号(去重、升序、都不小于 0)。</summary>
    public sealed class DungeonMotion
    {
        public DungeonMotion(DungeonMotionKind kind, string path, IEnumerable<int> frames)
        {
            if (frames == null)
            {
                throw new ArgumentNullException(nameof(frames));
            }
            Kind = kind;
            Path = path;
            var sorted = new SortedSet<int>();
            foreach (int frame in frames)
            {
                if (frame >= 0)
                {
                    sorted.Add(frame);
                }
            }
            var list = new List<int>(sorted);
            Frames = list;
            MaxFrame = list.Count == 0 ? -1 : list[list.Count - 1];
        }

        public DungeonMotionKind Kind { get; }

        /// <summary>动画的 PVF 路径(小写斜杠);测试里直接造的可以是任意标记名。</summary>
        public string Path { get; }

        /// <summary>这个动画用到的 IMG 帧号,去重、升序。</summary>
        public IReadOnlyList<int> Frames { get; }

        /// <summary>用到的最大帧号;没有任何帧是 -1。一个图层要画全这个动作,帧数必须大于它。</summary>
        public int MaxFrame { get; }
    }

    /// <summary>
    /// 副本里主角用到的全部动作(按角色脚本读,每个种类可有几个动画)。读法与 <see cref="TownHero"/> 加载动作的一致:每个标签取脚本里<b>第一次出现</b>的那一行,
    /// 动画路径相对角色脚本目录解析;动画读不出或没有帧的当它不存在(主角做不出这个动作,也就没有这个动作的画面要覆盖)。
    /// <para>
    /// 不含:[sit motion](只有潜水类技能用)与 [etc motion](技能动作,枪手的技能表还是空的,见 G-1);这两个以后要用到时在 <see cref="Sources"/> 里加。
    /// </para>
    /// </summary>
    public sealed class DungeonMotionSet
    {
        /// <summary>动作种类的个数(<see cref="DungeonMotionKind"/> 的取值是 0 到 <see cref="KindCount"/> − 1)。</summary>
        public const int KindCount = 11;

        // 标签、种类、这个标签是不是把所有字符串都当动画(只有 [attack motion] 有好几段)
        private static readonly (string Tag, DungeonMotionKind Kind, bool All)[] Sources =
        {
            ("[rest motion]", DungeonMotionKind.Rest, false),
            ("[waiting motion]", DungeonMotionKind.Waiting, false),
            ("[move motion]", DungeonMotionKind.Move, false),
            ("[dash motion]", DungeonMotionKind.Dash, false),
            ("[attack motion]", DungeonMotionKind.Attack, true),
            ("[dashattack motion]", DungeonMotionKind.DashAttack, false),
            ("[jump motion]", DungeonMotionKind.Jump, false),
            ("[jumpattack motion]", DungeonMotionKind.JumpAttack, false),
            ("[damage motion 1]", DungeonMotionKind.Damage, false),
            ("[damage motion 2]", DungeonMotionKind.Damage, false),
            ("[down motion]", DungeonMotionKind.Down, false),
            ("[buff motion]", DungeonMotionKind.Buff, false),
        };

        private static readonly string[] KindNames =
        {
            "rest", "waiting", "move", "dash", "attack", "dashattack", "jump", "jumpattack", "damage", "down", "buff",
        };

        public DungeonMotionSet(IEnumerable<DungeonMotion> motions)
        {
            if (motions == null)
            {
                throw new ArgumentNullException(nameof(motions));
            }
            Motions = new List<DungeonMotion>(motions);
        }

        public IReadOnlyList<DungeonMotion> Motions { get; }

        /// <summary>种类的英文短名(报告、统计用);越界返回 "unknown"。</summary>
        public static string KindName(DungeonMotionKind kind)
        {
            int at = (int)kind;
            return (uint)at < (uint)KindNames.Length ? KindNames[at] : "unknown";
        }

        /// <summary>读角色脚本 <paramref name="chrPath"/> 里副本用到的全部动作。角色脚本不在抛 <see cref="DnfFormatException"/>。</summary>
        public static DungeonMotionSet Read(DnfAssets assets, string chrPath)
        {
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            ScriptLine[] doc = assets.ReadScript(chrPath);
            if (doc == null)
            {
                throw new DnfFormatException("PVF 里没有角色脚本: " + chrPath);
            }
            var motions = new List<DungeonMotion>();
            foreach ((string tag, DungeonMotionKind kind, bool all) in Sources)
            {
                ScriptLine line = FirstLineOf(doc, tag);
                if (line == null)
                {
                    continue;
                }
                foreach (ScriptValue value in line.Values)
                {
                    if (value.Kind != ScriptValueKind.String || string.IsNullOrEmpty(value.Text))
                    {
                        continue;
                    }
                    string path = PvfPath.ResolveRelativeTo(chrPath, value.Text);
                    AniFile ani = assets.LoadAni(path);
                    if (ani != null && ani.Frames.Length > 0)
                    {
                        var frames = new List<int>(ani.Frames.Length);
                        foreach (AniFrame frame in ani.Frames)
                        {
                            frames.Add(frame.FrameIndex);
                        }
                        motions.Add(new DungeonMotion(kind, path, frames));
                    }
                    if (!all)
                    {
                        break;
                    }
                }
            }
            return new DungeonMotionSet(motions);
        }

        private static ScriptLine FirstLineOf(ScriptLine[] doc, string tag)
        {
            foreach (ScriptLine line in doc)
            {
                if (line.TagIs(tag))
                {
                    return line;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// 副本换装的"动作覆盖"规则(G-1b):一件装备(武器或时装)的每个图层,图片帧数都得够副本里每个动作用到的最大帧号,这件装备才算能穿;
    /// 皮肤类时装看的是它换上的那张身体图。图层没有图片路径、IMG 不存在、是旧版 IMG,都算每个动作都缺。
    /// 只用帧表判断(<see cref="DnfAssets.FrameCountOf"/>),不解码像素;与城镇那一关(第 0 帧画得出来)是两关,互相独立。
    /// </summary>
    public sealed class DungeonLookRule : IAvatarLookRule
    {
        private readonly DnfAssets _assets;
        private readonly AvatarClass _class;
        private readonly DungeonMotionSet _motions;

        public DungeonLookRule(DnfAssets assets, AvatarClass cls, DungeonMotionSet motions)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _class = cls ?? throw new ArgumentNullException(nameof(cls));
            _motions = motions ?? throw new ArgumentNullException(nameof(motions));
        }

        public DungeonMotionSet Motions => _motions;

        /// <summary>
        /// 这件装备在哪些动作种类上画不全:返回位掩码(第 <see cref="DungeonMotionKind"/> 号位为 1 就是那个种类缺),0 是每个动作都画得全。
        /// 一个种类里只要有一个动画的某一帧缺就算缺。
        /// </summary>
        public int MissingMotions(AvatarItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            int mask = 0;
            if (item.IsSkin)
            {
                mask |= MissingOn(_class.BodyImage(item.AvatarNumber));
            }
            else
            {
                foreach (AvatarLayer layer in item.Layers)
                {
                    mask |= MissingOn(layer.ImagePath);
                }
            }
            return mask;
        }

        public bool AllowsWeapon(AvatarItem weapon)
        {
            return MissingMotions(weapon) == 0;
        }

        public bool AllowsAvatar(AvatarItem avatar, int part)
        {
            return MissingMotions(avatar) == 0;
        }

        /// <summary>这张图在哪些动作种类上帧数不够。</summary>
        private int MissingOn(string imagePath)
        {
            int count = imagePath == null ? -1 : _assets.FrameCountOf(imagePath);
            int mask = 0;
            foreach (DungeonMotion motion in _motions.Motions)
            {
                if (motion.MaxFrame >= count)
                {
                    mask |= 1 << (int)motion.Kind;
                }
            }
            return mask;
        }
    }
}
