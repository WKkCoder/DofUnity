using System.Reflection;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 分阶段会话构造时把入参逐字段抄进一份私有副本,会话内部的 <see cref="OnlineTownEntry"/> 用的是这份副本。
/// 新增公开设置项而这里漏抄,它在 <c>RunAsync</c> 与分阶段会话里就悄悄失效(物品类型回调就漏过一次,被变异自检与读码发现)。
/// 与 <see cref="OnlineEntrySettingsCloneTests"/> 同款:用反射逐个公开设置项检查,新增任何设置项而副本里没带上,这里就失败。
/// </summary>
public sealed class OnlineClientSessionSettingsCopyTests
{
    private static OnlineEntrySettings PrivateCopyOf(OnlineClientSession session)
    {
        FieldInfo field = typeof(OnlineClientSession).GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsType<OnlineEntrySettings>(field.GetValue(session));
    }

    [Fact]
    public void The_private_copy_carries_every_public_setting_including_the_credentials()
    {
        OnlineEntrySettings source = OnlineEntrySettingsCloneTests.Populated();

        using var session = new OnlineClientSession(source);
        OnlineEntrySettings copy = PrivateCopyOf(session);

        Assert.NotSame(source, copy);
        foreach (PropertyInfo property in OnlineEntrySettingsCloneTests.Settings())
        {
            object original = property.GetValue(source);
            object copied = property.GetValue(copy);
            if (property.PropertyType == typeof(byte[]))
            {
                Assert.Equal((byte[])original, (byte[])copied);
            }
            else if (property.PropertyType.IsValueType || property.PropertyType == typeof(string))
            {
                Assert.True(Equals(original, copied), "会话私有副本漏抄了设置项 " + property.Name);
            }
            else
            {
                Assert.True(ReferenceEquals(original, copied), "会话私有副本漏抄了设置项 " + property.Name);
            }
        }
    }

    [Fact]
    public void A_defaulted_source_gives_a_defaulted_copy()
    {
        var source = new OnlineEntrySettings();

        using var session = new OnlineClientSession(source);
        OnlineEntrySettings copy = PrivateCopyOf(session);

        foreach (PropertyInfo property in OnlineEntrySettingsCloneTests.Settings())
        {
            object expected = property.GetValue(source);
            object actual = property.GetValue(copy);
            if (property.PropertyType == typeof(byte[]))
            {
                Assert.Equal((byte[])expected, (byte[])actual);
            }
            else
            {
                Assert.Equal(expected, actual);
            }
        }
    }
}
