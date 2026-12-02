using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Whose a name is, as a writer: a person's, a key's, both, or nobody's. Asked
/// of the two tables once, and answered from memory after that.
/// </summary>
public class IssueTextWriterDirectoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task APersonInPeople_IsAPerson_AndAKeyInApiKeys_IsAKey()
    {
        var directory = await BuildAsync(db =>
        {
            db.Add(NewPerson("Ada"));
            db.Add(NewKey("Claude"));
        });

        Assert.Equal(WriterKind.Person, directory.KindOf("Ada"));
        Assert.Equal(WriterKind.Key, directory.KindOf("Claude"));
    }

    [Fact]
    public async Task ARevokedKey_IsStillAKey()
    {
        var directory = await BuildAsync(db => db.Add(NewKey("Old", revokedAt: Now.AddDays(-30))));

        Assert.Equal(WriterKind.Key, directory.KindOf("Old"));
    }

    [Fact]
    public async Task TwoPeopleUnderOneName_AreStillAPerson()
    {
        var directory = await BuildAsync(db =>
        {
            db.Add(NewPerson("Sam"));
            db.Add(NewPerson("Sam"));
        });

        Assert.Equal(WriterKind.Person, directory.KindOf("Sam"));
    }

    [Fact]
    public async Task ANameInBothTables_IsBoth()
    {
        var directory = await BuildAsync(db =>
        {
            db.Add(NewPerson("Dual"));
            db.Add(NewKey("Dual"));
        });

        Assert.Equal(WriterKind.Both, directory.KindOf("Dual"));
    }

    [Fact]
    public async Task ANameInNeitherTable_IsNeither()
    {
        var directory = await BuildAsync(db => db.Add(NewPerson("Ada")));

        Assert.Equal(WriterKind.Neither, directory.KindOf("Ghost"));
        Assert.Equal(WriterKind.Neither, directory.KindOf(null));
    }

    [Theory]
    [InlineData("the board")]
    [InlineData("Hatch")]
    public async Task TheBoardsOwnNames_AreKeys(string name)
    {
        var directory = await BuildAsync(_ => { });

        Assert.Equal(WriterKind.Key, directory.KindOf(name));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheUnattributedName_IsNobodys_WhoeverHoldsItToday(bool aPerson, bool aKey)
    {
        var directory = await BuildAsync(db =>
        {
            if (aPerson) db.Add(NewPerson(CallerIdentity.Unattributed));
            if (aKey) db.Add(NewKey(CallerIdentity.Unattributed));
        });

        Assert.Equal(WriterKind.Neither, directory.KindOf(CallerIdentity.Unattributed));
    }

    [Fact]
    public async Task TheUnattributedName_IsNobodys_WhereTheLocalPersonGoesByIt()
    {
        var directory = await BuildAsync(_ => { }, localFromSetting: CallerIdentity.Unattributed);

        Assert.Equal(WriterKind.Neither, directory.KindOf(CallerIdentity.Unattributed));
    }

    /// <summary>The sentence a left-whole ticket shows is chosen on this word, so it is the one a history records.</summary>
    [Fact]
    public void TheNameTheSentencesKnow_IsTheOneACallerNobodyCanIdentifyGoesBy()
    {
        Assert.Equal(CallerIdentity.Unattributed, LeftWholeReasons.UnattributedName);
    }

    [Fact]
    public async Task TheLocalPerson_IsAPersonWhereTheWallIsOff_ByTheSettingElseTheConfiguredNameElseTheDefault()
    {
        var bySetting = await BuildAsync(_ => { }, localFromSetting: "Lou", localFromConfig: "Cfg");
        Assert.Equal(WriterKind.Person, bySetting.KindOf("Lou"));
        Assert.Equal(WriterKind.Neither, bySetting.KindOf("Cfg"));

        var byConfig = await BuildAsync(_ => { }, localFromConfig: "Cfg");
        Assert.Equal(WriterKind.Person, byConfig.KindOf("Cfg"));

        var byDefault = await BuildAsync(_ => { });
        Assert.Equal(WriterKind.Person, byDefault.KindOf(LocalCaller.DefaultName));
    }

    [Fact]
    public async Task TheLocalPerson_IsNobodyWhereTheWallIsOn()
    {
        var directory = await BuildAsync(_ => { }, wallEnabled: true, localFromSetting: "Lou");

        Assert.Equal(WriterKind.Neither, directory.KindOf("Lou"));
        Assert.Equal(WriterKind.Neither, directory.KindOf(LocalCaller.DefaultName));
    }

    [Fact]
    public void TheNameSetConstructor_NeedsNoDatabase_AndComparesExactly()
    {
        var directory = new IssueTextWriterDirectory(["Ada"], ["Claude"]);

        Assert.Equal(WriterKind.Person, directory.KindOf("Ada"));
        Assert.Equal(WriterKind.Neither, directory.KindOf("ada"));
        Assert.Equal(WriterKind.Key, directory.KindOf("Claude"));
    }

    private static async Task<IssueTextWriterDirectory> BuildAsync(
        Action<AppDbContext> seed, bool wallEnabled = false, string? localFromSetting = null, string? localFromConfig = null)
    {
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        seed(db);
        await db.SaveChangesAsync();

        var options = Options.Create(new AuthOptions
        {
            Enabled = wallEnabled,
            LocalPerson = new LocalPersonOptions { Name = localFromConfig ?? "" },
        });

        return await IssueTextWriterDirectory.BuildAsync(
            db, new StubSiteSettings(localPersonName: localFromSetting), options, default);
    }

    private static EfPerson NewPerson(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAt = Now, UpdatedAt = Now };

    private static EfApiKey NewKey(string name, DateTimeOffset? revokedAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Prefix = "hatch_ak_abc",
        Hash = Guid.NewGuid().ToByteArray(),
        CreatedAt = Now,
        RevokedAt = revokedAt,
    };
}
