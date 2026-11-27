using System.Text.RegularExpressions;

namespace Dnf.Play.Tests;

/// <summary>
/// M-06:存档类(角色存档与仓库存档)读写失败时留下的说明会被宿主原样写进玩家日志(DNF_SAVE problem …)。
/// 以前拼的是 e.Message——文件类异常的消息里带完整的本机路径;现在只留"异常类型名 at 抛出处"。
/// 每个失败点都用真的文件系统失败触发(挡路的文件、占着名字的目录、没有读权限的文件),原来的消息里都带这次测试用的临时目录;
/// 断言:前面的中文说明还在、后面是"XxxException at 某处"的固定形状、临时目录与它的名字都不出现。
/// </summary>
public sealed class SaveStoreFailureTextTests : IDisposable
{
    private const string Marker = "dnf-save-failure-text-";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Marker + Guid.NewGuid().ToString("N"));

    public SaveStoreFailureTextTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private static HeroSave AHeroSave()
    {
        return new HeroSave { Level = 3 };
    }

    private static StorageSave AStorageSave()
    {
        return new StorageSave { AccountCapacity = 8, AccountGold = 1 };
    }

    /// <summary>尾部那段说明:不含本机路径(临时目录与它的名字),也不含源文件与行号的痕迹。</summary>
    private void AssertNoLocalDetail(string text)
    {
        Assert.DoesNotContain(_dir, text);
        Assert.DoesNotContain(Marker, text);
        Assert.DoesNotContain(".cs", text);
        Assert.DoesNotContain("line ", text);
    }

    // ------------------------------------------------------------------ 写失败(Save)

    [Fact]
    public void A_hero_save_that_cannot_be_written_reports_only_the_exception_type_and_site()
    {
        string blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "i am a file");
        var store = new FileHeroSaveStore(Path.Combine(blocker, "hero.sav"));      // "目录"其实是个文件

        Assert.False(store.Save(AHeroSave(), out string error));

        Assert.Matches(new Regex(@"^写存档失败:[A-Za-z]+Exception at [^\s]+$"), error);
        AssertNoLocalDetail(error);
        Assert.DoesNotContain("blocker", error);
    }

    [Fact]
    public void A_storage_save_that_cannot_be_written_reports_only_the_exception_type_and_site()
    {
        string blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "i am a file");
        var store = new FileStorageSaveStore(Path.Combine(blocker, "storage.txt"));

        Assert.False(store.Save(AStorageSave(), out string error));

        Assert.Matches(new Regex(@"^写仓库存档失败:[A-Za-z]+Exception at [^\s]+$"), error);
        AssertNoLocalDetail(error);
        Assert.DoesNotContain("blocker", error);
    }

    // ------------------------------------------------------------------ 坏档复制失败(Load 里的 .bad)

    [Fact]
    public void A_broken_hero_save_whose_bad_copy_cannot_be_made_reports_only_the_exception_type_and_site()
    {
        string file = Path.Combine(_dir, "hero.sav");
        File.WriteAllText(file, "DNFUNITY-SAVE 1\nlevel abc\n");
        Directory.CreateDirectory(file + ".bad");                                   // 占着 .bad 的名字,复制过去必失败

        Assert.Null(new FileHeroSaveStore(file).Load(out string note));

        Assert.StartsWith("存档读不懂(", note);
        Assert.Contains("已复制成 hero.sav.bad(复制失败:", note);                  // 原有的说明与文件名(不含目录)还在
        Assert.Matches(new Regex(@"\(复制失败:[A-Za-z]+Exception at [^\s)]+\)$"), note);
        AssertNoLocalDetail(note);
    }

    [Fact]
    public void A_broken_storage_save_whose_bad_copy_cannot_be_made_reports_only_the_exception_type_and_site()
    {
        string file = Path.Combine(_dir, "storage.txt");
        File.WriteAllText(file, "garbage");
        Directory.CreateDirectory(file + ".bad");

        Assert.Null(new FileStorageSaveStore(file).Load(out string note));

        Assert.StartsWith("仓库存档读不懂(", note);
        Assert.Contains("已复制成 storage.txt.bad(复制失败:", note);
        Assert.Matches(new Regex(@"\(复制失败:[A-Za-z]+Exception at [^\s)]+\)$"), note);
        AssertNoLocalDetail(note);
    }

    // ------------------------------------------------------------------ 读失败(Load)

    /// <summary>去掉读权限;本机以管理员身份跑、或系统不支持改权限时,文件仍读得出来,这条测试没有可测的失败,直接返回。</summary>
    private static bool TryMakeUnreadable(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            File.ReadAllText(file);
            return false;
        }
        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
        {
            return true;
        }
    }

    [Fact]
    public void An_unreadable_hero_save_reports_only_the_exception_type_and_site()
    {
        string file = Path.Combine(_dir, "hero.sav");
        File.WriteAllText(file, "x");
        if (!TryMakeUnreadable(file))
        {
            return;
        }

        Assert.Null(new FileHeroSaveStore(file).Load(out string note));

        Assert.Matches(new Regex(@"^读存档失败:[A-Za-z]+Exception at [^\s]+$"), note);
        AssertNoLocalDetail(note);
        Assert.DoesNotContain("hero.sav", note);
    }

    [Fact]
    public void An_unreadable_storage_save_reports_only_the_exception_type_and_site()
    {
        string file = Path.Combine(_dir, "storage.txt");
        File.WriteAllText(file, "x");
        if (!TryMakeUnreadable(file))
        {
            return;
        }

        Assert.Null(new FileStorageSaveStore(file).Load(out string note));

        Assert.Matches(new Regex(@"^读仓库存档失败:[A-Za-z]+Exception at [^\s]+$"), note);
        AssertNoLocalDetail(note);
        Assert.DoesNotContain("storage.txt", note);
    }
}
