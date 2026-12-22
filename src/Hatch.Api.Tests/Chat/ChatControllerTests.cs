using System.Security.Cryptography;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// An admin connects, lists, re-tokens and removes chat workspaces. The
/// provider is a fake answering from a token-to-workspace table, so nothing
/// here calls a chat service; <see cref="SlackChatProviderTests"/> holds that
/// half. The in-memory context does not enforce the unique index, so the race
/// it guards is in <c>ChatWorkspaceCascadeTests</c>, on Postgres.
/// </summary>
public class ChatControllerTests
{
    private const string AcmeToken = FakeChatProvider.AcmeToken;
    private const string AcmeNewToken = FakeChatProvider.AcmeNewToken;
    private const string GlobexToken = FakeChatProvider.GlobexToken;
    private const string RefusedToken = FakeChatProvider.RefusedToken;
    private const string AcmeAppToken = FakeChatProvider.AcmeAppToken;
    private const string AcmeNewAppToken = FakeChatProvider.AcmeNewAppToken;
    private const string RefusedAppToken = FakeChatProvider.RefusedAppToken;

    [Fact]
    public async Task TwoWorkspaces_Connect_AndBothAreListed_OldestFirst()
    {
        var h = NewHarness();

        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var globex = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(GlobexToken), default));

        var listed = Value(await h.Chat.GetWorkspaces(default));

        Assert.Equal([acme.Id, globex.Id], listed.Select(w => w.Id));
        Assert.Equal(["Acme", "Globex"], listed.Select(w => w.Name));
        Assert.Equal(["TACME", "TGLOBEX"], listed.Select(w => w.ExternalId));
        Assert.All(listed, w => Assert.Equal("fake", w.Provider));
        Assert.All(listed, w => Assert.True(w.HasToken));
        Assert.Equal(Now, acme.CreatedAt);
    }

    [Fact]
    public async Task ABlankToken_IsABadRequest_AndCallsNothing()
    {
        var h = NewHarness();

        foreach (var token in new string?[] { null, "", "   " })
        {
            var result = await h.Chat.ConnectWorkspace(new ChatTokenRequest(token), default);
            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        Assert.Equal(0, h.Provider.Checks);
        Assert.Empty(h.Db.ChatWorkspaces);
    }

    [Fact]
    public async Task ARefusedToken_AddsNothing_AndSaysTheProvidersSentence()
    {
        var h = NewHarness();

        var result = await h.Chat.ConnectWorkspace(new ChatTokenRequest(RefusedToken), default);

        var refusal = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(FakeChatProvider.RefusalSentence, refusal.Value);
        Assert.Empty(h.Db.ChatWorkspaces);
    }

    [Fact]
    public async Task AWorkspaceAlreadyConnected_IsAConflict_NamingTheReplaceRoute()
    {
        var h = NewHarness();
        await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default);

        var again = await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeNewToken), default);

        var conflict = Assert.IsType<ConflictObjectResult>(again.Result);
        Assert.Contains("replace its token", (string)conflict.Value!);
        Assert.Single(h.Db.ChatWorkspaces);
        Assert.Equal(AcmeToken, h.Open((await h.Db.ChatWorkspaces.SingleAsync()).Token));
    }

    [Fact]
    public async Task ReplacingAToken_EndsTheSendersHoldOnTheWorkspace()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var row = await h.Db.ChatWorkspaces.SingleAsync();
        row.HoldUntil = Now.AddMinutes(10);
        row.FailStreak = 6;
        row.SendFailingSince = Now;
        row.LastRefusal = "Slack did not accept that token";
        row.LastRefusalAt = Now;
        await h.Db.SaveChangesAsync();

        await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(AcmeNewToken), default);

        row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Null(row.HoldUntil);
        Assert.Equal(0, row.FailStreak);
        Assert.Null(row.SendFailingSince);
    }

    [Fact]
    public async Task ReplacingATokenForTheSameWorkspace_ChangesTheTokenNameAndUpdatedAt_AndNothingElse()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Provider.Workspaces[AcmeNewToken] = ("TACME", "Acme Renamed");
        h.Time.Advance(TimeSpan.FromHours(1));

        var replaced = Value(await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(AcmeNewToken), default));

        var row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal(AcmeNewToken, h.Open(row.Token));
        Assert.Equal("Acme Renamed", row.Name);
        Assert.Equal(Now.AddHours(1), row.UpdatedAt);
        Assert.Equal(acme.Id, row.Id);
        Assert.Equal("TACME", row.ExternalId);
        Assert.Equal("fake", row.Provider);
        Assert.Equal(Now, row.CreatedAt);
        AssertWorkspace(new ChatWorkspaceDto(acme.Id, "fake", "TACME", "Acme Renamed", true, false, false, Now, []), replaced);
    }

    [Fact]
    public async Task ReplacingWithATokenForAnotherWorkspace_IsAConflict_AndKeepsTheOldToken()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var result = await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(GlobexToken), default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("another workspace", (string)conflict.Value!);
        var row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal(AcmeToken, h.Open(row.Token));
        Assert.Equal("Acme", row.Name);
        Assert.Equal(Now, row.UpdatedAt);
    }

    [Fact]
    public async Task ReplacingAToken_ThatIsRefused_KeepsTheOldToken()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var result = await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(RefusedToken), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(AcmeToken, h.Open((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).Token));
    }

    [Fact]
    public async Task ReplacingTheTokenOfAnUnknownWorkspace_IsNotFound()
    {
        var h = NewHarness();

        var result = await h.Chat.ReplaceToken(404, new ChatTokenRequest(AcmeToken), default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Equal(0, h.Provider.Checks);
    }

    [Fact]
    public async Task ATypeEmojiPattern_IsSet_ThenCleared_AndShownOnTheWorkspace()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Assert.Null(acme.TypeEmoji);

        var set = Value(await h.Chat.PutTypeEmoji(acme.Id, new ChatTypeEmojiRequest(" :issue-{type}: "), default));

        Assert.Equal("issue-{type}", set.TypeEmoji);
        Assert.Equal("issue-{type}", (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).TypeEmoji);
        Assert.Equal("issue-{type}", Assert.Single(Value(await h.Chat.GetWorkspaces(default))).TypeEmoji);

        var cleared = Value(await h.Chat.PutTypeEmoji(acme.Id, new ChatTypeEmojiRequest(""), default));

        Assert.Null(cleared.TypeEmoji);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).TypeEmoji);
    }

    [Fact]
    public async Task ATypeEmojiPattern_SlackWouldRefuse_IsABadRequest_AndKeepsTheOldOne()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Value(await h.Chat.PutTypeEmoji(acme.Id, new ChatTypeEmojiRequest("issue-{type}"), default));

        var result = await h.Chat.PutTypeEmoji(acme.Id, new ChatTypeEmojiRequest("issue-task"), default);

        Assert.Contains("{type}", (string)Assert.IsType<BadRequestObjectResult>(result.Result).Value!);
        Assert.Equal("issue-{type}", (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).TypeEmoji);
    }

    [Fact]
    public async Task ATypeEmojiPattern_ForNoWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PutTypeEmoji(404, new ChatTypeEmojiRequest("issue-{type}"), default)).Result);
    }

    private static async Task<int> StatusAsync(Harness h, string name, bool terminal = false, bool deferred = false)
    {
        var status = new EfHatchStatus { Name = name, SortOrder = 1, IsTerminal = terminal, IsDeferred = deferred };
        h.Db.Statuses.Add(status);
        await h.Db.SaveChangesAsync();
        return status.Id;
    }

    [Fact]
    public async Task AFilingColumn_IsSet_ReadBack_AndCleared()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Assert.Null(acme.FilingStatusId);
        var ready = await StatusAsync(h, "Ready");

        var set = Value(await h.Chat.PutFilingColumn(acme.Id, new ChatFilingColumnRequest(ready), default));

        Assert.Equal(ready, set.FilingStatusId);
        Assert.Equal(ready, (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingStatusId);
        Assert.Equal(ready, Assert.Single(Value(await h.Chat.GetWorkspaces(default))).FilingStatusId);

        var cleared = Value(await h.Chat.PutFilingColumn(acme.Id, new ChatFilingColumnRequest(null), default));

        Assert.Null(cleared.FilingStatusId);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingStatusId);
    }

    [Theory]
    [InlineData(true, false, "is a done column")]
    [InlineData(false, true, "is deferred")]
    public async Task AFilingColumn_ThatIsDoneOrDeferred_IsABadRequest_AndKeepsTheOldOne(bool terminal, bool deferred, string words)
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var ready = await StatusAsync(h, "Ready");
        var refused = await StatusAsync(h, "Refused", terminal, deferred);
        Value(await h.Chat.PutFilingColumn(acme.Id, new ChatFilingColumnRequest(ready), default));

        var result = await h.Chat.PutFilingColumn(acme.Id, new ChatFilingColumnRequest(refused), default);

        Assert.Contains(words, (string)Assert.IsType<BadRequestObjectResult>(result.Result).Value!);
        Assert.Equal(ready, (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingStatusId);
    }

    [Fact]
    public async Task AFilingColumn_ThatDoesNotExist_IsABadRequest()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var result = await h.Chat.PutFilingColumn(acme.Id, new ChatFilingColumnRequest(9999), default);

        Assert.Equal("No such column.", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingStatusId);
    }

    [Fact]
    public async Task AFilingColumn_ForNoWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PutFilingColumn(404, new ChatFilingColumnRequest(null), default)).Result);
    }

    [Fact]
    public async Task AFilingEmoji_IsSet_ThenCleared_AndShownOnTheWorkspace()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Assert.Null(acme.FilingEmoji);

        var set = Value(await h.Chat.PutFilingEmoji(acme.Id, new ChatFilingEmojiRequest(" :ticket: "), default));

        Assert.Equal("ticket", set.FilingEmoji);
        Assert.Equal("ticket", (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingEmoji);
        Assert.Equal("ticket", Assert.Single(Value(await h.Chat.GetWorkspaces(default))).FilingEmoji);

        var cleared = Value(await h.Chat.PutFilingEmoji(acme.Id, new ChatFilingEmojiRequest(""), default));

        Assert.Null(cleared.FilingEmoji);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingEmoji);
    }

    [Fact]
    public async Task AFilingEmoji_NamedTheOneQuackerPutsOnAFiledMessage_IsABadRequest_AndKeepsTheOldOne()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Value(await h.Chat.PutFilingEmoji(acme.Id, new ChatFilingEmojiRequest("ticket"), default));

        var result = await h.Chat.PutFilingEmoji(acme.Id, new ChatFilingEmojiRequest(ChatMentionFiler.FiledReaction), default);

        Assert.Contains(ChatMentionFiler.FiledReaction, (string)Assert.IsType<BadRequestObjectResult>(result.Result).Value!);
        Assert.Equal("ticket", (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).FilingEmoji);
    }

    [Fact]
    public async Task AFilingEmoji_ForNoWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PutFilingEmoji(404, new ChatFilingEmojiRequest("ticket"), default)).Result);
    }

    [Fact]
    public async Task JoiningEveryPublicChannel_IsOffUntilTurnedOn_AndOffAgain()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Assert.False(acme.JoinPublicChannels);
        Value(await h.Chat.PutTypeEmoji(acme.Id, new ChatTypeEmojiRequest("issue-{type}"), default));
        h.Time.Advance(TimeSpan.FromHours(1));

        var on = Value(await h.Chat.PutJoinPublicChannels(acme.Id, new ChatJoinPublicChannelsRequest(true), default));

        Assert.True(on.JoinPublicChannels);
        // A route of its own, so it never clears the emoji.
        Assert.Equal("issue-{type}", on.TypeEmoji);
        var row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.True(row.JoinPublicChannels);
        Assert.Equal(Now.AddHours(1), row.UpdatedAt);
        Assert.True(Assert.Single(Value(await h.Chat.GetWorkspaces(default))).JoinPublicChannels);
        // The listener does the joining, not the request.
        Assert.Empty(h.Provider.Joins);

        var off = Value(await h.Chat.PutJoinPublicChannels(acme.Id, new ChatJoinPublicChannelsRequest(false), default));

        Assert.False(off.JoinPublicChannels);
        Assert.False((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).JoinPublicChannels);
        Assert.IsType<NotFoundResult>(
            (await h.Chat.PutJoinPublicChannels(404, new ChatJoinPublicChannelsRequest(true), default)).Result);
    }

    [Fact]
    public async Task AnAppToken_IsSet_ThenReplaced_ThenRemoved()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Assert.False(acme.HasAppToken);
        Assert.False(acme.AppTokenUnreadable);
        h.Time.Advance(TimeSpan.FromHours(1));

        var set = Value(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest($"  {AcmeAppToken}\n"), default));

        Assert.True(set.HasAppToken);
        Assert.False(set.AppTokenUnreadable);
        Assert.True(set.HasToken);
        var row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal(AcmeAppToken, h.OpenApp(row.AppToken));
        Assert.Equal(Now.AddHours(1), row.UpdatedAt);
        Assert.Equal(AcmeAppToken, Assert.Single(h.Provider.AppChecks));

        var replaced = Value(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeNewAppToken), default));

        Assert.True(replaced.HasAppToken);
        Assert.Equal(AcmeNewAppToken, h.OpenApp((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken));

        Assert.IsType<NoContentResult>(await h.Chat.RemoveAppToken(acme.Id, default));

        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken);
        Assert.False(Assert.Single(Value(await h.Chat.GetWorkspaces(default))).HasAppToken);
    }

    [Fact]
    public async Task AnAppToken_IsSealedUnderItsOwnRowName_NotTheBotTokens()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default);

        var stored = (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken!;

        Assert.StartsWith("v2:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("acmeAppSecretPart", stored);
        Assert.Null(h.Protector.Unprotect(stored, SecretStores.ChatWorkspace("fake", "TACME")));
        Assert.Null(h.Protector.Unprotect(stored, SecretStores.ChatWorkspaceAppToken("fake", "TGLOBEX")));
    }

    [Fact]
    public async Task AnAppToken_ThatIsRefused_StoresNothing()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default);

        var result = await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(RefusedAppToken), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(FakeChatProvider.AppRefusalSentence, bad.Value);
        // The earlier one is kept.
        Assert.Equal(AcmeAppToken, h.OpenApp((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken));
    }

    [Fact]
    public async Task AnAppToken_OfTheWrongShape_IsABadRequest_AndStoresNothing()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var result = await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeToken), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken);
    }

    [Fact]
    public async Task ABlankAppToken_IsABadRequest_AndCallsNothing()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        foreach (var token in new string?[] { null, "", "   " })
        {
            Assert.IsType<BadRequestObjectResult>((await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(token), default)).Result);
        }

        Assert.Empty(h.Provider.AppChecks);
    }

    [Fact]
    public async Task WithNoKey_AnAppToken_IsABadRequestNamingTheKey_AndNeverCallsTheProvider()
    {
        var h = NewHarness(withKey: false);
        var row = new EfHatchChatWorkspace
        {
            Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = "", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.ChatWorkspaces.Add(row);
        await h.Db.SaveChangesAsync();

        var result = await h.Chat.PutAppToken(row.Id, new ChatTokenRequest(AcmeAppToken), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("HATCH_SECRET_KEY", (string)bad.Value!);
        Assert.Empty(h.Provider.AppChecks);
        Assert.Null((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).AppToken);
    }

    [Fact]
    public async Task TheAppToken_OfAnUnknownWorkspace_IsNotFound_OnBothRoutes()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PutAppToken(404, new ChatTokenRequest(AcmeAppToken), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Chat.RemoveAppToken(404, default));
        Assert.Empty(h.Provider.AppChecks);
    }

    [Fact]
    public async Task RemovingAnAppToken_NoneWasSet_IsStillNoContent()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        Assert.IsType<NoContentResult>(await h.Chat.RemoveAppToken(acme.Id, default));
        Assert.IsType<NoContentResult>(await h.Chat.RemoveAppToken(acme.Id, default));
    }

    [Fact]
    public async Task ReplacingTheBotToken_KeepsTheAppToken()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default);

        var replaced = Value(await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(AcmeNewToken), default));

        Assert.True(replaced.HasAppToken);
        var row = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal(AcmeNewToken, h.Open(row.Token));
        Assert.Equal(AcmeAppToken, h.OpenApp(row.AppToken));
    }

    [Fact]
    public async Task AnUnreadableAppToken_ReadsAsNotSet_AndANewOneClearsThat()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default);
        var row = await h.Db.ChatWorkspaces.SingleAsync();
        // Sealed for another row, so it does not open here.
        Assert.True(h.Protector.TrySeal(AcmeAppToken, SecretStores.ChatWorkspaceAppToken("fake", "TELSEWHERE"), out var other));
        row.AppToken = other;
        await h.Db.SaveChangesAsync();

        var listed = Assert.Single(Value(await h.Chat.GetWorkspaces(default)));

        Assert.False(listed.HasAppToken);
        Assert.True(listed.AppTokenUnreadable);

        var fixedUp = Value(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeNewAppToken), default));

        Assert.True(fixedUp.HasAppToken);
        Assert.False(fixedUp.AppTokenUnreadable);
    }

    [Fact]
    public async Task RemovingTheWorkspace_LeavesNoAppToken()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default);

        await h.Chat.RemoveWorkspace(acme.Id, default);

        Assert.Empty(await h.Db.ChatWorkspaces.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task SettingAnAppToken_AnswersWithTheBoundProjects()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default);

        var set = Value(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default));

        Assert.Equal([a], set.ProjectIds);
    }

    [Fact]
    public async Task Removing_DeletesTheRow_AndAnUnknownIdIsNotFound()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var globex = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(GlobexToken), default));

        Assert.IsType<NoContentResult>(await h.Chat.RemoveWorkspace(acme.Id, default));
        Assert.IsType<NotFoundResult>(await h.Chat.RemoveWorkspace(acme.Id, default));

        Assert.Equal([globex.Id], (await h.Db.ChatWorkspaces.AsNoTracking().ToListAsync()).Select(w => w.Id));
    }

    [Fact]
    public async Task TheStoredToken_IsNotThePlaintext_AndUnprotectsBackToIt()
    {
        var h = NewHarness();
        await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default);

        var stored = (await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).Token;

        Assert.NotEqual(AcmeToken, stored);
        Assert.DoesNotContain("acmeSecretPart", stored);
        Assert.StartsWith("v2:", stored, StringComparison.Ordinal);
        Assert.Equal(AcmeToken, h.Open(stored));
        // Sealed for this workspace's row and no other.
        Assert.Null(h.Protector.Unprotect(stored, SecretStores.ChatWorkspace("fake", "TGLOBEX")));
    }

    [Fact]
    public async Task TheToken_IsTrimmedBeforeItIsChecked()
    {
        var h = NewHarness();

        Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest($"  {AcmeToken}\n"), default));

        Assert.Equal(AcmeToken, h.Open((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).Token));
    }

    /// <summary>With no key there is nothing to seal under, so the token is never sent to the chat service.</summary>
    [Fact]
    public async Task WithNoKey_BothWritesAreABadRequestNamingTheKey_AndNeverCallTheProvider()
    {
        var h = NewHarness(withKey: false);
        var acme = new EfHatchChatWorkspace
        {
            Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = "", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.ChatWorkspaces.Add(acme);
        await h.Db.SaveChangesAsync();

        var connect = await h.Chat.ConnectWorkspace(new ChatTokenRequest(GlobexToken), default);
        var replace = await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(AcmeNewToken), default);

        foreach (var refused in new[] { connect.Result, replace.Result })
        {
            var bad = Assert.IsType<BadRequestObjectResult>(refused);
            Assert.Contains("HATCH_SECRET_KEY", (string)bad.Value!);
        }

        Assert.Equal(0, h.Provider.Checks);
        Assert.Single(h.Db.ChatWorkspaces);
    }

    [Fact]
    public void TheManifest_IsTheProvidersJson_UnderItsName()
    {
        var h = NewHarness();

        var manifest = Value(h.Chat.GetManifest());

        Assert.Equal("fake", manifest.Provider);
        Assert.Equal(FakeChatProvider.ManifestText, manifest.Manifest);
    }

    [Fact]
    public async Task NoResponseAndNoLogLine_HoldsTheTokenOrAnyPartOfIt_OnSuccessOrAnyRefusal()
    {
        var h = NewHarness();
        var bodies = new List<string>();

        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        bodies.Add(Text(acme));
        bodies.Add(Text(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)));
        bodies.Add(Text(await h.Chat.ConnectWorkspace(new ChatTokenRequest(RefusedToken), default)));
        bodies.Add(Text(await h.Chat.ConnectWorkspace(new ChatTokenRequest(" "), default)));
        bodies.Add(Text(await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(AcmeNewToken), default)));
        bodies.Add(Text(await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(GlobexToken), default)));
        bodies.Add(Text(await h.Chat.ReplaceToken(acme.Id, new ChatTokenRequest(RefusedToken), default)));
        bodies.Add(Text(await h.Chat.ReplaceToken(404, new ChatTokenRequest(AcmeToken), default)));
        bodies.Add(Text(await h.Chat.GetWorkspaces(default)));
        bodies.Add(Text(h.Chat.GetManifest()));
        bodies.Add(Text(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(AcmeAppToken), default)));
        bodies.Add(Text(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest(RefusedAppToken), default)));
        bodies.Add(Text(await h.Chat.PutAppToken(acme.Id, new ChatTokenRequest("xapp-1-not-sent-anywhere"), default)));
        bodies.Add(Text(await h.Chat.PutAppToken(404, new ChatTokenRequest(AcmeAppToken), default)));
        bodies.Add(Text(await h.Chat.GetWorkspaces(default)));
        bodies.Add(Text(await h.Chat.RemoveAppToken(acme.Id, default)));
        await h.Chat.RemoveWorkspace(acme.Id, default);

        Assert.NotEmpty(h.Log.Lines);
        foreach (var token in new[] { AcmeToken, AcmeNewToken, GlobexToken, RefusedToken, AcmeAppToken, RefusedAppToken })
        foreach (var part in Parts(token))
        {
            Assert.DoesNotContain(bodies, b => b.Contains(part, StringComparison.Ordinal));
            Assert.DoesNotContain(h.Log.Lines, l => l.Contains(part, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AWrite_LogsWhoDidWhatToWhich_AndNothingMore()
    {
        var h = NewHarness();

        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var line = Assert.Single(h.Log.Lines);
        Assert.Contains("Root", line);
        Assert.Contains(acme.Id.ToString(), line);
    }

    [Fact]
    public void TheDto_HasNoTokenMember()
    {
        Assert.DoesNotContain(typeof(ChatWorkspaceDto).GetProperties(), p => p.Name.Contains("Token") && p.Name is not ("HasToken" or "HasAppToken" or "AppTokenUnreadable"));
    }

    [Fact]
    public async Task PutProjects_BindsAndReplacesTheWholeSet()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");

        var bound = Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a, b]), default));
        Assert.Equal([a, b], bound.Order());

        var replaced = Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([b]), default));
        Assert.Equal([b], replaced);

        var listed = Value(await h.Chat.GetWorkspaces(default));
        Assert.Equal([b], Assert.Single(listed).ProjectIds);
    }

    [Fact]
    public async Task PutProjects_AnUnknownId_IsBadRequest_AndChangesNothing()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default));

        var result = await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a, 999_999]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal([a], await h.Db.ChatWorkspaceProjects.AsNoTracking().Select(p => p.ProjectId).ToListAsync());
    }

    [Fact]
    public async Task PutProjects_AnUnknownWorkspace_IsNotFound()
    {
        var h = NewHarness();

        var result = await h.Chat.PutProjects(404, new ChatProjectsRequest([]), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task PutProjects_AHiddenBinding_SurvivesAScopedReplace()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");
        Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a, b]), default));

        var scoped = h.ScopedChat(new VisibleProjects(false, new HashSet<int> { a }));
        var bound = Value(await scoped.PutProjects(acme.Id, new ChatProjectsRequest([a]), default));
        Assert.Equal([a], bound);

        var everything = (await h.Db.ChatWorkspaceProjects.AsNoTracking().Select(p => p.ProjectId).ToListAsync()).Order();
        Assert.Equal([a, b], everything);
    }

    [Fact]
    public async Task PutProjects_AHiddenId_IsUnknownProject_AndNeverSaysHiddenOrCarriesNone()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");

        var scoped = h.ScopedChat(new VisibleProjects(false, new HashSet<int> { a }));
        var result = await scoped.PutProjects(acme.Id, new ChatProjectsRequest([b]), default);

        var refusal = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("unknown project", refusal.Value);
    }

    [Fact]
    public async Task GetDelivery_CountsWaitingAndDropped_PerWorkspace_AndCarriesWhatSlackSaid()
    {
        var h = NewHarness(publicUrl: "https://hatch.example.com");
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var globex = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(GlobexToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var room = await AddRoomAsync(h.Db, acme.Id);

        h.Db.ChatMessages.AddRange(
            Message(room, acme.Id, a, "issue:1"),
            Message(room, acme.Id, a, "issue:2"),
            Message(room, acme.Id, a, "issue:3", sent: true),
            Message(room, acme.Id, a, "issue:4", dropped: true));
        var row = await h.Db.ChatWorkspaces.SingleAsync(w => w.Id == acme.Id);
        row.LastRefusal = "ratelimited";
        row.LastRefusalAt = Now;
        row.SendFailingSince = Now.AddMinutes(-5);
        row.ListeningSince = Now.AddHours(-2);
        row.ListenFailingSince = Now.AddMinutes(-7);
        row.ListenLastRefusal = "invalid_auth";
        await h.Db.SaveChangesAsync();

        var delivery = Value(await h.Chat.GetDelivery(default));

        Assert.True(delivery.LinksOn);
        var acmeRow = delivery.Workspaces.Single(w => w.WorkspaceId == acme.Id);
        Assert.Equal(2, acmeRow.Waiting);
        Assert.Equal(1, acmeRow.Dropped);
        Assert.Equal("ratelimited", acmeRow.LastSaid);
        Assert.Equal(Now, acmeRow.LastSaidAt);
        Assert.Equal(Now.AddMinutes(-5), acmeRow.FailingSince);

        var globexRow = delivery.Workspaces.Single(w => w.WorkspaceId == globex.Id);
        Assert.Equal(0, globexRow.Waiting);
        Assert.Equal(0, globexRow.Dropped);
        Assert.Null(globexRow.LastSaid);
        Assert.Null(globexRow.FailingSince);

        Assert.Equal(Now.AddHours(-2), acmeRow.ListeningSince);
        Assert.Equal(Now.AddMinutes(-7), acmeRow.ListenFailingSince);
        Assert.Equal("invalid_auth", acmeRow.ListenLastSaid);
        Assert.Null(globexRow.ListeningSince);
        Assert.Null(globexRow.ListenFailingSince);
        Assert.Null(globexRow.ListenLastSaid);
    }

    [Fact]
    public async Task GetDelivery_CountsDirectMessages_UnderTheirLinksWorkspace()
    {
        var h = NewHarness(publicUrl: "https://hatch.example.com");
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var room = await AddRoomAsync(h.Db, acme.Id);
        var link = new EfHatchChatLink
        {
            WorkspaceId = acme.Id, PersonId = Guid.NewGuid(), MemberId = "U1", MemberName = "U1", ConversationId = "D1",
            CreatedAt = Now, ConfirmedAt = Now,
        };
        h.Db.ChatLinks.Add(link);
        await h.Db.SaveChangesAsync();
        h.Db.ChatMessages.AddRange(
            Message(room, acme.Id, a, "issue:1"),
            new EfHatchChatMessage
            {
                LinkId = link.Id, WorkspaceId = acme.Id, Kind = "direct", Subject = "failure:1", Content = "{}",
                QueuedAt = Now, PendingSince = Now,
            },
            new EfHatchChatMessage
            {
                LinkId = link.Id, WorkspaceId = acme.Id, Kind = "direct", Subject = "failure:2", Content = "{}",
                QueuedAt = Now, PendingSince = Now, DroppedAt = Now,
            });
        await h.Db.SaveChangesAsync();

        var row = Value(await h.Chat.GetDelivery(default)).Workspaces.Single(w => w.WorkspaceId == acme.Id);

        Assert.Equal(2, row.Waiting);
        Assert.Equal(1, row.Dropped);
    }

    [Fact]
    public async Task GetDelivery_CountsAReport_WaitingAndDropped_UnderItsRoomsWorkspace_ToAScopedAdminToo()
    {
        var h = NewHarness(publicUrl: "https://hatch.example.com");
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");
        var room = await AddRoomAsync(h.Db, acme.Id);
        var outbox = new ChatOutbox(h.Db, new FakeTimeProvider(Now));
        var content = new ChatMessageContent("Progress report", null, [], []);
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:a", room, content, default);
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:b", room, content, default);
        await h.Db.SaveChangesAsync();
        (await h.Db.ChatMessages.SingleAsync(m => m.Subject == "report:now:1:b")).DroppedAt = Now;
        h.Db.ChatMessages.Add(Message(room, acme.Id, b, "issue:1"));
        await h.Db.SaveChangesAsync();

        var everything = Value(await h.Chat.GetDelivery(default)).Workspaces.Single(w => w.WorkspaceId == acme.Id);
        var scoped = Value(await h.ScopedChat(new VisibleProjects(false, new HashSet<int> { a })).GetDelivery(default)).Workspaces.Single(w => w.WorkspaceId == acme.Id);

        // A report is about no project, so it is the install's and not a hidden project's: a scoped admin counts it.
        Assert.Equal((2, 1), (everything.Waiting, everything.Dropped));
        Assert.Equal((1, 1), (scoped.Waiting, scoped.Dropped));
    }

    [Fact]
    public async Task GetDelivery_CountsAReadinessPost_AsWaiting_UnderItsRoomsWorkspace()
    {
        var h = NewHarness(publicUrl: "https://hatch.example.com");
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var room = await AddRoomAsync(h.Db, acme.Id);
        var content = new ChatMessageContent("AAA readiness", null, [], []);
        await new ChatOutbox(h.Db, new FakeTimeProvider(Now)).QueueToRoomAsync(
            ChatMessageKind.Readiness, "readiness:now:a:1", room, content, default, projectId: a);
        await h.Db.SaveChangesAsync();

        var row = Value(await h.Chat.GetDelivery(default)).Workspaces.Single(w => w.WorkspaceId == acme.Id);

        Assert.Equal((1, 0), (row.Waiting, row.Dropped));
    }

    [Fact]
    public async Task GetDelivery_CountsAMessagesFile_WaitingWithItsBytes_AndDropped_UnderItsWorkspace()
    {
        var h = NewHarness(publicUrl: "https://hatch.example.com");
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var globex = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(GlobexToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var room = await AddRoomAsync(h.Db, acme.Id);
        var outbox = new ChatOutbox(h.Db, new FakeTimeProvider(Now));
        var content = new ChatMessageContent("Progress report", null, [], []);
        var made = ChatFile.Of("report.pdf", [1, 2, 3]);
        // Its message and its file both waiting.
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:a", room, content, default, made);
        // Sent, with its file still to go.
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:b", room, content, default, made);
        // Dropped, and its file with it.
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:c", room, content, default, made);
        // A file that could not be made waits for nothing.
        await outbox.QueueToRoomAsync(ChatMessageKind.Report, "report:now:1:d", room, content, default, ChatFile.NotMade("no"));
        await h.Db.SaveChangesAsync();

        (await h.Db.ChatMessages.SingleAsync(m => m.Subject == "report:now:1:b")).SentRevision = 1;
        var dropped = await h.Db.ChatMessages.SingleAsync(m => m.Subject == "report:now:1:c");
        dropped.DroppedAt = Now;
        var gone = await h.Db.ChatMessageFiles.SingleAsync(f => f.MessageId == dropped.Id);
        gone.DroppedAt = Now;
        gone.Bytes = null;
        h.Db.ChatMessages.Add(Message(room, acme.Id, a, "issue:1"));
        await h.Db.SaveChangesAsync();

        var delivery = Value(await h.Chat.GetDelivery(default));

        // Messages a, d and the changelog wait, with the files of a and b; message c and its file are dropped.
        var row = delivery.Workspaces.Single(w => w.WorkspaceId == acme.Id);
        Assert.Equal((5, 2), (row.Waiting, row.Dropped));
        var other = delivery.Workspaces.Single(w => w.WorkspaceId == globex.Id);
        Assert.Equal((0, 0), (other.Waiting, other.Dropped));
    }

    [Fact]
    public async Task GetDelivery_WithNoPublicAddress_SaysLinksAreOff()
    {
        var h = NewHarness();

        Assert.False(Value(await h.Chat.GetDelivery(default)).LinksOn);
    }

    [Fact]
    public async Task GetDelivery_AScopedAdmin_CountsOnlyWhatIsAboutAProjectTheySee()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");
        var room = await AddRoomAsync(h.Db, acme.Id);
        h.Db.ChatMessages.AddRange(
            Message(room, acme.Id, a, "issue:1"),
            Message(room, acme.Id, b, "issue:2"),
            Message(room, acme.Id, b, "issue:3", dropped: true));
        await h.Db.SaveChangesAsync();

        var everything = Value(await h.Chat.GetDelivery(default)).Workspaces.Single();
        var scoped = Value(await h.ScopedChat(new VisibleProjects(false, new HashSet<int> { a })).GetDelivery(default)).Workspaces.Single();

        Assert.Equal((2, 1), (everything.Waiting, everything.Dropped));
        Assert.Equal((1, 0), (scoped.Waiting, scoped.Dropped));
    }

    private static async Task<int> AddRoomAsync(HatchContext db, int workspaceId)
    {
        var room = new EfHatchChatRoom { WorkspaceId = workspaceId, ExternalId = "C1", Name = "general", CreatedAt = Now, UpdatedAt = Now };
        db.ChatRooms.Add(room);
        await db.SaveChangesAsync();

        return room.Id;
    }

    private static EfHatchChatMessage Message(int room, int workspace, int project, string subject, bool sent = false, bool dropped = false) => new()
    {
        RoomId = room, WorkspaceId = workspace, ProjectId = project, Kind = "changelog", Subject = subject,
        Content = "{}", QueuedAt = Now, PendingSince = Now,
        SentRevision = sent ? 1 : 0, DroppedAt = dropped ? Now : null,
    };

    [Fact]
    public async Task GetChannels_ListsFromTheProvider()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Provider.Channels[AcmeToken] = [new ChatChannel("C1", "general", false, true)];

        var channels = Value(await h.Chat.GetChannels(acme.Id, default));

        Assert.Equal([new ChatChannelDto("C1", "general", false, true)], channels);
    }

    [Fact]
    public async Task GetChannels_AnUnknownWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.GetChannels(404, default)).Result);
    }

    [Fact]
    public async Task GetChannels_AProviderRefusal_Is502WithTheSentence()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Provider.Workspaces.Remove(AcmeToken); // the fake refuses a token it does not know

        var result = await h.Chat.GetChannels(acme.Id, default);

        var bad = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, bad.StatusCode);
        Assert.Equal(FakeChatProvider.RefusalSentence, bad.Value);
    }

    [Fact]
    public async Task GetManifestChanges_ListsWhatTheProviderSaysTheAppLacks()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Provider.ManifestChanges[AcmeToken] = [new ChatManifestAddition("oauth_config.scopes.bot", "\"commands\"")];

        var changes = Value(await h.Chat.GetManifestChanges(acme.Id, default));

        Assert.Equal([new ChatManifestAdditionDto("oauth_config.scopes.bot", "\"commands\"")], changes.Additions);
    }

    [Fact]
    public async Task GetManifestChanges_AnUnknownWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.GetManifestChanges(404, default)).Result);
    }

    [Fact]
    public async Task GetManifestChanges_AProviderRefusal_Is502WithTheSentence()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        h.Provider.Workspaces.Remove(AcmeToken); // the fake refuses a token it does not know

        var result = await h.Chat.GetManifestChanges(acme.Id, default);

        var bad = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, bad.StatusCode);
        Assert.Equal(FakeChatProvider.RefusalSentence, bad.Value);
    }

    [Fact]
    public async Task CreateRoom_SetsUpAChannel_AndItIsListed()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default));

        var room = Value(await h.Chat.CreateRoom(acme.Id, new ChatRoomCreateRequest(
            "C1", "general", Changelog: true, Questions: false, Problems: true, UnownedProblems: false,
            AllProjects: false, ProjectIds: [a]), default));

        Assert.Equal(acme.Id, room.WorkspaceId);
        Assert.Equal("C1", room.ChannelId);
        Assert.Equal("general", room.ChannelName);
        Assert.True(room.Changelog);
        Assert.False(room.Questions);
        Assert.True(room.Problems);
        Assert.False(room.AllProjects);
        Assert.Equal([a], room.ProjectIds);

        var rooms = Value(await h.Chat.GetRooms(acme.Id, default));
        AssertRoom(room, Assert.Single(rooms));
    }

    [Fact]
    public async Task CreateRoom_AChannelAlreadyARoom_IsAConflict()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));

        var result = await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("already a room", (string)conflict.Value!);
    }

    [Fact]
    public async Task CreateRoom_AChosenProjectNotBoundToTheWorkspace_IsBadRequest()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");

        var result = await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1") with { AllProjects = false, ProjectIds = [a] }, default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await h.Db.ChatRooms.ToListAsync());
    }

    [Fact]
    public async Task CreateRoom_AnUnknownWorkspace_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.CreateRoom(404, NewRoomRequest("C1"), default)).Result);
    }

    [Fact]
    public async Task PatchRoom_ChangesSwitchesAllProjectsAndChosenProjects_LeavingOutAFieldLeavesItAlone()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var a = await AddProjectAsync(h.Db, "AAA");
        var b = await AddProjectAsync(h.Db, "BBB");
        Value(await h.Chat.PutProjects(acme.Id, new ChatProjectsRequest([a, b]), default));
        var room = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1") with { AllProjects = false, ProjectIds = [a] }, default));

        var patched = Value(await h.Chat.PatchRoom(room.Id, new ChatRoomPatchRequest(
            Changelog: true, Questions: null, Problems: null, UnownedProblems: null, AllProjects: null, ProjectIds: [a, b]), default));

        Assert.True(patched.Changelog);
        Assert.False(patched.AllProjects);
        Assert.Equal([a, b], patched.ProjectIds.Order());

        // Switching to every project clears what was chosen.
        var cleared = Value(await h.Chat.PatchRoom(room.Id, new ChatRoomPatchRequest(null, null, null, null, true, null), default));
        Assert.True(cleared.AllProjects);
        Assert.Empty(cleared.ProjectIds);
        Assert.Empty(await h.Db.ChatRoomProjects.Where(p => p.RoomId == room.Id).ToListAsync());
    }

    [Fact]
    public async Task ARoomFilesMessages_OnlyWhereAsked_AndAPatchWithoutTheFieldLeavesIt()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));

        var off = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));
        var on = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C2") with { FilesMessages = true }, default));
        Assert.False(off.FilesMessages);
        Assert.True(on.FilesMessages);

        var switched = Value(await h.Chat.PatchRoom(off.Id, new ChatRoomPatchRequest(
            Changelog: null, Questions: null, Problems: null, UnownedProblems: null, AllProjects: null, ProjectIds: null,
            FilesMessages: true), default));
        Assert.True(switched.FilesMessages);

        var untouched = Value(await h.Chat.PatchRoom(off.Id, new ChatRoomPatchRequest(
            Changelog: true, Questions: null, Problems: null, UnownedProblems: null, AllProjects: null, ProjectIds: null), default));
        Assert.True(untouched.FilesMessages);

        var cleared = Value(await h.Chat.PatchRoom(off.Id, new ChatRoomPatchRequest(
            Changelog: null, Questions: null, Problems: null, UnownedProblems: null, AllProjects: null, ProjectIds: null,
            FilesMessages: false), default));
        Assert.False(cleared.FilesMessages);
    }

    [Fact]
    public async Task PatchRoom_AChosenProjectNotBoundToTheWorkspace_IsBadRequest()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var room = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));
        var a = await AddProjectAsync(h.Db, "AAA");

        var result = await h.Chat.PatchRoom(room.Id, new ChatRoomPatchRequest(null, null, null, null, false, [a]), default);

        var refusal = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("unknown project", refusal.Value);
    }

    [Fact]
    public async Task PatchRoom_AnUnknownRoom_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PatchRoom(404, new ChatRoomPatchRequest(null, null, null, null, null, null), default)).Result);
    }

    [Fact]
    public async Task RemoveRoom_DeletesIt_AndAnUnknownIdIsNotFound()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var room = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));

        Assert.IsType<NoContentResult>(await h.Chat.RemoveRoom(room.Id, default));
        Assert.IsType<NotFoundResult>(await h.Chat.RemoveRoom(room.Id, default));
        Assert.Empty(await h.Db.ChatRooms.ToListAsync());
    }

    [Fact]
    public async Task PostTestMessage_Delivered()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var room = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));

        var result = Value(await h.Chat.PostTestMessage(room.Id, default));

        Assert.True(result.Delivered);
        Assert.Null(result.Reason);
        var post = Assert.Single(h.Provider.Posts);
        Assert.Equal(AcmeToken, post.Token);
        Assert.Equal("C1", post.ChannelId);
        Assert.Contains("test message from Hatch", post.Text);
    }

    [Fact]
    public async Task PostTestMessage_ARefusal_Answers200WithDeliveredFalse()
    {
        var h = NewHarness();
        var acme = Value(await h.Chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default));
        var room = Value(await h.Chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default));
        h.Provider.PostRefusals["C1"] = "the fake refuses to post there";

        var result = Value(await h.Chat.PostTestMessage(room.Id, default));

        Assert.False(result.Delivered);
        Assert.Equal("the fake refuses to post there", result.Reason);
    }

    [Fact]
    public async Task PostTestMessage_AnUnknownRoom_IsNotFound()
    {
        var h = NewHarness();

        Assert.IsType<NotFoundResult>((await h.Chat.PostTestMessage(404, default)).Result);
    }

    private static ChatRoomCreateRequest NewRoomRequest(string channelId) =>
        new(channelId, "general", Changelog: false, Questions: false, Problems: false, UnownedProblems: false, AllProjects: true, ProjectIds: null);

    /// <summary>A record compares its list by reference, so compare the parts.</summary>
    private static void AssertWorkspace(ChatWorkspaceDto expected, ChatWorkspaceDto actual)
    {
        Assert.Equal(expected with { ProjectIds = [] }, actual with { ProjectIds = [] });
        Assert.Equal(expected.ProjectIds, actual.ProjectIds);
    }

    /// <summary>A record compares its list by reference, so compare the parts.</summary>
    private static void AssertRoom(ChatRoomDto expected, ChatRoomDto actual)
    {
        Assert.Equal(expected with { ProjectIds = [] }, actual with { ProjectIds = [] });
        Assert.Equal(expected.ProjectIds, actual.ProjectIds);
    }

    /// <summary>Every run of eight characters, so "any part of it" means a part long enough to be the token and not a prefix like <c>xoxb-</c>.</summary>
    private static IEnumerable<string> Parts(string token) =>
        Enumerable.Range(0, token.Length - 7).Select(i => token.Substring(i, 8));

    private static string Text(object? result) => result switch
    {
        ActionResult<ChatWorkspaceDto> a => Text(a.Result ?? (object?)a.Value),
        ActionResult<ChatManifestDto> a => Text(a.Result ?? (object?)a.Value),
        ActionResult<IReadOnlyList<ChatWorkspaceDto>> a => Text(a.Result ?? (object?)a.Value),
        ObjectResult o => Text(o.Value),
        string s => s,
        null => "",
        _ => JsonSerializer.Serialize(result, result.GetType()),
    };

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required ChatController Chat { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeChatProvider Provider { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required CapturingLogger Log { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required SecretProtector Protector { get; init; }
        public required ChatLinks Links { get; init; }

        /// <summary>A second controller over the same database, scoped as <paramref name="visible"/> sees it.</summary>
        public ChatController ScopedChat(VisibleProjects visible) =>
            Scoped(ScopeSeed.Request(Options, visible));

        private ChatController Scoped(HatchContext scoped) =>
            new(scoped, Provider, new StubCaller("Root"), Time, Protector, Links, RosterSeed.For(scoped, RosterSeed.NewAppDb()), Log)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

        /// <summary>The plaintext of a stored token, opened for the Acme workspace's row.</summary>
        public string? OpenApp(string? stored) => Protector.Unprotect(stored, SecretStores.ChatWorkspaceAppToken("fake", "TACME"))?.Reveal();

        /// <summary>The plaintext of a stored token, opened for the Acme workspace row.</summary>
        public string? Open(string stored) => Protector.Unprotect(stored, SecretStores.ChatWorkspace("fake", "TACME"))?.Reveal();
    }

    private static Harness NewHarness(bool withKey = true, string publicUrl = "")
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var provider = new FakeChatProvider();
        var time = new FakeTimeProvider(Now);
        var log = new CapturingLogger();
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = publicUrl }));
        var protector = new SecretProtector(new SecretCipher(withKey ? RandomNumberGenerator.GetBytes(32) : null, null));

        return new Harness
        {
            Chat = new ChatController(db, provider, new StubCaller("Root"), time, protector, links, RosterSeed.For(db, RosterSeed.NewAppDb()), log)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
            Db = db,
            Provider = provider,
            Time = time,
            Log = log,
            Options = options,
            Protector = protector,
            Links = links,
        };
    }

    private static async Task<int> AddProjectAsync(HatchContext db, string key)
    {
        var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private sealed class CapturingLogger : ILogger<ChatController>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }

    private sealed class StubCaller(string name) : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(name);
    }
}
