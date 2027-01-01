using System.Text.Json;

namespace Hatch.Contracts;

// ---- Projects ----

/// <param name="IssueCount">
/// What the delete guard will look at, so the Projects page can grey the button
/// rather than offer a 409.
/// </param>
/// <param name="Color">
/// <c>#rrggbb</c>, lower case, or null if nobody has chosen one yet - see
/// <see cref="EfHatchProject.Color"/>.
/// </param>
/// <param name="Icon">A slug naming one of a closed set of stock icons, or null if nobody has chosen one yet - see <see cref="EfHatchProject.Icon"/>.</param>
/// <param name="Repositories">The remotes this project is bound to, in order - the first is the primary.</param>
/// <param name="LogoUpdatedAt">When the project's logo was last written, or null if it has none.</param>
/// <param name="Members">Who owns or approves on this project, resolved - the same list <c>GET .../members</c> answers with.</param>
/// <param name="CanApprove">Whether the caller is a live owner or approver - the same question <c>IProjectAccess.CanApproveAsync</c> answers.</param>
/// <param name="CanAdminister">Whether the caller is a live owner - the same question <c>IProjectAccess.IsOwnerAsync</c> answers.</param>
/// <param name="AutoHealBugEnabled">Whether a trunk failure files a bug at all - see <see cref="EfHatchProject.AutoHealBugEnabled"/>. Off by default, which is today's behaviour.</param>
/// <param name="AutoHealBugPriority">The priority a trunk-failure bug is filed at - see <see cref="PriorityLevels"/>.</param>
/// <param name="AutoHealBugPreApproval">The pre-approval level a trunk-failure bug is born at - see <see cref="PreApprovalLevels"/>.</param>
/// <param name="AutoHealBugModel">The model a trunk-failure bug is filed to run on - see <see cref="EfHatchProject.AutoHealBugModel"/>.</param>
/// <param name="AutoHealBugEffort">The thinking budget a trunk-failure bug is filed to run at - see <see cref="EfHatchProject.AutoHealBugEffort"/>.</param>
/// <param name="AutoHealBugStatusId">The column a trunk-failure bug is born in, or null to track the column that feeds implementation - see <see cref="EfHatchProject.AutoHealBugStatusId"/>.</param>
/// <param name="RepoSourced">Whether this project's playbooks are sourced from its repository rather than written on the board - see <see cref="EfHatchProject.RepoSourced"/>. Off by default.</param>
/// <param name="RepoSourcedBy">Who last set <paramref name="RepoSourced"/>, or null until the first write - see <see cref="EfHatchProject.RepoSourcedBy"/>.</param>
/// <param name="RepoSourcedAt">When <paramref name="RepoSourced"/> was last set, or null until the first write - see <see cref="EfHatchProject.RepoSourcedAt"/>.</param>
/// <param name="RunnerTags">Which runners may implement this project's work, normalised - see <see cref="EfHatchProject.RunnerTags"/>.</param>
/// <param name="ReflectionCadenceDays">How often this project reflects, in whole days, or null if it never does - see <see cref="EfHatchProject.ReflectionCadenceDays"/>.</param>
/// <param name="ReflectionLastPeriodStart">The start of the last period this project reflected on, or null if it never has - see <see cref="EfHatchProject.ReflectionLastPeriodStart"/>.</param>
/// <param name="ReflectionNextDueAt">When this project's next reflection falls due - see <see cref="ReflectionCadence.NextDue"/>. Null where <paramref name="ReflectionCadenceDays"/> is null.</param>
/// <param name="BindsTracker">Whether this project binds the tracker's own repository - see <see cref="EfHatchProject.BindsTracker"/>. At most one project does. Off by default.</param>
/// <param name="BindsTrackerBy">Who last changed <paramref name="BindsTracker"/> on this project, or null until the first write - see <see cref="EfHatchProject.BindsTrackerBy"/>.</param>
/// <param name="BindsTrackerAt">When <paramref name="BindsTracker"/> was last changed on this project, or null until the first write - see <see cref="EfHatchProject.BindsTrackerAt"/>.</param>
/// <param name="StoriesOnEpics">Whether this project's stories show on their epics - see <see cref="EfHatchProject.StoriesOnEpics"/>. Off by default.</param>
/// <param name="CheckApprovesMerge">Whether a passing check counts as the approval that lets a pull request merge - see <see cref="EfHatchProject.CheckApprovesMerge"/>. Off by default.</param>
/// <param name="CheckApprovesMergeBy">Who last changed <paramref name="CheckApprovesMerge"/>, or null until the first change - see <see cref="EfHatchProject.CheckApprovesMergeBy"/>.</param>
/// <param name="CheckApprovesMergeAt">When <paramref name="CheckApprovesMerge"/> was last changed, or null until the first change - see <see cref="EfHatchProject.CheckApprovesMergeAt"/>.</param>
/// <param name="NoCodeCloses">Whether a no-code declaration on an issue closes it outright - see <see cref="EfHatchProject.NoCodeCloses"/>. Off by default.</param>
/// <param name="NoCodeClosesBy">Who last changed <paramref name="NoCodeCloses"/>, or null until the first change - see <see cref="EfHatchProject.NoCodeClosesBy"/>.</param>
/// <param name="NoCodeClosesAt">When <paramref name="NoCodeCloses"/> was last changed, or null until the first change - see <see cref="EfHatchProject.NoCodeClosesAt"/>.</param>
/// <param name="RunnersWorkContributions">Whether a runner works a contribution's branch when it conflicts or its build fails - see <see cref="EfHatchProject.RunnersWorkContributions"/>. Off by default.</param>
/// <param name="RunnersWorkContributionsBy">Who last changed <paramref name="RunnersWorkContributions"/>, or null until the first change - see <see cref="EfHatchProject.RunnersWorkContributionsBy"/>.</param>
/// <param name="RunnersWorkContributionsAt">When <paramref name="RunnersWorkContributions"/> was last changed, or null until the first change - see <see cref="EfHatchProject.RunnersWorkContributionsAt"/>.</param>
/// <param name="OnePullRequestPolicy">Whether the project's one-PR default binds its stories - see <see cref="OnePullRequestPolicies"/> and <see cref="EfHatchProject.OnePullRequestPolicy"/>. Optional by default.</param>
/// <param name="OnePullRequestPolicyBy">Who last changed <paramref name="OnePullRequestPolicy"/>, or null until the first change - see <see cref="EfHatchProject.OnePullRequestPolicyBy"/>.</param>
/// <param name="OnePullRequestPolicyAt">When <paramref name="OnePullRequestPolicy"/> was last changed, or null until the first change - see <see cref="EfHatchProject.OnePullRequestPolicyAt"/>.</param>
/// <param name="Priority">How much the project matters to the loop - see <see cref="ProjectPriorities"/> and <see cref="EfHatchProject.Priority"/>. Normal by default.</param>
/// <param name="PriorityBy">Who last changed <paramref name="Priority"/>, or null until the first change - see <see cref="EfHatchProject.PriorityBy"/>.</param>
/// <param name="PriorityAt">When <paramref name="Priority"/> was last changed, or null until the first change - see <see cref="EfHatchProject.PriorityAt"/>.</param>
/// <param name="FilesContributions">Whether the board files its repositories' outside pull requests as contributions - see <see cref="EfHatchProject.FilesContributions"/>. Off by default.</param>
/// <param name="FilesContributionsBy">Who last changed <paramref name="FilesContributions"/>, or null until the first change - see <see cref="EfHatchProject.FilesContributionsBy"/>.</param>
/// <param name="FilesContributionsAt">When <paramref name="FilesContributions"/> was last changed, or null until the first change - see <see cref="EfHatchProject.FilesContributionsAt"/>.</param>
/// <param name="AllowsUnsignedCommits">Whether the project allows commits that are not signed - see <see cref="EfHatchProject.AllowsUnsignedCommits"/>. On by default.</param>
/// <param name="AllowsUnsignedCommitsBy">Who last changed <paramref name="AllowsUnsignedCommits"/>, or null until the first change - see <see cref="EfHatchProject.AllowsUnsignedCommitsBy"/>.</param>
/// <param name="AllowsUnsignedCommitsAt">When <paramref name="AllowsUnsignedCommits"/> was last changed, or null until the first change - see <see cref="EfHatchProject.AllowsUnsignedCommitsAt"/>.</param>
/// <param name="FilesSecondTryTickets">Whether the board files a bug for a test that keeps needing a second try - see <see cref="EfHatchProject.FilesSecondTryTickets"/>. On by default.</param>
/// <param name="FilesSecondTryTicketsBy">Who last changed <paramref name="FilesSecondTryTickets"/>, or null until the first change - see <see cref="EfHatchProject.FilesSecondTryTicketsBy"/>.</param>
/// <param name="FilesSecondTryTicketsAt">When <paramref name="FilesSecondTryTickets"/> was last changed, or null until the first change - see <see cref="EfHatchProject.FilesSecondTryTicketsAt"/>.</param>
/// <param name="LastIssueNumber">The highest issue number this project has handed out, or 0 for none. Never lowered when an issue is deleted - see <see cref="EfHatchProject.NextIssueNumber"/>.</param>
/// <param name="TrainDriver">This project's merge train's own last driver act, or null where nobody has acted - see <see cref="ProjectTrainActDto"/>.</param>
/// <param name="Kind">What the project is - see <see cref="ProjectKinds"/> and <see cref="EfHatchProject.Kind"/>. A board by default.</param>
/// <param name="UpdateBeforeMerge">Whether the merge train brings a branch current with the trunk before merging it - see <see cref="EfHatchProject.UpdateBeforeMerge"/>. On by default.</param>
/// <param name="DecisionsLimit">How many decisions the project may owe a person at once, or null for no limit - see <see cref="EfHatchProject.DecisionsLimit"/>.</param>
/// <param name="DecisionsLimitBy">Who last changed <paramref name="DecisionsLimit"/>, a clear included, or null until the first change - see <see cref="EfHatchProject.DecisionsLimitBy"/>.</param>
/// <param name="DecisionsLimitAt">When <paramref name="DecisionsLimit"/> was last changed, or null until the first change - see <see cref="EfHatchProject.DecisionsLimitAt"/>.</param>
/// <param name="FeedFloor">The fewest open tickets the feed wants waiting before it files, or null where the feed is off - see <see cref="EfHatchProject.FeedFloor"/>.</param>
/// <param name="FeedBatchSize">How many tickets one feed files at once - see <see cref="EfHatchProject.FeedBatchSize"/>.</param>
/// <param name="FeedColumnIds">The columns the feed counts, sorted - see <see cref="EfHatchProject.FeedColumnIds"/>.</param>
/// <param name="FeedBrief">What the feed is told to file about - see <see cref="EfHatchProject.FeedBrief"/>.</param>
/// <param name="FeedDailyLimit">How many feeds a day the project may file - see <see cref="EfHatchProject.FeedDailyLimit"/>.</param>
/// <param name="DecisionsOwed">How many decisions the project owes right now: a waiting question counts one, and so does a pull request waiting on an approver. Null unless the project has a limit, and filled only by <c>GET /api/projects</c>.</param>
/// <param name="KeysPickModels">Whether an API key may set an issue's picks here, only where there is none or lower - see <see cref="EfHatchProject.KeysPickModels"/>. On by default, and an owner can turn it off.</param>
/// <param name="KeysPickModelsBy">Who last changed <paramref name="KeysPickModels"/>, or null until the first change - see <see cref="EfHatchProject.KeysPickModelsBy"/>.</param>
/// <param name="KeysPickModelsAt">When <paramref name="KeysPickModels"/> was last changed, or null until the first change - see <see cref="EfHatchProject.KeysPickModelsAt"/>.</param>
/// <param name="ScreensPitches">Whether runners may read this project's pitches from outside, giving each a yes or a no with a reason - see <see cref="EfHatchProject.ScreensPitches"/>. On by default.</param>
/// <param name="QuestionClockEasyMinutes">How many minutes an easy question waits before the board settles it, or null where it never does - see <see cref="EfHatchProject.QuestionClockEasyMinutes"/>.</param>
/// <param name="QuestionClockHardMinutes">How many minutes a hard question waits before the board settles it, or null where it never does - see <see cref="EfHatchProject.QuestionClockHardMinutes"/>.</param>
/// <param name="QuestionClockLevel">The level an easy question settles to, <c>build</c> or <c>merge</c>, or null where every wait is null - see <see cref="EfHatchProject.QuestionClockLevel"/>.</param>
/// <param name="QuestionClockBy">Who last changed the question clock, a clear included, or null until the first change - see <see cref="EfHatchProject.QuestionClockBy"/>.</param>
/// <param name="QuestionClockAt">When the question clock was last changed, or null until the first change - see <see cref="EfHatchProject.QuestionClockAt"/>.</param>
/// <param name="QuestionClockAwayEasyMinutes">How many minutes an easy question waits while every owner is away, or null to use the usual wait - see <see cref="EfHatchProject.QuestionClockAwayEasyMinutes"/>.</param>
/// <param name="QuestionClockAwayHardMinutes">How many minutes a hard question waits while every owner is away, or null to use the usual wait - see <see cref="EfHatchProject.QuestionClockAwayHardMinutes"/>.</param>
/// <param name="ShapingDailyLimit">How many shaping tickets the project may file a day, 1 to 100 - see <see cref="EfHatchProject.ShapingDailyLimit"/>. Five until an owner sets it.</param>
/// <param name="AreasClimbingAtOnce">How many areas of the project climb at once - see <see cref="EfHatchProject.AreasClimbingAtOnce"/>. 3 by default.</param>
/// <param name="AgentAllowancePerDay">How many pitches a day an agent's yes may start, 0 to 100 - see <see cref="EfHatchProject.AgentAllowancePerDay"/>. 0, so agents only advise, until an owner sets it.</param>
/// <param name="AgentAllowanceSetBy">The name of the owner who set <paramref name="AgentAllowancePerDay"/>. Null where nobody has, and where that person no longer owns the project.</param>
/// <param name="AgentAllowanceHoldsNothing">True where the person who set the allowance no longer owns the project, so it holds nothing until an owner sets it again.</param>
/// <param name="QuestionClockHardLevel">The level a hard question settles to, <c>build</c> or <c>merge</c>, or null where <paramref name="QuestionClockLevel"/> is - see <see cref="EfHatchProject.QuestionClockHardLevel"/>.</param>
public record ProjectDto(
    int Id, string Key, string Name, int IssueCount, DateTimeOffset CreatedAt, string? Color, string? Icon,
    IReadOnlyList<ProjectRepositoryDto> Repositories, DateTimeOffset? LogoUpdatedAt,
    IReadOnlyList<ProjectMemberDto> Members, bool CanApprove, bool CanAdminister,
    string Landing = Landings.PullRequest, bool ChecksRequired = true, bool OnePullRequest = false,
    string AutoHealBugPriority = PriorityLevels.EmergencyName, string AutoHealBugPreApproval = PreApprovalLevels.ExpressName,
    bool AutoHealBugEnabled = false, int? AutoHealBugStatusId = null,
    string AutoHealBugModel = TrunkBugDefaults.Model, string AutoHealBugEffort = TrunkBugDefaults.Effort,
    bool RepoSourced = false, string? RepoSourcedBy = null, DateTimeOffset? RepoSourcedAt = null,
    IReadOnlyList<string> RunnerTags = null!,
    int? ReflectionCadenceDays = null, DateTimeOffset? ReflectionLastPeriodStart = null, DateTimeOffset? ReflectionNextDueAt = null,
    bool BindsTracker = false, string? BindsTrackerBy = null, DateTimeOffset? BindsTrackerAt = null,
    bool StoriesOnEpics = false,
    bool CheckApprovesMerge = false, string? CheckApprovesMergeBy = null, DateTimeOffset? CheckApprovesMergeAt = null,
    bool NoCodeCloses = false, string? NoCodeClosesBy = null, DateTimeOffset? NoCodeClosesAt = null,
    bool RunnersWorkContributions = false, string? RunnersWorkContributionsBy = null, DateTimeOffset? RunnersWorkContributionsAt = null,
    string OnePullRequestPolicy = OnePullRequestPolicies.Optional, string? OnePullRequestPolicyBy = null, DateTimeOffset? OnePullRequestPolicyAt = null,
    string Priority = ProjectPriorities.Normal, string? PriorityBy = null, DateTimeOffset? PriorityAt = null,
    bool FilesContributions = false, string? FilesContributionsBy = null, DateTimeOffset? FilesContributionsAt = null,
    bool AllowsUnsignedCommits = true, string? AllowsUnsignedCommitsBy = null, DateTimeOffset? AllowsUnsignedCommitsAt = null,
    int LastIssueNumber = 0,
    ProjectTrainActDto? TrainDriver = null,
    string Kind = ProjectKinds.Board,
    bool UpdateBeforeMerge = true,
    int? DecisionsLimit = null, string? DecisionsLimitBy = null, DateTimeOffset? DecisionsLimitAt = null,
    int? DecisionsOwed = null,
    // Contracts cannot see ProjectFeed in Hatch.Api, so its defaults (10 and 1) are written out here.
    int? FeedFloor = null, int FeedBatchSize = 10, IReadOnlyList<int>? FeedColumnIds = null, string FeedBrief = "", int FeedDailyLimit = 1,
    bool KeysPickModels = false, string? KeysPickModelsBy = null, DateTimeOffset? KeysPickModelsAt = null,
    bool ScreensPitches = true,
    int? QuestionClockEasyMinutes = null, int? QuestionClockHardMinutes = null, string? QuestionClockLevel = null,
    string? QuestionClockBy = null, DateTimeOffset? QuestionClockAt = null,
    int? QuestionClockAwayEasyMinutes = null, int? QuestionClockAwayHardMinutes = null,
    int ShapingDailyLimit = ReadinessProjectShapingDto.DefaultDailyLimit,
    // Written out for the same reason as the feed's defaults: see ProjectClimbs.
    int AreasClimbingAtOnce = 3,
    // And ProjectAgentAllowance.DefaultPerDay.
    int AgentAllowancePerDay = 0, string? AgentAllowanceSetBy = null, bool AgentAllowanceHoldsNothing = false,
    bool FilesSecondTryTickets = true, string? FilesSecondTryTicketsBy = null, DateTimeOffset? FilesSecondTryTicketsAt = null,
    string? QuestionClockHardLevel = null)
{
    // A default parameter value must be a compile-time constant, so the
    // empty-rather-than-null default lives here instead of on the parameter -
    // see RunnerDto.Tags for the same shape.
    public IReadOnlyList<string> RunnerTags { get; init; } = RunnerTags ?? [];

    // The same empty-rather-than-null shape, for the feed's column ids.
    public IReadOnlyList<int> FeedColumnIds { get; init; } = FeedColumnIds ?? [];
}

/// <summary>
/// A stored file, as the list and the upload describe it. The bytes are not
/// here: <c>GET /api/attachments/{id}</c> serves them.
/// </summary>
public record AttachmentDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset CreatedAt);

/// <summary>
/// A new project. <paramref name="Key"/> is checked against
/// <see cref="EfHatchProject.KeyPattern"/> and against every existing key. It
/// can be changed later, at a price the operator is shown first - see
/// <see cref="EfHatchProject.Key"/>.
/// </summary>
/// <param name="Color"><c>#rrggbb</c>, or absent to leave it unset.</param>
/// <param name="Icon">A slug naming one of a closed set of stock icons, or absent to leave it unset.</param>
public record ProjectCreateRequest(string Key, string Name, string? Color = null, string? Icon = null);

/// <summary>
/// A rename. <paramref name="Name"/> is what usually moves;
/// <paramref name="Key"/> is the one that costs something and is null in almost
/// every request - see <see cref="EfHatchProject.Key"/> for what a rekey breaks
/// and what it does not.
/// </summary>
/// <param name="Color">Null leaves it alone; <c>""</c> clears it; a hex value like <c>#6b7280</c> sets it.</param>
/// <param name="Icon">Null leaves it alone; <c>""</c> clears it; a slug sets it.</param>
public record ProjectPatchRequest(string? Name, string? Key = null, string? Color = null, string? Icon = null);

/// <summary>
/// One git remote bound to a project, as every client reads it back.
/// </summary>
/// <param name="Canonical">
/// The matching identity <c>RemoteIdentity.Canonical</c> folded <paramref name="Remote"/> to -
/// what a second entry is checked against, never recomputed by a client.
/// </param>
/// <param name="Changelog">True when the repository takes a changelog file; false until an owner elects it.</param>
public record ProjectRepositoryDto(string Remote, string Canonical, string? BaseBranch, bool Changelog = false);

/// <summary>
/// One entry in the ordered list a <c>PUT</c> replaces the whole set with -
/// the first in the array is the primary.
/// </summary>
/// <param name="Changelog">True when the repository takes a changelog file. The list is replaced whole, so leaving it out writes false.</param>
public record ProjectRepositoryWriteRequest(string Remote, string? BaseBranch, bool Changelog = false);

/// <summary>One person's role on a project, as every client reads it back.</summary>
/// <param name="Agent">On a list: the name of the key this member has let in as their agent and that still reaches the list, or null. A board's members never carry one.</param>
/// <param name="AgentId">The id of that key, on the caller's own row alone: every other row says null, so no key id of somebody else's goes on the wire. It is the id a hand-off names.</param>
/// <param name="ForgeLogin">On a project: the forge account this member opens pull requests from, as typed, or null. A list's members never carry one.</param>
/// <param name="PreApprovesPullRequests">On a project: whether this member's outside pull requests are approved in advance. Needs a forge account. False on a list.</param>
/// <param name="PreApprovesPullRequestsBy">Who last changed the switch, or null until the first change.</param>
/// <param name="PreApprovesPullRequestsAt">When the switch last changed, or null until the first change.</param>
/// <param name="AwayUntil">On a project: when this member is away until, or null when they are not away or the time has passed. Null on a list.</param>
public record ProjectMemberDto(
    Guid PersonId, string Name, string Role, string? Agent = null, Guid? AgentId = null,
    string? ForgeLogin = null, bool PreApprovesPullRequests = false,
    string? PreApprovesPullRequestsBy = null, DateTimeOffset? PreApprovesPullRequestsAt = null,
    DateTimeOffset? AwayUntil = null);

/// <summary>
/// A list, as its members read it back: a project of kind <see cref="ProjectKinds.List"/>.
/// </summary>
/// <param name="Key">The list's key, upper case, in the same namespace as a board project's.</param>
/// <param name="MyRole">The caller's own role on the list - <c>owner</c> until others can be added.</param>
public record ListDto(string Key, string Name, DateTimeOffset CreatedAt, IReadOnlyList<ProjectMemberDto> Members, string MyRole);

/// <summary>
/// A list as an admin sees that it exists: its key, its name, when it was made, who is
/// in it, and whether an owner is left. Nothing from inside it - no todo, no title, no
/// count - and no time that moves when a todo does.
/// </summary>
/// <param name="HasLiveOwner">False when every owner's person is gone, so nobody is left who may change the list.</param>
public record ListSummaryDto(string Key, string Name, DateTimeOffset CreatedAt, IReadOnlyList<ProjectMemberDto> Members, bool HasLiveOwner);

/// <summary>
/// An admin's hand-over of a list nobody is looking after: the list's key, which must match
/// the path, and the person who becomes its owner, who must be one of its live members.
/// </summary>
public record ListHandOverRequest(string? Key, Guid? PersonId);

/// <summary>An admin's delete of a list with no live member: the list's key, which must match the path, so a wrong id deletes nothing.</summary>
public record ListCleanupRequest(string? Key);

/// <summary>A new list: its key and its name, both required, under the rules a project's follow.</summary>
public record ListCreateRequest(string? Key, string? Name);

/// <summary>A rename, a rekey, or both. A field left out is left alone.</summary>
public record ListPatchRequest(string? Name = null, string? Key = null);

/// <summary>
/// A role to set a member to - <c>"owner"</c> or <c>"approver"</c>, nothing else - and, optionally, the
/// forge account the member opens pull requests from and whether those are approved in advance.
/// </summary>
/// <param name="ForgeLogin">Left out (null) leaves the account alone; <c>""</c> clears it.</param>
/// <param name="PreApprovesPullRequests">Left out (null) leaves the switch alone. On needs a forge account.</param>
public record ProjectMemberWriteRequest(string Role, string? ForgeLogin = null, bool? PreApprovesPullRequests = null);

/// <summary>The key a member lets into a list as their agent: one of their own, by id.</summary>
public record ListAgentWriteRequest(Guid? ApiKeyId);

/// <summary>
/// What one person may see of the projects: <c>none</c>, <c>all</c>, or <c>some</c>, with the
/// project ids it names. <c>all</c> carries every project id, the same as a person who has
/// never been given a scope, so a client never branches on the mode to draw the list.
/// </summary>
public record PersonScopeDto(Guid PersonId, string Mode, IReadOnlyList<int> ProjectIds);

/// <summary>
/// A scope to give a person. <c>ProjectIds</c> is required under <c>some</c> and ignored
/// under <c>none</c> and <c>all</c>.
/// </summary>
public record PersonScopeWriteRequest(string? Mode, IReadOnlyList<int>? ProjectIds);

/// <summary>
/// A chat workspace Hatch is connected to. There is no token field: the bot
/// token goes in and never comes back out, <c>HasToken</c> says only that one
/// is held. <c>HasAppToken</c> says the same of the app-level token, and
/// <c>AppTokenUnreadable</c> that one is stored but cannot be opened with the
/// current key. <c>ProjectIds</c> is the caller's own view: a project hidden from
/// a scoped admin is not counted here either.
/// </summary>
public record ChatWorkspaceDto(
    int Id, string Provider, string ExternalId, string Name, bool HasToken, bool HasAppToken, bool AppTokenUnreadable,
    DateTimeOffset CreatedAt, IReadOnlyList<int> ProjectIds, string? TypeEmoji = null, string? FilingEmoji = null,
    bool JoinPublicChannels = false, int? FilingStatusId = null);

/// <summary>A workspace's type emoji pattern, such as <c>issue-{type}</c>; empty or null clears it.</summary>
public record ChatTypeEmojiRequest(string? Pattern);

/// <summary>The column a workspace's chat tickets are born in; null clears it, and the column marked for filing is used.</summary>
public record ChatFilingColumnRequest(int? StatusId);

/// <summary>A workspace's filing emoji name, such as <c>ticket</c>; empty or null clears it.</summary>
public record ChatFilingEmojiRequest(string? Name);

/// <summary>Whether the workspace's app joins every public channel on its own.</summary>
public record ChatJoinPublicChannelsRequest(bool On);

/// <summary>
/// What is waiting to be sent to one workspace, and what the chat service last
/// said. <c>Waiting</c> and <c>Dropped</c> count messages; <c>LastSaid</c> is
/// the last sentence a send was refused with and <c>LastSaidAt</c> when, both
/// null while sends work. <c>FailingSince</c> is when the run of failures began.
/// <c>ListeningSince</c> is when Hatch last opened its connection to listen to the
/// workspace, null until one has opened. <c>ListenFailingSince</c> is when the run
/// of failed attempts to open or keep it began, null while listening works.
/// <c>ListenLastSaid</c> is the sentence the last failed attempt was refused with,
/// null when there is none; for a token that cannot be opened it is Hatch's own
/// sentence, not the chat service's.
/// </summary>
public record ChatWorkspaceDeliveryDto(
    int WorkspaceId, int Waiting, int Dropped, string? LastSaid, DateTimeOffset? LastSaidAt, DateTimeOffset? FailingSince,
    DateTimeOffset? ListeningSince, DateTimeOffset? ListenFailingSince, string? ListenLastSaid);

/// <summary>
/// Delivery state for every connected workspace. <c>LinksOn</c> is whether
/// messages can link back to a ticket, which needs the install's public address.
/// </summary>
public record ChatDeliveryDto(bool LinksOn, IReadOnlyList<ChatWorkspaceDeliveryDto> Workspaces);

/// <summary>A bot token to connect a workspace with, or to replace its token with.</summary>
public record ChatTokenRequest(string? Token);

/// <summary>The app manifest a chat service's own screen takes, as the JSON text it wants pasted.</summary>
public record ChatManifestDto(string Provider, string Manifest);

/// <summary>Lines to add to an existing app's manifest, at the place <c>Path</c> names.</summary>
public record ChatManifestAdditionDto(string Path, string Lines);

/// <summary>What a workspace's app lacks of the manifest. Empty when it lacks nothing.</summary>
public record ChatManifestChangesDto(IReadOnlyList<ChatManifestAdditionDto> Additions);

/// <summary>The projects to bind a workspace to, replacing the set it carries now.</summary>
public record ChatProjectsRequest(IReadOnlyList<int>? ProjectIds);

/// <summary>One channel a workspace's token can see.</summary>
public record ChatChannelDto(string Id, string Name, bool IsPrivate, bool IsMember);

/// <summary>
/// A channel set up as a room: which of the four kinds of message it takes, and
/// which projects it carries. <c>ProjectIds</c> is empty under
/// <c>AllProjects</c>, and is the caller's own visible set otherwise.
/// <c>FilesMessages</c> files a ticket from every message a person posts there.
/// </summary>
public record ChatRoomDto(
    int Id, int WorkspaceId, string ChannelId, string ChannelName, bool Changelog, bool Questions, bool Problems,
    bool UnownedProblems, bool AllProjects, IReadOnlyList<int> ProjectIds, bool FilesMessages = false);

/// <summary>A channel to set up as a room, or the switches and project list it starts with.</summary>
public record ChatRoomCreateRequest(
    string ChannelId, string ChannelName, bool Changelog, bool Questions, bool Problems, bool UnownedProblems,
    bool AllProjects, IReadOnlyList<int>? ProjectIds, bool FilesMessages = false);

/// <summary>A change to a room. A field left null leaves it as it was.</summary>
public record ChatRoomPatchRequest(
    bool? Changelog, bool? Questions, bool? Problems, bool? UnownedProblems, bool? AllProjects, IReadOnlyList<int>? ProjectIds,
    bool? FilesMessages = null);

/// <summary>The stretch of time a progress report covers: from when the last one was composed (or the first day of the period) to when this one posts.</summary>
public record ChatReportCoversDto(DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// A room's report schedule. <c>Weekday</c> is the English name in lower case,
/// <c>At</c> is <c>HH:mm</c> on the clock in <c>TimeZone</c>, and <c>Written</c>
/// is <c>client</c> or <c>team</c>. <c>NextPostAt</c> is an instant. <c>AttachPdf</c>
/// is whether each post sends the report as a file under its message.
/// </summary>
public record ChatReportScheduleDto(
    int Every, string Weekday, string At, string TimeZone, string Written, string SetBy, DateTimeOffset SetAt,
    DateTimeOffset NextPostAt, ChatReportCoversDto NextCovers, bool AttachPdf);

/// <summary>
/// One room that carries a project the caller may see, with its schedule or
/// null, and its last scheduled post or null. Carries no channel id and no token: <c>ChannelName</c> is the name
/// alone. <c>Projects</c> are the keys of the projects it carries that the
/// caller may see, and <c>CarriesOthers</c> is whether it carries more.
/// </summary>
public record ChatReportScheduleRowDto(
    int RoomId, string ChannelName, int WorkspaceId, string WorkspaceName, IReadOnlyList<string> Projects, bool CarriesOthers,
    bool Changelog, bool Questions, bool Problems, ChatReportScheduleDto? Schedule, ChatReportLastPostDto? LastPost);

/// <summary>
/// A room's last scheduled post that was sent: <c>At</c> is when it was composed, equal to <c>Covers.To</c>
/// (the sender records no send time), and <c>Covers</c> is the period it covered.
/// </summary>
public record ChatReportLastPostDto(DateTimeOffset At, ChatReportCoversDto Covers);

/// <summary>
/// A room's flow schedule. <c>StartsAt</c> is <c>HH:mm</c> on the clock in <c>TimeZone</c>: the time of the daily
/// post, with a post every <c>EveryHours</c> from it round the clock. <c>NextPostAt</c> is an instant, and
/// <c>NextIsDaily</c> is whether that post is the daily one.
/// </summary>
public record ChatFlowScheduleDto(
    int EveryHours, string StartsAt, string TimeZone, string SetBy, DateTimeOffset SetAt, DateTimeOffset NextPostAt, bool NextIsDaily);

/// <summary>
/// One room that carries a project the caller may see, with its flow schedule or null. Carries no channel id and
/// no token. <c>Projects</c> are the keys of the projects it carries that the caller may see, and
/// <c>CarriesOthers</c> is whether it carries more.
/// </summary>
public record ChatFlowScheduleRowDto(
    int RoomId, string ChannelName, int WorkspaceId, string WorkspaceName, IReadOnlyList<string> Projects, bool CarriesOthers,
    ChatFlowScheduleDto? Schedule);

/// <summary>
/// A flow schedule to set or to replace a room's with. A field left out takes its default: <c>EveryHours</c> 4 and
/// <c>StartsAt</c> 09:00. <c>TimeZone</c> is required.
/// </summary>
public record ChatFlowScheduleRequest(int? EveryHours, string? StartsAt, string? TimeZone);

/// <summary>When a flow schedule that is not saved would next post, and whether that post is the daily one.</summary>
public record ChatFlowNextPostDto(DateTimeOffset NextPostAt, bool NextIsDaily);

/// <summary>
/// A schedule to set or to replace a room's with. A field left out is refused, but for <c>AttachPdf</c>,
/// where null is false.
/// </summary>
public record ChatReportScheduleRequest(
    int? Every, string? Weekday, string? At, string? TimeZone, string? Written, bool? AttachPdf = null);

/// <summary>When a schedule that is not saved would next post, and what that post would cover.</summary>
public record ChatReportNextPostDto(DateTimeOffset NextPostAt, ChatReportCoversDto NextCovers);

/// <summary>
/// What to post to a room now: who the report is written for (<c>client</c> or <c>team</c>), how many weeks
/// it covers (1, 2 or 4), and the time zone whose days it counts. A field left out is refused, but for
/// <c>AttachPdf</c>, whether the report goes as a file too, where null is false.
/// </summary>
public record ChatReportPostRequest(string? Written, int? Every, string? TimeZone, bool? AttachPdf = null);

/// <summary>
/// A room's readiness schedule. <c>Weekday</c> is the English name in lower case, <c>At</c> is <c>HH:mm</c> on the
/// clock in <c>TimeZone</c>, and <c>Written</c> is <c>client</c> or <c>team</c>. <c>LeaveOut</c> is the ids of the
/// areas a post leaves out, ascending, of the projects the caller may see. <c>NextPostAt</c> and <c>Since</c> are
/// instants: when the next post goes, and where it reads what moved from.
/// </summary>
public record ChatReadinessScheduleDto(
    int Every, string Weekday, string At, string TimeZone, string Written, IReadOnlyList<long> LeaveOut, string SetBy,
    DateTimeOffset SetAt, DateTimeOffset NextPostAt, DateTimeOffset Since, bool AttachPdf);

/// <summary>
/// One room that carries a project the caller may see, with its readiness schedule or null. Carries no channel
/// id and no token. <c>Projects</c> are the keys of the projects it carries that the caller may see, and
/// <c>CarriesOthers</c> is whether it carries more.
/// </summary>
public record ChatReadinessScheduleRowDto(
    int RoomId, string ChannelName, int WorkspaceId, string WorkspaceName, IReadOnlyList<string> Projects, bool CarriesOthers,
    ChatReadinessScheduleDto? Schedule);

/// <summary>
/// A readiness schedule to set or to replace a room's with. A field left out is refused, but for <c>LeaveOut</c>,
/// where null is none, and <c>AttachPdf</c>, whether each post sends each project's readiness as a file too,
/// where null is false.
/// </summary>
public record ChatReadinessScheduleRequest(
    int? Every, string? Weekday, string? At, string? TimeZone, string? Written, IReadOnlyList<long>? LeaveOut = null,
    bool? AttachPdf = null);

/// <summary>
/// A room's readiness to post now. <c>Written</c> is <c>client</c> or <c>team</c>, <c>Every</c> is 1, 2 or 4 weeks
/// and <c>TimeZone</c> names a zone; all three are required. <c>LeaveOut</c> is the ids of the areas to leave out,
/// with every area under one, where null is none. <c>AttachPdf</c> is whether each project's readiness goes as a
/// file too, where null is false.
/// </summary>
public record ChatReadinessPostRequest(
    string? Written, int? Every, string? TimeZone, IReadOnlyList<long>? LeaveOut = null, bool? AttachPdf = null);

/// <summary>When a readiness schedule that is not saved would next post, and where that post reads what moved from.</summary>
public record ChatReadinessNextPostDto(DateTimeOffset NextPostAt, DateTimeOffset Since);

/// <summary>
/// What to post to a room now as its flow report: how many hours the last count is of, and the mean is per
/// (1, 2, 3, 4, 6, 8, 12 or 24; 4 where left out), and the time zone whose clock the title's times read in,
/// which is required. The message goes with one picture of the flow charts for the last 4 hours and the
/// last 2 days, drawn in that zone; <c>IncludeWeek</c> adds the chart for the last 7 days, where null is false.
/// </summary>
public record ChatFlowReportPostRequest(int? EveryHours, string? TimeZone, bool? IncludeWeek = null);

/// <summary>Whether a report was queued, and the sentence saying why not where it was not. <c>Reason</c> is left out when it was.</summary>
public record ChatReportPostedDto(bool Queued, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

/// <summary>Whether a test message was delivered, and the sentence if it was not.</summary>
public record ChatTestResultDto(bool Delivered, string? Reason);

/// <summary>
/// The caller's own Slack links: whether Hatch can send a link back at all, and
/// each workspace the caller may see with where their link stands there.
/// </summary>
public record MeChatDto(bool LinksOn, IReadOnlyList<MeChatWorkspaceDto> Workspaces);

/// <summary>One workspace the caller may see, and their link in it, or null for none.</summary>
public record MeChatWorkspaceDto(int Id, string Name, MeChatLinkDto? Link);

/// <summary>
/// The caller's link in a workspace. <c>State</c> is <c>waiting</c> or
/// <c>linked</c>; <c>ExpiresAt</c> is when a waiting link stops working, and
/// null once linked. <c>RunnerFailures</c> is whether a failing runner is told
/// to this person here; <c>StuckTickets</c> is whether a stuck ticket may be told to them
/// in a direct message, and off it goes to the project's blockers channel instead; <c>LastRefusal</c> is what the chat service last said
/// when it refused a direct message to them, and <c>LastRefusalAt</c> when - both
/// null until one is refused, and again after the next one is sent. <c>AssistantRunner</c> is the
/// name of the runner chosen to answer this person's conversations here - null where none is chosen,
/// its key is revoked, or it is no longer theirs.
/// </summary>
public record MeChatLinkDto(
    int Id, string State, string MemberName, DateTimeOffset? ExpiresAt,
    bool RunnerFailures, bool StuckTickets, string? LastRefusal, DateTimeOffset? LastRefusalAt,
    string? AssistantRunner = null);

/// <summary>A write to one of the caller's links - <c>null</c> on a field leaves it alone.</summary>
/// <param name="RunnerFailures">Whether a failing runner is told to the caller through this link.</param>
/// <param name="StuckTickets">Whether a stuck ticket may be told to the caller in a direct message through this link.</param>
/// <param name="AssistantRunner">The name of one of the caller's runners to answer their conversations through this link; an empty string clears the choice.</param>
public record MeChatLinkPatchRequest(bool? RunnerFailures, bool? StuckTickets = null, string? AssistantRunner = null);

/// <summary>
/// One person's Slack link, as an admin sees it. <c>State</c> is <c>waiting</c>
/// or <c>linked</c>; <c>ExpiresAt</c> is when a waiting link stops working, and
/// null once linked. Carries no member id, conversation id or secret.
/// </summary>
public record ChatLinkRowDto(
    int Id, Guid PersonId, int WorkspaceId, string WorkspaceName, string MemberName, string State, DateTimeOffset? ExpiresAt);

/// <summary>A Slack member, for the caller to pick themselves from. Never carries an email.</summary>
public record MeChatMemberDto(string Id, string Name, string? DisplayName);

/// <summary>The member whose email is one the caller signed in with, or null when none matched.</summary>
public record MeChatSuggestionDto(MeChatMemberDto? Member);

/// <summary>The Slack member the caller chose in a workspace.</summary>
public record MeChatLinkRequest(int WorkspaceId, string? MemberId);

/// <summary>The secret from a confirmation link. In the body, never the URL.</summary>
public record MeChatConfirmRequest(string? Secret);

/// <summary>A write to a project's landing settings - <c>null</c> on a field leaves it alone.</summary>
/// <param name="Landing">One of <see cref="Landings"/>.</param>
/// <param name="OnePullRequest">The project default for whether a story's tasks share its branch and one pull request - see <see cref="EfHatchProject.OnePullRequest"/>. Null leaves it alone.</param>
/// <param name="AutoHealBugEnabled">Whether a trunk failure files a bug at all - see <see cref="EfHatchProject.AutoHealBugEnabled"/>. Null leaves it alone.</param>
/// <param name="AutoHealBugPriority">A name from <see cref="PriorityLevels"/>. Null leaves it alone.</param>
/// <param name="AutoHealBugPreApproval">A name from <see cref="PreApprovalLevels"/>. Null leaves it alone.</param>
/// <param name="AutoHealBugStatusId">Null leaves it alone; <c>""</c> clears it back to automatic; a column id sets it - see <see cref="EfHatchProject.AutoHealBugStatusId"/>.</param>
/// <param name="AutoHealBugModel">A model a playbook accepts. Null leaves it alone; <c>""</c> puts the default back - see <see cref="EfHatchProject.AutoHealBugModel"/>.</param>
/// <param name="AutoHealBugEffort">An effort a playbook accepts. Null leaves it alone; <c>""</c> puts the default back - see <see cref="EfHatchProject.AutoHealBugEffort"/>.</param>
/// <param name="UpdateBeforeMerge">Whether the merge train brings a branch current with the trunk before merging it - see <see cref="EfHatchProject.UpdateBeforeMerge"/>. Null leaves it alone.</param>
public record ProjectLandingWriteRequest(
    string? Landing, bool? ChecksRequired, bool? OnePullRequest = null,
    bool? AutoHealBugEnabled = null, string? AutoHealBugPriority = null,
    string? AutoHealBugPreApproval = null, string? AutoHealBugStatusId = null,
    string? AutoHealBugModel = null, string? AutoHealBugEffort = null,
    bool? UpdateBeforeMerge = null);

/// <summary>A write to a project's reflection cadence - see <see cref="EfHatchProject.ReflectionCadenceDays"/>.</summary>
/// <param name="CadenceDays">A positive number of days, or null to turn reflection off.</param>
public record ProjectReflectionWriteRequest(int? CadenceDays);

/// <summary>A write to whether runners read a project's pitches - see <see cref="EfHatchProject.ScreensPitches"/>.</summary>
/// <param name="On">True to let runners read them, false to stop. Required: a body without it is refused.</param>
public record ProjectScreeningWriteRequest(bool? On);

/// <summary>
/// A write to a project's feed setting - see <see cref="EfHatchProject.FeedFloor"/>. A null
/// <paramref name="Floor"/> turns the feed off; a null on any other field leaves it alone.
/// </summary>
public record ProjectFeedWriteRequest(int? Floor, int? BatchSize = null, IReadOnlyList<int>? ColumnIds = null, string? Brief = null, int? DailyLimit = null);

/// <summary>A write to how many area shapings the board files for a project in a day: 1 to 100.</summary>
public record ProjectShapingWriteRequest(int DailyLimit);

/// <summary>A write to how many areas of a project climb at once: 1 to 100.</summary>
public record ProjectClimbsWriteRequest(int AtOnce);

/// <summary>A write to how many pitches a day an agent's yes may start in a project: 0 to 100.</summary>
public record ProjectAgentAllowanceWriteRequest(int PerDay);

/// <summary>A person asking for the next levels of these areas to be shaped.</summary>
public record AreaShapeRequest(IReadOnlyList<long>? AreaIds);

/// <summary>
/// What became of one area in an ask. <paramref name="Outcome"/> is <c>filed</c> (with its <paramref name="IssueKey"/>),
/// <c>waiting</c> for the day's limit, <c>already</c> in flight, or <c>refused</c> with a <paramref name="Sentence"/>.
/// </summary>
public record AreaShapeOutcomeDto(long AreaId, string Outcome, string? IssueKey = null, string? Sentence = null);

/// <summary>
/// Where one project's feed stands - the verdict of <c>FeedStanding.ReadAsync</c>. A project with the
/// feed off answers a null <paramref name="Floor"/> and <paramref name="Kind"/> 'off'.
/// </summary>
/// <param name="Kind">The verdict's kind, lower-camel: off, atFloor, open, limitReached, noRow or due.</param>
/// <param name="Sentence">The verdict's own sentence - the one the feed job logs.</param>
/// <param name="OpenKey">The brainstorm standing open, where there is one.</param>
/// <param name="NextMayFileAt">The earliest instant the daily limit lets another be filed, where it is reached.</param>
public record ProjectFeedStandingDto(int ProjectId, string ProjectKey, int? Floor, int Count, string Kind, string Sentence, string? OpenKey, DateTimeOffset? NextMayFileAt);

/// <summary>
/// Where one project's screening of pitches stands - the verdict of <c>ScreeningStanding.ReadAsync</c>.
/// </summary>
/// <param name="On">Whether the project screens pitches from outside. Its own pitches are screened either way.</param>
/// <param name="Unread">Pitches that no screening has read, and that one may still be handed: the project's own, and those from outside where <paramref name="On"/>.</param>
/// <param name="Kind">The verdict's kind, lower-camel: off, clear, open, limitReached, noRow or due.</param>
/// <param name="Sentence">The verdict's own sentence - the one the screening job logs.</param>
/// <param name="OpenKey">The screening standing open, where there is one.</param>
/// <param name="NextMayFileAt">The earliest instant the daily limit lets another be filed, where it is reached.</param>
public record ProjectScreeningStandingDto(int ProjectId, string ProjectKey, bool On, int Unread, string Kind, string Sentence, string? OpenKey, DateTimeOffset? NextMayFileAt);

/// <summary>A write to a project's playbook source - see <see cref="EfHatchProject.RepoSourced"/>.</summary>
public record ProjectRepoSourcedWriteRequest(bool RepoSourced);

/// <summary>A write to which runners may implement a project's work - see <see cref="EfHatchProject.RunnerTags"/>.</summary>
public record ProjectRunnerTagsWriteRequest(IReadOnlyList<string> Tags);

/// <summary>A write to whether a project binds the tracker's own repository - see <see cref="EfHatchProject.BindsTracker"/>.</summary>
public record ProjectBindsTrackerWriteRequest(bool BindsTracker);

/// <summary>A write to whether a project's stories show on their epics - see <see cref="EfHatchProject.StoriesOnEpics"/>.</summary>
public record ProjectStoriesOnEpicsWriteRequest(bool StoriesOnEpics);

/// <summary>A write to whether a passing check approves a project's pull request to merge - see <see cref="EfHatchProject.CheckApprovesMerge"/>.</summary>
public record ProjectCheckApprovesMergeWriteRequest(bool CheckApprovesMerge);

/// <summary>A write to whether a no-code declaration closes an issue outright - see <see cref="EfHatchProject.NoCodeCloses"/>.</summary>
public record ProjectNoCodeClosesWriteRequest(bool NoCodeCloses);

/// <summary>A write to whether runners work a contribution's branch - see <see cref="EfHatchProject.RunnersWorkContributions"/>.</summary>
public record ProjectRunnersWorkContributionsWriteRequest(bool RunnersWorkContributions);

/// <summary>A write to whether a project files outside pull requests as contributions - see <see cref="EfHatchProject.FilesContributions"/>.</summary>
public record ProjectFilesContributionsWriteRequest(bool FilesContributions);

/// <summary>A write to whether a project allows unsigned commits - see <see cref="EfHatchProject.AllowsUnsignedCommits"/>.</summary>
public record ProjectAllowsUnsignedCommitsWriteRequest(bool AllowsUnsignedCommits);

/// <summary>A write to whether a project files a bug for a test that keeps needing a second try - see <see cref="EfHatchProject.FilesSecondTryTickets"/>.</summary>
public record ProjectFilesSecondTryTicketsWriteRequest(bool FilesSecondTryTickets);

/// <summary>A write to whether an API key may set picks in a project - see <see cref="EfHatchProject.KeysPickModels"/>.</summary>
public record ProjectKeysPickModelsWriteRequest(bool KeysPickModels);

/// <summary>A write to a project's decisions limit, or null to clear it - see <see cref="EfHatchProject.DecisionsLimit"/>.</summary>
public record ProjectDecisionsLimitWriteRequest(int? DecisionsLimit);

/// <summary>
/// A write to a project's question clock - see <see cref="EfHatchProject.QuestionClockLevel"/>. Each wait is
/// null (that grade never settles) or within <see cref="QuestionClock.MinMinutes"/> and
/// <see cref="QuestionClock.MaxMinutes"/>. Each level is <c>build</c> or <c>merge</c>: <c>Level</c> for an easy
/// question, and for a hard one too where <c>HardLevel</c> is left out. A grade with a usual or away wait needs
/// its level, and with no wait both are null. Everything null clears the clock. The away waits, which apply while
/// every owner is away, take the same bounds; the request is the whole setting, so a caller that leaves them out
/// clears them.
/// </summary>
public record ProjectQuestionClockWriteRequest(
    int? EasyMinutes, int? HardMinutes, string? Level, int? AwayEasyMinutes = null, int? AwayHardMinutes = null,
    string? HardLevel = null);

/// <summary>The bounds of a question clock's waits, shared by the API, the board and the web.</summary>
public static class QuestionClock
{
    /// <summary>The shortest wait a question clock may hold, in minutes.</summary>
    public const int MinMinutes = 1;

    /// <summary>The longest wait a question clock may hold, in minutes: 30 days.</summary>
    public const int MaxMinutes = 43200;
}

/// <summary>A write to whether a project's one-PR default binds its stories - see <see cref="EfHatchProject.OnePullRequestPolicy"/>.</summary>
public record ProjectOnePrPolicyWriteRequest(string Policy);

/// <summary>A write to a project's level - see <see cref="EfHatchProject.Priority"/>.</summary>
public record ProjectPriorityWriteRequest(string Priority);

/// <summary>The answer to a <see cref="ProjectBindsTrackerWriteRequest"/>: the project as written, and which project the flag was taken from.</summary>
/// <param name="Project">The project written.</param>
/// <param name="ClearedKey">The key of the project the flag was taken from, or null if it was taken from none.</param>
public record ProjectBindsTrackerDto(ProjectDto Project, string? ClearedKey);

// ---- Statuses ----

/// <param name="Color">
/// <c>#rrggbb</c>, lower case. Carried on every column the board draws, because
/// the colour is what makes a column identifiable at a glance once the cards in
/// it are too narrow to read.
/// </param>
/// <param name="IsDeferred">
/// Whether this column is parked work rather than a lane on the board. Every
/// column is sent on every read, deferred ones included: the board drops them
/// when it draws itself, and the issue page needs them in order to offer the
/// move into one. A reader that wants the board's shape wants the columns this
/// is false on - the same list <c>Columns</c> measures the board off.
/// </param>
/// <param name="IsWip">
/// The stored flag: whether the operator has ticked this column into the WIP
/// section, whatever else is true of it. Not the same question as "does this
/// column count towards the limit" - a deferred or terminal column keeps
/// whatever it was flagged, and it is <c>WipSectionDto.StatusIds</c> that
/// answers the counted question. See <see cref="EfHatchStatus.IsWip"/>.
/// </param>
/// <param name="IsImplementation">
/// The stored tick: whether the operator has named this column as where code
/// gets written. A tick on a deferred or terminal column is carried as stored
/// and ignored by the reader, the same stranded-flag tolerance as
/// <paramref name="IsWip"/>. See <see cref="EfHatchStatus.IsImplementation"/>.
/// </param>
/// <param name="RunnerTags">Which runners may implement work standing in this column, normalised - see <see cref="EfHatchStatus.RunnerTags"/>.</param>
public record StatusDto(
    int Id, string Name, int SortOrder, bool IsTerminal, bool IsDeferred, bool IsWip, string Color,
    bool ExpressSkips = false, bool ParentPulls = false, bool AgentFiles = false, bool IsImplementation = false,
    bool IsProtected = false, bool MergesPullRequest = false, IReadOnlyList<string> RunnerTags = null!)
{
    // A default parameter value must be a compile-time constant, so the
    // empty-rather-than-null default lives here instead of on the parameter -
    // see ProjectDto.RunnerTags for the same shape.
    public IReadOnlyList<string> RunnerTags { get; init; } = RunnerTags ?? [];
}

/// <summary>
/// A new column. The optional fields each have a server-side default -
/// rightmost position, neither terminal nor deferred, and
/// <see cref="EfHatchStatus.DefaultColor"/> - so the shortest way to add a
/// column is still a name.
///
/// There is no <c>IsWip</c> here or on <see cref="StatusPatchRequest"/>: this
/// route accepts a key on every verb, and the WIP section is
/// the operator's to set - see <see cref="EfHatchStatus.IsWip"/> and
/// <c>WipController</c>.
/// </summary>
public record StatusCreateRequest(
    string Name, int? SortOrder, bool? IsTerminal, string? Color = null, bool? IsDeferred = null);

/// <summary>Every field optional: null means "leave this one alone". No <c>IsWip</c> - see <see cref="StatusCreateRequest"/>.</summary>
public record StatusPatchRequest(
    string? Name, int? SortOrder, bool? IsTerminal, string? Color = null, bool? IsDeferred = null);

// ---- WIP ----

/// <summary>
/// The board's WIP section, as the settings route reads it: one set of
/// columns, and every slice Hatch knows - <c>story,bug</c> then <c>epic</c>,
/// always both, in that order.
/// </summary>
/// <param name="StatusIds">
/// The flagged columns that actually count: <see cref="StatusDto.IsWip"/> is
/// true and the column is neither deferred nor terminal, in board order. A flag
/// stranded on a column that has since become deferred or terminal is left out
/// here and cleared by the next <see cref="WipSectionRequest"/> that names
/// <see cref="StatusIds"/>, whatever it names - see <c>Wip.SectionAsync</c>.
/// </param>
/// <param name="Slices">Always two entries, <c>story,bug</c> then <c>epic</c>.</param>
public record WipSectionDto(IReadOnlyList<int> StatusIds, IReadOnlyList<WipSliceDto> Slices);

/// <summary>
/// One slice of the section: which types it counts, and what its limit is, or
/// null where no row is held for it - a slice with no row still exists, and
/// still has a load, it just gates nothing.
/// </summary>
/// <param name="Types">The issue types this slice counts.</param>
/// <param name="Limit">The limit in force, or null for none. Where <paramref name="PerRunner"/> is set, the multiple resolved against the live runners: the number the gate and the dispatcher hold the slice to.</param>
/// <param name="PerRunner">The multiple of runners the limit is set as, or null where it is a fixed number.</param>
/// <param name="Runners">How many live runners the multiple was resolved against; null where the limit is not a multiple, 0 where none could be counted.</param>
public record WipSliceDto(IReadOnlyList<string> Types, int? Limit, int? PerRunner = null, int? Runners = null);

/// <summary>
/// A write to the section: absent or null leaves a field alone, the bulk rule
/// every other clearable number in Hatch already follows - see
/// <see cref="RunnerPatchRequest"/>.
/// </summary>
/// <param name="Limit">
/// Absent or null leaves the stories-and-bugs limit alone; <c>""</c> (or
/// whitespace) removes the row; a whole number of one or more sets it; a whole
/// multiple of runners (<c>3x</c>, <c>3 x runners</c>, <c>3×</c>; case and spaces
/// ignored) sets it as that many per live runner.
/// Anything else is refused with a sentence.
/// </param>
/// <param name="StatusIds">
/// Absent or null leaves the section alone; otherwise the whole section - not a
/// delta - so <c>[]</c> clears it. Every column in the house is set to
/// <see cref="StatusDto.IsWip"/> true if it is named here and false otherwise.
/// A deferred or terminal column named here is refused with a sentence.
/// </param>
/// <param name="EpicLimit">The same rule as <paramref name="Limit"/>, for the epic slice.</param>
public record WipSectionRequest(string? Limit = null, IReadOnlyList<int>? StatusIds = null, string? EpicLimit = null);

/// <summary>
/// Whether an express issue standing in this column is carried on to the next
/// one with no session. One required boolean, for the reason
/// <see cref="ExpressRequest"/> is: the same route both ticks and unticks it,
/// and the caller says which it meant.
/// </summary>
public record ExpressSkipsRequest(bool ExpressSkips);

/// <summary>
/// Whether a child standing in this column is carried on to the next one with
/// no session while its parent stands in the implementation column. One
/// required boolean, for the reason <see cref="ExpressSkipsRequest"/> is: the
/// same route both ticks and unticks it, and the caller says which it meant.
/// </summary>
public record ParentPullsRequest(bool ParentPulls);

/// <summary>
/// Whether this column is where an issue filed by a program is born. One
/// required boolean, for the reason <see cref="ExpressSkipsRequest"/> is: the
/// same route both ticks and unticks it, and the caller says which it meant.
/// </summary>
public record AgentFilesRequest(bool AgentFiles);

/// <summary>
/// Whether this column is where code gets written. One required boolean, for
/// the reason <see cref="ExpressSkipsRequest"/> is: the same route both ticks
/// and unticks it, and the caller says which it meant.
/// </summary>
public record ImplementationRequest(bool IsImplementation);

/// <summary>
/// Whether this column is protected: who may move work into it. One required
/// boolean, named <c>On</c> rather than <c>Protected</c>, for the reason
/// <see cref="ExpressSkipsRequest"/> is - the same route both ticks and
/// unticks it, and the caller says which it meant.
/// </summary>
public record ProtectedRequest(bool On);

/// <summary>
/// Whether this column merges the pull request. One required boolean, named
/// <c>On</c> rather than <c>MergesPullRequest</c>, for the reason
/// <see cref="ExpressSkipsRequest"/> is - the same route both ticks and
/// unticks it, and the caller says which it meant.
/// </summary>
public record MergesPullRequestRequest(bool On);

/// <summary>
/// Replaces a column's own <see cref="StatusDto.RunnerTags"/> whole - the
/// same shape <see cref="ProjectRunnerTagsWriteRequest"/> is, for the same
/// reason: a <c>PUT</c> that only ever sets the entire list.
/// </summary>
public record StatusRunnerTagsWriteRequest(IReadOnlyList<string> Tags);

// ---- Issues ----

/// <summary>
/// Who an issue belongs to: a person, or an API key, or - said as
/// <c>null</c> wherever this appears - nobody at all.
/// </summary>
/// <remarks>
/// <para>Hatch's own wire shape built from
/// <see cref="Hatch.Api.Services.Auth.Actor"/>, so the module's payload stays
/// the module's and the platform record can grow a field without changing what
/// a board read looks like.</para>
///
/// <para>Null is the only way "nobody" is said: there is no empty-object form,
/// so a client's test is <c>assignee &amp;&amp; …</c> and never a comparison
/// against a sentinel id. An assignee whose person has been deleted or whose
/// key has been revoked reads as null too, at every reader at once - see
/// <see cref="Hatch.Api.Services.Auth.IActorDirectory"/>.</para>
/// </remarks>
/// <param name="Kind"><c>person</c> or <c>key</c> - see <see cref="Hatch.Api.Services.Auth.ActorKind"/>.</param>
public record AssigneeDto(string Kind, Guid Id, string Name);

/// <summary>
/// How a todo reached whoever has it: who gave it, when, and the comment that
/// carried the note, if any. Null wherever nobody gave it - there is no
/// assignee to have been given it to, or the giver no longer resolves.
/// </summary>
/// <param name="By">The giver, in the shape an assignee is - see <see cref="AssigneeDto"/>.</param>
/// <param name="At">When it was given.</param>
/// <param name="CommentId">The note's own comment, or null where there was none.</param>
public record GivenDto(AssigneeDto By, DateTimeOffset At, long? CommentId);

/// <summary>
/// One contributor to an issue's effective runner tags - the project's own,
/// or one ancestor's own - see <see cref="RunnerTagSourceKinds"/>.
/// </summary>
/// <param name="Kind"><c>project</c> or <c>issue</c> - see <see cref="RunnerTagSourceKinds"/>.</param>
/// <param name="Key">The project's key, or the ancestor's issue key. Blank where <paramref name="BeyondScope"/>.</param>
/// <param name="BeyondScope">The ancestor is in a project the reader's scope does not hold: the tags still apply, and the key is blank.</param>
public record RunnerTagSourceDto(string Kind, string Key, IReadOnlyList<string> Tags, bool BeyondScope = false);

/// <summary>
/// One runner an issue is kept off - its own omission, or one inherited from
/// an ancestor.
/// </summary>
/// <param name="Runner">The runner's name.</param>
/// <param name="Reason">Why it is omitted; null where none was given.</param>
/// <param name="By">Who omitted it.</param>
/// <param name="At">When it was omitted.</param>
/// <param name="FromKey">The key of the ancestor the omission comes from; null when it is the issue's own, blank where <paramref name="BeyondScope"/>.</param>
/// <param name="BeyondScope">The ancestor is in a project the reader's scope does not hold: the omission still applies, and the key is blank.</param>
public record RunnerOmissionDto(string Runner, string? Reason, string By, DateTimeOffset At, string? FromKey, bool BeyondScope = false);

/// <summary>
/// A card. What the board draws, and nothing more - descriptions and comments
/// are a detail-page request, because the board holds every issue in the house
/// and shipping every description with it would make the first paint the
/// slowest one.
/// </summary>
/// <param name="Key">The display key, <c>AER-12</c>. Computed from the project and number, never stored.</param>
/// <param name="ReadyAt">
/// Carried on the card because the board decides what to fold away with it -
/// see <see cref="BoardDto"/>.
/// </param>
/// <param name="OpenQuestions">
/// How many questions on this issue nobody has answered. A count rather than
/// the questions themselves: the board draws a badge and the detail page is
/// where they are read. Defaulted, because the lists that are not the board -
/// an issue's children, a search result - are not places anybody answers a
/// question from, and counting for them would be a query nobody reads.
/// </param>
/// <param name="Assignee">
/// Who owns this card, or null for nobody - which is most of the board, and
/// which is why the card draws no element at all rather than an empty chip.
/// Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is,
/// though every list that draws a card fills it: an assignee that read one way
/// through the board and another through the plan is the divergence this record
/// exists to prevent.
/// </param>
/// <param name="Expedited">
/// <em>This one first.</em> An expedited card is served above every
/// non-expedited card in its column, whatever its rank, and the client slices
/// the one ordered list rather than sorting for itself - so the board, the plan
/// and the queue cannot disagree about where a card sits. Trailing and
/// defaulted for the reason <paramref name="OpenQuestions"/> is, though every
/// list that draws a card fills it. Derived from the effective level - the one
/// <paramref name="Priority"/> names - as
/// <c>effective >= PriorityLevels.Expedited</c> - nothing writes it directly
/// any more.
/// </param>
/// <param name="Priority">
/// The effective level's name - see <see cref="PriorityLevels"/> -
/// <c>"economy"</c>, <c>"normal"</c>, <c>"expedited"</c> or <c>"emergency"</c>.
/// Walked live, at read, to the nearest ancestor - including this issue itself
/// - whose own level is set; never stored or copied. Trailing and defaulted for
/// the reason <paramref name="OpenQuestions"/> is, though every list that
/// draws a card fills it.
/// </param>
/// <param name="PriorityOwn">
/// The level this issue's own row carries, regardless of what it inherits -
/// see <see cref="EfHatchIssue.Priority"/> - or <see cref="PriorityLevels.InheritName"/>
/// where the row sets none.
/// </param>
/// <param name="PriorityFrom">
/// The ancestor <paramref name="Priority"/> was inherited from, or null when
/// the effective level is this issue's own, or no ancestor sets one.
/// </param>
/// <param name="PreApproval">
/// The effective level's name - see <see cref="PreApprovalLevels"/> -
/// <c>"none"</c>, <c>"express"</c> or <c>"preapproved"</c>. Walked live, at
/// read, to the nearest ancestor - including this issue itself - that is not
/// None; never stored or copied. Trailing and defaulted for the reason
/// <paramref name="OpenQuestions"/> is, though every list that draws a card
/// fills it.
/// </param>
/// <param name="PreApprovalOwn">The level this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.PreApproval"/>.</param>
/// <param name="PreApprovalFrom">
/// The ancestor <paramref name="PreApproval"/> was inherited from, or null
/// when the effective level is this issue's own, or None.
/// </param>
/// <param name="LocalModel">
/// The effective local-model level's name - see <see cref="LocalModelLevels"/> -
/// <c>"none"</c>, <c>"prefer"</c> or <c>"require"</c>. Walked live, at read, to
/// the nearest ancestor - including this issue itself - that is not none;
/// never stored or copied. Trailing and defaulted for the reason
/// <paramref name="OpenQuestions"/> is, though every list that draws a card
/// fills it.
/// </param>
/// <param name="LocalModelOwn">The level this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.LocalModel"/>.</param>
/// <param name="LocalModelFrom">
/// The ancestor <paramref name="LocalModel"/> was inherited from, or null
/// when the effective level is this issue's own, or none.
/// </param>
/// <param name="OnePr">
/// Whether this issue's story or bug shares one branch and one pull request
/// across its tasks - walked live, at read, to the nearest story or bug at or
/// above this issue, whose own override wins and whose project's default fills
/// in where it has none; never stored or copied. False where none sits above. See
/// <see cref="EfHatchIssue.OnePullRequest"/>. Trailing and defaulted for the
/// reason <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="OnePrOwn">The override this row itself carries - true, false, or null for "inherit the project's default". Always null on anything but a story or a bug.</param>
/// <param name="OnePrFrom">
/// The story <paramref name="OnePr"/> was read from, or null when the value is
/// this issue's own, comes from its project, or does not exist.
/// </param>
/// <param name="HumanWork">
/// Who works this issue, live - <c>"human"</c>, <c>"local"</c> or <c>"agent"</c>. Walked live,
/// at read, to the nearest ancestor - including this issue itself - whose own
/// value is not inherit; "agent" where nothing is set. Never stored or copied.
/// </param>
/// <param name="HumanWorkOwn">
/// This issue's own override, by name - <c>"human"</c>, <c>"local"</c>, <c>"agent"</c> or
/// <c>"inherit"</c> - see <see cref="EfHatchIssue.HumanWork"/>.
/// </param>
/// <param name="HumanWorkFrom">
/// The ancestor <paramref name="HumanWork"/> was inherited from, or null when
/// the effective value is this issue's own, or nothing is set.
/// </param>
/// <param name="ClosedAt">
/// The instant this issue last entered a terminal column, or null - see
/// <see cref="EfHatchIssue.ClosedAt"/>. Trailing and defaulted for the reason
/// <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="RunnerTagsOwn">The list this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.RunnerTags"/>.</param>
/// <param name="RunnerTags">The union <see cref="RunnerTagsOwn"/> contributes to, read live with the project's and every ancestor's own - see <see cref="PriorityTree.EffectiveRunnerTags"/>.</param>
/// <param name="RunnerTagsFrom">Where each tag in <paramref name="RunnerTags"/> beyond this issue's own comes from - see <see cref="RunnerTagSourceDto"/>.</param>
/// <param name="DangerousOwn">The reason this issue's own row carries, or null where it is not flagged itself - see <see cref="EfHatchIssue.Dangerous"/>.</param>
/// <param name="Dangerous">The reason that applies: this issue's own, else the nearest flagged ancestor's, else null - see <see cref="PriorityTree.EffectiveDangerous"/>.</param>
/// <param name="DangerousFrom">The key of the ancestor <paramref name="Dangerous"/> comes from; null when it is this issue's own or there is none.</param>
/// <param name="OmittedRunnersOwn">The runners this issue's own rows omit, regardless of what it inherits - see <see cref="PriorityTree.OwnOmittedRunners"/>.</param>
/// <param name="OmittedRunners">The union of this issue's and every ancestor's omissions, the root-most winning a runner named twice - see <see cref="PriorityTree.EffectiveOmittedRunners"/>.</param>
/// <param name="NoCode">Why this issue finished with no code, or null where it has not declared that - see <see cref="EfHatchIssue.NoCode"/>. Null on an issue with a child, whatever it declared, since the declaration there says nothing. Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is.</param>
/// <param name="Contribution">The record that this issue came from outside, or null where it did not - see <see cref="EfHatchContribution"/>. Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is.</param>
/// <param name="CreatedBy">The name that filed this issue - a person's or an API key's, never a person id - see <see cref="EfHatchIssue.CreatedBy"/>. Empty on the synthetic "Other" card, which has no issue.</param>
/// <param name="ProjectPriority">The level of the project this issue sits in - one of <see cref="ProjectPriorities.All"/>. See <see cref="QueueEntryDto.ProjectPriority"/> for what it does to the walk; the board floats a card by it the same way.</param>
/// <param name="PreApprovalPassedOver">
/// The key of the nearest ancestor whose pre-approval was passed over at a
/// project line - its setter has no say in this issue's project, or none was
/// recorded - or null where nothing was. It is what a card needs to say
/// "pre-approved on AER-1, not honoured in OPS". Walked live, never stored.
/// </param>
/// <param name="PriorityPassedOver">
/// The same for the priority: the nearest ancestor in another project whose
/// priority was passed over because its setter is not a live person in scope
/// of this issue's project, or none was recorded. Null where nothing was.
/// </param>
/// <param name="PullPassedOver">
/// The key of this issue's parent where the parent is in another project and
/// in progress, yet may not pull this issue - the person who started it has
/// no say in this issue's project, or none was recorded - or null where
/// nothing was withheld. It is what a card needs to say "AER-1 is running, but
/// does not pull this". Read live, never stored. See <see cref="IssueDto.PullPassedOver"/>.
/// </param>
/// <param name="PreApprovalPassedOverLevel">
/// The name of the level <paramref name="PreApprovalPassedOver"/>'s ancestor
/// carried - <c>"express"</c> or <c>"preapproved"</c> - or null where nothing
/// was passed over. Never disclosed: the value, not the key, and the value
/// already applies with no ancestor named.
/// </param>
/// <param name="PriorityPassedOverLevel">
/// The same for <paramref name="PriorityPassedOver"/>'s level, or null where
/// nothing was passed over.
/// </param>
/// <param name="ParentBeyondScope">This issue has a parent in a project the reader's scope does not hold. The parent's key is null and nothing else of it is told.</param>
/// <param name="ChildBeyondScope">Some child of this issue is in a project the reader's scope does not hold. No key and no count of it is told.</param>
/// <param name="HasChildren">This issue has a child, in any project. What a <c>work</c> ticket is counted by in the WIP section: see <see cref="IssueTypeKinds.RunsAs"/>. Trailing and defaulted.</param>
/// <param name="FromBeyondScope">
/// The values whose from-key was blanked because the ancestor it names is in a
/// project the reader's scope does not hold: any of <c>priority</c>,
/// <c>preApproval</c>, <c>localModel</c>, <c>humanWork</c>, <c>onePr</c>,
/// <c>dangerous</c>, <c>preApprovalPassedOver</c>, <c>priorityPassedOver</c>
/// and <c>pullPassedOver</c>. The value itself still applies. Empty for a
/// reader whose scope holds everything.
/// </param>
/// <param name="PullRequestRecordedBy">
/// Who recorded <paramref name="PullRequestUrl"/> - a person's or an API
/// key's name, never a person id. Null where the url was recorded before
/// this was kept, or none is held.
/// </param>
/// <param name="PullRequestRecordedByKind">
/// <c>"person"</c> or <c>"key"</c>: which kind of caller recorded
/// <paramref name="PullRequestUrl"/>, since a person and a key may share a
/// name. Null where the url was recorded before this was kept, or none is
/// held.
/// </param>
/// <param name="EnteredColumnAt">
/// When this card entered the column it stands in: the instant of its newest
/// status change, else its creation. A rank move changes nothing. Set only on
/// the board read; null elsewhere.
/// </param>
/// <param name="Aged">
/// Whether this card has stood in its column longer than the column's normal
/// (<see cref="ColumnNormalDto"/>), leaving out the time it was paused there,
/// and has no open child. Never true while the card is paused. Set only on the
/// board read; false elsewhere.
/// </param>
/// <param name="Design">Whether a person has marked this issue for design - see <see cref="EfHatchIssue.Design"/>. The issue's own and never inherited, so there is no effective or "own" variant. Trailing and defaulted so every existing caller still compiles.</param>
/// <param name="DesignedAt">When <paramref name="Design"/> was turned on; null exactly when it is off.</param>
/// <param name="DesignDoneAt">When the design was finished; null while a marked issue is still to be designed, and always null on an unmarked one. Cleared when the mark is turned off and when a person changes the description. Trailing and defaulted.</param>
/// <param name="PausedSeconds">
/// How long this card was paused since <paramref name="EnteredColumnAt"/>, in
/// whole seconds, floored. Worked out only on the board read, for a card that is
/// past normal on plain time and not paused now; 0 elsewhere. Trailing and
/// defaulted.
/// </param>
/// <param name="ActivityAt">When anything last happened on the issue; see <see cref="EfHatchIssue.ActivityAt"/>. Trailing and defaulted; null where the builder had no issue row.</param>
/// <param name="Parked">Why the ticket is parked, or null where it is not. See <see cref="ParkedDto"/>. Trailing and defaulted.</param>
/// <param name="HumanWorkState">Whether open human work is ready, and what blocks it; null on every other issue. See <see cref="HumanWorkStateDto"/>. Trailing and defaulted.</param>
/// <param name="Category">
/// The ticket's own category - <c>"feature"</c>, <c>"bug"</c> or <c>"none"</c>,
/// see <see cref="Categories"/>. Null only where a board sent none, which is how
/// a runner newer than its board tells. Trailing and defaulted.
/// </param>
/// <param name="SplitAskedAt">When a person marked this ticket to be split, or null while it is not marked. See <see cref="EfHatchIssue.SplitAskedAt"/>. Trailing and defaulted.</param>
/// <param name="SplitAskedQuestionId">The open question on this ticket that the mark names; null when not marked. Trailing and defaulted.</param>
/// <param name="SplitAskedQuestion">The words of that question; null when not marked. Trailing and defaulted.</param>
public record IssueCardDto(
    string Key,
    string ProjectKey,
    string Type,
    string Title,
    int StatusId,
    long Rank,
    string? ParentKey,
    string? ReadyAt,
    string? DueAt,
    int OpenQuestions = 0,
    AssigneeDto? Assignee = null,
    IssueClaimDto? Claim = null,
    bool Expedited = false,
    bool Express = false,
    string Priority = PriorityLevels.NormalName,
    string PriorityOwn = PriorityLevels.InheritName,
    string? PriorityFrom = null,
    string PreApproval = PreApprovalLevels.NoneName,
    string PreApprovalOwn = PreApprovalLevels.InheritName,
    string? PreApprovalFrom = null,
    DateTimeOffset? StalledAt = null,
    string? StalledWhy = null,
    bool Held = false,
    string? PullRequestUrl = null,
    bool OnePr = false,
    bool? OnePrOwn = null,
    string? OnePrFrom = null,
    DateTimeOffset? ClosedAt = null,
    IReadOnlyList<string> RunnerTagsOwn = null!,
    IReadOnlyList<string> RunnerTags = null!,
    IReadOnlyList<RunnerTagSourceDto> RunnerTagsFrom = null!,
    string? DangerousOwn = null,
    string? Dangerous = null,
    string? DangerousFrom = null,
    IReadOnlyList<RunnerOmissionDto> OmittedRunnersOwn = null!,
    IReadOnlyList<RunnerOmissionDto> OmittedRunners = null!,
    string? NoCode = null,
    ContributionDto? Contribution = null,
    string CreatedBy = "",
    string ProjectPriority = ProjectPriorities.Normal,
    string LocalModel = LocalModelLevels.NoneName,
    string LocalModelOwn = LocalModelLevels.NoneName,
    string? LocalModelFrom = null,
    string HumanWork = HumanWorkValues.Agent,
    string HumanWorkOwn = HumanWorkValues.Inherit,
    string? HumanWorkFrom = null,
    string? PreApprovalPassedOver = null,
    string? PriorityPassedOver = null,
    string? PullPassedOver = null,
    string? PreApprovalPassedOverLevel = null,
    string? PriorityPassedOverLevel = null,
    bool ParentBeyondScope = false,
    bool ChildBeyondScope = false,
    bool HasChildren = false,
    IReadOnlyList<string> FromBeyondScope = null!,
    string? PullRequestRecordedBy = null,
    string? PullRequestRecordedByKind = null,
    DateTimeOffset? EnteredColumnAt = null,
    bool Aged = false,
    string? State = null,
    DateTimeOffset? InboxAt = null,
    bool Today = false,
    GivenDto? Given = null,
    bool Design = false,
    DateTimeOffset? DesignedAt = null,
    DateTimeOffset? DesignDoneAt = null,
    IReadOnlyList<TrunkFixDto>? TrunkFix = null,
    long PausedSeconds = 0,
    DateTimeOffset? ActivityAt = null,
    ParkedDto? Parked = null,
    HumanWorkStateDto? HumanWorkState = null,
    string? Category = null,
    DateTimeOffset? SplitAskedAt = null,
    long? SplitAskedQuestionId = null,
    string? SplitAskedQuestion = null)
{
    // A default parameter value must be a compile-time constant, so the
    // empty-rather-than-null default lives here instead of on the parameter -
    // see RunnerDto.Tags for the same shape.
    public IReadOnlyList<string> RunnerTagsOwn { get; init; } = RunnerTagsOwn ?? [];
    public IReadOnlyList<string> RunnerTags { get; init; } = RunnerTags ?? [];
    public IReadOnlyList<RunnerTagSourceDto> RunnerTagsFrom { get; init; } = RunnerTagsFrom ?? [];
    public IReadOnlyList<RunnerOmissionDto> OmittedRunnersOwn { get; init; } = OmittedRunnersOwn ?? [];
    public IReadOnlyList<RunnerOmissionDto> OmittedRunners { get; init; } = OmittedRunners ?? [];
    public IReadOnlyList<string> FromBeyondScope { get; init; } = FromBeyondScope ?? [];
}

/// <summary>
/// The lease a running dispatcher holds on an issue, or null where nothing
/// holds it - see <see cref="EfHatchIssue.ClaimToken"/>. An expired claim
/// projects as null rather than as a claim with an old heartbeat: the
/// arithmetic is the server's, and a card drawing a holder that stopped
/// existing four hours ago is worse than a card drawing nothing.
/// </summary>
/// <remarks>
/// There is deliberately no token here. The token is a capability - it is what
/// a heartbeat and a release present - and a board read that carried it would
/// let anybody holding a board read steal or refresh a lease. What a client
/// needs is who, from where, and how recently, which is all of this.
/// </remarks>
/// <param name="Chatter">A line the holder is carrying: what it is doing right now, or null if it has not said.</param>
public record IssueClaimDto(
    string ClaimedBy,
    string Runner,
    DateTimeOffset ClaimedAt,
    DateTimeOffset HeartbeatAt,
    string? Chatter,
    DateTimeOffset? ChatterAt,
    /// <summary>
    /// The lease this claim is judged against, in seconds - the same value
    /// <see cref="ClaimTakenDto"/> carries, on the read as well as on the take.
    /// Here rather than beside the claim so that a claim is self-describing
    /// wherever one is drawn: a card on the board, a child row on the plan, a
    /// section on the issue page. A client that had to fetch the TTL from
    /// somewhere else could draw a claim before it knew what "recently" meant.
    ///
    /// It is not a second copy of the rule. <see cref="IssueClaims.IsLive"/>
    /// still decides whether there is a claim at all, and this only says how
    /// much of the lease there was to spend - which is what lets a client draw
    /// a runner that has gone quiet without deciding for itself when one is
    /// gone.
    /// </summary>
    int TtlSeconds,
    /// <summary>
    /// The quiet window this claim is judged against, in seconds - its own
    /// where its playbook or its playbook's file row set one, the board's
    /// otherwise, and <c>0</c> when lapsing is off for this claim. Here for
    /// the reason <see cref="TtlSeconds"/> is: so a client can say when a
    /// claim goes quiet without deciding for itself.
    ///
    /// It is not a second copy of the rule. <see cref="IssueClaims.IsQuiet"/>
    /// still decides whether a claim has gone quiet; this only says what it
    /// was measured against.
    /// </summary>
    int StallLapseSeconds);

/// <summary>One issue, whole - the detail page's payload.</summary>
/// <param name="ChildKeys">Its stories, or its tasks. Keys rather than nested issues: the page links to them and does not draw them.</param>
/// <param name="DependsOnKeys">
/// What must be done before this is implemented, in key order. An edge is
/// satisfied only once the issue it names sits in a terminal column, so a
/// blocker in review still blocks - anything softer and the second story is
/// built on the first one's unmerged branch.
/// </param>
/// <param name="DependentKeys">
/// The issues waiting on this one - the same edges read backwards. Named for
/// what they are rather than "blocked", which has two readings.
/// </param>
/// <param name="ReadyAt">
/// When the issue becomes workable, or null if it always was. A bare date
/// (<c>2026-09-12</c>) or an instant (<c>2026-09-12T17:00:00Z</c>) - the two
/// forms mean different things and <see cref="IssueMoment"/> says how.
/// </param>
/// <param name="DueAt">When it is owed, in the same two forms, or null.</param>
/// <param name="PullRequestUrl">
/// Where the work is being reviewed, or null while it is nowhere. An absolute
/// http(s) URL - see <see cref="EfHatchIssue.PullRequestUrl"/> for why it is one
/// and not a list of them.
/// </param>
/// <param name="ModelOverride">
/// The model every increment dispatched for this issue runs on, or null for
/// whatever the playbook for its next move names. Readable by a key - an agent
/// may see what it is being spent on - and writable only by a person, through
/// <see cref="IssuePlaybookController"/>.
/// </param>
/// <param name="EffortOverride">The same, for the thinking budget, and independent of it.</param>
/// <param name="Assignee">
/// Who owns it, or null for nobody. Beside <paramref name="CreatedBy"/> because
/// the two are the same kind of fact - who filed it, and whose it is now -
/// though only one of them can change. Readable by a key, and writable only by
/// a person through <see cref="AssigneeController"/>: under the loop's
/// <c>people only</c> rule an assignee is a dispatch gate, and a key that could
/// write one could hand itself work somebody had reserved.
/// </param>
/// <param name="Expedited">
/// <em>This one first.</em> The board floats it to the top of its column and
/// the dispatcher considers it before anything else - and nothing else changes,
/// because it is a sort key and not a gate. Readable by a key for the reason
/// <paramref name="ModelOverride"/> is, and writable only by a person through
/// <see cref="IssueExpediteController"/>: a key that could set one could put
/// its own ticket at the front of every night. Derived from the effective
/// level - the one <paramref name="Priority"/> names - as
/// <c>effective >= PriorityLevels.Expedited</c> - nothing writes it directly
/// any more.
/// </param>
/// <param name="Priority">
/// The effective level's name - see <see cref="PriorityLevels"/> -
/// <c>"economy"</c>, <c>"normal"</c>, <c>"expedited"</c> or <c>"emergency"</c>.
/// Walked live, at read, to the nearest ancestor - including this issue itself
/// - whose own level is set; never stored or copied.
/// </param>
/// <param name="PriorityOwn">
/// The level this issue's own row carries, regardless of what it inherits -
/// see <see cref="EfHatchIssue.Priority"/> - or <see cref="PriorityLevels.InheritName"/>
/// where the row sets none.
/// </param>
/// <param name="PriorityFrom">
/// The ancestor <paramref name="Priority"/> was inherited from, or null when
/// the effective level is this issue's own, or no ancestor sets one.
/// </param>
/// <param name="PreApproval">
/// The effective level's name - see <see cref="PreApprovalLevels"/> -
/// <c>"none"</c>, <c>"express"</c> or <c>"preapproved"</c>. Walked live, at
/// read, to the nearest ancestor - including this issue itself - that is not
/// None; never stored or copied.
/// </param>
/// <param name="PreApprovalOwn">The level this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.PreApproval"/>.</param>
/// <param name="PreApprovalFrom">
/// The ancestor <paramref name="PreApproval"/> was inherited from, or null
/// when the effective level is this issue's own, or None.
/// </param>
/// <param name="LocalModel">
/// The effective local-model level's name - see <see cref="LocalModelLevels"/> -
/// <c>"none"</c>, <c>"prefer"</c> or <c>"require"</c>. Walked live, at read, to
/// the nearest ancestor - including this issue itself - that is not none;
/// never stored or copied. Trailing and defaulted for the reason
/// <paramref name="OpenQuestions"/> is, though every list that draws a card
/// fills it.
/// </param>
/// <param name="LocalModelOwn">The level this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.LocalModel"/>.</param>
/// <param name="LocalModelFrom">
/// The ancestor <paramref name="LocalModel"/> was inherited from, or null
/// when the effective level is this issue's own, or none.
/// </param>
/// <param name="HumanWork">
/// Who works this issue, live - <c>"human"</c>, <c>"local"</c> or <c>"agent"</c>. Walked live,
/// at read, to the nearest ancestor - including this issue itself - whose own
/// value is not inherit; "agent" where nothing is set. Never stored or copied.
/// </param>
/// <param name="HumanWorkOwn">
/// This issue's own override, by name - <c>"human"</c>, <c>"local"</c>, <c>"agent"</c> or
/// <c>"inherit"</c> - see <see cref="EfHatchIssue.HumanWork"/>.
/// </param>
/// <param name="HumanWorkFrom">
/// The ancestor <paramref name="HumanWork"/> was inherited from, or null when
/// the effective value is this issue's own, or nothing is set.
/// </param>
/// <param name="WipLimit">
/// How many of an epic's stories may be in progress at once, or null for
/// no limit - meaningful on an epic and on nothing else. Readable by a key, like every other field a dispatch
/// needs, and writable only by a person through
/// <see cref="IssueWipLimitController"/>: a key that could raise its own
/// epic's ceiling could pull more of its own stories into progress at once.
/// </param>
/// <param name="StallResumeSeconds">
/// How long after <paramref name="StalledAt"/> this issue resumes on its own,
/// in seconds, or <c>0</c> when the install has turned unattended resuming
/// off - the same window <see cref="ClaimTakenDto.StallLapseSeconds"/> rides
/// back for a live claim. The server is what honours it, so the server is
/// what says what it is: a client could not draw a countdown without this,
/// and hardcoding the shipped default would be true of today's install and
/// not of every one.
/// </param>
/// <param name="MergeWork">
/// The judge's answer for a row in the merges column, or null for a row
/// anywhere else - the same judgement <see cref="ReviewCheckDto.MergeWork"/>
/// carries for the CLI's poll.
/// </param>
/// <param name="Landings">What each bound repository holds for this issue's branch - see <see cref="LandingController"/>.</param>
/// <param name="OnePr">
/// Whether this issue's story or bug shares one branch and one pull request
/// across its tasks - walked live, at read, to the nearest story or bug at or
/// above this issue, whose own override wins and whose project's default fills
/// in where it has none; never stored or copied. False where none sits above. See
/// <see cref="EfHatchIssue.OnePullRequest"/>. Trailing and defaulted for the
/// reason <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="OnePrOwn">The override this row itself carries - true, false, or null for "inherit the project's default". Always null on anything but a story or a bug.</param>
/// <param name="OnePrFrom">
/// The story <paramref name="OnePr"/> was read from, or null when the value is
/// this issue's own, comes from its project, or does not exist.
/// </param>
/// <param name="PullRequestMergeState">
/// What the forge last said of the pull request recorded on this issue - one of
/// <see cref="MergeStates"/> - or null where none has been read, or none is
/// recorded. Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="PullRequestReviewDecision">What the forge last said of the pull request's reviews - one of <see cref="ReviewDecisions"/> - or null where none has been read.</param>
/// <param name="PullRequestHeadSha">The head commit of the pull request when the forge was last read, or null where none has been read.</param>
/// <param name="PullRequestHeadBranch">The branch the recorded pull request comes from, as a runner read it off the forge, or null where none has been read. Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is.</param>
/// <param name="PullRequestReadAt">When the forge was last read for the pull request, or null where it has not been.</param>
/// <param name="ClosedAt">
/// The instant this issue last entered a terminal column, or null - see
/// <see cref="EfHatchIssue.ClosedAt"/>. Trailing and defaulted for the reason
/// <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="ReleaseNote">
/// The note the changelog shows for this issue, or null where none is written -
/// see <see cref="EfHatchIssue.ReleaseNote"/>. Trailing and defaulted for the
/// reason <paramref name="OpenQuestions"/> is.
/// </param>
/// <param name="RunnerTagsOwn">The list this issue's own row carries, regardless of what it inherits - see <see cref="EfHatchIssue.RunnerTags"/>.</param>
/// <param name="RunnerTags">The union <see cref="RunnerTagsOwn"/> contributes to, read live with the project's and every ancestor's own - see <see cref="PriorityTree.EffectiveRunnerTags"/>.</param>
/// <param name="RunnerTagsFrom">Where each tag in <paramref name="RunnerTags"/> beyond this issue's own comes from - see <see cref="RunnerTagSourceDto"/>.</param>
/// <param name="DangerousOwn">The reason this issue's own row carries, or null where it is not flagged itself - see <see cref="EfHatchIssue.Dangerous"/>.</param>
/// <param name="Dangerous">The reason that applies: this issue's own, else the nearest flagged ancestor's, else null - see <see cref="PriorityTree.EffectiveDangerous"/>.</param>
/// <param name="DangerousFrom">The key of the ancestor <paramref name="Dangerous"/> comes from; null when it is this issue's own or there is none.</param>
/// <param name="NoCode">Why this issue finished with no code, or null where it has not declared that - see <see cref="EfHatchIssue.NoCode"/>.</param>
/// <param name="NoCodeAt">When <paramref name="NoCode"/> was declared; null exactly when it is.</param>
/// <param name="OmittedRunnersOwn">The runners this issue's own rows omit, regardless of what it inherits - see <see cref="PriorityTree.OwnOmittedRunners"/>.</param>
/// <param name="OmittedRunners">The union of this issue's and every ancestor's omissions, the root-most winning a runner named twice - see <see cref="PriorityTree.EffectiveOmittedRunners"/>.</param>
/// <param name="OnePrEnforced">Whether this issue's project enforces its one-PR default - <see cref="EfHatchProject.OnePullRequestPolicy"/> is <see cref="OnePullRequestPolicies.Enforced"/>. Filled wherever an <see cref="IssueDto"/> is built.</param>
/// <param name="FiledFromKey">The key of the issue whose session filed this one, or null - see <see cref="EfHatchIssue.FiledFromId"/>. Provenance only; nothing that gates work reads it.</param>
/// <param name="FiledKeys">The issues filed from this one, in key order. Empty where there are none.</param>
/// <param name="Contribution">The record that this issue came from outside, or null where it did not - see <see cref="EfHatchContribution"/>.</param>
/// <param name="PreApprovalPassedOver">
/// The key of the nearest ancestor whose pre-approval was passed over at a
/// project line - its setter has no say in this issue's project, or none was
/// recorded - or null where nothing was. It is what a card needs to say
/// "pre-approved on AER-1, not honoured in OPS". Walked live, never stored.
/// </param>
/// <param name="PriorityPassedOver">
/// The same for the priority: the nearest ancestor in another project whose
/// priority was passed over because its setter is not a live person in scope
/// of this issue's project, or none was recorded. Null where nothing was.
/// </param>
/// <param name="PreApprovalPassedOverLevel">
/// The name of the level <paramref name="PreApprovalPassedOver"/>'s ancestor
/// carried - <c>"express"</c> or <c>"preapproved"</c> - or null where nothing
/// was passed over. Never disclosed: the value, not the key, and the value
/// already applies with no ancestor named.
/// </param>
/// <param name="PriorityPassedOverLevel">
/// The same for <paramref name="PriorityPassedOver"/>'s level, or null where
/// nothing was passed over.
/// </param>
/// <param name="ParentBeyondScope">This issue has a parent in a project the reader's scope does not hold. The parent's key is null and nothing else of it is told.</param>
/// <param name="ChildBeyondScope">Some child of this issue is in a project the reader's scope does not hold. No key and no count of it is told.</param>
/// <param name="DependsOnBeyondScope">This issue waits on an issue in a project the reader's scope does not hold. No key and no count of it is told.</param>
/// <param name="FromBeyondScope">
/// The values whose from-key was blanked because the ancestor it names is in a
/// project the reader's scope does not hold: any of <c>priority</c>,
/// <c>preApproval</c>, <c>localModel</c>, <c>humanWork</c>, <c>onePr</c>,
/// <c>dangerous</c>, <c>preApprovalPassedOver</c>, <c>priorityPassedOver</c>
/// and <c>pullPassedOver</c>. The value itself still applies. Empty for a
/// reader whose scope holds everything.
/// </param>
/// <param name="StartedBy">
/// The name of whoever first moved this issue rightward into the column
/// work gets started in, or null for a key's move, for an issue started
/// before this was recorded, or for one never started at all. See
/// <see cref="StartedAt"/> and HA-2481.
/// </param>
/// <param name="PullPassedOver">
/// The key of this issue's parent where the parent is in another project and
/// in progress, yet may not pull this issue - the person who started it has
/// no say in this issue's project, or none was recorded - or null where
/// nothing was withheld. It is what a card needs to say "AER-1 is running, but
/// does not pull this". Read live, never stored. See <see cref="StartedBy"/>
/// and HA-2482.
/// </param>
/// <param name="StartedAt">
/// When this issue last crossed into the column work gets started in - set
/// alongside <see cref="StartedBy"/>, including by a key's move, which
/// leaves <see cref="StartedBy"/> null but still starts the clock. Null only
/// where it never crossed.
/// </param>
/// <param name="PullRequestRecordedBy">
/// Who recorded <paramref name="PullRequestUrl"/> - a person's or an API
/// key's name, never a person id. Null where the url was recorded before
/// this was kept, or none is held.
/// </param>
/// <param name="PullRequestRecordedByKind">
/// <c>"person"</c> or <c>"key"</c>: which kind of caller recorded
/// <paramref name="PullRequestUrl"/>, since a person and a key may share a
/// name. Null where the url was recorded before this was kept, or none is
/// held.
/// </param>
/// <param name="WaitingPullRequest">
/// A pull request that is written and waiting to be opened, or null where
/// there is none - see <see cref="EfHatchIssue.WaitingPrTitle"/>. Gone once a
/// pull request url is recorded. Trailing and defaulted for the reason
/// <paramref name="PullRequestRecordedByKind"/> is.
/// </param>
/// <param name="Specification">
/// The second text on the issue, for what Hatch has to say about it - see
/// <see cref="EfHatchIssue.Specification"/>. Empty where there is none, and
/// wherever the description is left empty, since a scan loads neither. Last
/// and defaulted so a runner older than the board still reads the answer.
/// </param>
/// <param name="DescriptionWrittenBy">
/// Who last wrote the description - a person's or an API key's name, never a
/// person id. Null where the description was written before this was kept,
/// where the board composed it, or where it is empty. Last and defaulted for
/// the reason <paramref name="Specification"/> is.
/// </param>
/// <param name="DescriptionWrittenByKind">
/// <c>"person"</c> or <c>"key"</c>: which kind of caller last wrote the
/// description, since a person and a key may share a name. Null wherever
/// <paramref name="DescriptionWrittenBy"/> is.
/// </param>
/// <param name="SpecificationWrittenBy">
/// Who last wrote the Specification - a person's or an API key's name. Null
/// where it was written before this was kept, or where it is empty.
/// </param>
/// <param name="SpecificationWrittenByKind">
/// <c>"person"</c> or <c>"key"</c>: which kind of caller last wrote the
/// Specification. Null wherever <paramref name="SpecificationWrittenBy"/> is.
/// </param>
/// <param name="TitleLevel">
/// How far a session may change this issue's title - <c>"rewrite"</c>,
/// <c>"tidy"</c> or <c>"locked"</c>, see <see cref="TitleLevels"/>. The issue's
/// own, never inherited. Null only where a board sent none, which is how a
/// runner newer than its board tells; this board always sends it.
/// </param>
/// <param name="Category">
/// The issue's own category - <c>"feature"</c>, <c>"bug"</c> or <c>"none"</c>,
/// see <see cref="Categories"/>. Null only where a board sent none, which is how
/// a runner newer than its board tells; this board always sends it.
/// </param>
/// <param name="TitleStandIn">
/// True while the issue's title is one the board composed itself and nobody has
/// retitled since, so a session may still replace it. False on every other
/// issue. Null only where a board sent none, which is how a runner newer than
/// its board tells; this board always sends it.
/// </param>
/// <param name="LeftWholeReason">
/// Why the board left this issue's description whole rather than set it into
/// the history of who wrote what - one of the words in
/// <see cref="LeftWholeReasons"/>. Null on an issue that was not left whole,
/// and cleared the first time a person changes the description. Null also where
/// a board sent none, which is how a runner newer than its board tells; this
/// board always sends it.
/// </param>
/// <param name="LeftWholeName">
/// The name in the issue's history that made the board leave it whole. Set
/// beside <c>unknown_writer</c> and <c>shared_name</c>, null beside the other
/// two reasons and wherever <paramref name="LeftWholeReason"/> is null.
/// </param>
/// <param name="Stopgap">Why this issue's plan only buys time, or null where it is not marked a stopgap - see <see cref="EfHatchIssue.Stopgap"/>. Trailing and defaulted for the reason <paramref name="OpenQuestions"/> is.</param>
/// <param name="StopgapCauseKey">The key of the issue that fixes the cause this stopgap covers, or null where none is linked - see <see cref="EfHatchIssue.StopgapCauseId"/>.</param>
/// <param name="AskedBy">
/// Who asked for a todo, or null where it does not say and on every issue that is
/// not a todo. Last and defaulted so a client older than the board still reads
/// the answer.
/// </param>
/// <param name="Source">Where a todo's ask came from, null as <paramref name="AskedBy"/> is.</param>
/// <param name="NeedsTicket">Whether a todo is marked as needing a ticket: false until set, and null on every issue that is not a todo.</param>
/// <param name="LeftOutOfReport">Whether a todo is left out of the client's report: false until set, and null on every issue that is not a todo.</param>
/// <param name="Todos">
/// The todos tied to this ticket, one for each in a list the reader is a member of: empty for every other reader, for a todo's own read, with Peck off, and on
/// every read that is not the single issue read. Last and defaulted, null read as empty, for the reason <paramref name="FiledKeys"/> is. See <see cref="LinkedTodoDto"/>.
/// </param>
/// <param name="Design">Whether a person has marked this issue for design - see <see cref="EfHatchIssue.Design"/>. The issue's own and never inherited, so there is no effective or "own" variant. Trailing and defaulted so every existing caller still compiles.</param>
/// <param name="DesignedAt">When <paramref name="Design"/> was turned on; null exactly when it is off.</param>
/// <param name="FailingTrunks">Every failing trunk of the issue's project, whoever fixes it - null where none fails. Carried by the single-issue read only, and last and defaulted for the reason <paramref name="Todos"/> is.</param>
/// <param name="DesignDoneAt">When the design was finished; null while a marked issue is still to be designed, and always null on an unmarked one. Cleared when the mark is turned off and when a person changes the description. Trailing and defaulted.</param>
/// <param name="PitchId">The pitch a yes filed this issue from, or made its area from where a climb filed it, or null. Only the single issue read carries it.</param>
/// <param name="PlanningModel">A model tier pick for planning moves, or null. A move out of a column left of implementation runs on it where it is lower than the playbook row's.</param>
/// <param name="PlanningEffort">The effort of the planning pick, or null.</param>
/// <param name="PlanningPickBy">Who last changed the planning pick, or null.</param>
/// <param name="CodingModel">A model tier pick for coding moves, or null. A move out of the implementation column or one right of it runs on it where it is lower than the playbook row's.</param>
/// <param name="CodingEffort">The effort of the coding pick, or null.</param>
/// <param name="CodingPickBy">Who last changed the coding pick, or null.</param>
/// <param name="Parked">Why the ticket is parked, or null where it is not. See <see cref="ParkedDto"/>. Only the single issue read carries it.</param>
/// <param name="HumanWorkState">Whether open human work is ready, and what blocks it; null on every other issue. See <see cref="HumanWorkStateDto"/>. Only the single issue read carries it.</param>
/// <param name="SplitLineage">Each split this ticket was part of, oldest first, read off history so it outlives a pause. Only the single issue read fills it; every other read sends an empty list. See <see cref="SplitLineageDto"/>.</param>
/// <param name="Stuck">The sentence saying why the board calls this open ticket stuck, by the rule the split plan uses, or null. Set only on an open ticket under an epic, and only the single issue read carries it: a scan, a card and the board leave it null.</param>
/// <param name="SplitAskedAt">When a person marked this ticket to be split, or null while it is not marked. See <see cref="EfHatchIssue.SplitAskedAt"/>. Trailing and defaulted.</param>
/// <param name="SplitAskedQuestionId">The open question on this ticket that the mark names; null when not marked. Trailing and defaulted.</param>
/// <param name="SplitAskedQuestion">The words of that question; null when not marked. Trailing and defaulted.</param>
/// <param name="SplitWaiting">What a marked ticket is waiting to be split at, as one sentence - the queue's and the train reads' own; null when not marked. Trailing and defaulted.</param>
/// <param name="SplitAskedBy">Who marked the ticket to be split, by name; null when not marked. Only the single issue read carries it. Trailing and defaulted.</param>
/// <param name="SplitHeld">Why no runner will take the mark - no row on the board splits here - as a sentence; null when not marked, or where a row does. Only the single issue read carries it. Trailing and defaulted.</param>
public record IssueDto(
    string Key,
    int ProjectId,
    string ProjectKey,
    string Type,
    string Title,
    string Description,
    int StatusId,
    long Rank,
    string? ParentKey,
    IReadOnlyList<string> ChildKeys,
    IReadOnlyList<string> DependsOnKeys,
    IReadOnlyList<string> DependentKeys,
    string? ReadyAt,
    string? DueAt,
    string? PullRequestUrl,
    string? ModelOverride,
    string? EffortOverride,
    AssigneeDto? Assignee,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IssueClaimDto? Claim = null,
    bool Expedited = false,
    IReadOnlyList<MergeCheckDto>? MergeChecks = null,
    IReadOnlyList<BuildCheckDto>? BuildChecks = null,
    bool Express = false,
    string Priority = PriorityLevels.NormalName,
    string PriorityOwn = PriorityLevels.InheritName,
    string? PriorityFrom = null,
    string PreApproval = PreApprovalLevels.NoneName,
    string PreApprovalOwn = PreApprovalLevels.InheritName,
    string? PreApprovalFrom = null,
    int? WipLimit = null,
    DateTimeOffset? StalledAt = null,
    string? StalledWhy = null,
    bool Held = false,
    int StallResumeSeconds = 0,
    MergeWorkDto? MergeWork = null,
    IReadOnlyList<LandingDto>? Landings = null,
    bool OnePr = false,
    bool? OnePrOwn = null,
    string? OnePrFrom = null,
    string? PullRequestMergeState = null,
    string? PullRequestReviewDecision = null,
    string? PullRequestHeadSha = null,
    DateTimeOffset? PullRequestReadAt = null,
    DateTimeOffset? ClosedAt = null,
    string? ReleaseNote = null,
    IReadOnlyList<string> RunnerTagsOwn = null!,
    IReadOnlyList<string> RunnerTags = null!,
    IReadOnlyList<RunnerTagSourceDto> RunnerTagsFrom = null!,
    string? DangerousOwn = null,
    string? Dangerous = null,
    string? DangerousFrom = null,
    string? NoCode = null,
    DateTimeOffset? NoCodeAt = null,
    IReadOnlyList<RunnerOmissionDto> OmittedRunnersOwn = null!,
    IReadOnlyList<RunnerOmissionDto> OmittedRunners = null!,
    bool OnePrEnforced = false,
    string? FiledFromKey = null,
    IReadOnlyList<string> FiledKeys = null!,
    ContributionDto? Contribution = null,
    string LocalModel = LocalModelLevels.NoneName,
    string LocalModelOwn = LocalModelLevels.NoneName,
    string? LocalModelFrom = null,
    string HumanWork = HumanWorkValues.Agent,
    string HumanWorkOwn = HumanWorkValues.Inherit,
    string? HumanWorkFrom = null,
    string? PullRequestHeadBranch = null,
    string? PreApprovalPassedOver = null,
    string? PriorityPassedOver = null,
    string? StartedBy = null,
    DateTimeOffset? StartedAt = null,
    bool ParentBeyondScope = false,
    bool ChildBeyondScope = false,
    bool DependsOnBeyondScope = false,
    IReadOnlyList<string> FromBeyondScope = null!,
    string? PullPassedOver = null,
    string? PreApprovalPassedOverLevel = null,
    string? PriorityPassedOverLevel = null,
    string? PullRequestRecordedBy = null,
    string? PullRequestRecordedByKind = null,
    WaitingPullRequestDto? WaitingPullRequest = null,
    string Specification = "",
    string? DescriptionWrittenBy = null,
    string? DescriptionWrittenByKind = null,
    string? SpecificationWrittenBy = null,
    string? SpecificationWrittenByKind = null,
    string? TitleLevel = null,
    bool? TitleStandIn = null,
    string? LeftWholeReason = null,
    string? LeftWholeName = null,
    string? Stopgap = null,
    string? StopgapCauseKey = null,
    string? State = null,
    AskedByDto? AskedBy = null,
    SourceDto? Source = null,
    DateTimeOffset? InboxAt = null,
    GivenDto? Given = null,
    bool? NeedsTicket = null,
    bool? LeftOutOfReport = null,
    IReadOnlyList<LinkedTodoDto> Todos = null!,
    bool Design = false,
    DateTimeOffset? DesignedAt = null,
    DateTimeOffset? DesignDoneAt = null,
    IReadOnlyList<TrunkFixDto>? TrunkFix = null,
    IReadOnlyList<TrunkFixDto>? FailingTrunks = null,
    string? TrunkFixWhy = null,
    long? PitchId = null,
    string? PlanningModel = null,
    string? PlanningEffort = null,
    string? PlanningPickBy = null,
    string? CodingModel = null,
    string? CodingEffort = null,
    string? CodingPickBy = null,
    HumanNoteDto? HumanNote = null,
    IssueClimbLevelDto? ClimbLevel = null,
    ParkedDto? Parked = null,
    HumanWorkStateDto? HumanWorkState = null,
    string? Category = null,
    string? Stuck = null,
    IReadOnlyList<SplitLineageDto> SplitLineage = null!,
    DateTimeOffset? SplitAskedAt = null,
    long? SplitAskedQuestionId = null,
    string? SplitAskedQuestion = null,
    string? SplitWaiting = null,
    string? SplitAskedBy = null,
    string? SplitHeld = null)
{
    // A default parameter value must be a compile-time constant, so the
    // empty-rather-than-null default lives here instead of on the parameter -
    // see RunnerDto.Tags for the same shape.
    public IReadOnlyList<string> RunnerTagsOwn { get; init; } = RunnerTagsOwn ?? [];
    public IReadOnlyList<string> RunnerTags { get; init; } = RunnerTags ?? [];
    public IReadOnlyList<RunnerTagSourceDto> RunnerTagsFrom { get; init; } = RunnerTagsFrom ?? [];
    public IReadOnlyList<RunnerOmissionDto> OmittedRunnersOwn { get; init; } = OmittedRunnersOwn ?? [];
    public IReadOnlyList<RunnerOmissionDto> OmittedRunners { get; init; } = OmittedRunners ?? [];
    public IReadOnlyList<string> FromBeyondScope { get; init; } = FromBeyondScope ?? [];
    public IReadOnlyList<string> FiledKeys { get; init; } = FiledKeys ?? [];
    public IReadOnlyList<SplitLineageDto> SplitLineage { get; init; } = SplitLineage ?? [];
    public IReadOnlyList<LinkedTodoDto> Todos { get; init; } = Todos ?? [];
}

/// <summary>The names of the ways a todo is tied to a ticket, as <see cref="LinkedTodoDto.Links"/> carries them.</summary>
public static class TodoLinkNames
{
    /// <summary>The todo was made from this ticket.</summary>
    public const string PulledIn = "pulled-in";

    /// <summary>This ticket was filed from the todo.</summary>
    public const string Filed = "filed";

    /// <summary>The todo waits on this ticket.</summary>
    public const string Waits = "waits";

    /// <summary>Every link name, in the order <see cref="LinkedTodoDto.Links"/> holds those that apply.</summary>
    public static readonly IReadOnlyList<string> All = [PulledIn, Filed, Waits];
}

/// <summary>A todo tied to the ticket being read, and how.</summary>
/// <param name="Key">The todo's key.</param>
/// <param name="Title">The todo's title.</param>
/// <param name="State"><c>open</c>, <c>done</c> or <c>dropped</c>, as a todo's own read says it.</param>
/// <param name="ListKey">The key of the list the todo is in.</param>
/// <param name="ListName">The name of that list.</param>
/// <param name="Links">Each of <see cref="TodoLinkNames"/> that applies, in that order: a todo that was hatched into this ticket holds <c>filed</c> and <c>waits</c>.</param>
public record LinkedTodoDto(string Key, string Title, string State, string ListKey, string ListName, IReadOnlyList<string> Links);

/// <summary>Taking the lease: who is asking is the credential's to say, so the body names only where from.</summary>
/// <param name="Runner">The checkout holding it - <c>host:/path/to/checkout</c>, as the runner names itself.</param>
/// <param name="PlaybookId">
/// Which playbook this take is under, or null where none is named. A table
/// row's id, or a repo-sourced file row's (negative) one - the id
/// <c>GET work/{key}</c> hands back on <c>Playbook.Id</c>. The server validates
/// it names a real row and resolves the claim's quiet window from it.
/// </param>
public record ClaimRequest(string Runner, int? PlaybookId = null)
{
    /// <summary>
    /// The longest runner the server will accept. Here rather than on the
    /// entity because both sides of the wire need it: the API refuses a longer
    /// one, and the runner shortens its own name to fit rather than discovering
    /// the limit as a 400 that stops a night's loop.
    /// </summary>
    public const int MaxRunnerLength = 240;

    /// <summary>
    /// The longest line a claim will carry. The server truncates rather than
    /// refusing - a lease is not worth losing to a wide terminal - so this is
    /// the length past which a client is writing for nobody.
    /// </summary>
    public const int MaxChatterLength = 512;
}

/// <summary>
/// A lease, just taken. The TTL rides back with it rather than being configured
/// on both sides: the server is what honours it, so the server is what says
/// what it is.
/// </summary>
/// <param name="Token">
/// The capability. Presented by every heartbeat and by the release, and the
/// only place it is ever handed out - it is on no read anywhere.
/// </param>
/// <param name="StallLapseSeconds">
/// The window this claim goes quiet under, in seconds, or <c>0</c> when quiet
/// detection is off for it - the playbook's own where it has one, otherwise
/// <see cref="IssueClaims.StallLapseSeconds"/>. The server is
/// what honours it, so the server is what says what it is, the same reason
/// <paramref name="TtlSeconds"/> rides back rather than being configured on
/// both sides.
/// </param>
/// <param name="MaxRunSeconds">
/// How long this claim may run, in seconds, or <c>0</c> where it has no cap -
/// the playbook's own <c>MaxRunSeconds</c> where it names one. A holder past
/// it is refused with <see cref="ClaimLostReasons.RunTime"/>, however
/// recently it spoke.
/// </param>
/// <param name="RunnerGoneAfterSeconds">
/// How long the board waits without hearing from a runner before its row reads
/// gone, in seconds, or <c>0</c> from a server that does not say. The holder
/// beats its claim often enough that one missed beat does not reach it - see
/// <c>Claim.Interval</c>.
/// </param>
public record ClaimTakenDto(
    Guid Token, string ClaimedBy, DateTimeOffset ClaimedAt, int TtlSeconds, int StallLapseSeconds = 0,
    int MaxRunSeconds = 0, int RunnerGoneAfterSeconds = 0);

/// <summary>
/// What a heartbeat answers where the caller is the runner the board has
/// chosen to preempt, instead of the plain <c>204</c> it answers every other
/// time - see <c>Preemption</c> for the five rules that decide this. An older
/// <c>hatch</c> reads only whether the call succeeded and is unaffected by the
/// new shape.
/// </summary>
/// <param name="Key">The emergency issue's key - what the runner is being asked to make room for.</param>
/// <param name="Title">Its title, so a runner can say why on the ticket it puts down without a second call.</param>
public record ClaimPreemptedDto(string Key, string Title);

/// <summary>
/// How a release said an increment ended, on <c>DELETE …/claim?token=…</c> -
/// what a runner may name, and nothing else. Absent is accepted exactly as it
/// always has been: the pick's own release, a restart, and an older CLI all
/// send no outcome at all.
/// </summary>
public static class ClaimOutcomes
{
    /// <summary>The increment spent itself and left the ticket where it found it.</summary>
    public const string Dropped = "dropped";

    /// <summary>The increment moved the ticket, or otherwise finished what it set out to do.</summary>
    public const string Worked = "worked";

    /// <summary>
    /// The board itself ordered the ticket put down, for an emergency - not a
    /// choice the increment made, so <c>WorkController.LetGoAsync</c>'s count
    /// of increments in a row that left a ticket where they found it neither
    /// counts this nor resets on it.
    /// </summary>
    public const string Preempted = "preempted";

    /// <summary>
    /// The session recused this runner from the ticket (<c>hatch recuse</c>);
    /// not a drop - the omission, not the let-go count, is what keeps the
    /// ticket off this runner, so <c>LetGo</c> stops at it as at
    /// <see cref="Worked"/>.
    /// </summary>
    public const string Recused = "recused";

    /// <summary>
    /// The runner's model could not be spawned (it was refused). The increment
    /// neither stalled nor did work, so <c>LetGo</c> steps over it as over
    /// <see cref="Preempted"/>.
    /// </summary>
    public const string Unservable = "unservable";

    /// <summary>
    /// The loop that ran the increment died - a crash, a closed window - and
    /// the next loop in that checkout ended the session it left and released
    /// the claim. Neither a drop nor work, so <c>LetGo</c> steps over it as
    /// over <see cref="Unservable"/>.
    /// </summary>
    public const string Abandoned = "abandoned";

    /// <summary>
    /// The runner could not start the session's agent at all - it printed no
    /// <c>init</c> - so the ticket was left untouched. Not a drop and not
    /// work, so <c>LetGo</c> steps over it as over <see cref="Unservable"/>.
    /// </summary>
    public const string Unstarted = "unstarted";

    /// <summary>
    /// The runner's account ran out of usage, so the session could not do the
    /// work. Not a drop and not work, so <c>LetGo</c> steps over it as over
    /// <see cref="Unstarted"/>.
    /// </summary>
    public const string UsageLimited = "usage-limited";

    public static bool IsValid(string outcome) =>
        outcome is Dropped or Worked or Preempted or Recused or Unservable or Abandoned or Unstarted or UsageLimited;
}

/// <summary>
/// Why a runner's claim was refused, on the <c>409</c> of a heartbeat or a
/// release (<see cref="ClaimRefusedDto"/>) - the five shapes a presented
/// token can be refused in. A release may also name <see cref="Quiet"/>,
/// <see cref="RunTime"/> or <see cref="Error"/> as the reason it is letting go,
/// and accepts no other.
/// </summary>
public static class ClaimLostReasons
{
    /// <summary>A release only: the increment ended in an error. Never a refusal, so <see cref="IsValid"/> leaves it out.</summary>
    public const string Error = "error";

    /// <summary>The runner's own lease, gone quiet for the stall lapse.</summary>
    public const string Quiet = "quiet";

    /// <summary>The runner's own lease, run past its playbook's cap.</summary>
    public const string RunTime = "run-time";

    /// <summary>The runner's own lease, simply over.</summary>
    public const string Expired = "expired";

    /// <summary>The row carries no claim: a person cleared it.</summary>
    public const string Cleared = "cleared";

    /// <summary>The row carries somebody else's token.</summary>
    public const string Taken = "taken";

    public static bool IsValid(string reason) => reason is Quiet or RunTime or Expired or Cleared or Taken;
}

/// <summary>
/// The <c>409</c> body a heartbeat or a release is refused with -
/// <c>{ error, reason }</c>, following <c>AuthErrorDto</c>'s <c>{ error }</c>
/// shape (<c>src/Hatch.Api/Models/Auth/Dtos.cs</c>) so a client can ask why
/// without parsing prose. <c>HatchClient.Sentence</c> already unwraps
/// <c>error</c>, so a client that reads only the sentence is unchanged.
/// </summary>
/// <param name="Error">The sentence a person reads.</param>
/// <param name="Reason">One of <see cref="ClaimLostReasons"/>.</param>
public record ClaimRefusedDto(string Error, string Reason);

/// <summary>
/// The six levels an issue's priority can sit at, ordered - see
/// <see cref="EfHatchIssue.Priority"/>.
/// </summary>
public static class PriorityLevels
{
    public const int Paused = -3;
    public const int Economy = -2;
    public const int Low = -1;
    public const int Normal = 0;
    public const int Expedited = 1;
    public const int Emergency = 2;

    public const string PausedName = "paused";
    public const string EconomyName = "economy";
    public const string LowName = "low";
    public const string NormalName = "normal";
    public const string ExpeditedName = "expedited";
    public const string EmergencyName = "emergency";

    /// <summary>
    /// The seventh name, for an issue's own row only - <see cref="EfHatchIssue.Priority"/>
    /// null. Never an effective level: <c>Name(int)</c> and <c>TryParse</c> speak for the
    /// six an issue can be found to be running at; <c>OwnName</c> and
    /// <c>TryParseOwn</c> speak for what a row itself carries, inherit included.
    /// </summary>
    public const string InheritName = "inherit";

    /// <summary>The level's name, for the wire - see <see cref="TryParse"/> for the reverse.</summary>
    public static string Name(int level) => level switch
    {
        Emergency => EmergencyName,
        Expedited => ExpeditedName,
        Low => LowName,
        Economy => EconomyName,
        Paused => PausedName,
        _ => NormalName,
    };

    /// <summary>The name's level, or <see langword="false"/> for anything that is not one of the six.</summary>
    public static bool TryParse(string? name, out int level)
    {
        (level, var ok) = name switch
        {
            EmergencyName => (Emergency, true),
            ExpeditedName => (Expedited, true),
            LowName => (Low, true),
            EconomyName => (Economy, true),
            NormalName => (Normal, true),
            PausedName => (Paused, true),
            _ => (Normal, false),
        };
        return ok;
    }

    /// <summary>
    /// An issue's own level, for the wire - null reads <see cref="InheritName"/>,
    /// and any set level reads as <see cref="Name(int)"/> does.
    /// </summary>
    public static string OwnName(int? level) => level is int set ? Name(set) : InheritName;

    /// <summary>
    /// The name's own level, or <see langword="false"/> for anything that is
    /// not one of the six levels or <see cref="InheritName"/>. Unlike
    /// <see cref="TryParse"/>, <see cref="InheritName"/> parses - to null,
    /// not to <see cref="Normal"/>.
    /// </summary>
    public static bool TryParseOwn(string? name, out int? level)
    {
        if (name == InheritName)
        {
            level = null;
            return true;
        }

        var ok = TryParse(name, out var set);
        level = ok ? set : null;
        return ok;
    }
}

/// <summary>
/// What a project's trunk-failure bug runs on until its owner says otherwise -
/// see <see cref="EfHatchProject.AutoHealBugModel"/>.
/// </summary>
public static class TrunkBugDefaults
{
    public const string Model = "fable";
    public const string Effort = "max";
}

/// <summary>
/// What the bug filed from a failing trunk build asks of whoever works it:
/// find the cause, show the evidence, fix that cause, say whether it was seen
/// before and, where it was, keep it out - and say so out loud where all that
/// is out of reach and only a stopgap is.
/// </summary>
/// <remarks>
/// One string, so the filing route, the prompt that tells the fixing session
/// and their tests read the same words. It holds nothing about any one
/// installation: the ticket key to run <c>hatch stopgap</c> against is the
/// bug's own, left for the reader.
/// </remarks>
public static class TrunkBugBrief
{
    /// <summary>The ask. The bug has no key until it is filed, so the stopgap command says <c>&lt;this key&gt;</c>.</summary>
    public static readonly string Ask = string.Join("\n\n",
    [
        "## What this asks for",
        "Find out why the build fails, not just how to make it pass. The work is done when it delivers all five:",
        "- **The cause.** Name what actually broke, in a sentence a reviewer can check.\n" +
        "- **The evidence.** Show it: a log line, a before-and-after timing, or a profile. A guess is not evidence.\n" +
        "- **A fix for that cause.** The change removes the cause, and the build then passes for the reason named.\n" +
        "- **Whether it was seen before.** Look for the same mistake, not the same test or file. " +
        "Search the known failures (`hatch known-failure --all --project <project>`), " +
        "earlier bugs (`hatch api GET \"/api/search?q=<words>\"`) and the git history. " +
        "List what matches, or say where you looked and that nothing did.\n" +
        "- **What keeps it out.** If the cause was seen before, add something that stops the mistake from being made again: " +
        "best, a default or helper that makes it impossible; next, a check that fails when someone makes it, " +
        "shown to fail on the original mistake; last, a written rule, where no check can see it. " +
        "If this is the first time, say so. Nothing more is needed.",
        "## Stopgaps",
        "A stopgap is a fix that leaves the cause free to break the build again. There are two kinds:",
        "- It only raises a limit or timeout, adds a retry or rerun, or skips or quarantines a test.\n" +
        "- It fixes one more case of a cause seen before, and adds nothing that keeps the cause out.",
        "A plan may use one only alongside a filed issue for what is left to do, the cause or what keeps it out, " +
        "at the same priority as this one.",
        "A plan that uses a stopgap then runs " +
        "`hatch stopgap <this key> \"why\" --cause <cause key>`, " +
        "after which a person approves it. If the board refuses the link because the priorities differ, " +
        "run it without `--cause` and name the issue in the reason.",
    ]);
}

/// <summary>A column a brainstorm's read names: where its ideas are filed into.</summary>
public record BrainstormColumnDto(int Id, string Name);

/// <summary>A top-level epic the project already has open, so a brainstorm does not ask for it again.</summary>
/// <param name="Column">The name of the column it stands in.</param>
public record BrainstormEpicDto(string Key, string Title, string Column);

/// <summary>
/// One epic an earlier brainstorm filed, and what a person did with it.
/// </summary>
/// <param name="Column">The name of the column it stands in now.</param>
/// <param name="PreApproved">A person pre-approved the epic itself - its own mark, not one it inherits.</param>
/// <param name="MarkedForDesign">A person marked the epic for design.</param>
/// <param name="Deferred">The epic stands in a deferred column: a person set it aside.</param>
/// <param name="PersonComment">The newest ordinary comment a person wrote on the epic. Null where no person has commented.</param>
public record BrainstormDecisionEpicDto(
    string Key, string Title, string Column, bool PreApproved, bool MarkedForDesign, bool Deferred, string? PersonComment);

/// <summary>One earlier brainstorm and the decisions on the epics it filed.</summary>
public record BrainstormDecisionDto(string Key, IReadOnlyList<BrainstormDecisionEpicDto> Epics);

/// <summary>
/// A person's call on a pitch an earlier brainstorm filed: what it was, what they said, and why.
/// Never a key's.
/// </summary>
/// <param name="Brainstorm">The key of the brainstorm that filed the pitch.</param>
/// <param name="Call">What the person decided: <c>yes</c>, <c>yes_design</c> or <c>no</c>.</param>
/// <param name="Reason">Why, in their words. Null where they gave none.</param>
public record BrainstormVerdictDto(string Brainstorm, string Title, string Call, string? Reason);

/// <summary>A pitch as a brainstorm reads it, to see what is already put to a person.</summary>
/// <param name="State">One of <c>waiting</c>, <c>turned_down</c> or <c>filed</c>.</param>
public record BrainstormPitchDto(long Id, string Title, string State);

/// <summary>
/// What a session handed a brainstorm learns in one read - see
/// <c>GET /api/issues/{key}/brainstorm</c>.
/// </summary>
/// <param name="Brief">What the project's feed is told to ask for, in the owner's words. Empty where none is written.</param>
/// <param name="Asked">How many ideas to file in all: the number the brainstorm was filed with, or the project's batch size for one filed by hand.</param>
/// <param name="Filed">The keys of the issues this brainstorm has already filed, in number order.</param>
/// <param name="FileInto">The drafting column: the first column on the board that is not terminal. Null on a board that has none.</param>
/// <param name="OpenEpics">The project's top-level epics that are neither finished nor set aside, in number order.</param>
/// <param name="Decisions">The last three earlier brainstorms of the project, newest first, each with the decisions on its epics.</param>
/// <param name="Verdicts">The calls people made on the pitches of those same earlier brainstorms, newest call first: the pitch's title, the call and the reason. A key's call is left out, and so is a pitch no person has decided.</param>
/// <param name="Pitched">The pitches this brainstorm has already filed, in any state, oldest first.</param>
/// <param name="WaitingPitches">The project's pitches nobody has decided yet, from any source, oldest first.</param>
/// <param name="Seeds">At most 20 waiting pitches from outside the project that no pitch has drawn on, most asked first, then the highest agents' lean, then oldest. A brainstorm's own pitch is never one.</param>
/// <param name="SeedsNote">What to remember about the seeds: their text came from outside the project.</param>
public record BrainstormDto(
    string Brief,
    int Asked,
    IReadOnlyList<string> Filed,
    BrainstormColumnDto? FileInto,
    IReadOnlyList<BrainstormEpicDto> OpenEpics,
    IReadOnlyList<BrainstormDecisionDto> Decisions,
    IReadOnlyList<BrainstormVerdictDto> Verdicts,
    IReadOnlyList<BrainstormPitchDto> Pitched,
    IReadOnlyList<BrainstormPitchDto> WaitingPitches,
    IReadOnlyList<BrainstormSeedDto> Seeds,
    string SeedsNote);

/// <summary>
/// A waiting pitch from outside the project, as a brainstorm reads it to draw on.
/// The title and body are text somebody outside the project wrote.
/// </summary>
/// <param name="Source">The sender's own source name.</param>
/// <param name="Asked">How many times the idea has been put.</param>
/// <param name="Agents">How many keys' latest call on it is each of the three.</param>
public record BrainstormSeedDto(long Id, string Source, int Asked, string Title, string Body, PitchAgentsDto Agents);

/// <summary>
/// What a session handed a screening reads in one call: the pitches to judge, a
/// note on where their text came from, and what the project already has.
/// </summary>
/// <param name="Pitches">The pitches to judge, the project's own first and then those from outside, each oldest first. The screening's own rows that still wait and that no key has judged; or, for a screening with no rows at all, the project's unread pitches by the batch rule.</param>
/// <param name="PitchesNote">What to remember about the pitches: where the text of each came from.</param>
/// <param name="Epics">Every epic of the project at any depth, in number order, each with its state.</param>
public record ScreeningDto(
    IReadOnlyList<ScreeningPitchDto> Pitches,
    string PitchesNote,
    IReadOnlyList<ScreeningEpicDto> Epics);

/// <summary>
/// A waiting pitch, as a screening reads it to judge. Where
/// <paramref name="Origin"/> is <c>outside</c> the title and body are text
/// somebody outside the project wrote.
/// </summary>
/// <param name="Source">The brainstorm's key, the sender's own source name, or the name of who filed it.</param>
/// <param name="Origin"><c>own</c> for a pitch written in the project, <c>outside</c> for one sent in from outside it.</param>
/// <param name="Asked">How many times the idea has been put.</param>
public record ScreeningPitchDto(long Id, string Source, string Origin, int Asked, string Title, string Body);

/// <summary>An epic of the project, as a screening reads it to see what the project already has.</summary>
/// <param name="State">One of <c>open</c>, <c>finished</c> or <c>setAside</c>, read from the epic's column's flags.</param>
public record ScreeningEpicDto(string Key, string Title, string State);

/// <summary>
/// What a session handed a shaping reads in one call: the area, what it holds, the levels above
/// <paramref name="From"/>, how it is doing and what has happened to it lately.
/// </summary>
/// <param name="From">The level the drafts start above: the higher of the area's goal and its own level, 0 for neither.</param>
/// <param name="Capabilities">Every capability in the area, lowest level first.</param>
/// <param name="Levels">Each level above <paramref name="From"/>, up to 9.</param>
/// <param name="Events">The area's newest 50 events, newest first, as <c>GET /api/areas/{id}/events</c> answers them.</param>
/// <param name="Numbers">The area's numbers, the same figures <c>GET /api/readiness</c> gives, by name; empty where nobody has posted any.</param>
public record ShapingDto(
    ShapingAreaDto Area,
    int From,
    IReadOnlyList<ShapingCapabilityDto> Capabilities,
    IReadOnlyList<ShapingLevelDto> Levels,
    IReadOnlyList<ProjectEventDto> Events,
    IReadOnlyList<ReadinessNumberDto> Numbers);

/// <summary>The area a shaping is for.</summary>
/// <param name="ParentName">The area it sits under, or null for a top-level one.</param>
/// <param name="Level">The level it stands at, or null for a heading.</param>
public record ShapingAreaDto(
    long Id, int ProjectId, string Name, string? ParentName, string? Summary, string? Note,
    int? Level, int? GoalLevel, DateOnly? GoalBy);

/// <summary>One capability of the area a shaping is for.</summary>
/// <param name="State">The newest verdict's word, or <c>not_checked</c>.</param>
/// <param name="Draft">True where a key was the last to place it.</param>
/// <param name="UpdatedAt">Later than <paramref name="CreatedAt"/> where it has been changed since it was added.</param>
public record ShapingCapabilityDto(
    long Id, int Level, string ShortName, string Statement, string HowToTell,
    string State, CapabilityVerdictDto? NewestVerdict, bool Draft,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>One level above <see cref="ShapingDto.From"/>: the house's words, and the project's where its ladder says any.</summary>
public record ShapingLevelDto(int Level, string Name, string Meaning, string Proof, ShapingLadderLevelDto? Ladder);

/// <summary>What the project's ladder says of one level. Any field it leaves unsaid is null.</summary>
public record ShapingLadderLevelDto(string? Name, string? Meaning, string? Brief, IReadOnlyList<LadderCapabilityDto>? Capabilities);

/// <summary>
/// The three levels an issue's pre-approval can sit at - see
/// <see cref="EfHatchIssue.PreApproval"/>.
/// </summary>
public static class PreApprovalLevels
{
    public const int None = 0;
    public const int Express = 1;
    public const int PreApproved = 2;

    public const string NoneName = "none";
    public const string ExpressName = "express";
    public const string PreApprovedName = "preapproved";

    /// <summary>
    /// The fourth name, for an issue's own row only - <see cref="EfHatchIssue.PreApproval"/>
    /// null. Never an effective level: <c>Name(int)</c> and <c>TryParse</c> speak for the
    /// three an issue can be found to be running at; <c>OwnName</c> and
    /// <c>TryParseOwn</c> speak for what a row itself carries, inherit included.
    /// A real <see cref="None"/> is its own level and stops the walk.
    /// </summary>
    public const string InheritName = "inherit";

    /// <summary>The level's name, for the wire - see <see cref="TryParse"/> for the reverse.</summary>
    public static string Name(int level) => level switch
    {
        PreApproved => PreApprovedName,
        Express => ExpressName,
        _ => NoneName,
    };

    /// <summary>The name's level, or <see langword="false"/> for anything that is not one of the three.</summary>
    public static bool TryParse(string? name, out int level)
    {
        (level, var ok) = name switch
        {
            PreApprovedName => (PreApproved, true),
            ExpressName => (Express, true),
            NoneName => (None, true),
            _ => (None, false),
        };
        return ok;
    }

    /// <summary>
    /// An issue's own level, for the wire - null reads <see cref="InheritName"/>,
    /// and any set level, a real None included, reads as <see cref="Name(int)"/> does.
    /// </summary>
    public static string OwnName(int? level) => level is int set ? Name(set) : InheritName;

    /// <summary>
    /// The name's own level, or <see langword="false"/> for anything that is
    /// not one of the three levels or <see cref="InheritName"/>. Unlike
    /// <see cref="TryParse"/>, <see cref="InheritName"/> parses - to null,
    /// not to <see cref="None"/>.
    /// </summary>
    public static bool TryParseOwn(string? name, out int? level)
    {
        if (name == InheritName)
        {
            level = null;
            return true;
        }

        var ok = TryParse(name, out var set);
        level = ok ? set : null;
        return ok;
    }
}

/// <summary>
/// How far work may go on an issue before one of its questions is answered -
/// see <see cref="EfHatchComment.Level"/>. Unlike <see cref="PreApprovalLevels"/>
/// the wire name is the stored value, so there is no int form.
/// </summary>
public static class QuestionLevels
{
    /// <summary>Nothing moves until a person answers. Every question's default.</summary>
    public const string HoldName = "hold";

    /// <summary>Work is dispatched and built and stands in review, but is not merged.</summary>
    public const string BuildName = "build";

    /// <summary>The work merges, and the answer is looked over after.</summary>
    public const string MergeName = "merge";

    /// <summary>Every level, strictest first. The one list the ordering is read from.</summary>
    public static IReadOnlyList<string> ByStrictness => Order;

    private static readonly string[] Order = [HoldName, BuildName, MergeName];

    /// <summary>
    /// Where the level sits in <see cref="ByStrictness"/>; zero is the strictest.
    /// A null or unknown name ranks as <see cref="HoldName"/>.
    /// </summary>
    public static int Rank(string? level)
    {
        var at = level is null ? -1 : Array.IndexOf(Order, level);
        return at < 0 ? 0 : at;
    }

    /// <summary>The level's own name, or <see cref="HoldName"/> for null and anything unknown.</summary>
    public static string Normalise(string? level) => ByStrictness[Rank(level)];

    /// <summary>
    /// The strictest of the levels given, each normalised first. Nothing to
    /// choose from is <see cref="HoldName"/>.
    /// </summary>
    public static string Strictest(IEnumerable<string?> levels)
    {
        var rank = int.MaxValue;
        foreach (var level in levels)
            rank = Math.Min(rank, Rank(level));
        return rank == int.MaxValue ? HoldName : ByStrictness[rank];
    }

    /// <summary>
    /// Whether a question asked on an issue of <paramref name="fromType"/> holds
    /// the issue carrying it (<paramref name="isOwn"/> true), or the one asked
    /// about. A question on anything other than an ambition reaches as it
    /// always has. A question on an ambition holds only the ambition itself,
    /// unless <paramref name="targetDangerous"/> - the issue, or an ancestor of
    /// it, is flagged dangerous - in which case the question still reaches it,
    /// the same as any other hold on dangerous work.
    /// </summary>
    public static bool Reaches(string fromType, bool isOwn, bool targetDangerous) =>
        isOwn || fromType != "ambition" || targetDangerous;
}

/// <summary>
/// How hard a question's recommendation is to undo - see
/// <see cref="EfHatchComment.Undo"/>. <c>easy</c> is one a person could reverse
/// in one change, with nothing outside the repository touched; <c>hard</c> is
/// anything else. Nothing said is null, and reads as never settling on its own.
/// </summary>
public static class QuestionUndo
{
    public const string Easy = "easy";
    public const string Hard = "hard";

    /// <summary>Whether <paramref name="grade"/> is one of the two, as written.</summary>
    public static bool IsValid(string? grade) => grade is Easy or Hard;
}

/// <summary>
/// Why a question is a person's - see <see cref="EfHatchComment.Reason"/>. One of five:
/// the question is about what a user sees, about money, about privacy or the law, about
/// something hard to undo, or about something only a person can do. Nothing said is null,
/// and the board counts it as none given.
/// </summary>
public static class QuestionReasons
{
    public const string UserSees = "user-sees";
    public const string Money = "money";
    public const string PrivacyLaw = "privacy-law";
    public const string HardToUndo = "hard-to-undo";
    public const string PersonOnly = "person-only";

    /// <summary>All five, in the order the decisions report lists them.</summary>
    public static readonly IReadOnlyList<string> All = [UserSees, Money, PrivacyLaw, HardToUndo, PersonOnly];

    /// <summary>Whether <paramref name="reason"/> is one of the five, as written.</summary>
    public static bool IsValid(string? reason) => reason is not null && All.Contains(reason);
}

/// <summary>
/// The three levels an issue's local-model preference can sit at - see
/// <see cref="EfHatchIssue.LocalModel"/>.
/// </summary>
public static class LocalModelLevels
{
    public const int None = 0;
    public const int Prefer = 1;
    public const int Require = 2;

    public const string NoneName = "none";
    public const string PreferName = "prefer";
    public const string RequireName = "require";

    /// <summary>The level's name, for the wire - see <see cref="TryParse"/> for the reverse.</summary>
    public static string Name(int level) => level switch
    {
        Require => RequireName,
        Prefer => PreferName,
        _ => NoneName,
    };

    /// <summary>The name's level, or <see langword="false"/> for anything that is not one of the three.</summary>
    public static bool TryParse(string? name, out int level)
    {
        (level, var ok) = name switch
        {
            RequireName => (Require, true),
            PreferName => (Prefer, true),
            NoneName => (None, true),
            _ => (None, false),
        };
        return ok;
    }
}

/// <summary>
/// The three levels an issue's title can sit at - how far a session may change
/// it, see <see cref="EfHatchIssue.TitleLevel"/>. Tidy is zero, so a column
/// that was never written reads as the default.
/// </summary>
public static class TitleLevels
{
    public const int Tidy = 0;
    public const int Rewrite = 1;
    public const int Locked = 2;

    public const string TidyName = "tidy";
    public const string RewriteName = "rewrite";
    public const string LockedName = "locked";

    /// <summary>The level's name, for the wire - see <see cref="TryParse"/> for the reverse. An unknown number reads tidy.</summary>
    public static string Name(int level) => level switch
    {
        Locked => LockedName,
        Rewrite => RewriteName,
        _ => TidyName,
    };

    /// <summary>The name's level, or <see langword="false"/> for anything that is not one of the three.</summary>
    public static bool TryParse(string? name, out int level)
    {
        (level, var ok) = name switch
        {
            LockedName => (Locked, true),
            RewriteName => (Rewrite, true),
            TidyName => (Tidy, true),
            _ => (Tidy, false),
        };
        return ok;
    }
}

/// <summary>
/// A ticket's category, whatever its type: a new feature, a bug fix, or none
/// said - see <see cref="EfHatchIssue.Category"/>. None is zero, so a column
/// that was never written reads none, and it is a name like the other two, so
/// that a child can be filed with none under a parent that has one.
/// </summary>
public static class Categories
{
    public const int None = 0;
    public const int Feature = 1;
    public const int Bug = 2;

    public const string NoneName = "none";
    public const string FeatureName = "feature";
    public const string BugName = "bug";

    /// <summary>The category's name, for the wire - see <see cref="TryParse"/> for the reverse. An unknown number reads none.</summary>
    public static string Name(int category) => category switch
    {
        Feature => FeatureName,
        Bug => BugName,
        _ => NoneName,
    };

    /// <summary>The name's category, or <see langword="false"/> for anything that is not exactly one of the three.</summary>
    public static bool TryParse(string? name, out int category)
    {
        (category, var ok) = name switch
        {
            FeatureName => (Feature, true),
            BugName => (Bug, true),
            NoneName => (None, true),
            _ => (None, false),
        };
        return ok;
    }

    /// <summary>What a name outside the three is refused with.</summary>
    public static string Unknown(string name) => $"\"{name}\" is not a category - {FeatureName}, {BugName} or {NoneName}";

    /// <summary>
    /// The category a ticket is filed with: the one named, else
    /// <see cref="Bug"/> for a bug-type ticket, else its parent's, else
    /// <see cref="None"/>. Asked at filing only: a later retype or reparent
    /// changes nothing.
    /// </summary>
    /// <param name="named">The category the filing named, or null where it named none.</param>
    /// <param name="type">The type the ticket is filed as.</param>
    /// <param name="parents">The parent's category, or null where there is no parent.</param>
    public static int AtFiling(int? named, string type, int? parents) =>
        named ?? (type == "bug" ? Bug : parents ?? None);
}

/// <summary>
/// The four reasons the board can give for leaving an issue's description whole,
/// see <see cref="EfHatchIssue.LeftWholeReason"/>. Words only: nothing else is
/// stored, and the sentences that say them live where they are shown.
/// </summary>
public static class LeftWholeReasons
{
    /// <summary>
    /// A name in the history that is no person's and no key's today, or
    /// <see cref="UnattributedName"/>.
    /// </summary>
    public const string UnknownWriter = "unknown_writer";
    /// <summary>A name in the history that is both a person's and a key's.</summary>
    public const string SharedName = "shared_name";
    /// <summary>A person edited the description after a session rewrote it.</summary>
    public const string PersonAfterSession = "person_after_session";
    /// <summary>The history does not join up.</summary>
    public const string BrokenHistory = "broken_history";

    /// <summary>
    /// The name a history records for a caller Hatch could not identify. It is
    /// nobody's as a writer whoever holds it today, so the sentence beside
    /// <see cref="UnknownWriter"/> says what it is rather than who does not
    /// hold it.
    /// </summary>
    public const string UnattributedName = "operator";

    /// <summary>True for exactly the four words.</summary>
    public static bool IsReason(string? value) =>
        value is UnknownWriter or SharedName or PersonAfterSession or BrokenHistory;
}

/// <summary>
/// The four settings a person's human-work override can hold on an issue -
/// see <see cref="EfHatchIssue.HumanWork"/>. Shared between the DTOs and
/// <see cref="IssueHumanWorkController"/> so the two never drift.
/// </summary>
/// <remarks>
/// <c>"local"</c> is stored as human work plus a mark
/// (<see cref="EfHatchIssue.HumanWorkLocal"/>), so every reader that asks only
/// "is it human work" is right about it without a change.
/// </remarks>
public static class HumanWorkValues
{
    public const string Human = "human";
    public const string Agent = "agent";
    public const string Inherit = "inherit";
    public const string Local = "local";

    /// <summary>
    /// The value's name, for the wire - see <see cref="TryParse(string?, out bool?, out bool)"/>
    /// for the reverse. <paramref name="local"/> is the mark and counts only beside <see langword="true"/>.
    /// </summary>
    public static string Name(bool? value, bool local = false) => value switch
    {
        true => local ? Local : Human,
        false => Agent,
        null => Inherit,
    };

    /// <summary>
    /// The name's value, or <see langword="false"/> for anything that is not one of the four.
    /// <c>"local"</c> reads as <see langword="true"/> here, as human work: for a reader
    /// that does not care which of the two it was.
    /// </summary>
    public static bool TryParse(string? name, out bool? value) => TryParse(name, out value, out _);

    /// <summary>
    /// As <see cref="TryParse(string?, out bool?)"/>, and says whether the name was
    /// <c>"local"</c> - for a writer, which stores the mark beside the value.
    /// </summary>
    public static bool TryParse(string? name, out bool? value, out bool local)
    {
        local = name == Local;
        (value, var ok) = name switch
        {
            Human or Local => (true, true),
            Agent => (false, true),
            Inherit => ((bool?)null, true),
            _ => (null, false),
        };
        return ok;
    }
}

/// <summary>
/// Still here. The token is the whole authorization; the line is optional and
/// cosmetic.
/// </summary>
/// <param name="Chatter">
/// What the holder is doing right now. Absent leaves whatever the claim was
/// carrying alone, and <c>""</c> clears it. Trimmed to its first line and
/// truncated rather than refused - a lease is not worth losing to a wide
/// terminal.
/// </param>
/// <param name="PlaybookId">
/// Absent leaves the claim's playbook and quiet window alone; a value
/// overwrites both, from the row it names - a table row, or a repo-sourced
/// file row by its (negative) id. There is no third state to clear them back
/// to null from a heartbeat.
/// </param>
/// <param name="Usage">
/// Same meaning as <see cref="RunnerHeartbeatRequest.Usage"/>; absent or empty
/// leaves the runner's row alone.
/// </param>
/// <param name="UsageReadAt">
/// Same meaning as <see cref="RunnerHeartbeatRequest.UsageReadAt"/>; absent
/// leaves the runner's row alone.
/// </param>
/// <param name="UsageSource">
/// Same meaning as <see cref="RunnerHeartbeatRequest.UsageSource"/>, including
/// the pairing with <paramref name="UsageProbeOff"/>.
/// </param>
/// <param name="UsageProbeOff">
/// Same meaning as <see cref="RunnerHeartbeatRequest.UsageProbeOff"/>.
/// </param>
public record ClaimHeartbeatRequest(
    Guid Token,
    string? Chatter,
    int? PlaybookId = null,
    IReadOnlyList<RunnerUsageWindowDto>? Usage = null,
    DateTimeOffset? UsageReadAt = null,
    string? UsageSource = null,
    string? UsageProbeOff = null);

/// <summary>
/// A todo to add to a list. Only the title is needed.
/// </summary>
/// <param name="Title">What is to be done. Required.</param>
/// <param name="Description">More about it, in the person's own words. Optional.</param>
/// <param name="DueAt">When it is due, a date or a date and time as an issue's is. Optional.</param>
/// <param name="Assignee">
/// Who it is given to, in the shape <c>PUT /api/issues/{key}/assignee</c> takes:
/// <c>{ "kind": "person", "id": "..." }</c>. Optional, and always a member of the list.
/// </param>
/// <param name="AskedBy">Who asked for it. Optional.</param>
/// <param name="Source">Where the ask came from. Optional.</param>
/// <param name="FiledFromKey">
/// The board issue the todo is pulled in from. Optional, and made at birth: a todo's own edit refuses it. It must name
/// an issue on a board the caller can see, never a todo. The todo is then the caller's when no assignee is sent and
/// the caller is a person, and it writes nothing on the issue.
/// </param>
/// <param name="NeedsTicket">Whether it needs a ticket. Optional; absent is false.</param>
/// <param name="SplitFromKey">
/// The open todo of this list that this one is split from. Optional, and made at birth: a todo's own edit refuses
/// it. The second takes the first's asker, source, due date and holder, so a request naming it sends only a
/// title - <paramref name="Description"/>, <paramref name="DueAt"/>, <paramref name="Assignee"/>,
/// <paramref name="AskedBy"/>, <paramref name="Source"/>, <paramref name="NeedsTicket"/> and
/// <paramref name="FiledFromKey"/> are each refused beside it. A person only - a key is refused.
/// </param>
public record TodoCreateRequest(
    string? Title, string? Description, string? DueAt, AssigneeRequest? Assignee,
    AskedByRequest? AskedBy = null, SourceRequest? Source = null, string? FiledFromKey = null, bool? NeedsTicket = null,
    string? SplitFromKey = null);

/// <summary>
/// Who asked for a todo. Sent with nothing in it - <c>{}</c>, or both members
/// absent or blank - it clears what the todo holds.
/// </summary>
/// <param name="Name">The name, kept as written. Absent beside a <paramref name="PersonId"/>, it is that person's name at the time.</param>
/// <param name="PersonId">A person who has a Hatch login, or null. They need not be on the list, and naming them shows them nothing.</param>
public record AskedByRequest(string? Name = null, Guid? PersonId = null);

/// <summary>
/// Where a todo's ask came from. Sent with nothing in it - <c>{}</c>, or every
/// member absent or blank - it clears what the todo holds.
/// </summary>
/// <param name="Kind"><c>meeting</c>, <c>slack</c>, <c>email</c> or <c>other</c>. Required beside a quote, a link or a name.</param>
/// <param name="Quote">What was said, as plain text. Optional.</param>
/// <param name="Link">An <c>http</c> or <c>https</c> address to go back to. Optional.</param>
/// <param name="Name">The meeting, channel or thread it came from, as plain text, at most 200 characters. Optional.</param>
public record SourceRequest(string? Kind = null, string? Quote = null, string? Link = null, string? Name = null);

/// <summary>Who asked for a todo. <paramref name="PersonId"/> is null where none was picked, or the one picked has since been deleted.</summary>
public record AskedByDto(string Name, Guid? PersonId);

/// <summary>
/// A name a list has heard: someone a todo was asked for by. <paramref name="LastHeardAt"/> is the newest
/// todo that name asked for and <paramref name="Count"/> how many; both are null and 0 for a member who has
/// asked for nothing. <paramref name="PersonId"/> is the login behind the name, or null where there is none.
/// </summary>
public record HeardNameDto(string Name, Guid? PersonId, DateTimeOffset? LastHeardAt, int Count);

/// <summary>
/// What came in and what went out of one list over a period, the time its todos had in it, and the tickets its
/// todos sent to engineering. A todo comes in when it is made, and goes out once, if it is closed at the period's
/// end. A ticket is the list's while a todo of the list has a standing link to it: it was filed from the todo,
/// the todo waits on it, or the todo was made from it. Counts go by when a thing happened; titles and names are
/// as they stand now.
/// </summary>
/// <param name="From">The first instant of the period, in UTC and cut to the second.</param>
/// <param name="To">The first instant past the period, likewise.</param>
/// <param name="OffsetMinutes">The reader's minutes east of UTC, which decided every day below.</param>
/// <param name="ReadAt">The server's clock when it read. Nothing after it is counted.</param>
/// <param name="Totals">The period's counts.</param>
/// <param name="Days">One row for each day the period touches, oldest first, empty and future days included.</param>
/// <param name="AskedBy">One row for each name with something counted, most came in first.</param>
/// <param name="Sources">Where the todos that came in were asked from.</param>
/// <param name="WentOut">Every todo that went out, oldest exit first.</param>
/// <param name="OldestOpen">The five todos still open at the end that were made longest ago.</param>
/// <param name="Time">The time everybody kept on the list's todos inside the period.</param>
/// <param name="Sent">The tickets first sent in the period: filed from a todo or waited on by one.</param>
/// <param name="Shipped">The list's tickets that entered a done column in the period and still stand in one.</param>
/// <param name="Shelved">How many of the list's tickets moved to a deferred column in the period and still stand in one.</param>
/// <param name="CameBack">How many todos were sent back to the inbox in the period because a ticket landed or was shelved.</param>
/// <param name="AskedAgain">How many todos were asked for again in the period, each once, whatever state it is in.</param>
/// <param name="RepeatAsks">How many repeat asks the period had in all.</param>
/// <param name="LeftOut">What the todos marked left out of the report did in the period. The same whoever the read is written for; the client's read holds none of these todos in any other field.</param>
public record ListReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int OffsetMinutes,
    DateTimeOffset ReadAt,
    ListReportTotalsDto Totals,
    IReadOnlyList<ListReportDayDto> Days,
    IReadOnlyList<ListReportAskerDto> AskedBy,
    ListReportSourcesDto Sources,
    IReadOnlyList<ListReportExitDto> WentOut,
    IReadOnlyList<ListReportOpenDto> OldestOpen,
    ListReportTimeDto Time,
    IReadOnlyList<ListReportSentDto> Sent,
    IReadOnlyList<ListReportTicketDto> Shipped,
    int Shelved,
    int CameBack,
    int AskedAgain,
    int RepeatAsks,
    ListReportLeftOutDto LeftOut);

/// <summary>What the todos marked left out of the report did in its period.</summary>
/// <param name="Todos">How many of them came in, went out or had time in the period, each counted once.</param>
/// <param name="CountedSeconds">The time they had inside the period, in whole seconds.</param>
public record ListReportLeftOutDto(int Todos, long CountedSeconds);

/// <summary>A report's counts over its whole period.</summary>
/// <param name="CameIn">Todos made in the period.</param>
/// <param name="Done">Todos that went out as done.</param>
/// <param name="Dropped">Todos that went out as dropped.</param>
/// <param name="OpenAtStart">Todos made before the period and not closed when it began.</param>
/// <param name="OpenAtEnd">Todos not closed when it ended.</param>
/// <param name="MedianSecondsToDone">The median time from made to done, over the todos done in the period; null where none was.</param>
public record ListReportTotalsDto(int CameIn, int Done, int Dropped, int OpenAtStart, int OpenAtEnd, long? MedianSecondsToDone);

/// <summary>One of the reader's days: how many todos came in, were done and were dropped.</summary>
public record ListReportDayDto(DateOnly Day, int CameIn, int Done, int Dropped);

/// <summary>
/// What one name asked for. <paramref name="Name"/> is null on the row for the todos nobody is named on;
/// <paramref name="PersonId"/> is the login behind the name, or null where there is none.
/// </summary>
public record ListReportAskerDto(string? Name, Guid? PersonId, int CameIn, int Done, int Dropped);

/// <summary>How many of the todos that came in were asked from each kind of place, <paramref name="None"/> being those that say none.</summary>
public record ListReportSourcesDto(int Meeting, int Slack, int Email, int Other, int None);

/// <summary>A todo that went out of the list. <paramref name="State"/> is <c>done</c> or <c>dropped</c> and <paramref name="At"/> when it was closed.</summary>
public record ListReportExitDto(string Key, string Title, AskedByDto? AskedBy, string State, DateTimeOffset At);

/// <summary>
/// A todo still open at the end of a report's period. <paramref name="TimesAsked"/> is one, plus every repeat
/// ask up to the period's end, earlier periods included.
/// </summary>
public record ListReportOpenDto(string Key, string Title, AskedByDto? AskedBy, DateTimeOffset MadeAt, int TimesAsked);

/// <summary>The time a list's todos had inside a report's period, in whole seconds that counted.</summary>
/// <param name="CountedSeconds">Everybody's time added up: two people on one todo both count.</param>
/// <param name="People">One row for each person who kept time in the period, the most first, then by name.</param>
/// <param name="Todos">One row for each todo that had time in the period, the most first, then by number.</param>
public record ListReportTimeDto(
    long CountedSeconds, IReadOnlyList<TodoTimePersonDto> People, IReadOnlyList<ListReportTimeTodoDto> Todos);

/// <summary>The time one todo had inside a report's period, everybody's together.</summary>
public record ListReportTimeTodoDto(string Key, string Title, AskedByDto? AskedBy, long CountedSeconds);

/// <summary>
/// A ticket of a list's. <paramref name="Key"/>, <paramref name="Title"/> and <paramref name="Type"/> are all
/// empty for a ticket the reader may not see; <paramref name="TodoKeys"/>, the list's todos linked to it, is not.
/// </summary>
public record ListReportTicketDto(string Key, string Title, string Type, IReadOnlyList<string> TodoKeys);

/// <summary>
/// A ticket first sent in a report's period, blank as a <see cref="ListReportTicketDto"/> is.
/// <paramref name="Landed"/> says whether it had shipped by the period's end; a shelved ticket has not.
/// </summary>
public record ListReportSentDto(string Key, string Title, string Type, IReadOnlyList<string> TodoKeys, bool Landed);

/// <summary>Where a todo's ask came from - see <see cref="SourceRequest"/>.</summary>
public record SourceDto(string Kind, string? Quote, string? Link, string? Name = null);

/// <summary>
/// One open todo the caller has, as <c>GET /api/todos/mine</c> answers it: what a session needs to start. <paramref name="ListKey"/>
/// and <paramref name="ListName"/> name the list it is in; <paramref name="AskedBy"/>, <paramref name="Source"/> and
/// <paramref name="Given"/> are the card's own, and <paramref name="DueAt"/> is the todo's due date as the card writes it.
/// <paramref name="Description"/> is the todo's notes, an empty string where it has none.
/// </summary>
public record MineTodoDto(
    string Key, string Title, string ListKey, string ListName, AskedByDto? AskedBy, SourceDto? Source, string? DueAt, GivenDto? Given,
    string Description = "");

/// <summary>
/// <c>GET /api/todos/mine</c>'s whole answer: the open todos the caller has, and whether the caller - a key - reaches
/// any list at all. <paramref name="ReachesAnyList"/> is what tells "reaches no list" apart from "reaches a list with
/// nothing open in it", which an empty <paramref name="Todos"/> alone cannot; it is always true for a person, who is
/// never let into a list and so always has the run of every one they are a member of.
/// </summary>
public record MineTodosDto(IReadOnlyList<MineTodoDto> Todos, bool ReachesAnyList);

/// <summary>
/// Setting a todo's state: <c>open</c>, <c>done</c> or <c>dropped</c>. The server picks the column.
/// <paramref name="AfterKey"/> and <paramref name="BeforeKey"/> name the neighbours a reopened todo is put
/// back between - what an undo sends; a closed todo always goes to the bottom of its column.
/// </summary>
public record TodoStateRequest(string? State, string? AfterKey = null, string? BeforeKey = null);

/// <summary>
/// Places an open todo in its list's rank, between two neighbours. Either key may be left out: with neither the
/// todo goes to the bottom, with only <paramref name="AfterKey"/> just after it, with only <paramref name="BeforeKey"/> just before it.
/// </summary>
public record TodoPlaceRequest(string? AfterKey = null, string? BeforeKey = null);

/// <summary>
/// A list's open todos as <c>GET /api/lists/{key}/todos</c> answers them: <paramref name="Inbox"/> holds the ones not yet
/// placed, newest first, and <paramref name="Ranked"/> the rest in rank order. For a closed state the inbox is empty. <paramref name="TodayAfterKey"/> is the todo the caller's
/// today line sits under, or null where it is at the top; each ranked card says whether it is <c>today</c> for the caller.
/// </summary>
public record TodoListDto(IReadOnlyList<IssueCardDto> Inbox, IReadOnlyList<IssueCardDto> Ranked, string? TodayAfterKey = null);

/// <summary>
/// Puts the caller's today line in a list's rank, just under the todo <paramref name="AfterKey"/> names. Left empty it
/// goes to the top, which means nothing is today. The todo must be an open one of the list that has been placed.
/// </summary>
public record TodoTodayRequest(string? AfterKey = null);

/// <summary>Where the caller's today line stands: under <paramref name="TodayAfterKey"/>, or at the top where that is null.</summary>
public record TodoTodayDto(string? TodayAfterKey);

/// <summary>
/// A board ticket a todo names, as <c>GET /lists/{key}/full</c> answers each entry of
/// <see cref="TodoFullDto.Tickets"/>. A todo names a ticket it was filed from, a ticket filed from it, or a
/// ticket it waits on; <paramref name="Waits"/> is true where it waits on it. <paramref name="Linked"/> is true
/// where the todo was filed from the ticket or the ticket was filed from the todo, and false where the wait is the
/// only link, so a reader can keep the ticket after the wait ends. A ticket both waited on and filed from reads
/// both true, once. A wait on a ticket of a board the caller cannot see reads <c>Linked</c> false. <paramref name="Landed"/> is true
/// where the ticket stands in a terminal or a deferred column. Where the todo waits on a ticket of a board the
/// caller cannot see, <paramref name="Key"/>, <paramref name="Title"/> and <paramref name="Column"/> are empty
/// and the other two still say what is true.
///
/// <para><paramref name="Places"/> is how many columns the board draws (every column that is not deferred) and
/// <paramref name="Place"/> is the 1-based position of the ticket's column among them, so a reader can draw how far
/// the ticket has come. A terminal column reports <c>Place == Places</c>. A deferred column reports
/// <c>Place == 0</c> with <paramref name="Places"/> still set, which a reader takes as shelved. A ticket the caller
/// cannot see reports <c>0</c> and <c>0</c>, so there is nothing to draw.</para>
/// </summary>
public record TodoTicketDto(string Key, string Title, string Column, bool Landed, bool Waits, int Place = 0, int Places = 0, bool Linked = false);

/// <summary>
/// One todo, every field it has, as <c>GET /lists/{key}/full</c> answers each entry of
/// <see cref="ListFullDto.Open"/> and <see cref="ListFullDto.Closed"/> - unlike the card
/// <see cref="IssueCardDto"/> is. <paramref name="InInbox"/> says whether it is still in the
/// list's inbox; for a closed todo it is always false. <paramref name="ClosedAt"/> is null for
/// a dropped todo, as it is everywhere else: dropping is not a terminal column. <paramref name="Description"/> is the
/// todo's notes, an empty string where it has none; the specification is not part of a whole list.
/// </summary>
public record TodoFullDto(
    string Key, string Title, string State, bool InInbox, AskedByDto? AskedBy, SourceDto? Source,
    string? DueAt, AssigneeDto? Assignee, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt,
    IReadOnlyList<TodoTicketDto> Tickets, IReadOnlyList<CommentDto> Comments, IReadOnlyList<IssueEventDto> Events,
    long CountedSeconds, IReadOnlyList<TodoTimePersonDto> CountedByPerson, GivenDto? Given = null, bool NeedsTicket = false,
    string Description = "", bool LeftOutOfReport = false);

/// <summary>
/// Hands a todo to another member of its list, with an optional note - <c>POST /api/todos/{key}/handoff</c>.
/// <paramref name="To"/> is a person on the list, never the caller and never a key. The note, where
/// there is one, is added as a plain comment. Where the todo is already <paramref name="To"/>'s, only
/// the note is written.
/// </summary>
public record TodoHandoffRequest(AssigneeRequest? To, string? Note);

/// <summary>
/// One person's share of a todo's time, in whole seconds that counted. <paramref name="Name"/> is null where the person is gone.
/// </summary>
public record TodoTimePersonDto(Guid PersonId, string? Name, long CountedSeconds);

/// <summary>
/// One stretch of a person's time on a todo. <paramref name="RanSeconds"/> is how long the clock ran and
/// <paramref name="CountedSeconds"/> how much of it counted, never more. <paramref name="Name"/> is null where the person is gone.
/// </summary>
public record TodoTimeStretchDto(Guid PersonId, string? Name, DateTimeOffset StartedAt, long RanSeconds, long CountedSeconds);

/// <summary>
/// A todo's time, as <c>GET /issues/{key}/time</c> answers it: the counted seconds in all, the counted seconds for each person - the
/// most first, then by name - and every stretch, newest first.
/// </summary>
public record TodoTimeDto(long CountedSeconds, IReadOnlyList<TodoTimePersonDto> People, IReadOnlyList<TodoTimeStretchDto> Stretches);

/// <summary>
/// A whole list, as <c>GET /lists/{key}/full</c> answers it: its name and key, its members, the
/// caller's own today line, every open todo in rank order and every todo closed in the last 28
/// days, done or dropped, and the names of everyone who has asked for a todo in the list.
/// <paramref name="Mark"/> is the value the response also sends as its <c>ETag</c>; a caller that
/// sends it back as <c>If-None-Match</c> and finds it unchanged is answered <c>304</c> with no
/// body. <paramref name="AsOf"/> is when the server made the read.
/// </summary>
public record ListFullDto(
    string Key, string Name, IReadOnlyList<ProjectMemberDto> Members, string? TodayAfterKey,
    IReadOnlyList<TodoFullDto> Open, IReadOnlyList<TodoFullDto> Closed, IReadOnlyList<string> AskedByNames,
    string Mark, DateTimeOffset AsOf);

/// <summary>
/// A queue of changes, as <c>POST /api/todos/changes</c> takes it: every change a phone is holding, in the order they were
/// made. Each is a raw JSON object - <c>{ id, kind, ...fields }</c> - so that a new kind adds fields without the request
/// changing shape. At most 500.
/// </summary>
public record TodoChangesRequest(IReadOnlyList<JsonElement>? Changes);

/// <summary>
/// What became of one change. <paramref name="Outcome"/> is <c>written</c>, <c>already_written</c>, <c>clash</c> or <c>refused</c>. A written
/// change carries the <paramref name="Key"/> of the todo it was about - the list's for a today line, and the new todo's for a
/// make. <c>already_written</c> is the answer to a change the same sender has sent before under the same id: nothing is written
/// again, and the key is the one the first answer carried. A client treats it as it treats <c>written</c>. A <c>clash</c> is a change some of whose fields were held back: it carries the <paramref name="Key"/> and
/// the <paramref name="Held"/> fields, and the rest of its fields were written. A refused change
/// carries a <paramref name="Reason"/>, a sentence, and has left nothing behind, so sent again it is judged again.
/// </summary>
public record TodoChangeResult(
    Guid Id,
    string Outcome,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Key = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HeldField>? Held = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? KeptSeconds = null);

/// <summary>
/// One field of a todo that a change did not write, because it no longer held what the sender last saw. <paramref name="Field"/> is
/// <c>title</c>, <c>description</c>, <c>specification</c>, <c>dueAt</c>, <c>askedBy</c>, <c>source</c> or <c>state</c>.
/// <paramref name="Sent"/> is the value the change would have written and <paramref name="Now"/> the value the field holds; each stays
/// in the answer when it is null, since null says the field holds nothing. <paramref name="By"/> and <paramref name="At"/> say who made
/// the change that put <paramref name="Now"/> there, and when it happened.
/// </summary>
public record HeldField(string Field, System.Text.Json.JsonElement? Sent, System.Text.Json.JsonElement? Now, string? By, DateTimeOffset? At);

/// <summary>One <see cref="TodoChangeResult"/> for each change sent, in the order sent.</summary>
public record TodoChangesAnswer(IReadOnlyList<TodoChangeResult> Results);

/// <summary>
/// A new issue. It lands in the leftmost status and at the bottom of that
/// column - the server decides both, so no client has to know what "the inbox"
/// is called this week.
/// </summary>
/// <param name="OnePr">
/// A story's one-PR setting from birth - <c>on</c>, <c>off</c> or
/// <c>inherit</c>, the names <c>PUT .../one-pr</c> takes. Absent (or null)
/// leaves it as it is for any story, which is inheriting the project's
/// default. Refused on anything but a story, <c>inherit</c> included.
/// </param>
/// <param name="Priority">
/// The priority the issue is born at - one of the six names <c>PUT
/// .../priority</c> takes. Absent (or null) is <c>normal</c>. A person's call:
/// a key that names it, even as <c>normal</c>, is refused before anything
/// else is read.
/// </param>
/// <param name="PreApproval">
/// The pre-approval level the issue is born at - <c>none</c>, <c>express</c> or
/// <c>preapproved</c>, the names <c>PUT .../pre-approval</c> takes. Absent (or
/// null) is <c>none</c>. A person's call, gated the way setting it later is: an
/// owner or approver for <c>preapproved</c>, and whoever may move work into
/// the send-back column for <c>express</c>. Either way it is born in the one
/// save, with no second event.
/// </param>
/// <param name="FiledFromKey">
/// The issue whose session is filing this one - provenance only, in any
/// project. Absent (or null or blank) is filed from nothing. Refused with a
/// sentence when it names no issue. Born in the one save, with no
/// <c>filed_from_changed</c> event.
/// </param>
/// <param name="LocalModel">
/// The local-model level the issue is born at - <c>none</c>, <c>prefer</c> or
/// <c>require</c>, the names <c>PUT .../local-model</c> takes. Absent (or null)
/// is <c>none</c>. A person's call: a key that names it is refused. Born in
/// the one save, with no second event.
/// </param>
/// <param name="TitleLevel">
/// The title level the issue is born at - <c>rewrite</c>, <c>tidy</c> or
/// <c>locked</c>, the names <c>PUT .../title-level</c> takes. Absent (or null)
/// is <c>tidy</c>. A person's call: a key that names it, even as <c>tidy</c>,
/// is refused before anything else is read. Any person who may file the issue
/// may name any of the three; there is no approver question. Born in the one
/// save, with no <c>title_level_changed</c> event.
/// </param>
/// <param name="Design">
/// Whether the issue is born marked for design - see <see cref="EfHatchIssue.Design"/>.
/// Absent (or null) is not marked. A person's call: a key that names it, even
/// as <c>false</c>, is refused before anything else is read. Unlike the two
/// levels above, a mark born <c>true</c> writes one <c>design_changed</c> event
/// in the same save as <c>created</c>.
/// </param>
/// <param name="Specification">
/// The issue's Specification, born with it. Absent (or null) is none. A key's
/// text is always its Specification, so a key may send this or
/// <paramref name="Description"/> but not both: the one text it sends is stored
/// as the Specification and the description is left empty. A person's two
/// texts go into their own fields as sent.
/// </param>
/// <param name="StatusId">
/// The column the issue is born in. Absent (or null) is the leftmost column,
/// or a program's agent-files column, exactly as before. Named, it goes
/// through the gates a move into that column meets: a deferred or terminal
/// column is a 400, a protected one is a 403 (never a key, and a person only
/// as an owner or approver), and a full WIP section is a 409 with the
/// <c>WipRefusalDto</c> body.
/// </param>
/// <param name="HumanWork">
/// Who works the issue - <c>human</c>, <c>local</c>, <c>agent</c> or <c>inherit</c>, the
/// names <c>PUT .../human-work</c> takes (<see cref="HumanWorkValues"/>). Absent
/// (or null) is <c>inherit</c>. A key may send <c>human</c> and nothing else, so a
/// breakdown can file a story only a person can do; any other name from a key is
/// refused before anything else is read. Born in the one
/// save, with no <c>human_work_changed</c> event.
/// </param>
/// <param name="PlanningModel">
/// The issue's planning pick, a model tier - haiku, sonnet or opus. Absent (or
/// null) is no pick. The four pick fields follow the picks route's rule: a key
/// may send one only where the project's owner turned that on, and may not send
/// <c>""</c>. Saved with the filing, with a <c>planning_pick_changed</c> or
/// <c>coding_pick_changed</c> event.
/// </param>
/// <param name="PlanningEffort">The planning pick's effort - low, medium, high, xhigh or max - like <paramref name="PlanningModel"/>.</param>
/// <param name="CodingModel">The coding pick's model tier, like <paramref name="PlanningModel"/>.</param>
/// <param name="CodingEffort">The coding pick's effort, like <paramref name="PlanningEffort"/>.</param>
/// <param name="HumanNote">
/// The ticket's note on its human work - see <see cref="HumanNoteDto"/>. Absent (or null) is none. Judged by the
/// limits of <c>PUT .../human-note</c>, a 400 where it is out of them, and born in the one save with no
/// <c>human_note_changed</c> event, as <paramref name="HumanWork"/> is.
/// </param>
/// <param name="Category">
/// The category the ticket is born with - <c>feature</c>, <c>bug</c> or
/// <c>none</c>, see <see cref="Categories"/>. Absent (or null) is <c>bug</c> for
/// a <c>bug</c> type, else the parent's, else <c>none</c>; a named one wins,
/// <c>none</c> included. A person or a key may name it. Any other name, <c>""</c>
/// included, is a 400. Born in the one save with no <c>category_changed</c> event.
/// </param>
public record IssueCreateRequest(
    int ProjectId,
    string? Type,
    string Title,
    string? Description,
    string? ParentKey,
    string? ReadyAt,
    string? DueAt,
    string? OnePr = null,
    string? Priority = null,
    string? PreApproval = null,
    string? FiledFromKey = null,
    string? LocalModel = null,
    string? Specification = null,
    string? TitleLevel = null,
    string? HumanWork = null,
    bool? Design = null,
    int? StatusId = null,
    string? PlanningModel = null,
    string? PlanningEffort = null,
    string? CodingModel = null,
    string? CodingEffort = null,
    HumanNoteDto? HumanNote = null,
    string? Category = null);

/// <summary>
/// An edit. Every field is optional and null means "leave this alone", which
/// leaves one thing that needs saying out loud: an empty
/// <paramref name="ParentKey"/> - <c>""</c> - clears the parent. A JSON body
/// cannot otherwise distinguish "no opinion" from "no parent", and the empty
/// string is unambiguous because no issue key can ever be one.
/// <paramref name="FiledFromKey"/> follows the same rule: <c>""</c> clears the
/// issue it was filed from.
///
/// <paramref name="ReadyAt"/>, <paramref name="DueAt"/> and
/// <paramref name="PullRequestUrl"/> read the empty string the same way, and for
/// the same reason: no date and no URL is written as "".
/// </summary>
/// <param name="PullRequestUrl">
/// An absolute <c>http</c> or <c>https</c> URL, or <c>""</c> to take the issue
/// off the one it holds. Anything else is refused with a sentence - a relative
/// path or a bare <c>github.com/...</c> is a link that would not open, and the
/// whole point of the field is that it opens.
/// </param>
/// <param name="ProjectId">
/// Which project the issue should belong to. No "clear" sentinel - an issue
/// always belongs to some project, so unlike <paramref name="ParentKey"/>
/// there is no empty-string meaning here.
/// </param>
/// <param name="MoveDescendants">
/// <c>null</c> reads as <c>true</c> - moving the whole subtree is the
/// default, and <c>false</c> is the one a caller has to ask for. <c>false</c>
/// leaves the direct children where they are, still under the moved issue, with
/// their own subtrees. Either way the moved issue keeps its own parent unless
/// <paramref name="ParentKey"/> names another or is <c>""</c>.
/// </param>
/// <param name="WipOverride">
/// <c>true</c> to move into a full WIP section anyway - a person's call, and a
/// key sending it is refused with <c>403</c>, whatever the load. Bulk never
/// sets it.
/// </param>
/// <param name="Specification">
/// The issue's second text. Null leaves it alone, <c>""</c> or white space
/// alone clears it. A change writes one <c>respecified</c> event; sending the
/// text it already holds writes none. The description is never touched, and
/// neither a key nor a person is refused. At most
/// <see cref="EfHatchIssue.MaxSpecificationLength"/> characters.
/// </param>
/// <param name="OpenedWaitingPullRequest">
/// True when this patch's <paramref name="PullRequestUrl"/> is the one the
/// calling runner itself just opened from the issue's own waiting pull
/// request text - never a person's <c>hatch pr</c>, and never a bulk edit,
/// which leaves it absent. Records nothing unless the issue in fact had a
/// waiting pull request at the moment this patch lands. See
/// <see cref="TrainActKinds.OpenedPullRequest"/>.
/// </param>
/// <param name="AskedBy">
/// Who asked for a todo. Null leaves it alone, and one with nothing in it clears
/// it. Refused for an issue that is not a todo.
/// </param>
/// <param name="Source">
/// Where a todo's ask came from, read the same way as <paramref name="AskedBy"/>.
/// </param>
/// <param name="NeedsTicket">
/// Whether a todo needs a ticket. Null leaves it alone; true or false sets it.
/// Refused for an issue that is not a todo.
/// </param>
/// <param name="LeftOutOfReport">
/// Whether a todo is left out of the client's report. Null leaves it alone; true or false sets it.
/// Refused for an issue that is not a todo.
/// </param>
/// <param name="Category">
/// The ticket's category - <c>feature</c>, <c>bug</c> or <c>none</c>, see
/// <see cref="Categories"/>. Null leaves it alone; any other name, <c>""</c>
/// included, is refused. A person or a key may set it. A change writes one
/// <c>category_changed</c> event. Refused for a todo.
/// </param>
public record IssuePatchRequest(
    string? Title,
    string? Description,
    string? Type,
    int? StatusId,
    string? ParentKey,
    string? ReadyAt,
    string? DueAt,
    string? PullRequestUrl,
    int? ProjectId,
    bool? MoveDescendants,
    bool WipOverride = false,
    string? FiledFromKey = null,
    string? Specification = null,
    bool? OpenedWaitingPullRequest = null,
    AskedByRequest? AskedBy = null,
    SourceRequest? Source = null,
    bool? NeedsTicket = null,
    bool? LeftOutOfReport = null,
    string? Category = null);

/// <summary>
/// A drop on the board: which column, and which cards it landed between. The
/// client names neighbours and never a rank - the server owns the number
/// (docs/hatch.md, "Rank computation"), which is what keeps every client
/// dumb, Claude included.
/// </summary>
/// <param name="AfterKey">The card immediately above the drop, or null at the top of the column.</param>
/// <param name="BeforeKey">The card immediately below it, or null at the bottom.</param>
/// <param name="FromStatusId">
/// The column the caller believes the card is in. A card that has left that
/// column is refused rather than moved - which is how an undo can never
/// overrule a move somebody made since. Null asks nothing of where it is now.
/// </param>
/// <param name="WipOverride">
/// <c>true</c> to move into a full WIP section anyway - a person's call, and a
/// key sending it is refused with <c>403</c>, whatever the load.
/// </param>
public record IssueMoveRequest(
    int StatusId, string? AfterKey, string? BeforeKey, int? FromStatusId = null, bool WipOverride = false);

// ---- Searching and editing in bulk ----

/// <summary>
/// What a bulk edit acted on, and what it refused. Never an exception and never
/// a partial-looking success: an issue whose edit could not be applied is named
/// here with the sentence saying why, and nothing about it was written.
/// </summary>
/// <param name="Changed">The keys that actually moved. An issue already holding every named value is not one of them.</param>
/// <param name="Unchanged">Keys that matched the request but had nothing to change - re-applying a bulk edit is not an edit.</param>
/// <param name="Failures">Keys the edit was refused for, each with its reason.</param>
/// <param name="Rekeyed">
/// The <c>{from, to}</c> pair for every issue a project move actually moved -
/// the named issue and, when the move carried descendants, every one of
/// those too, named in the request or not. Empty when no project was named.
/// </param>
public record IssueBulkResultDto(
    IReadOnlyList<string> Changed,
    IReadOnlyList<string> Unchanged,
    IReadOnlyList<IssueBulkFailureDto> Failures,
    IReadOnlyList<IssueBulkRekeyedDto> Rekeyed);

public record IssueBulkFailureDto(string Key, string Reason);

public record IssueBulkRekeyedDto(string From, string To);

/// <summary>
/// The <c>409</c> body a move or a patch is refused with when the WIP section
/// is full - <c>{ error, load, limit }</c>, following <c>AuthErrorDto</c>'s
/// <c>{ error }</c> shape (<c>src/Hatch.Api/Models/Auth/Dtos.cs</c>) so the
/// browser can ask without parsing prose. <see cref="Load"/> is the load
/// <em>before</em> the move - what a dialog quotes as "5 of 5" - not the load
/// an accepted override would leave.
/// <see cref="Keys"/> is set only where a project's decisions limit holds the
/// move: <see cref="Load"/> and <see cref="Limit"/> are then the decisions the
/// project owes and its limit, and <see cref="Keys"/> the issues whose
/// questions or pull requests are waiting, as many as the sentence names.
/// </summary>
public record WipRefusalDto(string Error, int Load, int Limit, IReadOnlyList<string>? Keys = null);

/// <summary>
/// The <c>409</c> body a fresh <c>loop</c> session beat is refused with when
/// the key already has a live session at the same <c>Where</c> -
/// <c>{ error, lastSeenAt, goneInSeconds }</c>, the <c>{ error }</c> shape
/// <see cref="WipRefusalDto"/> follows, so an older CLI still prints the
/// sentence. <see cref="LastSeenAt"/> is when the held session last beat, and
/// <see cref="GoneInSeconds"/> is at most how long until the server marks it
/// gone (at least 1): a fresh loop waits that long, and is refused for good
/// the moment <see cref="LastSeenAt"/> moves, because then a live loop is
/// beating it.
/// </summary>
public record RunnerSessionRefusalDto(string Error, DateTimeOffset LastSeenAt, int GoneInSeconds);

/// <summary>
/// One edit applied to many issues. The fields are
/// <see cref="IssuePatchRequest"/>'s, minus the three - title, description and
/// pull request URL - that describe a single issue and could only be applied to
/// a hundred of them by mistake.
///
/// Null still means "leave this alone", and the empty string still clears, so
/// "take the due date off all of these" is <c>dueAt: ""</c> and nothing else.
/// </summary>
/// <param name="Keys">
/// The issues to edit, named rather than described. The filter that found them
/// is the client's business: a request that re-ran a query server-side could
/// act on a row that arrived between the operator reading the list and pressing
/// the button, which is the one thing a bulk edit must never do.
/// </param>
/// <param name="ProjectId">
/// Which project the issue should belong to. No "clear" sentinel - an issue
/// always belongs to some project, so unlike <paramref name="ParentKey"/>
/// there is no empty-string meaning here.
/// </param>
/// <param name="MoveDescendants">
/// <c>null</c> reads as <c>true</c> - moving the whole subtree is the
/// default, and <c>false</c> is the one a caller has to ask for. <c>false</c>
/// leaves the direct children where they are, still under the moved issue, with
/// their own subtrees. Either way the moved issue keeps its own parent unless
/// <paramref name="ParentKey"/> names another or is <c>""</c>.
/// </param>
/// <param name="Priority">
/// The priority to set on each issue, by the name <c>PUT /issues/{key}/priority</c>
/// takes: <c>inherit</c>, <c>paused</c>, <c>economy</c>, <c>low</c>, <c>normal</c>,
/// <c>expedited</c> or <c>emergency</c>. <c>inherit</c> takes the issue's own
/// setting off; there is no <c>""</c> clear. A person's call - a key naming it is refused.
/// </param>
/// <param name="PreApproval">
/// The pre-approval level to set, by the name <c>PUT /issues/{key}/pre-approval</c>
/// takes: <c>inherit</c>, <c>none</c>, <c>express</c> or <c>preapproved</c>. Each issue is
/// asked the single route's own gate, so one refused issue does not take the batch with it.
/// A person's call - a key naming it is refused.
/// </param>
/// <param name="HumanWork">
/// The human-work setting, by the name <c>PUT /issues/{key}/human-work</c> takes:
/// <c>inherit</c>, <c>human</c>, <c>local</c> or <c>agent</c>. A person's call - a key naming it is refused.
/// </param>
/// <param name="Category">
/// The category to set on each ticket - <c>feature</c>, <c>bug</c> or
/// <c>none</c>, as <see cref="IssuePatchRequest"/> takes it. A key may send it.
/// A todo named in the request is reported as a failure.
/// </param>
public record IssueBulkEditRequest(
    IReadOnlyList<string> Keys,
    string? Type = null,
    int? StatusId = null,
    string? ParentKey = null,
    string? ReadyAt = null,
    string? DueAt = null,
    int? ProjectId = null,
    bool? MoveDescendants = null,
    string? FiledFromKey = null,
    string? Priority = null,
    string? PreApproval = null,
    string? HumanWork = null,
    string? Category = null);

// ---- Comments and events ----

/// <param name="Kind">
/// <c>""</c> for an ordinary note, <c>"question"</c>, <c>"answer"</c> or
/// <c>"message"</c> - see <see cref="EfHatchComment.Kind"/> for why those are a
/// column.
/// </param>
/// <param name="AnswersId">The question this answers, on the same issue. Null on everything else.</param>
/// <param name="Options">
/// The answers a question offers, or null on one asked in prose. See
/// <see cref="EfHatchComment.Options"/>.
/// </param>
/// <param name="DeliveredAt">
/// When a <c>message</c> was put in front of a session, or null while it has
/// not been - and always null on any other kind.
/// </param>
/// <param name="DeliveredTo">The runner that was holding the issue then, or the caller's name where nothing was.</param>
/// <param name="Level">
/// How far work may go before this question is answered - one of
/// <see cref="QuestionLevels.ByStrictness"/>. Null on anything that is not a question.
/// </param>
/// <param name="AnsweredAfter">
/// Set only on an answer read inside a <see cref="QuestionDto"/>: true where it
/// was given after its issue closed. False on every other comment. Derived at read time.
/// </param>
/// <param name="AuthorKind">
/// <c>"person"</c> or <c>"key"</c> - which kind of caller wrote this. Null on a
/// comment the board wrote in its own voice, and on one written before the
/// column existed. See <see cref="EfHatchComment.AuthorKind"/>.
/// </param>
/// <param name="SentAt">When a person said this draft was sent. Null on everything else, and on a draft nobody has marked.</param>
/// <param name="SentBy">Who said so. Null whenever <paramref name="SentAt"/> is.</param>
/// <param name="AlsoHolds">
/// The keys of the open tickets beneath the one asked on that this question holds, ordered by project key then number. Set
/// only on the answer to asking a question, and null on everything else and on a question with none beneath it. Names only
/// tickets the caller can see.
/// </param>
/// <param name="AskedAgain">
/// Set only on a question that was set aside and asked again elsewhere: where it is asked now. Null on everything else.
/// </param>
public record CommentDto(
    long Id,
    string Author,
    string Body,
    string Kind,
    long? AnswersId,
    IReadOnlyList<QuestionOptionDto>? Options,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt = null,
    string? DeliveredTo = null,
    string? Level = null,
    bool AnsweredAfter = false,
    string? AuthorKind = null,
    DateTimeOffset? SentAt = null,
    string? SentBy = null,
    IReadOnlyList<string>? AlsoHolds = null,
    AskedAgainDto? AskedAgain = null);

/// <summary>Where a question that was set aside is asked now. Such a question is not open, and nothing was decided on it.</summary>
/// <param name="Key">The ticket the newer question is on, or null where the reader may not see it.</param>
public record AskedAgainDto(string? Key);

/// <summary>One dream: a line somebody wanted said, leaning toward a project or loose.</summary>
/// <param name="WovenInto">The keys of the issues that drew on this dream, ordered by project key then issue number. Never null.</param>
/// <param name="RemandedFrom">The keys of the issues this dream was remanded from: the root first, then the rest by project key and issue number. Never null.</param>
public record DreamDto(
    long Id, string Body, string Author, string? Source,
    int? ProjectId, string? ProjectKey, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyList<string> WovenInto,
    IReadOnlyList<string> RemandedFrom);

/// <summary>What it takes to add a dream. <see cref="ProjectId"/> is the lean, and may be left out.</summary>
public record DreamCreateRequest(string Body, string? Source = null, int? ProjectId = null);

/// <summary>
/// What a weave press sends to file the epic it asks for - see
/// <c>DreamWeaveController</c> and <c>DreamWeave</c>.
/// </summary>
/// <param name="ProjectId">The project the epic is born in. Nullable so a missing one is a sentence ("an epic needs a home"), not a bound default.</param>
/// <param name="Mode">One of <c>DreamWeave.Modes</c> - <c>seed</c>, <c>pressing</c>, <c>common</c> or <c>next</c>. Nullable for the same reason as <see cref="ProjectId"/>.</param>
/// <param name="Seed">The free text behind mode <c>seed</c>; required there, and refused on every other mode.</param>
/// <param name="DreamIds">The dreams the person had on screen when they pressed, if any.</param>
public record DreamWeaveRequest(int? ProjectId, string? Mode, string? Seed = null, IReadOnlyList<long>? DreamIds = null);

/// <summary>
/// What a person sends to file a draft ambition - see
/// <c>DreamShapeController</c> and <c>AmbitionShape</c>. At least one of
/// <paramref name="Words"/>, <paramref name="DreamIds"/> and <paramref name="AttachmentIds"/> is needed.
/// </summary>
/// <param name="ProjectId">The project the draft is born in. Nullable so a missing one is a sentence ("an ambition needs a home"), not a bound default.</param>
/// <param name="Words">What the person wrote, quoted into the draft's description. The first line becomes its title.</param>
/// <param name="DreamIds">Dreams the draft is shaped from. They are recorded on the draft, not copied into it.</param>
/// <param name="AttachmentIds">Uploaded files, linked from the draft's description. Each belongs to this project or to none.</param>
public record DreamShapeRequest(int? ProjectId, string? Words = null, IReadOnlyList<long>? DreamIds = null, IReadOnlyList<Guid>? AttachmentIds = null);

/// <summary>A page of dreams, and how many matched before paging.</summary>
public record DreamsPageDto(IReadOnlyList<DreamDto> Dreams, int Total);

/// <summary>
/// An idea put to a project for a yes or a no - see docs/hatch.md, "Pitch".
/// </summary>
/// <param name="SourceKind">One of <c>brainstorm</c>, <c>person</c>, <c>key</c> or <c>outside</c>.</param>
/// <param name="Source">The brainstorm's key for <c>brainstorm</c>, the sender's source name for <c>outside</c>, else the name of who filed it.</param>
/// <param name="State">One of <c>waiting</c>, <c>turned_down</c> or <c>filed</c>.</param>
/// <param name="Asked">How many times the idea has been put; 1 unless a repeat was sent in bulk.</param>
/// <param name="IssueKey">The issue a yes filed; null until then, and where the yes made an area.</param>
/// <param name="Verdicts">The calls made on it, newest first. Null on a list and on the create's <c>201</c>.</param>
/// <param name="CanFile">Whether the caller may make the call. Null on a list and on the create's <c>201</c>.</param>
/// <param name="Agents">How many keys' latest call on the pitch is each of the three; a person's call is never counted. Null only on an older read.</param>
/// <param name="DrewOn">The seeds the pitch was filed as drawing on, by id. Null only on an older read.</param>
/// <param name="DrawnOnBy">The pitches that were filed as drawing on this one, by id. Null only on an older read.</param>
/// <param name="Area">The area a yes made, in a project with a ladder; null otherwise.</param>
/// <param name="HasLadder">Whether the project has a ladder, so a yes makes an area and no epic. Only the single read says.</param>
public record PitchDto(
    long Id, int ProjectId, string ProjectKey, string Title, string Body,
    string SourceKind, string Source, string FiledBy, bool FiledByKey, string State, int Asked,
    string? IssueKey, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyList<PitchVerdictDto>? Verdicts = null, bool? CanFile = null,
    PitchAgentsDto? Agents = null,
    IReadOnlyList<PitchLinkDto>? DrewOn = null, IReadOnlyList<PitchLinkDto>? DrawnOnBy = null,
    PitchAreaDto? Area = null, bool? HasLadder = null);

/// <summary>The area a yes made from a pitch.</summary>
public record PitchAreaDto(long Id, string Name);

/// <summary>The other end of a seed link: a pitch, as much of it as a reader needs to follow it.</summary>
/// <param name="Source">The pitch's source, as on the pitch itself.</param>
/// <param name="State">One of <c>waiting</c>, <c>turned_down</c> or <c>filed</c>.</param>
/// <param name="IssueKey">The issue a yes filed; null until then.</param>
public record PitchLinkDto(long Id, string Title, string Source, string State, string? IssueKey);

/// <summary>How many keys' latest call on a pitch is each of the three.</summary>
public record PitchAgentsDto(int Yes, int YesDesign, int No);

/// <summary>One call made on a pitch.</summary>
/// <param name="Call">One of <c>yes</c>, <c>yes_design</c> or <c>no</c>.</param>
/// <param name="SameAsKey">The issue the call says the pitch repeats, or null.</param>
/// <param name="Started">Whether this is a key's call that started the pitch on the project's agent allowance.</param>
public record PitchVerdictDto(long Id, string Actor, bool ByKey, string Call, string? Reason, DateTimeOffset At, string? SameAsKey = null, bool Started = false);

/// <summary>A page of pitches, and how many matched before paging.</summary>
public record PitchesPageDto(IReadOnlyList<PitchDto> Pitches, int Total);

/// <summary>How many pitches match, per source, most first.</summary>
public record PitchSourcesDto(IReadOnlyList<PitchSourceCountDto> Sources);

/// <summary>How many pitches one source has sent.</summary>
/// <param name="SourceKind">One of the pitch source kinds.</param>
/// <param name="Source">Where an <c>outside</c> pitch came from, or null for every other kind.</param>
/// <param name="Count">How many pitches, always at least one.</param>
public record PitchSourceCountDto(string SourceKind, string? Source, int Count);

/// <summary>
/// What a person or a key sends to file a pitch. The first three are nullable so
/// a missing one is a sentence, not a bound default.
/// </summary>
/// <param name="ProjectId">The project the pitch is put to.</param>
/// <param name="BrainstormKey">The brainstorm in that project the pitch came from, if any.</param>
/// <param name="SeedIds">The seeds the pitch drew on: waiting or decided pitches from outside the same project, at most 20. Each is left as it is.</param>
public record PitchCreateRequest(int? ProjectId, string? Title, string? Body, string? BrainstormKey = null, IReadOnlyList<long>? SeedIds = null);

/// <summary>
/// A batch of pitches sent by a program outside Hatch - see docs/hatch.md,
/// "Pitch". Nullable so a missing field is a sentence, not a bound default.
/// </summary>
/// <param name="Source">The sender's own name for itself, a lowercase slug of at most 40 characters.</param>
public record PitchBatchRequest(int? ProjectId, string? Source, IReadOnlyList<PitchBatchItemRequest>? Pitches);

/// <summary>One idea in a batch.</summary>
/// <param name="Ref">The sender's own id for the idea; a repeat is matched on it when given, else on the title.</param>
/// <param name="Asked">How many times the idea has been put, 1 when omitted.</param>
public record PitchBatchItemRequest(string? Title, string? Body, string? Ref = null, int? Asked = null);

/// <summary>What a batch did with one idea.</summary>
/// <param name="Outcome">One of <c>created</c>, <c>raised</c> or <c>unchanged</c>.</param>
public record PitchBatchItemResultDto(long Id, string Outcome);

/// <summary>What a batch did, one result per idea sent, in the order sent.</summary>
public record PitchBatchResultDto(IReadOnlyList<PitchBatchItemResultDto> Results, int Created, int Raised, int Unchanged);

/// <summary>A call on a pitch - see docs/hatch.md, "Pitch".</summary>
/// <param name="Call">One of <c>yes</c>, <c>yes_design</c> or <c>no</c>; nullable so a missing one is a sentence.</param>
/// <param name="Reason">Why, at most 500 characters; blank is none. With a yes that files an epic, it is the epic's description.</param>
/// <param name="SameAsKey">The key of an issue the pitch repeats, if it does; blank is none.</param>
public record PitchVerdictRequest(string? Call, string? Reason = null, string? SameAsKey = null);

/// <summary>One verdict in a batch: the single route's fields, and the pitch they are for.</summary>
/// <param name="PitchId">The pitch decided; nullable so a missing one is a sentence.</param>
public record PitchVerdictBatchItemRequest(long? PitchId, string? Call, string? Reason = null, string? SameAsKey = null);

/// <summary>Up to 100 verdicts, each on a different pitch.</summary>
public record PitchVerdictBatchRequest(IReadOnlyList<PitchVerdictBatchItemRequest>? Verdicts);

/// <summary>What a batch of verdicts did.</summary>
/// <param name="Pitches">Each pitch as it now stands, in the order sent.</param>
/// <param name="Filed">Verdicts that filed their pitch, as an epic or as an area.</param>
/// <param name="TurnedDown">Verdicts that turned a waiting pitch down.</param>
/// <param name="Recorded">Verdicts written with the pitch neither filed nor turned down.</param>
public record PitchVerdictBatchResultDto(IReadOnlyList<PitchDto> Pitches, int Filed, int TurnedDown, int Recorded);

/// <summary>
/// Mark messages as read, and get back the ones this call marked.
/// </summary>
/// <param name="Ids">
/// Exactly these messages, or null for every unread one on the issue. Ids that
/// are not unread messages on this issue are ignored, not refused.
/// </param>
public record MessageDeliverRequest(IReadOnlyList<long>? Ids = null);

/// <summary>
/// One answer a question offers up front.
///
/// A label and a detail rather than one string, because they are read at
/// different moments: the label is what is scanned down a list and what becomes
/// the answer's own text, and the detail is what is read once, by somebody
/// deciding between two of them.
/// </summary>
/// <param name="Label">
/// The choice, as it will be said. Short enough to press and to read back in a
/// thread six months later - "child-weighted", not a sentence about weighting.
/// </param>
/// <param name="Detail">What taking it means, and what it costs. Optional; a self-evident choice does not need one.</param>
/// <param name="Recommended">
/// The one the asker would take. At most one per question - a recommendation
/// that covers two options is not a recommendation.
/// </param>
/// <param name="NeedsPerson">
/// Whether taking this option needs a person to do something: run a command by
/// hand, make a secret, name the phones, sign in somewhere.
/// </param>
/// <param name="GoesOn">
/// Whether this option goes on without a person. At most one per question,
/// never the recommended one, and only where the recommended one needs a person.
/// </param>
/// <param name="Picture">
/// The id of an image attachment that shows this option, or null. The comment route stores it as a lower-case id,
/// whether it was sent as a bare id or an <c>/api/images/&lt;id&gt;</c> link.
/// </param>
public record QuestionOptionDto(
    string Label,
    string? Detail = null,
    bool Recommended = false,
    bool NeedsPerson = false,
    bool GoesOn = false,
    string? Picture = null)
{
    public const int MaxLabelLength = 120;
    public const int MaxDetailLength = 2_000;

    /// <summary>
    /// Enough to cover a decision and few enough to read without scrolling. A
    /// question with nine answers is two questions.
    /// </summary>
    public const int MaxPerQuestion = 8;
}

/// <summary>
/// A new comment. <paramref name="Kind"/> is omitted by everything that just
/// wants to say something, which is most callers and every caller that predates
/// questions.
/// </summary>
/// <param name="Options">
/// Offered answers, on a question only. Omitted asks in prose, which stays
/// legal - not every decision is a menu.
/// </param>
/// <param name="Level">
/// Never accepted. It exists only so the server can see one and refuse it,
/// since an unknown JSON property is otherwise dropped without a word: a level
/// is set by a person after the question is asked.
/// </param>
/// <param name="AskedBy">
/// Who asked again, on a <c>repeat</c> comment on a todo only. Omitted when nobody is named.
/// </param>
/// <param name="Meeting">
/// The name of the meeting the todo was asked for again in, on a <c>repeat</c> comment only. Trimmed; blank is none.
/// </param>
/// <param name="Undo">
/// How hard the recommendation is to undo, on a question only - one of
/// <see cref="QuestionUndo"/>. Trimmed and lower-cased; blank is nothing said.
/// </param>
/// <param name="Reason">
/// Why the question is a person's, on a question only - one of <see cref="QuestionReasons"/>.
/// Trimmed and lower-cased; blank is none given. Never required.
/// </param>
public record CommentCreateRequest(
    string Body,
    string? Kind = null,
    long? AnswersId = null,
    IReadOnlyList<QuestionOptionDto>? Options = null,
    string? Level = null,
    AskedByRequest? AskedBy = null,
    string? Meeting = null,
    string? Undo = null,
    string? Reason = null);

/// <summary>
/// A question and whatever has been said back to it - what the CLI walks
/// through, what the issue page threads together, and what the board counts.
/// </summary>
/// <param name="IssueKey">
/// Carried on the question rather than looked up, because the house-wide list
/// is read by somebody answering several tickets in a row and a question
/// without its ticket is unanswerable.
/// </param>
/// <param name="Answers">Oldest first. Empty is what "open" means; there is no second flag saying so.</param>
/// <param name="Options">The answers it offers, or null if it was asked in prose.</param>
/// <param name="Obviated">
/// Whether the issue this question is on has reached a terminal or a deferred
/// column - left out of the list a person answers from, kept in the record.
/// Moving the issue back out of a deferred column clears it.
/// </param>
/// <param name="Level">
/// How far work may go on the issue before this is answered - one of
/// <see cref="QuestionLevels.ByStrictness"/>. Never null; <c>hold</c> unless a person said otherwise.
/// </param>
/// <param name="LookBack">
/// Whether the work went ahead on this question and what is left is to keep or overturn it:
/// every answer is a key's, or an open <c>merge</c> question whose issue has reached a terminal
/// column, or one the board settled (<paramref name="SettledAt"/>) at <c>build</c> or <c>merge</c>
/// with nobody answering. Derived at read time; nothing is stored.
/// </param>
/// <param name="AmbitionKey">
/// The key of the ambition above the question's issue, at any depth, or null
/// where none stands above it. Derived at read time; nothing is stored.
/// </param>
/// <param name="Undo">
/// How hard the recommendation is to undo: <c>easy</c>, <c>hard</c>, or null
/// where the asker said nothing. Null is read as never settling on its own.
/// </param>
/// <param name="Reason">
/// Why the question is a person's: one of <see cref="QuestionReasons"/>, or null where the asker
/// gave none.
/// </param>
/// <param name="SettledAt">
/// When the board settled the question, moving it to its project's question-clock level after it
/// waited too long, or null where it never did - see <see cref="EfHatchComment.SettledAt"/>.
/// </param>
/// <param name="SettledOn">
/// The label of the option the board went ahead on, filled only while its settle stands:
/// <paramref name="SettledAt"/> is set and the level is above <c>hold</c>. Null otherwise, and on a
/// question settled before this was recorded, which was settled on the recommendation.
/// </param>
/// <param name="OverturnedAt">
/// When a person overturned the question, or null where nobody has - see
/// <see cref="EfHatchComment.OverturnedAt"/>.
/// </param>
/// <param name="Settle">
/// When and on which option the sweep will settle this question, or why it never will - see
/// <see cref="QuestionSettling.Forecast"/>. Filled only for an unanswered question; null on one
/// already answered.
/// </param>
/// <param name="ParkedSeconds">
/// How long the question's issue was paused since the question was asked, which a wait leaves out.
/// Filled by the Ballot alone; 0 elsewhere.
/// </param>
/// <param name="AskedAgain">
/// Set only on a question that was set aside and asked again elsewhere: where it is asked now. Null on every other.
/// </param>
public record QuestionDto(
    long Id,
    string IssueKey,
    string IssueTitle,
    string Body,
    string AskedBy,
    DateTimeOffset AskedAt,
    IReadOnlyList<QuestionOptionDto>? Options,
    IReadOnlyList<CommentDto> Answers,
    bool Obviated = false,
    string Level = QuestionLevels.HoldName,
    bool LookBack = false,
    string? AmbitionKey = null,
    string? Undo = null,
    DateTimeOffset? SettledAt = null,
    string? SettledOn = null,
    DateTimeOffset? OverturnedAt = null,
    QuestionSettleDto? Settle = null,
    long ParkedSeconds = 0,
    AskedAgainDto? AskedAgain = null,
    string? Reason = null);

/// <summary>
/// When an open question will settle, and on which option, or why it never will - what
/// <see cref="QuestionSettling.Forecast"/> decides and <see cref="Questions.ProjectAsync"/> reads
/// onto <see cref="QuestionDto.Settle"/>. The Ballot (HA-4000) and Slack (HA-4001) read this.
/// </summary>
/// <param name="At">When the sweep will settle it, or null where it never will.</param>
/// <param name="Option">
/// The label of the option it will settle on - the recommendation, or the fallback where that needs
/// a person - or null where it never will.
/// </param>
/// <param name="NeedsPerson">
/// Whether the recommended option needs a person to do something - true whether or not this
/// settles, since a fallback may still carry the work on.
/// </param>
/// <param name="Why">
/// Why it never settles, one of <c>stopped</c>, <c>level-set</c>, <c>no-wait</c>, <c>no-recommendation</c>,
/// <c>needs-person</c> (the recommendation needs a person and there is no fallback), <c>dangerous</c>,
/// <c>no-grade</c> or <c>parked</c> (the clock is stopped while the ticket is parked) - or null where it will.
/// </param>
/// <param name="WhyText">The sentence for <paramref name="Why"/>, or null where it will settle.</param>
/// <param name="StoppedAt">When a person stopped the clock, or null where nobody has.</param>
/// <param name="WaitMinutes">
/// On a settled question: the wait, in minutes, it actually settled on - null on one settled
/// before this column existed, and on an open one.
/// </param>
public record QuestionSettleDto(
    DateTimeOffset? At,
    string? Option,
    bool NeedsPerson,
    string? Why,
    string? WhyText,
    DateTimeOffset? StoppedAt,
    int? WaitMinutes);

/// <summary>Whether to stop a question's clock - see <see cref="EfHatchComment.ClockStoppedAt"/>. What <c>PUT .../clock</c> takes.</summary>
public record QuestionClockRequest(bool Stopped);

/// <summary>
/// What a person decides against the loop on a look-back question - an
/// option's label, or a sentence in prose. What
/// <c>POST /api/issues/{key}/questions/{id}/overturn</c> takes.
/// </summary>
public record QuestionOverturnRequest(string? Answer);

/// <summary>
/// What overturning a look-back question answers with: the question, now
/// answered, and the key of the task filed to bring the work in line - or null for
/// the board's own human-work question, where nothing was built and so no task is filed.
/// </summary>
public record QuestionOverturnDto(QuestionDto Question, string? TaskKey);

/// <summary>
/// The sentence to promote into a principle - an answer's own words, or
/// one given instead. What
/// <c>POST /api/issues/{key}/questions/{id}/promote</c> takes.
/// </summary>
/// <param name="Principle">
/// The sentence, trimmed. Null or empty takes the question's newest answer
/// instead.
/// </param>
public record QuestionPromoteRequest(string? Principle)
{
    /// <summary>Enough for a sentence; a principle longer than this is a paragraph, not a bullet.</summary>
    public const int MaxPrincipleLength = 500;
}

/// <summary>
/// What promoting an answer into a principle answers with: the ambition it
/// landed on, and the sentence as written there.
/// </summary>
public record QuestionPromoteDto(string AmbitionKey, string Principle);

/// <summary>
/// Every waiting question in the house, each under the chain of issues that
/// encloses it - what <c>GET /api/ballot</c> answers.
/// </summary>
/// <param name="Roots">
/// The topmost issue of each chain, oldest waiting question beneath it first.
/// </param>
/// <param name="Questions">
/// The same waiting questions as one list, in the order to answer them: those
/// that are not look-backs first, the one holding the most work at the top, then
/// the parked ones - a split a session made and nobody has seen, or a day to
/// look again that has come - the oldest first, and the look-backs after,
/// oldest first.
/// </param>
public record BallotDto(IReadOnlyList<BallotNodeDto> Roots, IReadOnlyList<BallotQuestionDto> Questions);

/// <summary>One picture a ticket links: an image its Specification or its description shows.</summary>
/// <param name="Id">The image's id, lower-cased: <c>/api/images/{id}</c> serves it.</param>
/// <param name="Name">The link's alt text, or <c>Picture 1</c>, <c>Picture 2</c> and so on where that is empty.</param>
public record PictureDto(string Id, string Name);

/// <summary>One waiting question on the ballot, with the work it holds.</summary>
/// <param name="Question">The question, as the tree carries it.</param>
/// <param name="Holds">
/// The issue it is on and every issue beneath it that stands in neither a
/// terminal nor a deferred column. A look-back on a closed issue with nothing
/// open beneath it holds none.
/// </param>
/// <param name="Pictures">
/// The pictures of the issue the question is on: those its Specification links, then those its description links,
/// each once, at most 12. Empty when it links none.
/// </param>
/// <param name="WentAheadOn">
/// A look-back's recommended option, by label: what the work went ahead on.
/// Null on any other question, and on a look-back with no recommended option.
/// </param>
/// <param name="IssueStatus">A look-back's issue's column, by name. Null on any other question.</param>
/// <param name="ClosedAt">When a look-back's issue closed. Null on any other question, or while it has no closing time.</param>
/// <param name="Merged">
/// Whether the merged route carried a look-back's issue to its column, read
/// off a status change marked <c>merged</c>. Null on any other question.
/// </param>
/// <param name="Landings">
/// The landings recorded on a look-back's issue, by repository. Empty when
/// none is; null on any other question.
/// </param>
/// <param name="Split">
/// Set where the question is on the Ballot only because a session split a ticket, parked part of it and no
/// person has seen that yet. Null on any other question.
/// </param>
/// <param name="LookAgain">
/// Set where the question is on the Ballot because its ticket is parked and the day a person chose to look again
/// has come. Null on any other question. A question can carry this and <paramref name="Split"/> both.
/// </param>
public record BallotQuestionDto(
    QuestionDto Question,
    int Holds,
    IReadOnlyList<PictureDto> Pictures,
    string? WentAheadOn = null,
    string? IssueStatus = null,
    DateTimeOffset? ClosedAt = null,
    bool? Merged = null,
    IReadOnlyList<BallotLandingDto>? Landings = null,
    BallotSplitDto? Split = null,
    BallotLookAgainDto? LookAgain = null);

/// <summary>A split a session made that no person has seen, as the card on the Ballot says it.</summary>
/// <param name="Key">The ticket the split made, which is parked.</param>
/// <param name="FromKey">The ticket it was split from, or null where the reader cannot see it.</param>
/// <param name="By">Who split it.</param>
/// <param name="SetAside">How many tickets the split moved under <paramref name="Key"/>.</param>
/// <param name="Cut">What the split took out of one ticket, or null where it cut none, the reader cannot see the ticket cut, or the split was made before this was recorded.</param>
public record BallotSplitDto(string Key, string? FromKey, string By, int SetAside, BallotCutDto? Cut = null);

/// <summary>The one ticket a split cut in two, as the card on the Ballot says it.</summary>
/// <param name="Key">The ticket that was cut.</param>
/// <param name="Moved">How many of its acceptance criteria were set aside.</param>
/// <param name="Total">How many criteria it had when it was cut.</param>
/// <param name="StandsAlone">Why what is left is worth landing, as the session said it.</param>
/// <param name="CommentId">The comment on <paramref name="Key"/> that records the cut.</param>
public record BallotCutDto(string Key, int Moved, int Total, string StandsAlone, long CommentId);

/// <summary>A parked ticket whose day to look again has come, as the card on the Ballot says it.</summary>
/// <param name="Key">The ticket with the day, which is parked.</param>
/// <param name="On">The day, as <c>yyyy-MM-dd</c>.</param>
/// <param name="ParkedSince">When it was parked.</param>
/// <param name="Under">How many open tickets are beneath it.</param>
public record BallotLookAgainDto(string Key, string On, DateTimeOffset ParkedSince, int Under);

/// <summary>A landing recorded on an issue: the repository, and the sha its work reached the trunk at.</summary>
public record BallotLandingDto(string Canonical, string Sha);

/// <summary>
/// Everything that waits on a person, as one list - what <c>GET /api/waiting</c> answers. The item that
/// holds the most work for the least time of a person's is first.
/// </summary>
/// <param name="Items">One item for each ticket, or for each thing that is no ticket's, in the order to do them.</param>
public record WaitingDto(IReadOnlyList<WaitingItemDto> Items);

/// <summary>One thing that waits on a person.</summary>
/// <param name="Kind">One of <see cref="WaitingKinds.All"/>. Where a ticket waits for several reasons, the first in that order.</param>
/// <param name="Key">The ticket it is about, or null where it is about something that is no ticket's - a backup, a runner.</param>
/// <param name="ProjectKey">The project it is about, or null where it names none.</param>
/// <param name="Title">The ticket's title, or a few words naming the thing where there is no ticket.</param>
/// <param name="Do">What to do, in one sentence.</param>
/// <param name="Why">Why it waits, in one sentence.</param>
/// <param name="Since">
/// When it began to wait, moved forward by the time its ticket was paused since then, so parked time is not
/// counted as waited. A row about no ticket carries its own time.
/// </param>
/// <param name="Minutes">About how long it takes a person.</param>
/// <param name="Holds">
/// How many open tickets cannot move until it clears: its own, the open ones under it, and every open
/// ticket that waits on any of those by <c>depends</c>, followed to the end.
/// </param>
/// <param name="Frees">How many of those no other item in the list also holds: what clearing it alone sets going.</param>
/// <param name="ClearedBy">One of <see cref="WaitingClearers.All"/>: who can clear it.</param>
/// <param name="Also">The other reasons the same ticket waits, each with its kind.</param>
/// <param name="Tickets">
/// Where the item is several human work tickets of one project done in one sitting - the same <see cref="HumanNoteDto.With"/> -
/// each of them, in board order; <paramref name="Key"/> is the first. Null for every other item.
/// </param>
/// <param name="FindingId">
/// The goose finding the item is, set only on an item of kind <c>goose-finding</c>: a finding with no ticket has no
/// <paramref name="Key"/>, so this is what names it. Null for every other item, including one where a finding is
/// only another reason the ticket waits.
/// </param>
public record WaitingItemDto(
    string Kind,
    string? Key,
    string? ProjectKey,
    string Title,
    string Do,
    string Why,
    DateTimeOffset Since,
    int Minutes,
    int Holds,
    int Frees,
    string ClearedBy,
    IReadOnlyList<WaitingReasonDto> Also,
    IReadOnlyList<WaitingTicketDto>? Tickets = null,
    long? FindingId = null);

/// <summary>One ticket of a grouped waiting item - see <see cref="WaitingItemDto.Tickets"/>.</summary>
/// <param name="Key">The ticket.</param>
/// <param name="Title">Its title.</param>
/// <param name="Do">What to do on it: its own sentence, or its title and that nobody has written one.</param>
/// <param name="Minutes">About how long it takes: its own, else the kind's.</param>
/// <param name="Since">When it began to wait. The item's own <see cref="WaitingItemDto.Since"/> is the earliest of these.</param>
public record WaitingTicketDto(string Key, string Title, string Do, int Minutes, DateTimeOffset? Since = null);

/// <summary>One more reason a ticket waits, beside the one that made it an item.</summary>
/// <param name="Kind">One of <see cref="WaitingKinds.All"/>.</param>
/// <param name="Why">Why, in one sentence.</param>
public record WaitingReasonDto(string Kind, string Why);

/// <summary>
/// The kinds of waiting, in the order a ticket that waits for several reasons takes its item's kind from: the
/// first that is true.
/// </summary>
public static class WaitingKinds
{
    public const string QuestionOptions = "question-options";
    public const string QuestionProse = "question-prose";
    public const string Close = "close";
    public const string Stalled = "stalled";
    public const string Review = "review";
    public const string Ambition = "ambition";
    public const string Proposal = "proposal";
    public const string HumanWork = "human-work";
    public const string GooseFinding = "goose-finding";
    public const string RunnerFailing = "runner-failing";
    public const string GooseStopped = "goose-stopped";
    public const string Backup = "backup";
    public const string TrainStalled = "train-stalled";
    public const string TrunkFailing = "trunk-failing";
    public const string Stuck = "stuck";

    /// <summary>Every kind, in order.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        QuestionOptions, QuestionProse, Close, Stalled, Review, Ambition, Proposal, HumanWork,
        GooseFinding, RunnerFailing, GooseStopped, Backup, TrainStalled, TrunkFailing, Stuck,
    ];
}

/// <summary>Who can clear an item, by the gate of the route that does it.</summary>
public static class WaitingClearers
{
    /// <summary>Any signed-in person who can see it.</summary>
    public const string Person = "person";

    /// <summary>An owner or approver of the ticket's project: the item moves a ticket into a protected column.</summary>
    public const string Approver = "approver";

    /// <summary>An admin. For a stopped merge train, also the project's owner, as the restart route allows.</summary>
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Person, Approver, Admin];
}

/// <summary>
/// One issue on the ballot: a container for the issues below it that have a
/// question waiting, and the holder of any waiting on itself.
/// </summary>
/// <param name="Excerpt">
/// The first three non-blank lines of the description, markdown as written,
/// cut to 300 characters with a full stop appended when cut. Empty when there
/// is no description.
/// </param>
/// <param name="IsTerminal">
/// Whether the issue stands in a terminal column. An ancestor can; the issue a
/// waiting question is asked on never is.
/// </param>
/// <param name="Children">Oldest waiting question beneath each first.</param>
/// <param name="Questions">The questions waiting on this issue itself, oldest first.</param>
/// <param name="Pictures">
/// The pictures of this issue: those its Specification links, then those its description links, each once, at
/// most 12. Empty when it links none.
/// </param>
public record BallotNodeDto(
    string Key,
    string ProjectKey,
    string Type,
    string Title,
    string Excerpt,
    bool IsTerminal,
    IReadOnlyList<BallotNodeDto> Children,
    IReadOnlyList<QuestionDto> Questions,
    IReadOnlyList<PictureDto> Pictures);

/// <param name="Payload">
/// <c>{ "from": …, "to": … }</c> for an edit, the source filename for an
/// import - served as JSON rather than as a string of JSON, so a client reads
/// it without a second parse.
/// </param>
/// <param name="At">When this happened - a todo change may say so, and every read counts by this.</param>
/// <param name="ArrivedAt">
/// The server's own clock when this was written, present only where it differs from <paramref name="At"/>: a todo
/// change named an earlier time. Absent where the two are the same moment, as they are outside a timed todo change.
/// </param>
/// <param name="For">
/// The name of the person whose conversation wrote this event, so the trail reads <c>Nimbus, for Ada</c>. Absent for
/// every other event, and with the wall off. A name only: the conversation's id is never sent.
/// </param>
public record IssueEventDto(long Id, string Actor, string Kind, JsonElement? Payload, DateTimeOffset At, DateTimeOffset? ArrivedAt = null, string? For = null);

/// <summary>One row of <see cref="ActivityPageDto"/> - the same shape as <see cref="IssueEventDto"/>, naming the issue it belongs to.</summary>
/// <param name="ViaKey">
/// On the activity report with <c>includeKeys</c> only: the name of the person's own key this
/// event was typed under, so the row reads as the person's but says which key wrote it. Absent otherwise.
/// </param>
public record ActivityEventDto(
    long Id, string IssueKey, string Actor, string Kind, JsonElement? Payload, DateTimeOffset At,
    string? ViaKey = null);

/// <summary>
/// A page of the event trail across every issue, newest first.
/// </summary>
/// <param name="HasMore">
/// Whether another page sits behind this one. There is no total: the page
/// says whether there is another, not how many there are.
/// </param>
public record ActivityPageDto(IReadOnlyList<ActivityEventDto> Events, bool HasMore);

/// <summary>
/// One issue a search found: the card the board would show for it, and why it was found.
/// </summary>
/// <param name="ClosedAt">
/// The same instant as <see cref="IssueCardDto.ClosedAt"/>, beside <paramref name="CreatedAt"/>
/// so a result row reads its two dates from one place.
/// </param>
/// <param name="Matched">
/// Which parts of the issue held the words searched for, in this order and no other:
/// <c>title</c>, <c>previous-title</c>, <c>description</c>, <c>specification</c>, <c>comment</c>, <c>work-log</c>.
/// Empty when the search named no words, because then nothing was matched against.
/// </param>
/// <param name="PreviousTitles">
/// This issue's own previous titles, newest first - see
/// <see cref="EfHatchIssue.PreviousTitlesNewestFirst"/>. Empty on an issue never
/// retitled, whether or not <paramref name="Matched"/> names <c>previous-title</c>.
/// </param>
public record SearchHitDto(
    IssueCardDto Card, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, IReadOnlyList<string> Matched,
    IReadOnlyList<string> PreviousTitles);

/// <summary>
/// A page of search results.
/// </summary>
/// <param name="Total">
/// How many issues matched every filter, before the page was cut - so a client can say
/// "12 of 340" and know whether to ask for more.
/// </param>
/// <param name="Hits">The page of issues, best first.</param>
/// <param name="ReadAs">
/// How the search read <c>q</c>: <c>hql</c> for a query, <c>text</c> for words. Null when
/// <c>q</c> was blank, since nothing was read.
/// </param>
/// <param name="HqlHint">
/// Set only where <c>q</c> was read as words although it opens like a query: the sentence
/// that <c>mode=hql</c> would refuse it with, so a person who meant HQL can see why it was
/// not read as HQL. Otherwise null.
/// </param>
public record SearchDto(int Total, IReadOnlyList<SearchHitDto> Hits, string? ReadAs, string? HqlHint);

/// <summary>
/// One row of the console's go-to list: an issue a typed number or key names, with
/// its column, so the row can be drawn without reading anything else.
/// </summary>
/// <param name="Key">The display key, <c>AER-12</c>.</param>
/// <param name="ProjectKey">The project half of <paramref name="Key"/>.</param>
/// <param name="Number">The number half of <paramref name="Key"/>.</param>
/// <param name="Type">epic, story, task or bug.</param>
/// <param name="Title">The issue's title.</param>
/// <param name="OutOfScope">
/// True when the issue is outside the projects the caller narrowed to, and listed only
/// because its whole key was typed.
/// </param>
/// <param name="StatusId">The column the issue stands in.</param>
/// <param name="StatusName">That column's name.</param>
/// <param name="StatusColor">That column's colour, as <c>#rrggbb</c>.</param>
/// <param name="ActivityAt">When anything last happened on the issue: the order a list runs in.</param>
public record GoToRowDto(
    string Key, string ProjectKey, int Number, string Type, string Title, bool OutOfScope,
    int StatusId, string StatusName, string StatusColor, DateTimeOffset ActivityAt);

/// <summary>
/// The issues a typed number or key could mean, the first few. There is no total:
/// counting every match of a short number across a large board is the slow part.
/// </summary>
/// <param name="Rows">At most the limit asked for.</param>
/// <param name="More">True when rows were left out past the limit.</param>
public record GoToDto(IReadOnlyList<GoToRowDto> Rows, bool More);

// ---- What is waiting on a person ----

/// <summary>
/// An issue standing in the review column with somewhere to review it, and
/// not held back by a conflict or a failed build.
/// </summary>
/// <param name="PullRequestUrl">
/// Non-null, unlike <see cref="IssueDto.PullRequestUrl"/>: an issue with
/// nowhere to review it is not a row here at all. It is counted instead - see
/// <see cref="AttentionDto.InReviewWithoutPullRequest"/> - because a control
/// that lit up for a ticket nobody can act on is a control nobody reads after
/// a week. Nor is an issue whose pull request is listed under
/// <see cref="AttentionDto.Conflicts"/> or <see cref="AttentionDto.FailingBuilds"/>
/// in the same response - see <see cref="AttentionDto.ReviewsHeldBack"/> - for
/// the same reason: a person cannot act on either.
/// </param>
/// <param name="BuildState">
/// One of <see cref="ReviewBuildStates"/>: whether every repository's build on
/// the branch's current tip passed. "Current tip" and "counted" are
/// <see cref="ReviewWork"/>'s own rules, so this agrees with the dispatcher
/// about what the branch's build is. Because a row held back by
/// <see cref="AttentionDto.FailingBuilds"/> never reaches this list,
/// <see cref="ReviewBuildStates.Failure"/> is drawn and tested but never seen
/// here in practice. Defaults to <see cref="ReviewBuildStates.Unknown"/> so an
/// older client still reads.
/// </param>
/// <param name="HoldsTrunk">
/// Whether the branch already holds the trunk's tip, from the counted
/// repositories' clean merge checks - <c>null</c> when none has said.
/// Non-null only alongside <paramref name="Trunk"/>.
/// </param>
/// <param name="Trunk">The trunk's name as a counted clean merge check reported it, or <c>null</c> when <paramref name="HoldsTrunk"/> is.</param>
/// <param name="HeldSentence">
/// Non-null only for a pre-approved row <c>MergeWork.Judge</c> still holds -
/// a closed pull request, an ambiguous or missing branch, a stale unread tip:
/// the four reasons HA-465 left standing on a person's row. Null for every row
/// that is not pre-approved, and null for a pre-approved row the judge would
/// merge, update, or is still progressing on its own, since neither of those
/// reaches this list at all. Defaults to <c>null</c> so an older client still
/// reads.
/// </param>
/// <param name="PlaybookFilePath">See <see cref="MergeCheckDto.PlaybookFilePath"/>, from the counted repositories' clean merge checks - <c>null</c> when none has named one. Defaults to <c>null</c> so an older client still reads.</param>
/// <param name="DependencyFilePath">See <see cref="MergeCheckDto.DependencyFilePath"/>, from the counted repositories' clean merge checks - <c>null</c> when none has named one. Defaults to <c>null</c> so an older client still reads.</param>
public record ReviewDto(
    string Key,
    string Title,
    string Type,
    string PullRequestUrl,
    string BuildState = ReviewBuildStates.Unknown,
    bool? HoldsTrunk = null,
    string? Trunk = null,
    string? HeldSentence = null,
    string? PlaybookFilePath = null,
    string? DependencyFilePath = null);

/// <summary>
/// The two things that stop a night, in one read: a pull request nobody has
/// reviewed, and a question nobody has answered.
///
/// One endpoint rather than two because the answer is drawn as a single number.
/// Two polls can disagree by a poll interval, and that disagreement shows up as
/// a lit control whose panel is empty - so both halves are read at one instant
/// or neither is.
/// </summary>
/// <param name="Reviews">
/// The review column's own issues that carry a pull request, in that column's
/// board order, and are not held back by a conflict or a failed build - see
/// <see cref="ReviewsHeldBack"/>. Which column is the review column is
/// measured and not named (<c>Columns.AwaitingReview</c>); a board too short
/// to have one answers with none rather than with an error.
/// </param>
/// <param name="InReviewWithoutPullRequest">
/// How many issues stand in that column with no pull request recorded. Not
/// listed and not counted towards the badge, but said out loud in the empty
/// state, so a ticket whose agent forgot <c>hatch pr</c> is still visible
/// without being loud.
/// </param>
/// <param name="Questions">
/// Every open question in the house, oldest first - the same list, the same
/// order and the same definition of open that <c>/api/questions</c>
/// answers with, because it is the same call.
/// </param>
/// <param name="Conflicts">
/// The review column's issues whose branch conflicts with the trunk in at
/// least one repository, in that column's board order, whether or not they
/// carry a pull request. Not counted towards the badge: a conflict is the
/// loop's to fix, and one it cannot fix becomes a stall, which is a question,
/// which already lights the control.
/// </param>
/// <param name="FailingBuilds">
/// The review column's issues whose build on the branch's tip failed, or is
/// still running with a check that has already failed, in at least one
/// repository, in that column's board order. Not counted towards the badge,
/// for the reason <paramref name="Conflicts"/> is not: the loop fixes a
/// failing build, and one it cannot fix becomes a question, which already
/// lights the control.
/// </param>
/// <param name="ReviewsHeldBack">
/// How many issues in that column carry a pull request but are held back -
/// listed under <paramref name="Conflicts"/> or <paramref name="FailingBuilds"/>
/// in this same response, so a pull request never appears in both halves.
/// Held back because a red build or a conflict is not ready for a person, and
/// the loop is already on it. Defaults to zero so an older client still reads.
/// </param>
/// <param name="TrunkBuilds">
/// Every repository's trunk whose latest build failed, or is still running
/// with a check that has already failed - a person's to fix, unlike
/// <paramref name="FailingBuilds"/>, because no agent owns a trunk. Ordered by
/// canonical, then trunk. Defaults to null so an older client still reads.
/// </param>
/// <param name="ExhaustedRunners">
/// Every runner that is still being heard from and is out of Claude usage,
/// soonest reset first. Not counted towards the badge, which is a dot rather
/// than a pill - see <see cref="AttentionDto"/>'s remarks. Defaults to empty so
/// an older client still reads.
/// </param>
/// <param name="ApprovedHeld">
/// The merge column's issues that are stuck - conflicted, ambiguous, branchless,
/// build-broken, or closed without merging - with the judge's own sentence
/// saying why. Counted towards the badge, unlike <paramref name="Conflicts"/>
/// and <paramref name="FailingBuilds"/>: nothing in this column is an agent's
/// to fix (HA-289), so a row here is a person's, every time. Defaults to null
/// so an older client still reads.
/// </param>
/// <param name="ApprovedWaiting">
/// The merge column's issues the loop is still progressing on its own - about
/// to merge, about to update, or waiting on its own next poll - each carrying
/// which of the three it is as <see cref="WorkKinds.Merge"/>/
/// <see cref="WorkKinds.Update"/>/<see cref="WorkKinds.Pending"/>. Not counted
/// towards the badge: the loop already owns these. Defaults to null so an
/// older client still reads.
/// </param>
/// <param name="LandingHeld">
/// The review column's trunk-landing issues - a project that lands straight on
/// the trunk, so no pull request - that <c>LandingWork.Judge</c> holds: the
/// build failed after the work landed, or no checks ran where the project
/// requires them, with the judge's own sentence saying which. Counted towards
/// the badge, as <paramref name="ApprovedHeld"/> is: nothing about a landing is
/// an agent's to fix, so a row here is a person's, every time. Defaults to null
/// so an older client still reads.
/// </param>
/// <param name="NoCodeHeld">
/// The review column's issues that declared they were finished with no code
/// and are not pre-approved, so no pull request will ever be recorded and the
/// loop will not close them: each with the reason it gave. Not counted in
/// <paramref name="InReviewWithoutPullRequest"/>: it is not waiting on a pull
/// request, a person closes it. A pre-approved one is closed by the board and
/// is not listed. Defaults to null so an older client still reads.
/// </param>
/// <param name="Deadlocked">
/// Every issue the work queue marks deadlocked - a ring of dependency edges,
/// or a wait on a parent's gate, that can never clear without a person - judged
/// board-wide and listed in the queue's own order, with the queue's own
/// sentence. Empty, not null, when there is none, on every board shape. Defaults
/// to null so an older client still reads.
/// </param>
/// <param name="Backup">
/// The backup folder's trouble, when there is any: the last attempt failed, the
/// folder cannot be read, or no copy is newer than two backup intervals. Counted
/// like <paramref name="ApprovedHeld"/> - nothing in the loop fixes a folder, so
/// it is a person's. Null when no backup path is configured or all is well, on
/// every board shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="WaitingOnARunner">
/// Every issue whose next move is clear but that no live runner can take,
/// because every live, running, not-out-of-usage runner's own declaration folds
/// it on the model it runs on or on a development dependency its project's
/// repository asks for - and on nothing else. Ordered by tier, then rank. Empty,
/// not null, when there is none or no runner is live, on every board shape.
/// Defaults to null so an older client still reads.
/// </param>
/// <param name="TrainStalled">
/// Every project whose merge train has passed over every live runner eligible
/// to drive it, ordered by project key. Listed beside the rest but not counted:
/// the row stays until the head moves on or a runner not yet tried turns up,
/// however often the passed-over runners check in. Empty, not null, when there
/// is none, on every board shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="UnelectedDrivers">
/// Every project whose merge train a runner that was not its elected driver
/// has been acting on for longer than the runner-gone bound, and whose newest
/// such act is under two hours old, ordered by project key. Read off the
/// project's stored last-act fields alone. Counted, as the backup row is, and
/// adds no pill. Empty, not null, when there is none, on every board shape.
/// Defaults to null so an older client still reads.
/// </param>
/// <param name="RunnerCapacity">
/// One row per project whose clear implementation steps no live runner, or only
/// one, can take, each with the reasons the rest cannot. Ordered by project key.
/// Empty, not null, when nothing qualifies or no runner is live. Defaults to
/// null so an older client still reads.
/// </param>
/// <param name="Stalled">
/// Every non-terminal, non-deferred issue that is held or marked stalled, in
/// board order - column, then rank, then id - each with who it waits on:
/// <c>person</c> when only a person can move it on, <c>loop</c> when the board
/// resumes it by itself. Empty, not null, when there is none, on every board
/// shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="StallResumeSeconds">
/// The board's resume window in seconds, 0 when the board does not resume a
/// stalled issue on its own. Answered on every board shape. Defaults to 0 so an
/// older client still reads.
/// </param>
/// <param name="HeldAtProjectLine">
/// Every issue the reader can see that the loop would carry now if every level
/// and pull it inherits were honoured, and does not, because the level or the
/// pull comes from another project whose setter has no say here: in review under
/// a pre-approved ancestor, in an express column under an express one, or left of
/// implementation under a parent in progress. Only an issue held for nothing but
/// that is listed. Each row names the issue's own project - the one whose approver
/// is needed - and never the key of an ancestor the reader cannot see. A row
/// leaves when an approver sets the level on the issue itself, or the issue
/// moves. In the queue's order: priority, then rank. Empty, not null, whatever the
/// board's shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="ContributionsHeld">
/// The review column's issues whose branch is a contribution's - its issue
/// carries a pull request - that conflicts with the trunk or whose build failed,
/// in a project whose <c>RunnersWorkContributions</c> is off: the loop leaves
/// each for a person, and each is listed here with what is wrong, instead of
/// under <paramref name="Conflicts"/> or <paramref name="FailingBuilds"/> or in
/// <paramref name="ReviewsHeldBack"/>. Empty, not null, on a board with a review
/// column; null on one without. Defaults to null so an older client still reads.
/// </param>
/// <param name="Findings">
/// Every open goose finding the reader may see, longest-standing first: the
/// condition that began earliest leads, then the lower id. A finding that names
/// no project is left out for a reader whose scope is narrowed. Empty, not null,
/// on every board shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="Goose">
/// The goose's own state: when its last sweep ran, how often it should, and
/// whether it has stopped. Answered on every board shape, and to every reader
/// whatever their scope. Defaults to null so an older client still reads.
/// </param>
/// <param name="RunnerFailures">
/// One entry per current runner failure - see <see cref="RunnerFailureDto"/> -
/// for the runners this reader is sent: a person's own, an admin's also those
/// that belong to nobody, and everybody's where the wall is off. Longest-standing
/// first. Counted towards the badge, one for each entry: unlike a runner out of
/// usage, a failing runner is a thing a person fixes. Empty, not null, whatever
/// the board's shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="StandingTrains">
/// The key of every project whose merge train is standing, by key, for the projects
/// this reader may see: the projects <c>GET /api/trains</c> gives the lamp
/// <c>standing</c>, decided by the same function. Adds to no count: the train
/// button's pip reads it. Empty, not null, on every board shape. Defaults to null
/// so an older client still reads.
/// </param>
/// <param name="HumanWork">
/// Every open issue that is human work and ready - not paused, its own start date
/// not ahead, nothing open it waits on - see <see cref="HumanWorkRowDto"/> - whose
/// column is neither terminal nor deferred, for the issues this reader may see, in
/// board order: column, then rank, then id. A <c>local</c> issue is not listed, nor
/// is one that is blocked; it joins once it is ready. Adds to no count. Empty, not
/// null, on every board shape. Defaults to null so an older client still reads.
/// </param>
/// <param name="Part">
/// The board's part - see <see cref="PartStateDto"/> - for an admin whose scope is not
/// narrowed, and null for everybody else. Adds to no count here: the page does. Defaults
/// to null so an older client still reads.
/// </param>
/// <param name="ParkedOnBallot">
/// How many parked questions are on the Ballot all the same: a session split a ticket, parked part of it and no
/// person has seen that yet, or the day a person chose to look again has come. One that is both counts once. Not among <paramref name="Questions"/>, and counted by the Ballot's row alone. Defaults
/// to 0 so an older client still reads.
/// </param>
public record AttentionDto(
    IReadOnlyList<ReviewDto> Reviews,
    int InReviewWithoutPullRequest,
    IReadOnlyList<QuestionDto> Questions,
    IReadOnlyList<ConflictDto> Conflicts,
    IReadOnlyList<FailingBuildDto>? FailingBuilds = null,
    int ReviewsHeldBack = 0,
    IReadOnlyList<TrunkBuildDto>? TrunkBuilds = null,
    IReadOnlyList<ExhaustedRunnerDto>? ExhaustedRunners = null,
    IReadOnlyList<ApprovedHeldDto>? ApprovedHeld = null,
    IReadOnlyList<ApprovedWaitingDto>? ApprovedWaiting = null,
    IReadOnlyList<LandingHeldDto>? LandingHeld = null,
    IReadOnlyList<NoCodeHeldDto>? NoCodeHeld = null,
    IReadOnlyList<DeadlockedDto>? Deadlocked = null,
    BackupAttentionDto? Backup = null,
    IReadOnlyList<WaitingOnARunnerDto>? WaitingOnARunner = null,
    IReadOnlyList<TrainStalledDto>? TrainStalled = null,
    IReadOnlyList<RunnerCapacityDto>? RunnerCapacity = null,
    IReadOnlyList<StalledIssueDto>? Stalled = null,
    int StallResumeSeconds = 0,
    IReadOnlyList<ContributionHeldDto>? ContributionsHeld = null,
    IReadOnlyList<ProjectLineHeldDto>? HeldAtProjectLine = null,
    IReadOnlyList<AttentionFindingDto>? Findings = null,
    AttentionGooseDto? Goose = null,
    IReadOnlyList<AttentionRunnerFailureDto>? RunnerFailures = null,
    IReadOnlyList<UnelectedDriverDto>? UnelectedDrivers = null,
    IReadOnlyList<string>? StandingTrains = null,
    IReadOnlyList<HumanWorkRowDto>? HumanWork = null,
    PartStateDto? Part = null,
    int ParkedOnBallot = 0);

/// <summary>
/// One thing a runner cannot do right now, for the attention panel - see
/// <see cref="AttentionDto.RunnerFailures"/>.
/// </summary>
/// <param name="Name">What the runner calls itself - the same string the Runners page keys on.</param>
/// <param name="Where">The checkout it is at, <c>host:/path</c>, or null where none was named.</param>
/// <param name="Kind">One of <see cref="RunnerFailureKinds.All"/>.</param>
/// <param name="Why">What the tool said, one line, or null where it said nothing.</param>
/// <param name="BeganAt">When a beat first found it failing.</param>
public record AttentionRunnerFailureDto(string Name, string? Where, string Kind, string? Why, DateTimeOffset BeganAt);

/// <summary>
/// One open goose finding, as the attention panel draws it - see
/// <see cref="AttentionDto.Findings"/>.
/// </summary>
/// <param name="Id">The finding's id.</param>
/// <param name="Check">The check's own name, e.g. <c>train-ready</c>.</param>
/// <param name="ProjectKey">The project the finding names, or null where the check names none.</param>
/// <param name="Sentence">A sentence a person can act on.</param>
/// <param name="BeganAt">When the condition began - the age a row shows is counted from here.</param>
/// <param name="OpenedAt">When the condition had stood long enough that the finding was written.</param>
/// <param name="BugIssueKey">The bug filed from this finding, or null until one is.</param>
/// <param name="IssueKey">
/// The issue the finding is about, when its subject is one of the finding's own
/// project's issues, or null - the row then links to the project's board. Derived
/// when read, never stored.
/// </param>
public record AttentionFindingDto(
    long Id, string Check, string? ProjectKey, string Sentence,
    DateTimeOffset BeganAt, DateTimeOffset OpenedAt, string? BugIssueKey, string? IssueKey);

/// <summary>The goose's own state - see <see cref="AttentionDto.Goose"/>.</summary>
/// <param name="LastSweepAt">When the newest run's last sweep ran, or null when no run is stored.</param>
/// <param name="IntervalSeconds">Seconds the goose waits between sweeps.</param>
/// <param name="Stopped">
/// True when the newest run's last sweep is older than three intervals - or, with
/// no run stored, when the server has been up longer than that. Judged by the
/// read's own clock; the sweep never writes it.
/// </param>
public record AttentionGooseDto(DateTimeOffset? LastSweepAt, int IntervalSeconds, bool Stopped);

/// <summary>
/// What is wrong with the backups, in a sentence, and when one last worked -
/// see <see cref="AttentionDto.Backup"/>.
/// </summary>
/// <param name="Sentence">The failure's own words, or that no backup has been taken in the last 48 hours.</param>
/// <param name="LastSuccessfulAt">The newest copy's own stamp, read from the folder, or null when there is no copy.</param>
public record BackupAttentionDto(string Sentence, DateTimeOffset? LastSuccessfulAt);

/// <summary>
/// The backup folder's truth and the last attempt's, for the Backups card -
/// what <c>GET /api/backup</c> and <c>POST /api/backup/run</c>
/// both answer.
/// </summary>
/// <param name="Configured">Whether an operator has set a backup path at all.</param>
/// <param name="Path">The configured backup path, or null when none is set.</param>
/// <param name="KeepDays">How many newest copies pruning always keeps.</param>
/// <param name="LastSuccessfulAt">The newest copy's own stamp, read from the folder - never from the last attempt, so deleting that file by hand changes the next read.</param>
/// <param name="LastAttemptAt">When the last backup attempt - of any outcome - was made, or null when none has.</param>
/// <param name="LastOutcome"><c>ok</c>, <c>failed</c>, <c>not-configured</c>, or <c>never</c> when no attempt has ever been recorded.</param>
/// <param name="LastError">The last attempt's failure sentence, set only when <paramref name="LastOutcome"/> is <c>failed</c>.</param>
/// <param name="FolderReadable">Whether the folder could be listed - false when not configured, or when the folder cannot be read.</param>
/// <param name="FolderProblem">The reason the folder could not be listed, set only when <paramref name="FolderReadable"/> is false and a folder was configured.</param>
/// <param name="Copies">The folder's finished backups, newest first.</param>
public record BackupStatusDto(
    bool Configured,
    string? Path,
    int KeepDays,
    DateTimeOffset? LastSuccessfulAt,
    DateTimeOffset? LastAttemptAt,
    string LastOutcome,
    string? LastError,
    bool FolderReadable,
    string? FolderProblem,
    IReadOnlyList<BackupCopyDto> Copies);

/// <summary>One finished backup on disk, as <see cref="BackupStatusDto.Copies"/> lists it.</summary>
public record BackupCopyDto(string Name, long Bytes, DateTimeOffset TakenAt);

/// <summary>
/// One runner out of Claude usage, for the top of the attention panel.
/// </summary>
/// <param name="Name">What the runner calls itself - the same string the Runners page keys on.</param>
/// <param name="Where">The machine and checkout it runs from, <c>host:/path</c>, or null when it never said.</param>
/// <param name="ExhaustedUntil">When it expects to reset.</param>
public record ExhaustedRunnerDto(string Name, string? Where, DateTimeOffset ExhaustedUntil);

/// <summary>
/// One issue in review whose branch conflicts with the trunk: what the panel
/// draws, and the words that say where.
/// </summary>
/// <param name="Checks">Only the conflicted verdicts, one per repository, so a clean repository beside a conflicted one is not listed as a conflict.</param>
public record ConflictDto(
    string Key,
    string Title,
    string Type,
    string? PullRequestUrl,
    IReadOnlyList<MergeCheckDto> Checks);

/// <summary>
/// One issue in review whose build failed, or is still running with a check
/// that has already failed: what the panel draws, and the checks that name
/// where.
/// </summary>
/// <param name="Checks">Only the failed or still-failing verdicts, one per repository, so a passing repository beside a failing one is not listed.</param>
public record FailingBuildDto(
    string Key,
    string Title,
    string Type,
    string? PullRequestUrl,
    IReadOnlyList<BuildCheckDto> Checks);

/// <summary>
/// One merge-column issue a person has to act on: conflicted, ambiguous,
/// branchless, build-broken, or closed without merging.
/// </summary>
public record ApprovedHeldDto(string Key, string Title, string Type, string? PullRequestUrl, string Sentence);

/// <summary>
/// One merge-column issue the loop is still progressing on its own.
/// </summary>
/// <param name="Kind">One of <see cref="WorkKinds.Merge"/>/<see cref="WorkKinds.Update"/>/<see cref="WorkKinds.Pending"/>.</param>
public record ApprovedWaitingDto(string Key, string Title, string Type, string? PullRequestUrl, string Kind, string Sentence);

/// <summary>
/// One review-column issue that landed on the trunk with no pull request and
/// that the landing judge holds, for a person to look at.
/// </summary>
/// <param name="Sentence">The judge's own words for why it is held.</param>
public record LandingHeldDto(string Key, string Title, string Type, string Sentence);

/// <summary>
/// One review-column issue that declared it finished with no code and is not
/// pre-approved, so a person closes it.
/// </summary>
/// <param name="Reason">The reason the declaration gave.</param>
public record NoCodeHeldDto(string Key, string Title, string Type, string Reason);

/// <summary>
/// One review-column issue whose branch is a contribution's, in a project that
/// has not asked runners to work those: it conflicts with the trunk or its
/// build failed, and a person acts on it.
/// </summary>
/// <param name="PullRequestUrl">The contribution's pull request.</param>
/// <param name="Sentence">What is wrong with the branch, in the judge's words.</param>
/// <param name="OriginInstance">The instance the contribution was mirrored from, or null where it was filed here.</param>
/// <param name="OriginKey">The issue's key on <paramref name="OriginInstance"/>, or null where it was filed here.</param>
public record ContributionHeldDto(string Key, string Title, string Type, string PullRequestUrl, string Sentence, string? OriginInstance, string? OriginKey);

/// <summary>
/// One issue the work queue marks deadlocked: waiting, directly or through a
/// chain, on something that is itself waiting on it.
/// </summary>
/// <param name="Sentence">The queue's own words, starting <c>deadlocked - </c>.</param>
public record DeadlockedDto(string Key, string Title, string Type, string Sentence);

/// <summary>
/// One issue that is held or marked stalled - see <see cref="AttentionDto.Stalled"/>.
/// </summary>
/// <param name="StalledAt">When the board marked it stalled; null when it is only held.</param>
/// <param name="StalledWhy">The reason the stall gave, when it gave one.</param>
/// <param name="Held">Whether a person has held it.</param>
/// <param name="LetGo">How many times in a row the loop let it go; 0 when it is not marked stalled.</param>
/// <param name="Sentence">The queue's own words for the fold; null when nothing folds it now.</param>
/// <param name="Kind">One of <see cref="StalledKinds"/>.</param>
public record StalledIssueDto(string Key, string Title, string Type, DateTimeOffset? StalledAt, string? StalledWhy, bool Held, int LetGo, string? Sentence, string Kind);

/// <summary>
/// An issue whose next move is clear, and that no live runner can take - see
/// <see cref="AttentionDto.WaitingOnARunner"/>.
/// </summary>
/// <param name="Move">The column the move starts from.</param>
/// <param name="Missing">
/// What no live runner has, in a sentence: <c>no live runner offers fable</c>,
/// or <c>no live runner has pwsh 7 or newer and playwright-browsers</c>.
/// </param>
public record WaitingOnARunnerDto(string Key, string Title, string Type, string Move, string Missing);

/// <summary>
/// An issue held only at a project line - see <see cref="AttentionDto.HeldAtProjectLine"/>.
/// </summary>
/// <param name="ProjectKey">The issue's own project: the one whose approver is needed.</param>
/// <param name="Sentence">
/// The queue's own words for the hold; where the ancestor is outside the reader's
/// scope it names no key, only that it is in another project.
/// </param>
public record ProjectLineHeldDto(string Key, string Title, string Type, string ProjectKey, string Sentence);

/// <summary>
/// An open issue that is human work - see <see cref="AttentionDto.HumanWork"/>.
/// </summary>
/// <param name="From">
/// The key of the ancestor the value was inherited from, or null when it is the
/// issue's own. Null too where that ancestor is outside the reader's scope: it is
/// never named.
/// </param>
/// <param name="Note">What the ticket says about doing it, or null where nobody has written a note.</param>
public record HumanWorkRowDto(string Key, string Title, string Type, string? From, HumanNoteDto? Note = null);

/// <summary>
/// A project whose merge train passed its driver over - see
/// <see cref="AttentionDto.TrainStalled"/>.
/// </summary>
/// <param name="ProjectKey">The project's key.</param>
/// <param name="ProjectName">The project's name.</param>
/// <param name="PassedOverRunner">The runner the train stopped waiting on.</param>
/// <param name="ElectedRunner">The runner elected in its place, or null when no other runner was eligible.</param>
/// <param name="HeadKey">The issue at the head of the train when it stalled.</param>
/// <param name="At">When the train was passed over.</param>
/// <param name="Reason">The head issue's newest comment - what a driver that skipped it said - or null when it has none.</param>
public record TrainStalledDto(string ProjectKey, string ProjectName, string PassedOverRunner, string? ElectedRunner, string HeadKey, DateTimeOffset At, string? Reason = null);

/// <summary>
/// A project whose merge train a runner that was not its elected driver has
/// been acting on - see <see cref="AttentionDto.UnelectedDrivers"/>.
/// </summary>
/// <param name="ProjectKey">The project's key.</param>
/// <param name="ProjectName">The project's name.</param>
/// <param name="Runner">The runner that acted without being elected.</param>
/// <param name="ElectedRunner">The project's elected driver now, or null when no runner is elected. Not stored: a fact about now.</param>
/// <param name="Act">What the runner last did, one of <see cref="TrainActKinds"/>.</param>
/// <param name="IssueKey">The issue the act was on, or null when it no longer exists.</param>
/// <param name="At">When the newest act happened.</param>
/// <param name="Since">When the unbroken run of unelected acts began.</param>
public record UnelectedDriverDto(string ProjectKey, string ProjectName, string Runner, string? ElectedRunner, string Act, string? IssueKey, DateTimeOffset At, DateTimeOffset Since);

/// <summary>
/// A project whose clear implementation steps no live runner, or only one, can
/// take - see <see cref="AttentionDto.RunnerCapacity"/>.
/// </summary>
/// <param name="ProjectKey">The project's key.</param>
/// <param name="Steps">How many clear implementation steps the project has.</param>
/// <param name="Keys">The first ten of those steps, in rank order.</param>
/// <param name="Takers">
/// The live runners that can take at least one of the steps; at most one name.
/// </param>
/// <param name="Reasons">
/// Why each live runner outside <paramref name="Takers"/> cannot, in the
/// queue's own words, by runner name.
/// </param>
public record RunnerCapacityDto(string ProjectKey, int Steps, IReadOnlyList<string> Keys, IReadOnlyList<string> Takers, IReadOnlyList<RunnerReasonDto> Reasons);

// ---- The board ----

/// <summary>
/// One request, the whole board: the columns in order and every card in the
/// house. Deliberately not paged - this is one household's work, and a board
/// that arrives in pieces cannot answer "what is in progress" in one glance.
/// </summary>
/// <remarks>
/// Every card, including the ones whose <see cref="IssueCardDto.ReadyAt"/> has
/// not arrived. The browser folds those behind a per-column count and the
/// server does not, because a default that silently drops rows leaves a client
/// unable to tell an empty board from a filtered one - and an agent asking what
/// it may work on has one comparison to make instead of a flag to know about.
///
/// The one card the server folds itself is the opposite case: a terminal
/// card whose <see cref="IssueCardDto.ClosedAt"/> is older than
/// <see cref="DoneHorizonHours"/> is withheld rather than handed over, because
/// a done column only grows and nobody is asking "what may I work on" of a
/// card that closed months ago. <see cref="Issues"/> is unchanged by
/// <see cref="PastHorizon"/>'s addition - what it withholds, the new list
/// alone carries.
/// </remarks>
/// <param name="Wip">
/// How full the WIP section is right now, or null only where the board has
/// never turned WIP on at all - no column flagged - so a board that has never
/// turned this on serves exactly what it served before. Present, with both
/// slices' limits null, wherever a column is flagged but no limit has been
/// typed.
/// </param>
/// <param name="DoneHorizonHours">
/// The horizon itself, so the client can say so. Null exactly where the fold
/// is off - an operator who set it to <c>0</c> - never wherever it is merely
/// unset: the default is 48, not null.
/// </param>
/// <param name="PastHorizon">
/// The stories the horizon folded out of <see cref="Issues"/>: closed before
/// the cutoff, in a terminal column, whose parent epic is still on the board
/// and not deferred. Empty wherever the horizon is off; the server always
/// sends the list, never null.
/// </param>
/// <param name="Normals">
/// One entry for every active column - after the first, not terminal, not
/// deferred - in board order. Null where the read worked none out.
/// </param>
/// <param name="At">The server's instant the board was read at, so a client ages a card against the same clock the server did.</param>
/// <param name="TerminalCounts">
/// Present only where the read asked for a limit (<c>terminalCards</c>), and then one entry for every terminal
/// column of every project that has a card there: how many cards the column holds inside the horizon, which is
/// what showing all of it draws. Null, and not written, where no limit was asked.
/// </param>
/// <param name="TrimmedStories">
/// Present only where the read asked for a limit: an epic's key to the number of its stories left out of
/// <see cref="Issues"/> and <see cref="PastHorizon"/> by that limit. An epic with none left out has no entry.
/// Null, and not written, where no limit was asked.
/// </param>
/// <param name="ColumnCounts">
/// Present only where the read asked for <c>columnCards</c>, and then one entry for every limited column (not
/// terminal, not deferred, not WIP, not named in <c>fullColumns</c>) of every project that has a card there: how
/// many cards it holds in all, counted before the cut. Null, and not written, where it was not asked.
/// </param>
/// <param name="ParkedCounts">
/// Present only where the read asked for <c>parked=counts</c> or <c>parked=cards</c>: how many parked cards
/// each column holds, per project. A parked card is left out of <see cref="Issues"/>, of each column's cut and
/// of <see cref="ColumnCounts"/>. Null, and not written, where it was not asked.
/// </param>
/// <param name="ParkedCards">
/// Present only where the read asked for <c>parked=cards</c>: the parked cards in the board's own order, each
/// column's share cut at <c>columnCards</c> unless <c>fullColumns</c> names it. A story its epic draws as a dot
/// comes here with a parked epic, whole and never counted. Null, and not written, where it was not asked.
/// </param>
public record BoardDto(
    IReadOnlyList<StatusDto> Statuses, IReadOnlyList<IssueCardDto> Issues, WipDto? Wip = null,
    int? DoneHorizonHours = null, IReadOnlyList<IssueCardDto>? PastHorizon = null,
    IReadOnlyList<ColumnNormalDto>? Normals = null, DateTimeOffset? At = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TerminalCountDto>? TerminalCounts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, int>? TrimmedStories = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TerminalCountDto>? ColumnCounts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TerminalCountDto>? ParkedCounts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IssueCardDto>? ParkedCards = null);

/// <summary>
/// Why a ticket is parked: paused, and standing in a column the board draws that is not a done column. Null on
/// the card or issue of a ticket that is not parked. Where more than one pause holds it, the project's is named
/// first, then the ticket's own, then an ancestor's - the order the dispatcher reads them.
/// </summary>
/// <param name="Pause"><c>project</c>, <c>own</c> or <c>ancestor</c>: which pause holds the ticket.</param>
/// <param name="From">The key of the ancestor whose pause it is. Null for any other pause, and for an ancestor the reader may not see.</param>
/// <param name="Since">When that pause began, and never before the ticket was filed. A ticket filed already paused was parked when it was filed.</param>
/// <param name="By">Who set that pause, as a name. Null where nobody is recorded, and for an ancestor the reader may not see.</param>
/// <param name="WaitsFor">The question the ticket waits for, where its pause was made by a split that named one. Null where it waits for nothing. Trailing and defaulted.</param>
/// <param name="LookAgainOn">The day a person meant to look at it again, a bare <c>yyyy-MM-dd</c> in UTC. Null where none is set, where the ticket's own pause waits for no question, and for an ancestor the reader may not see. Trailing and defaulted.</param>
public record ParkedDto(string Pause, string? From, DateTimeOffset Since, string? By, ParkedWaitsForDto? WaitsFor = null, string? LookAgainOn = null);

/// <summary>
/// The question a parked ticket waits for. Both are null where the reader may not see the ticket the question
/// is asked on: the wait exists, and no more is said of it.
/// </summary>
/// <param name="IssueKey">The key of the ticket the question is asked on.</param>
/// <param name="Body">The question, as it was asked.</param>
/// <param name="Answered">The newest answer to the question, or null where it is still open. Trailing and defaulted.</param>
public record ParkedWaitsForDto(string? IssueKey, string? Body, ParkedAnsweredDto? Answered = null);

/// <summary>
/// The newest answer to a parked ticket's question. <see cref="By"/> and <see cref="Body"/> are both null
/// where the reader may not see the ticket the question is asked on; <see cref="At"/> always leaves, so a
/// reader who cannot see the answer can still see how long ago it was given.
/// </summary>
/// <param name="At">When the answer was given.</param>
/// <param name="By">Who gave it, as a name. Null where the reader may not see the ticket the question is asked on.</param>
/// <param name="Body">The answer, as it was given. Null where the reader may not see the ticket the question is asked on.</param>
public record ParkedAnsweredDto(DateTimeOffset At, string? By, string? Body);

/// <summary>
/// One split of a ticket, read off history, so it outlives the pause.
/// </summary>
/// <param name="Kind"><c>to</c>: this ticket stayed and the rest waits in <paramref name="OtherKey"/>. <c>from</c>: this ticket is the rest, split from <paramref name="OtherKey"/>.</param>
/// <param name="At">When the split happened.</param>
/// <param name="OtherKey">The key of the other half. Null where the reader may not see it.</param>
public record SplitLineageDto(string Kind, DateTimeOffset At, string? OtherKey);

/// <summary>The names <see cref="SplitLineageDto.Kind"/> takes.</summary>
public static class SplitLineageKinds
{
    public const string To = "to";
    public const string From = "from";
}

/// <summary>
/// Whether open human work can be started, and every reason it cannot. Open human work is an issue whose
/// effective <c>humanWork</c> is <c>human</c> and whose column is neither done nor deferred. A pause is a
/// reason too, and is read off <see cref="ParkedDto"/> beside this.
/// </summary>
/// <param name="Ready">True where the issue is not paused, has no start date ahead and waits on nothing.</param>
/// <param name="StartsAt">The issue's own start date while it is still ahead, else null.</param>
/// <param name="WaitsOn">The keys of the open issues it waits on - its own, or the nearest ancestor's - that the reader may see.</param>
/// <param name="WaitsOnFrom">The ancestor whose dependencies these are; null where they are the issue's own, or the ancestor is beyond the reader's scope.</param>
/// <param name="WaitsOnBeyondScope">True where it also waits on an issue the reader cannot see.</param>
public record HumanWorkStateDto(bool Ready, string? StartsAt, IReadOnlyList<string> WaitsOn, string? WaitsOnFrom, bool WaitsOnBeyondScope);

/// <summary>The names <see cref="ParkedDto.Pause"/> takes.</summary>
public static class ParkedPauses
{
    public const string Own = "own";
    public const string Ancestor = "ancestor";
    public const string Project = "project";
}

/// <summary>
/// How long a card normally stands in one column: the ninetieth percentile of
/// the stays that ended over the last thirty days, across every project.
/// </summary>
/// <param name="StatusId">The column.</param>
/// <param name="Seconds">The normal, in seconds, or null where the column has fewer than ten stays to go on.</param>
public record ColumnNormalDto(int StatusId, long? Seconds);

/// <summary>
/// How many cards one terminal column holds for one project, inside the done horizon. Sent with a limited board
/// read, so a client that was handed only the newest cards can still say how many the column holds in all.
/// </summary>
/// <param name="StatusId">The terminal column.</param>
/// <param name="ProjectKey">The project the cards belong to.</param>
/// <param name="Count">The cards the column holds for that project, inside the horizon.</param>
public record TerminalCountDto(int StatusId, string ProjectKey, int Count);

/// <summary>
/// How full the WIP section is right now, the shape <c>GET /board</c> carries
/// and <c>hatch board</c> prints its lines from. Not <see cref="WipSectionDto"/>:
/// that is the settings route's shape (a nullable limit, no load); this one
/// carries a load for every slice, whether or not it has a limit.
/// </summary>
/// <param name="StatusIds">The counted columns, in board order. Never includes a deferred or terminal column, whatever it is flagged.</param>
/// <param name="Slices">Always two entries, <c>story,bug</c> then <c>epic</c>.</param>
/// <param name="Projects">One row per project with a decisions limit that the reader may see, owing nothing included. Null where no project has a limit. Present even on a board with no WIP-flagged column, where <paramref name="StatusIds"/> is empty and both slices have no limit.</param>
public record WipDto(IReadOnlyList<int> StatusIds, IReadOnlyList<WipSliceLoadDto> Slices, IReadOnlyList<WipProjectDto>? Projects = null);

/// <summary>What one project with a decisions limit owes a person, against that limit.</summary>
/// <param name="ProjectKey">The project's key.</param>
/// <param name="Owed">How many decisions the project owes: <paramref name="Questions"/> plus <paramref name="PullRequests"/>.</param>
/// <param name="Limit">The project's decisions limit.</param>
/// <param name="Questions">The issue key of each waiting question, one entry per question, so a key may repeat.</param>
/// <param name="PullRequests">The issue key of each pull request waiting on an approver.</param>
public record WipProjectDto(string ProjectKey, int Owed, int Limit, IReadOnlyList<string> Questions, IReadOnlyList<string> PullRequests);

/// <summary>One slice's load against its limit, or against no limit at all.</summary>
/// <param name="Types">The issue types this slice counts.</param>
/// <param name="Limit">How many issues of <paramref name="Types"/> may sit across the counted columns at once, or null for no limit.</param>
/// <param name="Load">How many counted issues are on the board right now - inside the section, plus <paramref name="ClaimedInbound"/>.</param>
/// <param name="ClaimedInbound">Of <paramref name="Load"/>, how many are outside the section but claimed and on their way in.</param>
/// <param name="Parked">
/// How many issues the load would have counted are parked - waiting on a person or on a runner nobody has - one per
/// line of the tree, across every project, the reader's own or not. Their slots are given back, so
/// <c>Load + Parked</c> is the old load, except where a parked issue's own counted descendant keeps the line.
/// </param>
/// <param name="ParkedIssues">
/// The parked issues the reader may see, ordered as the queue is: tier, rank, id. Shorter than
/// <paramref name="Parked"/> where a project is out of the reader's sight. Null where none was read.
/// </param>
/// <param name="PerRunner">The multiple of runners <paramref name="Limit"/> is set as, or null where it is a fixed number.</param>
/// <param name="Runners">How many runners <paramref name="Limit"/> was resolved against; null where it is not a multiple.</param>
public record WipSliceLoadDto(
    IReadOnlyList<string> Types, int? Limit, int Load, int ClaimedInbound,
    int Parked = 0, IReadOnlyList<ParkedIssueDto>? ParkedIssues = null, int? PerRunner = null, int? Runners = null);

/// <summary>One parked issue, as the board's <c>wip</c> block lists it.</summary>
/// <param name="Key">The issue's key.</param>
/// <param name="Title">The issue's title.</param>
/// <param name="Why">One of five fixed sentences: the first reason that applies to the issue.</param>
public record ParkedIssueDto(string Key, string Title, string Why);

// ---- The importer ----

/// <summary>
/// How far along an imported node is, before it is matched to a column. The
/// parser reads a shape and this names it; the import endpoint is the only
/// thing that knows which status row a shape lands in, because column names are
/// the operator's to change.
/// </summary>
public enum PlanState
{
    Todo,
    InProgress,
    Done,
}

/// <summary>One checkbox from a plan.</summary>
public record ParsedTask(string Title, string Description, PlanState State);

/// <summary>One <c>## Phase</c> section: its heading, its prose, and its checkboxes.</summary>
public record ParsedStory(string Title, string Description, PlanState State, IReadOnlyList<ParsedTask> Tasks);

/// <summary>
/// One uploaded plan file, as the issues it would become. Handed back by
/// <c>preview</c> and handed in again to <c>import</c> unchanged - so what the
/// operator approved on screen is exactly what gets written, with no second
/// parse in between to disagree with the first.
/// </summary>
public record ParsedEpic(
    string Filename,
    string Title,
    string Description,
    PlanState State,
    IReadOnlyList<ParsedStory> Stories);

/// <summary>
/// One plan typed or pasted straight into the page, rather than uploaded as a
/// file. The same document by the time the parser sees it - which is the point:
/// a plan that only ever existed in somebody's clipboard should reach the board
/// by the same road as one that lives in <c>docs/plans</c>, not by a second
/// implementation of the same reading.
/// </summary>
/// <param name="Title">
/// What this document is called. It plays the part a filename plays for an
/// upload: the name every imported issue's provenance line carries, and the
/// epic's own title when the body has no <c>#</c> heading of its own.
/// </param>
/// <param name="Body">The markdown, exactly as the file would have held it.</param>
public record PastedPlan(string Title, string Body);

/// <param name="Docs">The trees from <c>preview</c>, whichever of them the operator kept.</param>
public record ImportRequest(int ProjectId, IReadOnlyList<ParsedEpic> Docs);

/// <param name="Key">The epic's display key, so the result list can link to what it made.</param>
public record ImportedEpicDto(string Filename, string Key, string Title, int StoryCount, int TaskCount);

public record ImportResultDto(IReadOnlyList<ImportedEpicDto> Epics, int IssueCount);

// ---- Playbooks ----

/// <summary>
/// Claude Code's own built-in tools, by their canonical names - read off
/// <c>https://code.claude.com/docs/en/tools-reference</c> (the "Tool" column,
/// canonical names per <c>docs/en/permissions</c>) and confirmed live against
/// the installed CLI. A denied-tools list draws from this set; re-pull the
/// docs page rather than trusting this list if a newer CLI is installed by
/// the time this is read again - names drift between releases.
/// </summary>
public static class ClaudeTools
{
    public static readonly string[] BuiltIn =
    [
        "Agent", "Artifact", "ArtifactCheck", "ArtifactComments", "ArtifactData", "AskUserQuestion", "Bash",
        "CronCreate", "CronDelete", "CronList", "DesignSync", "Edit", "EndConversation", "EnterPlanMode",
        "EnterWorktree", "ExitPlanMode", "ExitWorktree", "Glob", "Grep", "ListAgents", "ListMcpResourcesTool",
        "LSP", "Monitor", "NotebookEdit", "PowerShell", "PushNotification", "Read", "ReadMcpResourceTool",
        "RemoteTrigger", "ReportFindings", "ScheduleWakeup", "SendFeedback", "SendMessage", "SendUserFile",
        "ShareOnboardingGuide", "Skill", "SubagentHandback", "TaskCreate", "TaskGet", "TaskList", "TaskOutput",
        "TaskStop", "TaskUpdate", "TodoWrite", "ToolSearch", "WaitForMcpServers", "WebFetch", "WebSearch",
        "Workflow", "Write",
    ];
}

/// <summary>One row of the matrix: a transition, the types and shape it speaks for, and what to spend on them.</summary>
/// <param name="Types">Empty means every type.</param>
/// <param name="Shape">One of "any", "leaf" or "parent" - whether the issue's children are consulted.</param>
/// <param name="DeniedTools">Empty means every tool.</param>
/// <param name="AnswersQuestions">
/// A row a session runs on to answer one question. The ordinary match never returns it, and it is never also a check.
/// </param>
/// <param name="WorksOutChanges">
/// A row a session runs on to work out what a change to an ambition does to its epics in flight. The ordinary
/// match never returns it, and it is never also a check or a row that answers questions.
/// </param>
/// <param name="ShapesAmbition">
/// A row a session runs on to shape a draft ambition: its title, its description and its capabilities. The ordinary
/// match never returns it, and it is never also a check, a row that answers questions or a row that works out changes.
/// </param>
/// <param name="Designs">
/// A row a session runs on to design a ticket before it is broken down: the flows, the pictures and the direction,
/// written into its Specification. The ordinary match never returns it, and it is never also a check, a row that
/// answers questions, a row that works out changes or a row that shapes an ambition.
/// </param>
/// <param name="Splits">
/// A row a session runs on to split a ticket in two: what stays, and what is parked until an answer comes. The board
/// reads neither of its columns, and the ordinary match never returns it. It is never also a check, a row that answers
/// questions, a row that works out changes, a row that shapes an ambition or a row that designs. Only a person sets it.
/// </param>
/// <param name="Source">
/// Which layer the row that matched came from: <c>"board"</c>, <c>"project"</c>
/// (today's own-project-row case) or <c>"file"</c>, a row read off a repo-sourced
/// project's own <c>.hatch/playbooks.yaml</c> copy.
/// </param>
public record PlaybookDto(
    int Id,
    int FromStatusId,
    string FromStatusName,
    int ToStatusId,
    string ToStatusName,
    IReadOnlyList<string> Types,
    string Shape,
    string Prompt,
    string? DefaultPrompt,
    string Model,
    string Effort,
    int? Budget,
    int? BriefLimit,
    IReadOnlyList<string> DeniedTools,
    bool IsCheck,
    DateTimeOffset UpdatedAt,
    int? ProjectId,
    string? ProjectKey,
    string? ProjectName,
    string Source = "board",
    int? QuietLimitSeconds = null,
    string? UnreachableReason = null,
    int? MaxRunSeconds = null,
    string? LocalModel = null,
    bool AnswersQuestions = false,
    bool WorksOutChanges = false,
    bool ShapesAmbition = false,
    bool Designs = false,
    bool Splits = false);

/// <summary>
/// The repo copy a dispatch was judged against - <see cref="Path"/> is always
/// <c>.hatch/playbooks.yaml</c>, carried for a client with no access to that
/// constant - whenever the project is repo-sourced and a copy was found.
/// </summary>
public record PlaybookFileReferenceDto(string Path, string Canonical, string Trunk, string Sha, string Hash);

/// <summary>
/// One row of the board-wide local-models table: an Ollama id, and what it
/// costs to run. <c>GET /api/runners</c> and a heartbeat's own answer each
/// read the table to say which ids fit an Ollama runner's own machine - see
/// <c>Hatch.Api.Modules.Hatch.LocalModelFit</c>.
/// </summary>
/// <param name="ContextLengthTokens">How many tokens of context this model holds.</param>
/// <param name="MemoryFootprintBytes">How much accelerator memory a copy of this model takes, in bytes.</param>
public record LocalModelDto(
    int Id,
    string OllamaId,
    int ContextLengthTokens,
    long MemoryFootprintBytes,
    string CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>A new row for the local-models table - <see cref="LocalModelDto"/>'s own fields, before they are given.</summary>
public record LocalModelCreateRequest(
    string OllamaId,
    int ContextLengthTokens,
    long MemoryFootprintBytes);

/// <summary>
/// How many millions of tokens this row budgets. Null means no budget (on
/// create) or leaves it alone (on patch); <c>""</c> or whitespace clears it;
/// a parsed positive integer sets it - the same three states
/// <see cref="IssueWipLimitRequest.Limit"/> carries.
/// </summary>
/// <param name="BriefLimit">
/// The brief's limit, in characters. Null means none (on create) or leaves
/// it alone (on patch); <c>""</c> or whitespace clears it; a parsed positive
/// integer sets it - the same three states <paramref name="Budget"/> carries.
/// </param>
/// <param name="QuietLimitSeconds">
/// The seconds a claim under this row may go without a word. Null means none
/// (on create) or leaves it alone (on patch); <c>""</c> or whitespace clears
/// it; a parsed positive integer sets it - the same three states
/// <paramref name="Budget"/> carries.
/// </param>
/// <param name="DeniedTools">Empty means every tool. Null leaves it alone on patch; <c>[]</c> clears it.</param>
/// <param name="ProjectId">
/// The one project this row speaks for, named despite its type - a string,
/// not an int, for the same three-state shape <paramref name="Budget"/>
/// carries. Null means board-wide (on create) or leaves it alone (on patch);
/// <c>""</c> or whitespace hands it back to the whole board; a parsed
/// positive integer names a project.
/// </param>
/// <param name="IsCheck">Null means false (on create) or leaves it alone (on patch).</param>
/// <param name="AnswersQuestions">
/// Null means false (on create) or leaves it alone (on patch). A row is a check, answers questions, works out
/// changes, shapes an ambition or designs - never more than one.
/// </param>
/// <param name="WorksOutChanges">
/// Null means false (on create) or leaves it alone (on patch). A row is a check, answers questions, works out
/// changes, shapes an ambition or designs - never more than one.
/// </param>
/// <param name="ShapesAmbition">
/// Null means false (on create) or leaves it alone (on patch). A row is a check, answers questions, works out
/// changes, shapes an ambition or designs - never more than one.
/// </param>
/// <param name="Designs">
/// Null means false (on create) or leaves it alone (on patch). A row is a check, answers questions, works out
/// changes, shapes an ambition or designs - never more than one.
/// </param>
/// <param name="Splits">
/// Null means false (on create) or leaves it alone (on patch). A row is a check, answers questions, works out
/// changes, shapes an ambition, designs or splits - never more than one.
/// </param>
/// <param name="MaxRunSeconds">
/// The seconds a session under this row may run before it is cut off. Null
/// means none (on create) or leaves it alone (on patch); <c>""</c> or
/// whitespace clears it; a parsed positive integer sets it - the same three
/// states <paramref name="Budget"/> carries.
/// </param>
/// <param name="LocalModel">
/// The Ollama id a move under this row runs on when it runs locally. Null or
/// blank means none (on create); a <c>name:tag</c> id sets it - an alias or
/// another agent's id is refused.
/// </param>
public record PlaybookCreateRequest(
    int FromStatusId,
    int ToStatusId,
    IReadOnlyList<string>? Types,
    string Prompt,
    string? Model,
    string? Effort,
    string? Budget = null,
    string? BriefLimit = null,
    string? Shape = null,
    IReadOnlyList<string>? DeniedTools = null,
    string? ProjectId = null,
    bool? IsCheck = null,
    string? QuietLimitSeconds = null,
    string? MaxRunSeconds = null,
    string? LocalModel = null,
    bool? AnswersQuestions = null,
    bool? WorksOutChanges = null,
    bool? ShapesAmbition = null,
    bool? Designs = null,
    bool? Splits = null);

/// <summary>Null leaves a field alone, as everywhere else in Hatch.</summary>
/// <param name="Prompt">
/// Null leaves it alone; <c>""</c> or whitespace hands the row back to its
/// prescribed text, and is refused where the row has none, in the same sentence
/// a missing prompt is refused in on create; a value sets it, unless it is
/// byte-identical to the prescribed text, in which case the override clears -
/// the three states <paramref name="Budget"/> carries, except that "unchanged"
/// here means the prescribed text rather than nothing.
/// </param>
/// <param name="BriefLimit">
/// The brief's limit, in characters. Null leaves it alone; <c>""</c> or
/// whitespace clears it; a parsed positive integer sets it - the same three
/// states <paramref name="Budget"/> carries.
/// </param>
/// <param name="QuietLimitSeconds">
/// The seconds a claim under this row may go without a word. Null leaves it
/// alone; <c>""</c> or whitespace clears it; a parsed positive integer sets
/// it - the same three states <paramref name="Budget"/> carries.
/// </param>
/// <param name="DeniedTools">Empty means every tool. Null leaves it alone; <c>[]</c> clears it.</param>
/// <param name="ProjectId">
/// The one project this row speaks for. Null leaves it alone; <c>""</c> or
/// whitespace hands it back to the whole board; a parsed positive integer
/// names a project - the same three states <paramref name="Budget"/> carries.
/// </param>
/// <param name="IsCheck">Null leaves it alone.</param>
/// <param name="AnswersQuestions">
/// Null leaves it alone. A row is a check, answers questions, works out changes, shapes an ambition or designs - never more
/// than one.
/// </param>
/// <param name="WorksOutChanges">
/// Null leaves it alone. A row is a check, answers questions, works out changes, shapes an ambition or designs - never more
/// than one.
/// </param>
/// <param name="ShapesAmbition">
/// Null leaves it alone. A row is a check, answers questions, works out changes, shapes an ambition or designs -
/// never more than one.
/// </param>
/// <param name="Designs">
/// Null leaves it alone. A row is a check, answers questions, works out changes, shapes an ambition or designs -
/// never more than one.
/// </param>
/// <param name="Splits">
/// Null leaves it alone. A row is a check, answers questions, works out changes, shapes an ambition, designs or splits -
/// never more than one.
/// </param>
/// <param name="MaxRunSeconds">
/// The seconds a session under this row may run before it is cut off. Null
/// leaves it alone; <c>""</c> or whitespace clears it; a parsed positive
/// integer sets it - the same three states <paramref name="Budget"/> carries.
/// </param>
/// <param name="LocalModel">
/// The Ollama id a move under this row runs on when it runs locally. Null
/// leaves it alone; <c>""</c> or whitespace clears it; a <c>name:tag</c> id
/// sets it - an alias or another agent's id is refused.
/// </param>
public record PlaybookPatchRequest(
    int? FromStatusId,
    int? ToStatusId,
    IReadOnlyList<string>? Types,
    string? Prompt,
    string? Model,
    string? Effort,
    string? Budget = null,
    string? BriefLimit = null,
    string? Shape = null,
    IReadOnlyList<string>? DeniedTools = null,
    string? ProjectId = null,
    bool? IsCheck = null,
    string? QuietLimitSeconds = null,
    string? MaxRunSeconds = null,
    string? LocalModel = null,
    bool? AnswersQuestions = null,
    bool? WorksOutChanges = null,
    bool? ShapesAmbition = null,
    bool? Designs = null,
    bool? Splits = null);

/// <summary>
/// One change in a proposal submission: the playbook, then every field
/// <see cref="PlaybookPatchRequest"/> takes (null leaves a field alone).
/// </summary>
public record PlaybookProposalChangeRequest(
    int PlaybookId,
    int? FromStatusId = null,
    int? ToStatusId = null,
    IReadOnlyList<string>? Types = null,
    string? Prompt = null,
    string? Model = null,
    string? Effort = null,
    string? Budget = null,
    string? BriefLimit = null,
    string? Shape = null,
    IReadOnlyList<string>? DeniedTools = null,
    string? ProjectId = null,
    bool? IsCheck = null,
    string? LocalModel = null,
    bool? AnswersQuestions = null,
    bool? WorksOutChanges = null,
    bool? ShapesAmbition = null,
    bool? Designs = null,
    bool? Splits = null)
{
    /// <summary>The fields alone, in <see cref="PlaybookPatchRequest"/>'s own shape.</summary>
    public PlaybookPatchRequest ToPatch() => new(
        FromStatusId: FromStatusId,
        ToStatusId: ToStatusId,
        Types: Types,
        Prompt: Prompt,
        Model: Model,
        Effort: Effort,
        Budget: Budget,
        BriefLimit: BriefLimit,
        Shape: Shape,
        DeniedTools: DeniedTools,
        ProjectId: ProjectId,
        IsCheck: IsCheck,
        LocalModel: LocalModel,
        AnswersQuestions: AnswersQuestions,
        WorksOutChanges: WorksOutChanges,
        ShapesAmbition: ShapesAmbition,
        Designs: Designs,
        Splits: Splits);

    /// <summary>Whether any of the eighteen patch fields is present - <c>""</c> and an empty list count.</summary>
    public bool NamesAField =>
        FromStatusId is not null || ToStatusId is not null || Types is not null || Prompt is not null ||
        Model is not null || Effort is not null || Budget is not null || BriefLimit is not null ||
        Shape is not null || DeniedTools is not null || ProjectId is not null || IsCheck is not null ||
        LocalModel is not null || AnswersQuestions is not null || WorksOutChanges is not null ||
        ShapesAmbition is not null || Designs is not null || Splits is not null;
}

/// <summary>A session's proposal: why, the ticket it was working, and the changes.</summary>
public record PlaybookProposalRequest(
    string? Reason,
    string? IssueKey,
    IReadOnlyList<PlaybookProposalChangeRequest>? Changes);

/// <param name="PlaybookId">Null once the playbook has been deleted; <paramref name="Before"/> still says what it was.</param>
/// <param name="ChangedFields">
/// Which fields differ between <paramref name="Before"/> and <paramref name="After"/>, from a fixed vocabulary
/// in this order: <c>fromStatusId, toStatusId, types, shape, prompt, model, localModel, effort, budget, briefLimit,
/// deniedTools, isCheck, answersQuestions, worksOutChanges, shapesAmbition, designs, projectId</c>.
/// </param>
/// <param name="OutOfDate">Whether the playbook has changed since the proposal was made.</param>
public record PlaybookProposalChangeDto(
    int Id,
    int? PlaybookId,
    PlaybookDto Before,
    PlaybookDto After,
    IReadOnlyList<string> ChangedFields,
    bool OutOfDate,
    string? OutOfDateReason);

public record PlaybookProposalDto(
    int Id,
    string Reason,
    string? IssueKey,
    string Author,
    string State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? DecidedBy,
    IReadOnlyList<PlaybookProposalChangeDto> Changes);

/// <param name="ProposalIds">Every id the caller's page showed as pending; a mismatch against what is actually pending is refused.</param>
public record PlaybookProposalDecisionRequest(IReadOnlyList<int>? ProposalIds);

public record PlaybookProposalRejectResponse(int Rejected);

public record PlaybookProposalApproveResponse(int Approved, IReadOnlyList<PlaybookDto> Playbooks);

/// <summary>
/// What one issue overrides its playbooks with. Null leaves a field alone and
/// <c>""</c> hands it back to the playbook, as everywhere else in Hatch; the
/// two fields are independent, so an issue may carry a model and no effort.
/// </summary>
/// <remarks>
/// Its own request, and its own route, because
/// <see cref="IssuesController"/> accepts a key and this must
/// not - see <see cref="IssuePlaybookController"/>. There is no prompt here on
/// purpose: a prompt is the <em>method</em> for a transition, and a per-issue
/// method is a paragraph, which is what a description is.
/// </remarks>
public record IssuePlaybookRequest(string? Model, string? Effort);

/// <summary>
/// Set, change or clear an issue's planning pick and coding pick. Null leaves a
/// field alone; <c>""</c> or whitespace clears it. A model is haiku, sonnet or
/// opus and an effort is low, medium, high, xhigh or max. A person at the
/// browser may write any of them. An API key may only where the project's owner
/// turned it on, and then only to set a pick where there is none or to lower
/// one - see <see cref="IssuePicksController"/>.
/// </summary>
public record IssuePicksRequest(string? PlanningModel, string? PlanningEffort, string? CodingModel, string? CodingEffort);

/// <summary>
/// How many of an epic's stories may run at once. Null leaves it alone, and
/// <c>""</c> clears it to no limit - the same bulk rule every other
/// clearable field in Hatch follows.
/// </summary>
public record IssueWipLimitRequest(string? Limit);

/// <summary>
/// An ambition's budget, in dollars. Null leaves it alone, and <c>""</c> clears
/// it to no budget - the same rule <see cref="IssueWipLimitRequest"/> follows.
/// Text rather than a number so that a blank can mean clear.
/// </summary>
public record IssueBudgetRequest(string? Amount);

/// <summary>
/// What an ambition may cost and what it has cost. Spent is worked out on each
/// read from the work log across the whole tree beneath the ambition.
/// </summary>
/// <param name="BudgetUsd">The budget, or null when a person has set none.</param>
/// <param name="SpentUsd">The summed cost of every priced session on the ambition and beneath it.</param>
/// <param name="UnpricedSessions">How many sessions carried no price, and so added nothing to <paramref name="SpentUsd"/>.</param>
/// <param name="Spent">True when there is a budget and <paramref name="SpentUsd"/> has reached it.</param>
public record IssueBudgetDto(decimal? BudgetUsd, decimal SpentUsd, int UnpricedSessions, bool Spent);

/// <summary>
/// Who an issue is to belong to. Both fields null is the unassign; exactly one
/// of them is refused with a sentence, because a kind with no id is a request
/// that meant something and did not say what.
/// </summary>
/// <remarks>
/// What you read is what you write: this is <see cref="AssigneeDto"/> minus the
/// name, so no client has to learn two shapes for one fact. The name is the
/// directory's to say and not a caller's to assert - a request naming a person
/// "Nathan" who is really somebody else would be a second source of truth about
/// a row this process owns.
/// </remarks>
public record AssigneeRequest(string? Kind, Guid? Id);

/// <summary>
/// Whether this one goes first. One required boolean, so the same route both
/// marks and unmarks and the caller says which it meant.
/// </summary>
/// <remarks>
/// Not a toggle, deliberately. A control that sent "the other one" would race
/// two browsers looking at the same card into flipping it back and forth, and
/// the answer to "is this expedited now" would depend on which request landed
/// second rather than on what anybody pressed. The client reads the state, and
/// sends the state it wants.
/// </remarks>
public record ExpediteRequest(bool Expedited);

/// <summary>
/// The level to set, by name - <c>"inherit"</c>, <c>"economy"</c>,
/// <c>"normal"</c>, <c>"expedited"</c> or <c>"emergency"</c> - see
/// <see cref="PriorityLevels"/>. <c>"inherit"</c> stores null: the issue sets
/// no level of its own, and the walk passes through it to the nearest
/// ancestor that does. <c>"normal"</c> stores a real Normal, which the walk
/// stops at the same as any other level. One required string
/// rather than a boolean, for the same reason <see cref="ExpediteRequest"/> is
/// one required boolean: the same route both marks and unmarks, and the
/// caller says which it meant.
///
/// <paramref name="From"/> is the level the caller believes the issue holds of
/// its own. Where it is sent and the issue holds another, the write is refused
/// with a 409 and nothing changes - what a move's <c>fromStatusId</c> is for,
/// and what an Undo of a parking sends.
/// </summary>
public record PriorityRequest(string Priority, string? From = null);

/// <summary>
/// The day to look again at a parked ticket: a bare <c>yyyy-MM-dd</c>, or empty (or null) to clear it.
/// </summary>
public record LookAgainRequest(string? On);

/// <summary>
/// Whether this issue is carried past a column marked <em>Express skips</em>
/// with no session, as long as it has no unanswered question. One required
/// boolean, for the same reason as <see cref="ExpediteRequest"/>: the same
/// route both marks and unmarks, and the caller says which it meant.
/// </summary>
public record ExpressRequest(bool Express);

/// <summary>
/// A story's one-PR override: <c>"on"</c>, <c>"off"</c> or <c>"inherit"</c>
/// (the project's default). A string rather than a nullable boolean, because
/// a JSON null and an absent field read the same on the wire and "inherit"
/// should be something the caller says.
/// </summary>
public record OnePrRequest(string Value);

/// <summary>A write to which runners may implement an issue's own work - see <see cref="EfHatchIssue.RunnerTags"/>.</summary>
public record IssueRunnerTagsWriteRequest(IReadOnlyList<string> Tags);

/// <summary>
/// An issue's release note. Null, empty or whitespace clears it.
/// </summary>
/// <param name="Note">The note, markdown. Trimmed before it is stored.</param>
public record ReleaseNoteRequest(string? Note)
{
    /// <summary>
    /// The longest note the server will accept, measured after trimming. Here
    /// rather than on the entity because both sides of the wire need it: the
    /// API refuses a longer one from a person, and the runner clips a
    /// session's note to fit rather than losing it to a 400.
    /// </summary>
    public const int MaxLength = 2000;
}

/// <summary>
/// The words for a project's progress report. Null, empty or whitespace clears them.
/// </summary>
/// <param name="Note">The note, plain text. Trimmed before it is stored.</param>
public record ProjectReportNoteRequest(string? Note)
{
    /// <summary>The longest note the server will accept, measured after trimming.</summary>
    public const int MaxLength = 1000;
}

/// <summary>A project's report note as its own routes answer it. All three are null where none is written.</summary>
/// <param name="Note">The note, plain text, served as stored. No reader may render it as markdown or HTML.</param>
/// <param name="WrittenBy">The name of the person who last saved it.</param>
/// <param name="WrittenAt">When it was last saved.</param>
public record ProjectReportNoteDto(string? Note, string? WrittenBy, DateTimeOffset? WrittenAt);

/// <summary>One known pre-existing failure on a project, as its routes answer it.</summary>
/// <param name="Id">The record's id, for retiring it.</param>
/// <param name="Name">The test or check that fails, one line.</param>
/// <param name="Summary">What it looks like and why it is unrelated to a change. Plain text.</param>
/// <param name="Where">The platform or environment it fails on, where it is not everywhere.</param>
/// <param name="Evidence">How it was confirmed, for instance a ticket key and a command.</param>
/// <param name="ConfirmedBy">The name of whoever last recorded or re-confirmed it.</param>
/// <param name="ConfirmedAt">When it was last recorded or re-confirmed.</param>
/// <param name="RetiredBy">The name of whoever retired it. Null while it is active.</param>
/// <param name="RetiredAt">When it was retired. Null while it is active.</param>
/// <param name="RetiredNote">Why it was retired. Null while it is active, and where no reason was given.</param>
public record KnownFailureDto(
    int Id,
    string Name,
    string Summary,
    string? Where,
    string Evidence,
    string ConfirmedBy,
    DateTimeOffset ConfirmedAt,
    string? RetiredBy,
    DateTimeOffset? RetiredAt,
    string? RetiredNote);

/// <summary>Records a known failure on a project, or re-confirms the active one of the same name.</summary>
/// <param name="Name">The test or check that fails. Trimmed; one line.</param>
/// <param name="Summary">What it looks like and why it is unrelated to a change. Plain text.</param>
/// <param name="Where">The platform or environment, where it is not everywhere. Optional.</param>
/// <param name="Evidence">How it was confirmed.</param>
public record KnownFailureRequest(string? Name, string? Summary, string? Where, string? Evidence)
{
    /// <summary>The longest name the server will accept, measured after trimming.</summary>
    public const int MaxName = 200;

    /// <summary>The longest summary the server will accept, measured after trimming.</summary>
    public const int MaxSummary = 1000;

    /// <summary>The longest where the server will accept, measured after trimming.</summary>
    public const int MaxWhere = 100;

    /// <summary>The longest evidence the server will accept, measured after trimming.</summary>
    public const int MaxEvidence = 500;
}

/// <summary>The tests one finished run of a repository's checks passed only on a second try.</summary>
/// <param name="Remote">The repository the run was for, in any spelling of its remote.</param>
/// <param name="RunId">The forge's id for the run: 1 to 100 letters, digits, <c>-</c>, <c>_</c> and <c>.</c>.</param>
/// <param name="RunUrl">An absolute http or https link to the run.</param>
/// <param name="Branch">The branch the run was on, where known.</param>
/// <param name="RanAt">When the run finished.</param>
/// <param name="Cases">The tests that needed a second try, 1 to <see cref="MaxCases"/>.</param>
/// <param name="Runner">The runner reporting it.</param>
public record SecondTriesRequest(
    string Remote, string RunId, string RunUrl, string? Branch, DateTimeOffset RanAt,
    IReadOnlyList<SecondTryCase> Cases, string? Runner = null)
{
    /// <summary>The most cases one request may name.</summary>
    public const int MaxCases = 50;

    /// <summary>The longest run id the server will accept.</summary>
    public const int MaxRunId = 100;

    /// <summary>The longest run link the server will accept.</summary>
    public const int MaxRunUrl = 2000;

    /// <summary>A longer branch name is cut to this.</summary>
    public const int MaxBranch = 255;
}

/// <summary>One test that failed and then passed within a run.</summary>
/// <param name="Name">The test's full name, one line, at most <see cref="MaxName"/> characters.</param>
/// <param name="Error">What the first try failed with. Cut to <see cref="MaxError"/> characters.</param>
public record SecondTryCase(string Name, string? Error = null)
{
    /// <summary>The longest name the server will accept, measured after trimming.</summary>
    public const int MaxName = 500;

    /// <summary>A longer error is cut to this.</summary>
    public const int MaxError = 4000;
}

/// <summary>What the board did with one case of a <see cref="SecondTriesRequest"/>.</summary>
/// <param name="Case">The test's name, trimmed.</param>
/// <param name="Outcome">One of <see cref="SecondTryOutcomes"/>.</param>
/// <param name="IssueKey">The ticket the run is linked to, where it is.</param>
public record SecondTryOutcomeDto(string Case, string Outcome, string? IssueKey = null);

/// <summary>The words <see cref="SecondTryOutcomeDto.Outcome"/> may hold.</summary>
public static class SecondTryOutcomes
{
    /// <summary>Stored, and no ticket yet.</summary>
    public const string Recorded = "recorded";

    /// <summary>A bug was filed for the case.</summary>
    public const string Filed = "filed";

    /// <summary>The run was added to a ticket that was already open.</summary>
    public const string Added = "added";

    /// <summary>A bug is owed, and the project has had its bugs for the day.</summary>
    public const string Capped = "capped";

    /// <summary>This run was reported for this case before; nothing was written.</summary>
    public const string Known = "known";

    /// <summary>The project files no such bugs; nothing was written.</summary>
    public const string Off = "off";
}

/// <summary>Retires a known failure.</summary>
/// <param name="Note">Why it no longer holds. Optional.</param>
public record KnownFailureRetireRequest(string? Note)
{
    /// <summary>The longest note the server will accept, measured after trimming.</summary>
    public const int MaxNote = 300;
}

/// <summary>A project's report note on a progress row whose period holds the moment it was written.</summary>
/// <param name="Note">The note, plain text, served as stored. No reader may render it as markdown or HTML.</param>
/// <param name="WrittenBy">The name of the person who last saved it.</param>
/// <param name="WrittenAt">When it was last saved.</param>
public record ProjectNoteDto(string Note, string WrittenBy, DateTimeOffset WrittenAt);

/// <summary>
/// An issue's dangerous flag. Empty or whitespace clears it; an absent or null
/// reason is refused, so clearing is something the caller says.
/// </summary>
/// <param name="Reason">Why running the issue is dangerous. Trimmed before it is stored.</param>
public record DangerousRequest(string? Reason)
{
    /// <summary>
    /// The longest reason the server will accept, measured after trimming. Here
    /// rather than on the entity because both sides of the wire need it.
    /// </summary>
    public const int MaxLength = 200;
}

/// <summary>
/// Omitting a runner from an issue. A null or empty reason is stored as no
/// reason, not as a clear.
/// </summary>
/// <param name="Reason">Why the runner is omitted. Trimmed before it is stored.</param>
public record OmitRunnerRequest(string? Reason)
{
    /// <summary>
    /// The longest reason the server will accept, measured after trimming. Here
    /// rather than on the entity because both sides of the wire need it.
    /// </summary>
    public const int MaxLength = 200;
}

/// <summary>
/// An issue's declaration that it finished with no code. Empty or whitespace
/// clears it; an absent or null reason is refused, so clearing is something the
/// caller says.
/// </summary>
/// <param name="Reason">Why the issue needed no code. Trimmed before it is stored.</param>
public record NoCodeRequest(string? Reason)
{
    /// <summary>
    /// The longest reason the server will accept, measured after trimming. Here
    /// rather than on the entity because both sides of the wire need it.
    /// </summary>
    public const int MaxLength = 200;
}

/// <summary>
/// An issue's mark that its plan only buys time, and the issue that fixes the
/// cause. Empty or whitespace clears both; an absent or null reason is
/// refused, so clearing is something the caller says. A cause with no reason is
/// refused.
/// </summary>
/// <param name="Reason">What the stopgap is. Trimmed before it is stored.</param>
/// <param name="CauseKey">The key of the issue that fixes the cause, in the same priority as this one; null or empty leaves the stopgap with no cause.</param>
public record StopgapRequest(string? Reason, string? CauseKey = null)
{
    /// <summary>
    /// The longest reason the server will accept, measured after trimming. Here
    /// rather than on the entity because both sides of the wire need it.
    /// </summary>
    public const int MaxLength = 500;
}

/// <summary>
/// A pull request that is written and waiting to be opened, as an issue
/// carries it. The runner that wrote it is the caller, so it is not here.
/// </summary>
/// <param name="Title">The pull request title; at most <see cref="WaitingPullRequestRequest.MaxTitleLength"/> characters.</param>
/// <param name="Body">The pull request body; at most <see cref="PullRequestEnvelopeWriter.GitHubBodyLimit"/> characters. May be empty.</param>
/// <param name="Branch">The branch it is to be opened from.</param>
/// <param name="Sha">The commit the branch stood at.</param>
/// <param name="Remote">The remote of the repository the branch is in - the checkout's origin, as <c>hatch landed</c> sends it. Null when the writer did not say.</param>
/// <param name="Why">Why it could not be opened where it was written; at most <see cref="WaitingPullRequestRequest.MaxWhyLength"/> characters.</param>
public record WaitingPullRequestRequest(
    string? Title, string? Body, string? Branch, string? Sha, string? Remote, string? Why)
{
    public const int MaxTitleLength = 256;
    public const int MaxWhyLength = 500;
}

/// <summary>A waiting pull request as an issue carries it - see <see cref="WaitingPullRequestRequest"/>.</summary>
/// <param name="Title">The pull request title.</param>
/// <param name="Body">The pull request body.</param>
/// <param name="Branch">The branch it is to be opened from.</param>
/// <param name="Sha">The commit the branch stood at.</param>
/// <param name="Remote">The remote of the repository the branch is in, or null where it was not said.</param>
/// <param name="Runner">The name that wrote it, a person's or an API key's.</param>
/// <param name="Why">Why it could not be opened where it was written.</param>
/// <param name="At">When it was last written or replaced.</param>
/// <param name="Canonical">The board's identity for <paramref name="Remote"/>, folded as every remote is; null where none is stored or it does not fold.</param>
public record WaitingPullRequestDto(
    string Title, string Body, string Branch, string Sha, string? Remote, string Runner, string Why, DateTimeOffset At,
    string? Canonical = null);

/// <summary>
/// The record that an issue came from outside, as stored - see
/// <see cref="EfHatchContribution"/>.
/// </summary>
/// <param name="PullRequestUrl">The pull request it came in as. Null on a mirrored ancestor.</param>
/// <param name="HeadBranch">The pull request's head branch. Null on a mirrored ancestor.</param>
/// <param name="AuthorLogin">Who opened the pull request, as the forge names them.</param>
/// <param name="AuthorAssociation">How the forge relates that author to the repository, in the forge's own word.</param>
/// <param name="FiledAt">When the record was written, by the server's clock.</param>
/// <param name="FiledBy">The name of the credential that wrote it.</param>
/// <param name="OriginInstance">The Hatch the issue was mirrored from, without a trailing slash. Null where it did not come from another Hatch.</param>
/// <param name="OriginProjectKey">The project key on that Hatch.</param>
/// <param name="OriginKey">The issue's key on that Hatch.</param>
/// <param name="EnvelopeVersion">The version of the envelope the pull request carried, where one was read.</param>
/// <param name="EnvelopeNote">Why an envelope could not be read, where it could not.</param>
/// <param name="PreApprovedFor">The name of the project member the issue was pre-approved for when the record was written, because their pull request came in under their forge login with their switch on. Null where nobody was.</param>
public record ContributionDto(
    string? PullRequestUrl,
    string? HeadBranch,
    string AuthorLogin,
    string AuthorAssociation,
    DateTimeOffset FiledAt,
    string FiledBy,
    string? OriginInstance = null,
    string? OriginProjectKey = null,
    string? OriginKey = null,
    int? EnvelopeVersion = null,
    string? EnvelopeNote = null,
    string? PreApprovedFor = null);

/// <summary>
/// A runner's record that an issue came from outside - see
/// <see cref="EfHatchContribution"/>. It is the record minus when and by whom
/// it was filed, which the server stamps from its clock and the caller.
/// </summary>
/// <param name="PullRequestUrl">The pull request it came in as, as the forge shows it. Null for a mirrored ancestor.</param>
/// <param name="HeadBranch">The pull request's head branch. Null for a mirrored ancestor.</param>
/// <param name="AuthorLogin">Who opened the pull request. Required.</param>
/// <param name="AuthorAssociation">The forge's word for how the author relates to the repository, stored as given. Required.</param>
/// <param name="OriginInstance">The Hatch the issue was mirrored from. Given with <paramref name="OriginKey"/> or not at all.</param>
/// <param name="OriginProjectKey">The project key on that Hatch.</param>
/// <param name="OriginKey">The issue's key on that Hatch.</param>
/// <param name="EnvelopeVersion">The version of the envelope that was read.</param>
/// <param name="EnvelopeNote">Why an envelope could not be read.</param>
public record ContributionRequest(
    string? PullRequestUrl,
    string? HeadBranch,
    string? AuthorLogin,
    string? AuthorAssociation,
    string? OriginInstance = null,
    string? OriginProjectKey = null,
    string? OriginKey = null,
    int? EnvelopeVersion = null,
    string? EnvelopeNote = null)
{
    // Here rather than on the entity because both sides of the wire need them;
    // the entity's own columns take their lengths from these.
    public const int MaxPullRequestUrlLength = 500;
    public const int MaxHeadBranchLength = 200;
    public const int MaxAuthorLoginLength = 100;
    public const int MaxAuthorAssociationLength = 40;
    public const int MaxOriginInstanceLength = 500;
    public const int MaxOriginProjectKeyLength = 16;
    public const int MaxOriginKeyLength = 32;
    public const int MaxEnvelopeNoteLength = 500;
}

/// <summary>
/// The level to set, by name - <c>"none"</c>, <c>"express"</c> or
/// <c>"preapproved"</c> - see <see cref="PreApprovalLevels"/>. One required
/// string rather than a boolean, for the same reason <see cref="PriorityRequest"/>
/// is: the same route both raises and lowers, and the caller says which it
/// meant.
/// </summary>
public record PreApprovalRequest(string Level);

/// <summary>
/// The level to set, by name - <c>"none"</c>, <c>"prefer"</c> or
/// <c>"require"</c> - see <see cref="LocalModelLevels"/>. One required string
/// for the same reason <see cref="PreApprovalRequest"/> is.
/// </summary>
public record LocalModelRequest(string Level);

/// <summary>
/// Whether the issue is marked for design. A plain bool: there is nothing to
/// parse, so no value of it is refused.
/// </summary>
public record DesignRequest(bool On);

/// <summary>
/// A person's mark on a ticket to be split. Exactly one of the two is sent: the id of an open question on the
/// ticket that a split would answer, or the words of a new one, which the same save files on the ticket.
/// </summary>
public record SplitRequestBody(long? QuestionId = null, string? Words = null);

/// <summary>
/// A session's refusal of a mark to split: why it will not split the ticket. Written on the ticket as a comment.
/// </summary>
public record SplitDeclinedRequest(string? Reason = null);

/// <summary>
/// Whether the issue is the fix for the project's failing trunks. A plain bool
/// for the same reason <see cref="DesignRequest"/> is.
/// </summary>
public record TrunkFixRequest(bool On);

/// <summary>
/// The level to set, by name - <c>"rewrite"</c>, <c>"tidy"</c> or
/// <c>"locked"</c> - see <see cref="TitleLevels"/>. One required string for the
/// same reason <see cref="LocalModelRequest"/> is.
/// </summary>
public record TitleLevelRequest(string Level);

/// <summary>
/// The level to set on a question, by name - <c>"hold"</c>, <c>"build"</c> or
/// <c>"merge"</c> - see <see cref="QuestionLevels"/>. One required string for
/// the same reason <see cref="PreApprovalRequest"/> is.
/// </summary>
public record QuestionLevelRequest(string Level);

/// <summary>
/// The override to set, by name - <c>"human"</c>, <c>"agent"</c> or
/// <c>"inherit"</c> - see <see cref="EfHatchIssue.HumanWork"/>.
/// </summary>
public record HumanWorkRequest(string Value);

/// <summary>
/// A ticket's note on its human work, what a person looking at the waiting list reads before they start. Each part
/// is optional. It is information and not permission: it changes nothing about who works the ticket. It is the body
/// of <c>PUT .../human-note</c>, which replaces the whole note - all three parts blank clears it - and what
/// <see cref="IssueDto.HumanNote"/> answers, null where there is none.
/// </summary>
/// <param name="Do">What to do, in one or two sentences. Trimmed, with runs of space and newlines made one space.</param>
/// <param name="Minutes">About how long it takes a person, a whole number from <see cref="MinMinutes"/> to <see cref="MaxMinutes"/>.</param>
/// <param name="With">
/// What it is done with: tickets of one project that carry the same words, in any case, are done in one sitting
/// and are one item of the waiting list.
/// </param>
public record HumanNoteDto(string? Do, int? Minutes, string? With)
{
    /// <summary>The longest <see cref="Do"/>, after trimming.</summary>
    public const int MaxDo = 300;

    /// <summary>The longest <see cref="With"/>, after trimming.</summary>
    public const int MaxWith = 60;

    public const int MinMinutes = 1;
    public const int MaxMinutes = 480;
}

/// <summary>
/// The area and level a climb filed an issue for - see <see cref="IssueDto.ClimbLevel"/>. Read from the climb's
/// record each time; nothing is copied onto the issue.
/// </summary>
/// <param name="AreaName">The area's name as it reads now.</param>
/// <param name="Level">The level the issue was filed for, 1 to 9.</param>
/// <param name="LevelName">The project ladder's name for the level, else the house's.</param>
public record IssueClimbLevelDto(long AreaId, string AreaName, int Level, string LevelName);

/// <summary>
/// The sentence an increment leaves behind it, saying why it left this ticket
/// where it found it - see <see cref="EfHatchIssue.StalledAt"/>.
/// </summary>
public record StallRequest(string Why);

/// <summary>
/// Hold the ticket, or resume it - see <see cref="EfHatchIssue.Held"/>. One
/// required boolean, for the same reason as <see cref="ExpressRequest"/>: the
/// same route both marks and unmarks, and the caller says which it meant.
/// </summary>
public record HoldRequest(bool Held);

/// <summary>
/// The picker's rows and the answer to "who am I", in one read.
/// </summary>
/// <remarks>
/// One request rather than two because <em>Assign to me</em> needs both and a
/// browser that inferred the second from a cookie would be a second
/// implementation of who the caller is. <paramref name="Me"/> is null where
/// nobody is signed in, which is the ordinary state of local development with
/// <c>Auth:Enabled</c> false - and the press is simply absent there.
/// </remarks>
/// <param name="Assignees">
/// Every person and every live key, people first and each A→Z. A revoked key is
/// not in it, which is the same predicate that makes an issue already pointing
/// at one read as unassigned.
/// </param>
public record AssigneeDirectoryDto(AssigneeDto? Me, IReadOnlyList<AssigneeDto> Assignees);

/// <summary>
/// One edge: this issue waits on <paramref name="DependsOnKey"/>.
/// </summary>
/// <remarks>
/// Unlike a playbook or a per-issue override, writing one of these is open to a
/// key. A dependency is a statement about the work rather than about an agent's
/// budget, and a planning session that has just filed five stories is exactly
/// who should chain them.
/// </remarks>
public record IssueDependencyRequest(string DependsOnKey);

/// <summary>
/// One capability of an ambition: what has to be true, and how anyone would tell.
/// </summary>
/// <param name="Position">1 to n within the ambition, with no gaps. Null where no ambition drives the capability.</param>
/// <param name="Name">The short name as written: one line, at most 60 characters. Null where none was written.</param>
/// <param name="ShortName">Never blank: the written name, or where there is none, the start of the statement - whole at 60 characters or fewer, otherwise cut at the last word that fits and ended with an ellipsis, 60 characters at most in all.</param>
/// <param name="State">The newest verdict's word, or <c>not_checked</c> with none. Derived on read, never stored.</param>
/// <param name="NewestVerdict">The verdict <paramref name="State"/> was read from, or null.</param>
/// <param name="ServedBy">The keys of every epic that serves this capability, in key order.</param>
/// <param name="ProjectId">The project the capability belongs to. Never 0 on a read from the server.</param>
/// <param name="AmbitionKey">The display key of the ambition that drives it, or null where none does.</param>
/// <param name="AreaId">The area it sits in, or null where it sits in none. Set exactly when <paramref name="Level"/> is.</param>
/// <param name="AreaName">The area's full name: an area under another names the one above it first, <c>Alerts › Email alerts</c>.</param>
/// <param name="Level">The readiness level it is written at, 1 to 9, or null where it sits in no area.</param>
public record CapabilityDto(
    long Id, int? Position, string Statement, string HowToTell, string? Name, string ShortName,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string State, CapabilityVerdictDto? NewestVerdict, IReadOnlyList<string> ServedBy,
    int ProjectId = 0, string? AmbitionKey = null, long? AreaId = null, string? AreaName = null, int? Level = null);

/// <summary>
/// One thing that happened to a capability, as <c>GET /api/capabilities/{id}/events</c> answers it: an
/// <see cref="IssueEventDto"/> with the project, area and capability it is about.
/// </summary>
/// <param name="AreaId">The area the capability sat in; null until areas exist.</param>
/// <param name="CapabilityId">The capability, which may have been removed since.</param>
public record ProjectEventDto(
    long Id, int ProjectId, long? AreaId, long? CapabilityId, string Actor, string Kind, JsonElement? Payload, DateTimeOffset At);

/// <summary>
/// One ambition and where it stands: its stage and what it needs next, its
/// capabilities counted four ways, and the epics open beneath it. Everything is
/// derived on read, never stored.
/// </summary>
/// <param name="Stage">The first of these that is true: <c>done</c>, <c>shelved</c>, <c>shaping</c>, <c>draft</c>, <c>ready</c>, <c>budget spent</c>, <c>complete</c>, <c>running</c>, <c>stopped</c>.</param>
/// <param name="StageWhy">One sentence saying what the ambition needs or waits for. A running ambition whose pass is folded reads as the queue words it.</param>
/// <param name="Limit">The ambition's <c>wipLimit</c>, read as one where it is unset.</param>
/// <param name="Capabilities">How many capabilities the ambition has. The four counts after it add up to this.</param>
/// <param name="Holds">Capabilities whose newest verdict is <c>holds</c>.</param>
/// <param name="InFlight">Capabilities not held that an open epic serves, where at least one of those epics is not waiting on a person.</param>
/// <param name="WaitsOnPerson">Capabilities not held that open epics serve, every one of them waiting on a person.</param>
/// <param name="NotStarted">Capabilities neither held nor served by an open epic.</param>
/// <param name="NewlyHolding">Of <paramref name="Holds"/>, those whose unbroken run of holds began within the last seven days.</param>
/// <param name="Open">The epics open beneath the ambition, in rank order. An epic is open when its column is neither closed nor deferred.</param>
/// <param name="Summary">The first sentence of the ambition's description as plain text, at most 200 characters; empty where it has no description.</param>
/// <param name="Decisions">Open hold-level questions on the ambition and everything beneath it that the reader may see. Other levels, answered questions and ones on closed issues are not counted, and the read's <c>projectId</c> does not narrow it.</param>
/// <param name="Budget">The ambition's budget and what it has spent, as its own page tells it. Spend is read for every ambition, not only a running one.</param>
/// <param name="ChildBeyondScope">Some child of this ambition is in a project the reader's scope does not hold. No key and no count of it is told.</param>
/// <param name="ShapingStatusId">The column that shapes a draft into capabilities: the from-column of the row flagged <c>ShapesAmbition</c> for this ambition's project, or null where no such row exists.</param>
/// <param name="ShapingStatusName">That column's name, or null with <paramref name="ShapingStatusId"/>.</param>
/// <param name="StartStatusId">The implementation column a ready ambition starts in, or null on a board with none.</param>
/// <param name="StartStatusName">That column's name, or null with <paramref name="StartStatusId"/>.</param>
public record AmbitionRowDto(
    string Key, string ProjectKey, string Title, int StatusId, string StatusName,
    string Stage, string StageWhy, int Limit,
    int Capabilities, int Holds, int InFlight, int WaitsOnPerson, int NotStarted, int NewlyHolding,
    IReadOnlyList<AmbitionOpenEpicDto> Open, string Summary, int Decisions, IssueBudgetDto Budget, bool ChildBeyondScope = false,
    int? ShapingStatusId = null, string? ShapingStatusName = null, int? StartStatusId = null, string? StartStatusName = null);

/// <summary>How far along one ambition is and when it is likely done, as <c>GET /api/ambitions/progress</c> answers it.</summary>
/// <param name="Key">The ambition's display key, which a client matches rows by.</param>
/// <param name="ProjectKey">The key of the project it is in.</param>
/// <param name="Title">Its title.</param>
/// <param name="StartedAt">When it first crossed into the implementation column, or null where it has not.</param>
/// <param name="From">The start of the range the read was asked about.</param>
/// <param name="To">The end of the range, which is the instant <paramref name="Now"/> is read at.</param>
/// <param name="Now">The figures at <paramref name="To"/>.</param>
/// <param name="AtStart">The figures as they stood at <paramref name="From"/>, worked out from the same history by the same rules as <paramref name="Now"/>.</param>
/// <param name="Moved">How far the middle of the likely range moved between <paramref name="AtStart"/> and <paramref name="Now"/>; null where <c>Now.Likely</c> is null.</param>
/// <param name="Because">Every change of scope after <paramref name="From"/> and up to <paramref name="To"/>, one entry per reader's day with a change, oldest first; empty where scope did not change.</param>
/// <param name="Period">What landed at or after <paramref name="From"/> and before <paramref name="To"/>.</param>
/// <param name="Deliveries">The reader's days on which the capabilities delivered at <paramref name="To"/> were delivered, oldest first. Not narrowed by <paramref name="From"/>.</param>
/// <param name="ScopeSteps">Every change of the scope count up to <paramref name="To"/>, oldest first. Not narrowed by <paramref name="From"/>.</param>
/// <param name="OpenEpics">The epics open beneath the ambition when the read is made, in rank order: <see cref="AmbitionRowDto.Open"/>'s. Not read at <paramref name="To"/>.</param>
/// <param name="Capabilities">One entry per capability the ambition has when the read is made, in position order: the stage its work has reached and the open epics serving it. Not read at <paramref name="To"/>, and not moved by <paramref name="From"/>.</param>
/// <param name="Summary">The first sentence of the ambition's description, as <see cref="AmbitionRowDto.Summary"/> tells it; empty where there is none.</param>
/// <param name="ReadAt">The instant the server read the board, taken once and the same on every row of one answer. It is not <paramref name="To"/>, which is the instant the figures are read at.</param>
/// <param name="ProjectNote">The project's report note, where it was written at or after <paramref name="From"/> and at or before <paramref name="To"/>; otherwise null. The note is the one held when the read is made.</param>
public record AmbitionProgressDto(
    string Key, string ProjectKey, string Title, DateTimeOffset? StartedAt,
    DateTimeOffset From, DateTimeOffset To, AmbitionNowDto Now,
    AmbitionNowDto AtStart, AmbitionMovedDto? Moved, IReadOnlyList<AmbitionScopeChangeDto> Because,
    AmbitionPeriodDto Period,
    IReadOnlyList<AmbitionDeliveryDto> Deliveries,
    IReadOnlyList<AmbitionScopeStepDto> ScopeSteps,
    IReadOnlyList<AmbitionProgressEpicDto> OpenEpics,
    IReadOnlyList<AmbitionProgressCapabilityDto> Capabilities,
    string Summary, DateTimeOffset ReadAt,
    ProjectNoteDto? ProjectNote = null);

/// <summary>One capability of an ambition and the stage its work has reached, as the progress read draws it.</summary>
/// <param name="Id">The capability's id.</param>
/// <param name="Position">Its number on the ambition.</param>
/// <param name="ShortName">Its written name, or the start of its statement where it has none.</param>
/// <param name="Stage">
/// The first of these that is true: <c>delivered</c> - its newest verdict holds, whatever its epics say;
/// <c>not_started</c> - no open epic serves it; <c>in_review</c> - an open epic serving it stands in the review column or right of it;
/// <c>building</c> - one stands in the implementation column or right of it; <c>planned</c> - otherwise, which includes a board with no implementation column.
/// An open epic is neither terminal nor deferred. No column is found by its name.
/// </param>
/// <param name="WaitsOnPerson">As <see cref="AmbitionRowDto.WaitsOnPerson"/> counts it: it does not hold, open epics serve it, and every one of them waits on a person.</param>
/// <param name="EpicKeys">The keys of the open epics serving it, each one of the row's <c>OpenEpics</c>, in that order.</param>
/// <param name="Statement">What it says is true, as it stands now.</param>
/// <param name="State">
/// The colour of its dot, the first of these that is true: <c>delivered</c> - its newest verdict holds;
/// <c>waiting</c> - open epics serve it and every one waits on a person; <c>in-progress</c> - open epics serve it and not every one waits on a person;
/// <c>not-started</c> - otherwise. It is the rule behind the four counts, so counting entries by <c>State</c> gives <c>Holds</c>, <c>WaitsOnPerson</c>, <c>InFlight</c> and <c>NotStarted</c>.
/// <paramref name="Stage"/> is how far along the work is, in five words; this is four.
/// </param>
public record AmbitionProgressCapabilityDto(
    long Id, int Position, string ShortName, string Stage, bool WaitsOnPerson, IReadOnlyList<string> EpicKeys,
    string Statement, string State);

/// <summary>The report of every ambition in one read, as <c>GET /api/ambitions/report</c> answers it.</summary>
/// <param name="To">The instant the figures are read at.</param>
/// <param name="ReadAt">The instant the server read the board: the <c>ReadAt</c> on every row's <c>Progress</c>, and told here too so an answer with no rows still says when it was read.</param>
/// <param name="Ambitions">One row per ambition counted, in board order.</param>
/// <param name="Totals">What the rows add up to.</param>
/// <param name="ComingUp">The ambitions that come next, none of them among the rows: those ready to start and those being shaped, in board order. Read now, whatever the period is.</param>
/// <param name="Summary">One paragraph saying where the ambitions stand, built from the totals and the rows and nothing else, in both wordings; null where no ambition is counted.</param>
public record AmbitionReportDto(
    DateTimeOffset To, DateTimeOffset ReadAt, IReadOnlyList<AmbitionReportRowDto> Ambitions, AmbitionReportTotalsDto Totals,
    IReadOnlyList<AmbitionReportComingDto> ComingUp, AmbitionReportSummaryDto? Summary = null);

/// <summary>An ambition that has not started and comes next.</summary>
/// <param name="Key">Its display key.</param>
/// <param name="ProjectKey">The key of its project.</param>
/// <param name="Title">Its title.</param>
/// <param name="Stage">Its stage, as <c>GET /api/ambitions</c> tells it: <c>ready</c> or <c>shaping</c>.</param>
/// <param name="Capabilities">How many capabilities it has.</param>
/// <param name="Summary">The first sentence of its description, as plain text; empty where it has none.</param>
public record AmbitionReportComingDto(
    string Key, string ProjectKey, string Title, string Stage, int Capabilities, string Summary);

/// <summary>The report's summary paragraph, written once for each reader.</summary>
/// <param name="Client">Written for the client: "delivered", and no key after a title.</param>
/// <param name="Team">Written for the team: the board's own word "hold", and the key after each title.</param>
public record AmbitionReportSummaryDto(string Client, string Team);

/// <summary>One ambition in the report.</summary>
/// <param name="Progress">Its row on <c>GET /api/ambitions/progress</c>, read with the same range.</param>
/// <param name="FinishedOn">The reader's day it closed, or null where it does not stand in a terminal column.</param>
/// <param name="Capabilities">Its capabilities counted four ways, as <c>GET /api/ambitions</c> counts them, read now.</param>
/// <param name="Budget">Its budget and what it has spent, as <c>GET /api/ambitions</c> tells it.</param>
/// <param name="Stage">Its stage, as <c>GET /api/ambitions</c> tells it, read now.</param>
/// <param name="Reason">Why its scope moved, as a phrase built from <c>Progress.Because</c> ("2 capabilities were added on 8 January"); null where scope did not change in the period.</param>
public record AmbitionReportRowDto(
    AmbitionProgressDto Progress, DateOnly? FinishedOn, AmbitionCapabilityCountsDto Capabilities,
    IssueBudgetDto Budget, string Stage, string? Reason = null);

/// <summary>An ambition's capabilities, counted once each in the first way that is true.</summary>
/// <param name="Total">How many capabilities it has.</param>
/// <param name="Holds">Those whose newest verdict holds.</param>
/// <param name="InFlight">Those an open epic serves where at least one of those epics does not wait on a person.</param>
/// <param name="WaitsOnPerson">Those open epics serve, every one of them waiting on a person.</param>
/// <param name="NotStarted">Those neither held nor served by an open epic.</param>
public record AmbitionCapabilityCountsDto(int Total, int Holds, int InFlight, int WaitsOnPerson, int NotStarted);

/// <summary>What the rows of the report add up to.</summary>
/// <param name="Capabilities">The rows' capability counts, summed.</param>
/// <param name="DeliveredInPeriod">Capabilities delivered in the period, summed over the rows.</param>
/// <param name="OpenEpics">Open epics beneath the ambitions, summed over the rows.</param>
/// <param name="ShippedEpics">Epics that shipped in the period, summed over the rows.</param>
/// <param name="ShippedStories">Stories that landed in the period, summed over the rows.</param>
/// <param name="Next">The unfinished ambition with the earliest likely finish, or null where none has one.</param>
/// <param name="SpentUsd">What the rows have spent, summed.</param>
/// <param name="BudgetUsd">The budgets the rows have, summed; 0 where none has one.</param>
/// <param name="WithoutBudget">How many rows have no budget.</param>
/// <param name="UnpricedSessions">Sessions with no price, summed over the rows.</param>
public record AmbitionReportTotalsDto(
    AmbitionCapabilityCountsDto Capabilities, int DeliveredInPeriod, int OpenEpics, int ShippedEpics, int ShippedStories,
    AmbitionReportNextDto? Next, decimal SpentUsd, decimal BudgetUsd, int WithoutBudget, int UnpricedSessions);

/// <summary>The ambition likely to finish next.</summary>
/// <param name="Key">Its display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="At">The late end of its likely range, <c>Likely.To</c>.</param>
public record AmbitionReportNextDto(string Key, string Title, DateTimeOffset At);

/// <summary>What one ambition delivered in a period: capabilities that came to hold, epics that shipped and stories that landed.</summary>
/// <param name="Delivered">Capabilities in scope and holding at the period's end whose unbroken run of holds began in the period, in position order.</param>
/// <param name="Epics">Epics directly under the ambition that stand in a terminal column and closed in the period, newest first.</param>
/// <param name="Stories">Stories in a terminal column that closed in the period under a listed epic or an open one, newest first.</param>
public record AmbitionPeriodDto(
    IReadOnlyList<AmbitionLandedCapabilityDto> Delivered,
    IReadOnlyList<AmbitionLandedEpicDto> Epics,
    IReadOnlyList<AmbitionLandedStoryDto> Stories);

/// <summary>A capability that came to hold in a period.</summary>
/// <param name="Id">The capability's id.</param>
/// <param name="Position">Its position in the ambition, from one.</param>
/// <param name="Statement">What it says is true.</param>
/// <param name="Day">The day its run of holds began, in the reader's offset.</param>
public record AmbitionLandedCapabilityDto(long Id, int Position, string Statement, DateOnly Day);

/// <summary>An epic that shipped in a period.</summary>
/// <param name="Key">The epic's display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="ClosedAt">When it last closed.</param>
/// <param name="ReleaseNote">Its release note, or null where it has none.</param>
/// <param name="Serves">The positions of the ambition's capabilities the epic serves.</param>
/// <param name="ServesHolding">Of those, the positions whose newest verdict holds now.</param>
public record AmbitionLandedEpicDto(
    string Key, string Title, DateTimeOffset ClosedAt, string? ReleaseNote,
    IReadOnlyList<int> Serves, IReadOnlyList<int> ServesHolding);

/// <summary>A story that landed in a period.</summary>
/// <param name="Key">The story's display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="ClosedAt">When it last closed.</param>
/// <param name="EpicKey">The key of the epic it is directly under.</param>
/// <param name="ReleaseNote">Its release note, or null where it has none.</param>
public record AmbitionLandedStoryDto(string Key, string Title, DateTimeOffset ClosedAt, string EpicKey, string? ReleaseNote);

/// <summary>How far an ambition's likely finish moved over a period.</summary>
/// <param name="Kind"><c>first</c> where there was no range at the start, so this is the first forecast; <c>steady</c> where the middles of the two ranges are within three days; otherwise <c>sooner</c> or <c>later</c>.</param>
/// <param name="Days">Whole days between the middles, rounded to the nearest: positive is later, negative is sooner, 0 for <c>first</c>.</param>
public record AmbitionMovedDto(string Kind, int Days);

/// <summary>The capabilities added to and removed from an ambition on one day.</summary>
/// <param name="Day">The day in the reader's own offset.</param>
/// <param name="Added">How many capabilities were added that day.</param>
/// <param name="Removed">How many were removed that day.</param>
public record AmbitionScopeChangeDto(DateOnly Day, int Added, int Removed);

/// <summary>One day, in the reader's offset, on which capabilities were delivered.</summary>
/// <param name="Day">The day, as the reader's offset draws it.</param>
/// <param name="Count">How many capabilities were delivered that day: the length of <paramref name="Capabilities"/>.</param>
/// <param name="Capabilities">Those whose unbroken run of holds began that day, by position.</param>
/// <param name="Landed">The epics directly under the ambition whose <c>closedAt</c> falls on that day, first closed first; empty where none does.</param>
public record AmbitionDeliveryDto(
    DateOnly Day, int Count, IReadOnlyList<AmbitionDeliveredDto> Capabilities, IReadOnlyList<AmbitionDeliveryEpicDto> Landed);

/// <summary>One delivered capability, as it reads now.</summary>
/// <param name="Id">The capability's id.</param>
/// <param name="Position">Its number within the ambition.</param>
/// <param name="Statement">Its statement as it stands now.</param>
/// <param name="Name">Its written name, or null where it has none.</param>
public record AmbitionDeliveredDto(long Id, int Position, string Statement, string? Name);

/// <summary>An epic that closed on a delivery day.</summary>
/// <param name="Key">The epic's display key.</param>
/// <param name="Title">Its title.</param>
public record AmbitionDeliveryEpicDto(string Key, string Title);

/// <summary>One change of an ambition's scope: a corner of its step line.</summary>
/// <param name="At">When the count changed.</param>
/// <param name="Scope">How many capabilities were in scope from that instant.</param>
public record AmbitionScopeStepDto(DateTimeOffset At, int Scope);

/// <summary>One epic open beneath an ambition, as the progress read draws it.</summary>
/// <param name="Key">The epic's display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="FiledOn">The day it was filed, as the reader's offset draws it.</param>
/// <param name="StatusId">The column it stands in.</param>
/// <param name="StatusName">That column's name.</param>
/// <param name="WaitsOnPerson">As <see cref="AmbitionOpenEpicDto.WaitsOnPerson"/>.</param>
/// <param name="Why">As <see cref="AmbitionOpenEpicDto.Why"/>.</param>
/// <param name="Serves">As <see cref="AmbitionOpenEpicDto.Serves"/>.</param>
public record AmbitionProgressEpicDto(
    string Key, string Title, DateOnly FiledOn, int StatusId, string StatusName,
    bool WaitsOnPerson, string? Why, IReadOnlyList<int> Serves);

/// <summary>An ambition's figures at one instant.</summary>
/// <param name="Scope">Capabilities added at or before the instant and not removed at or before it.</param>
/// <param name="Delivered">Of those, the ones whose newest verdict at or before the instant says holds.</param>
/// <param name="Remaining"><paramref name="Scope"/> minus <paramref name="Delivered"/>.</param>
/// <param name="PaceSinceStart">Capabilities delivered per day since <c>startedAt</c>, the days read as one until a day has passed; null where <c>startedAt</c> is null.</param>
/// <param name="PaceRecent">Capabilities delivered per day over the last 21 days, counting those whose unbroken run of holds began inside them; 0 where none did.</param>
/// <param name="Likely">The range the finish is likely to fall in, or null where there is no honest one; <paramref name="Reason"/> says why.</param>
/// <param name="Reason">Where <paramref name="Likely"/> is null: <c>complete</c>, <c>too-early</c> or <c>no-pace</c>.</param>
/// <param name="Needs">Where <paramref name="Reason"/> is <c>too-early</c>: how many more capabilities must be delivered before a range is drawn.</param>
public record AmbitionNowDto(
    int Scope, int Delivered, int Remaining, double? PaceSinceStart, double PaceRecent,
    AmbitionLikelyDto? Likely, string? Reason, int? Needs);

/// <summary>A range of instants an ambition is likely to be done in. Instants, not days: the client draws days in the reader's own offset.</summary>
/// <param name="From">The earlier finish.</param>
/// <param name="To">The later finish; the same instant as <paramref name="From"/> where one pace stands alone.</param>
/// <param name="Basis"><c>both</c>, <c>since-start</c> or <c>recent</c>: the pace or paces the range rests on.</param>
public record AmbitionLikelyDto(DateTimeOffset From, DateTimeOffset To, string Basis);

/// <summary>One epic open beneath an ambition, as the Ambitions read draws it.</summary>
/// <param name="Serves">The positions of the capabilities of its ambition that it serves, ascending.</param>
/// <param name="WaitsOnPerson">Nothing can move on this epic until a person acts: a hold-level question, a dangerous flag over a question, or its own <c>held</c>.</param>
/// <param name="Why">One line saying so, where <paramref name="WaitsOnPerson"/> is true. It names no key and quotes no reason, since the cause may sit on an issue the reader cannot see.</param>
public record AmbitionOpenEpicDto(
    string Key, string ProjectKey, string Title, int StatusId, string StatusName,
    IReadOnlyList<int> Serves, bool WaitsOnPerson, string? Why);

/// <summary>What changed under the reader's ambitions since an instant, as <c>GET /api/ambitions/changes</c> answers it.</summary>
/// <param name="Since">The instant the lines run from, inclusive.</param>
/// <param name="Basis"><c>given</c> when a <c>since</c> was sent, <c>visit</c> when it is the person's stored last visit, <c>week</c> when there was nothing to go on and <paramref name="Since"/> is seven days before now.</param>
/// <param name="Omitted">How many more lines there were than <c>MaxLines</c>.</param>
/// <param name="Lines">Newest first by <see cref="AmbitionChangeLineDto.At"/>, then kind, issue key and statement.</param>
public record AmbitionChangesDto(DateTimeOffset Since, string Basis, int Omitted, IReadOnlyList<AmbitionChangeLineDto> Lines);

/// <summary>One thing that changed. Fields a kind has no use for are null.</summary>
/// <param name="Kind"><c>holds</c>, <c>carved</c>, <c>decided</c> or <c>asked</c>.</param>
/// <param name="At">When it happened: the newest verdict's time, the epic's filing, the answer or the close, or the newest question.</param>
/// <param name="AmbitionKey">The ambition it is beneath, or itself for <c>holds</c>.</param>
/// <param name="IssueKey">The issue the line is about: the ambition for <c>holds</c>.</param>
/// <param name="Statement">The capability's statement, for <c>holds</c>.</param>
/// <param name="LookedAt">What the verdict says was looked at, for <c>holds</c>.</param>
/// <param name="Serves">The positions of the ambition's capabilities the epic serves, ascending, for <c>carved</c>.</param>
/// <param name="WentAheadOn">What the work went ahead on, for <c>decided</c>.</param>
/// <param name="Question">The first line of the newest question, for <c>asked</c>.</param>
/// <param name="Count">How many hold-level questions are open on the issue, for <c>asked</c>.</param>
public record AmbitionChangeLineDto(
    string Kind, DateTimeOffset At, string AmbitionKey, string AmbitionTitle, string IssueKey, string IssueTitle,
    string? Statement, string? LookedAt, IReadOnlyList<int>? Serves, string? WentAheadOn, string? Question, int? Count);

/// <summary>When one person last opened one page, as <c>PUT /api/me/visits/ambitions</c> answers it.</summary>
public record PersonVisitDto(string Page, DateTimeOffset VisitedAt);

/// <summary>Adds a capability. Neither line may be blank.</summary>
/// <param name="Position">Where to put it, 1 to one past the last. Left out, it goes at the end.</param>
/// <param name="Name">An optional short name: one line, at most 60 characters once trimmed. Left out or blank, the capability has none.</param>
/// <remarks>
/// <c>AreaId</c> and <c>Level</c> place it in an area of its project, and go together: both set, or both
/// left out. A key's placement is refused at or below its area's goal, and is a draft: it never lifts the
/// area's level while it does not hold. A person is never refused.
/// </remarks>
public record CapabilityCreateRequest(string Statement, string HowToTell, int? Position = null, string? Name = null)
{
    private long? _areaId;
    private int? _level;
    private bool _placementSent;

    /// <summary>The area to place it in. Set with <see cref="Level"/>.</summary>
    public long? AreaId { get => _areaId; init { _areaId = value; _placementSent = true; } }

    /// <summary>The level to place it at, 1 to 9. Set with <see cref="AreaId"/>.</summary>
    public int? Level { get => _level; init { _level = value; _placementSent = true; } }

    /// <summary>True where the body carried <c>areaId</c> or <c>level</c>, null or not.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PlacementSent => _placementSent;
}

/// <summary>Edits a capability. A field left out keeps its value; neither line may be sent blank.</summary>
/// <param name="Name">Left out, the name is left alone. Sent as <c>""</c> (or blank), it is cleared.</param>
/// <remarks>
/// <c>AreaId</c> and <c>Level</c> place it, move it between levels or areas, or - both <c>null</c> - take
/// it out of its area. Left out, the placement is left alone; sent, the two are set together or both
/// <c>null</c>. A key is refused where a level it touches - the row's now, or the one asked for - is at or below
/// its area's goal; a person is never refused. A key's placement is a draft, and a person's clears that.
/// </remarks>
public record CapabilityPatchRequest(string? Statement = null, string? HowToTell = null, string? Name = null)
{
    private long? _areaId;
    private int? _level;
    private bool _placementSent;

    /// <summary>The area to place it in, or null to take it out. Set with <see cref="Level"/>.</summary>
    public long? AreaId { get => _areaId; init { _areaId = value; _placementSent = true; } }

    /// <summary>The level to place it at, 1 to 9, or null to take it out. Set with <see cref="AreaId"/>.</summary>
    public int? Level { get => _level; init { _level = value; _placementSent = true; } }

    /// <summary>True where the body carried <c>areaId</c> or <c>level</c>, null or not.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PlacementSent => _placementSent;
}

// ---- Areas and the readiness scale ----

/// <summary>
/// One area of a project and the capabilities it holds, by level.
/// </summary>
/// <param name="ParentId">The area this one sits under, or null at the top level. An area goes one level deep.</param>
/// <param name="Position">1 to n among the areas that share a parent.</param>
/// <param name="FullName">The name, with the area above it first where there is one: <c>Alerts › Email alerts</c>.</param>
/// <param name="GoalLevel">The level aimed at, or null. A person writes it with <c>PUT /api/areas/{id}/goal</c>.</param>
/// <param name="GoalBy">The day the goal is for, or null.</param>
/// <param name="CapabilitiesByLevel">Nine counts, index 0 being level 1. Each area counts only its own capabilities.</param>
/// <param name="Note">A person's line on where the area stands, at most 300 characters, or null.</param>
/// <param name="NoteBy">Who last saved the note, or null with <paramref name="Note"/>.</param>
/// <param name="NoteAt">When the note was last saved, even with the same text, or null with <paramref name="Note"/>.</param>
/// <param name="PitchId">The pitch a yes made the area from, or null.</param>
public record AreaDto(
    long Id, int ProjectId, long? ParentId, int Position, string Name, string FullName, string? Summary,
    int? GoalLevel, DateOnly? GoalBy, int[] CapabilitiesByLevel, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string? Note = null, string? NoteBy = null, DateTimeOffset? NoteAt = null, long? PitchId = null);

/// <summary>Sets an area's note: one or two sentences, trimmed, 1 to 300 characters.</summary>
public record AreaNoteRequest(string Text);

/// <summary>Adds an area: a name of one line, at most 60 characters, and a summary of at most 300.</summary>
/// <param name="ParentId">Put it under this area of the project. Left out, it is top level.</param>
/// <param name="Position">Where among its siblings, 1 to one past the last. Left out, it goes last.</param>
public record AreaCreateRequest(string Name, string? Summary = null, long? ParentId = null, int? Position = null);

/// <summary>
/// Changes an area. A field left out is left alone. <c>Summary</c> sent blank clears it.
/// <c>ParentId</c> moves it: an area's id to go under it, <c>null</c> for the top level, left out to stay.
/// A moved area goes last among its new siblings.
/// </summary>
public record AreaPatchRequest(string? Name = null, string? Summary = null)
{
    private long? _parentId;
    private bool _parentSent;

    /// <summary>The area to go under, or null for the top level.</summary>
    public long? ParentId { get => _parentId; init { _parentId = value; _parentSent = true; } }

    /// <summary>True where the body carried <c>parentId</c>, null or not.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ParentSent => _parentSent;
}

/// <summary>Puts the areas that share a parent in a new order: every one of them, once. <c>ParentId</c> null is the top level.</summary>
public record AreaOrderRequest(long? ParentId, IReadOnlyList<long> Ids);

/// <summary>
/// Sets an area's goal: a level above the one it stands at, and optionally the day it is for. The body is the whole
/// goal, so a <c>By</c> left out clears the date.
/// </summary>
/// <param name="Level">1 to 9, and above the area's level now.</param>
/// <param name="By">The day the goal is for, or null for none. A day already past is accepted.</param>
public record AreaGoalRequest(int Level, DateOnly? By = null);

/// <summary>
/// Sets, raises or clears the goal of many areas in one call. Each area follows the rules of one goal.
/// </summary>
/// <param name="AreaIds">The areas, at most 500. A repeated id counts once.</param>
/// <param name="Level">1 to 9, and above each area's level now. Null, or left out, clears the goal of each.</param>
/// <param name="By">The day the goals are for, or null for none. Only with a level.</param>
public record AreaGoalsRequest(IReadOnlyList<long>? AreaIds, int? Level, DateOnly? By = null);

/// <summary>
/// What a batch of goals did, shaped like <see cref="IssueBulkResultDto"/>.
/// </summary>
/// <param name="Changed">The areas whose goal moved.</param>
/// <param name="Unchanged">The areas that already had that goal, or had none to clear.</param>
/// <param name="Failures">The areas refused, each with the sentence one goal would answer.</param>
public record AreaGoalsResultDto(
    IReadOnlyList<long> Changed,
    IReadOnlyList<long> Unchanged,
    IReadOnlyList<AreaGoalFailureDto> Failures);

public record AreaGoalFailureDto(long AreaId, string Reason);

// ---- Numbers on an area ----

/// <summary>Posts one number: the area, name and day are in the path.</summary>
/// <param name="Value">A JSON number. Read as sent, so a wrong one is refused in Hatch's own words.</param>
public record AreaNumberRequest(JsonElement Value);

/// <summary>One number as stored: one per area, name and day.</summary>
/// <param name="PostedBy">The person or key that posted it last.</param>
public record AreaNumberDto(long AreaId, string Name, DateOnly Day, decimal Value, string PostedBy, DateTimeOffset PostedAt);

/// <summary>One entry of a batch. It names its area by <c>AreaId</c> or by <c>Area</c>, its name, one of the two.</summary>
/// <param name="Area">The area's name, matched whatever its case.</param>
/// <param name="Day"><c>YYYY-MM-DD</c>. Read as text, so a wrong one is refused with its position.</param>
/// <param name="Value">A JSON number.</param>
public record AreaNumberEntry(long? AreaId, string? Area, string? Name, string? Day, JsonElement Value);

/// <summary>Posts up to 1,000 numbers on a project's areas, all or none.</summary>
public record AreaNumberBatchRequest(IReadOnlyList<AreaNumberEntry?>? Numbers);

/// <summary>What a batch wrote.</summary>
public record AreaNumberBatchDto(int Added, int Replaced);

/// <summary>What removing a name took: how many values went, across every area of the project.</summary>
public record AreaNumbersRemovedDto(int Removed);

/// <summary>Why one entry of a batch was refused.</summary>
/// <param name="Position">The entry's place in the batch, from 1.</param>
public record AreaNumberRefusalDto(int Position, string Sentence);

/// <summary>The <c>400</c> for a batch with a bad entry: every bad one, in order. Nothing was written.</summary>
public record AreaNumbersRefusedDto(IReadOnlyList<AreaNumberRefusalDto> Refused);

/// <summary>One level of the readiness scale: its number, name, stage, what it means for software and what proves it.</summary>
/// <param name="Level">0 to 9. Level 0, <c>Not yet at level 1</c>, is where an area stands with nothing holding; no capability is written at it.</param>
public record ReadinessLevelDto(int Level, string Name, string Stage, string Meaning, string Proof);

/// <summary>One of the scale's four stages and the levels it covers, <paramref name="From"/> to <paramref name="To"/>.</summary>
public record ReadinessStageDto(string Name, int From, int To, string Summary);

/// <summary>
/// Where each area of the caller's projects stands on the readiness scale, as <c>GET /api/readiness</c>
/// answers it. Evidence only: a level is read from the capabilities' newest verdicts and stored nowhere.
/// </summary>
/// <param name="ReadAt">The instant the read was taken, before any row was read.</param>
/// <param name="Since">The instant each area's <c>levelThen</c> is read at: the <c>since</c> sent, else the person's stored last visit to the page, else seven days before <paramref name="ReadAt"/>.</param>
/// <param name="Basis"><c>given</c> when a <c>since</c> was sent, <c>visit</c> when it is the stored last visit, <c>week</c> when there was nothing to go on.</param>
/// <param name="Levels">The scale: levels 0 to 9.</param>
/// <param name="Stages">The four stages and the levels each covers.</param>
/// <param name="Projects">Each project in the caller's scope, by key.</param>
/// <param name="LevelCostDays">The window, in days before <paramref name="ReadAt"/>, that each project's <c>levelCosts</c> covers. Present on <c>GET /api/readiness</c> only.</param>
public record ReadinessDto(
    DateTimeOffset ReadAt, DateTimeOffset Since, string Basis, IReadOnlyList<ReadinessLevelDto> Levels, IReadOnlyList<ReadinessStageDto> Stages,
    IReadOnlyList<ReadinessProjectDto> Projects,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? LevelCostDays = null);

/// <summary>One project's areas, each top-level area followed by those under it.</summary>
/// <param name="Ladder">The project's ladder, or null where it has none or a cleared one.</param>
/// <param name="Shaping">The project's shaping pace. The read always sets it.</param>
/// <param name="Proposals">
/// In a project with a ladder, its waiting pitches: its own first, then those from outside; within each the agents' pick
/// first, then the older. At most 200. Absent from the JSON where the project has no ladder, and from a read that asked
/// for none (the readiness file and the Slack post).
/// </param>
/// <param name="ProposalsMore">How many waiting pitches <paramref name="Proposals"/> leaves out; absent wherever it is.</param>
/// <param name="Cost">What the work of every area of the project has cost, an issue two areas count counted once. Present on <c>GET /api/readiness</c> only.</param>
/// <param name="LevelCosts">What each level usually costs here, levels ascending: the median over the areas that reached it in the last 90 days. A level no area counts toward has no entry. Present on <c>GET /api/readiness</c> only.</param>
public record ReadinessProjectDto(
    int Id, string Key, string Name, IReadOnlyList<ReadinessAreaDto> Areas, ReadinessLadderDto? Ladder = null,
    ReadinessProjectShapingDto? Shaping = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessProposalDto>? Proposals = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ProposalsMore = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessCostDto? Cost = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessUsualCostDto>? LevelCosts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessAllowanceDto? Allowance = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessStartedPitchDto>? StartedByAgents = null);

/// <summary>What reaching one level usually costs in a project.</summary>
/// <param name="Level">The level.</param>
/// <param name="MedianUsd">The median, in US dollars, of what the areas that reached the level in the window spent on work filed at it. The mean of the middle two where there is an even number.</param>
/// <param name="Areas">How many areas the median was taken over.</param>
public record ReadinessUsualCostDto(int Level, decimal MedianUsd, int Areas);

/// <summary>
/// What work has cost: the summed price of every session on it, and how many sessions had no price. Worked out on each
/// read and stored nowhere; only <c>GET /api/readiness</c> asks for it.
/// </summary>
/// <param name="SpentUsd">The sum of every priced session's cost, in US dollars.</param>
/// <param name="UnpricedSessions">The sessions with no price, which add nothing to <paramref name="SpentUsd"/>.</param>
public record ReadinessCostDto(decimal SpentUsd, int UnpricedSessions);

/// <summary>What one area's work has cost, in total and at each level.</summary>
/// <param name="SpentUsd">The sum of every priced session's cost, in US dollars.</param>
/// <param name="UnpricedSessions">The sessions with no price, which add nothing to <paramref name="SpentUsd"/>.</param>
/// <param name="ByLevel">
/// The same two figures split by level, levels ascending and then the part with no level. The entries add up to the two
/// totals. A level with no session has no entry.
/// </param>
public record ReadinessAreaCostDto(decimal SpentUsd, int UnpricedSessions, IReadOnlyList<ReadinessLevelCostDto> ByLevel);

/// <summary>The part of an area's cost at one level.</summary>
/// <param name="Level">
/// The level a climb filed the nearest issue at, itself or above, for this area; null where no climb filed one.
/// </param>
/// <param name="SpentUsd">The sum of every priced session's cost, in US dollars.</param>
/// <param name="UnpricedSessions">The sessions with no price, which add nothing to <paramref name="SpentUsd"/>.</param>
public record ReadinessLevelCostDto(int? Level, decimal SpentUsd, int UnpricedSessions);

/// <summary>One waiting pitch as the readiness read carries it. Never its body.</summary>
/// <param name="SourceKind">One of <c>brainstorm</c>, <c>person</c>, <c>key</c> or <c>outside</c>.</param>
/// <param name="Source">
/// The brainstorm's key for <c>brainstorm</c>, the sender's source name for <c>outside</c>, else the name of who filed it,
/// or <c>a person</c> where that name is an email.
/// </param>
/// <param name="Asked">How many times the idea has been put.</param>
/// <param name="CreatedAt">When it was filed.</param>
/// <param name="Agents">How many keys' latest call on it is each of the three.</param>
/// <param name="Level">1 for a pitch from outside, 2 for one from a brainstorm, a person or a key.</param>
/// <param name="LevelName">That level's name in the project's ladder.</param>
public record ReadinessProposalDto(
    long Id, string Title, string SourceKind, string Source, int Asked, DateTimeOffset CreatedAt, PitchAgentsDto Agents,
    int Level, string LevelName);

/// <summary>
/// How many pitches a day agents may start in a project with a ladder, and how many they started in the last 24 hours.
/// <paramref name="SetBy"/> is the owner who set it, or <c>a person</c> where the name is an email.
/// <paramref name="HoldsNothing"/> says whoever set it is no longer an owner, so a key's yes starts nothing.
/// </summary>
public record ReadinessAllowanceDto(int PerDay, int StartedInDay, string? SetBy = null, bool HoldsNothing = false);

/// <summary>
/// One pitch a key's yes started on the allowance. The reason is the key's own text, to be shown as plain text. The area
/// is the one the pitch was filed as, and both its fields are null once that area is removed.
/// </summary>
public record ReadinessStartedPitchDto(
    long PitchId, string Title, string Key, string Call, string? Reason, DateTimeOffset At, long? AreaId = null, string? AreaName = null);

/// <summary>How fast a project's shaping asks are filed, and how many wait.</summary>
/// <param name="DailyLimit">The most shaping tickets the board files for the project in a day.</param>
/// <param name="Waiting">The asks with no ticket yet.</param>
/// <param name="NextMayFileAt">Where asks wait and the day's limit is filed, the earliest instant another may be filed; else null.</param>
/// <param name="FiledInDay">The shaping tickets the board filed for the project in the last 24 hours, which the limit counts.</param>
public record ReadinessProjectShapingDto(int DailyLimit, int Waiting, DateTimeOffset? NextMayFileAt, int FiledInDay = 0)
{
    /// <summary>The daily limit of a project whose owner has not set one.</summary>
    public const int DefaultDailyLimit = 5;
}

/// <summary>Where an area's shaping stands.</summary>
/// <param name="State"><c>waiting</c> while the ask has no ticket, <c>under_way</c> while its ticket is left of review.</param>
/// <param name="Place">For a waiting ask, its place in the project's filing order, 1 first; else null.</param>
/// <param name="IssueKey">The ticket, for one under way; else null.</param>
/// <param name="AskedBy">The name of who asked, or <c>a person</c> where the name is an email.</param>
/// <param name="AskedAt">When they asked.</param>
public record ReadinessShapingDto(string State, int? Place, string? IssueKey, string AskedBy, DateTimeOffset AskedAt);

/// <summary>
/// Where an area's climb to its goal stands. Only an area of a project with a ladder carries one, and a heading never does.
/// </summary>
/// <param name="State"><c>climbing</c> while a level is being worked, <c>waiting</c> while the climb waits, <c>at_rest</c> where nothing is climbing.</param>
/// <param name="Open">True where the area has a climb that has not ended.</param>
/// <param name="Level">For a climbing area, the level being worked; else null.</param>
/// <param name="IssueKey">For a climbing area, the open issue filed for <paramref name="Level"/>; null where none is.</param>
/// <param name="WorkKeys">For a climbing area with no issue filed for an <c>ambition</c> level because work for it is already on the board, the keys of that work; else null.</param>
/// <param name="Place">For a climb waiting its turn, its place in the project's line, 1 first; else null.</param>
/// <param name="Reason">For a climb waiting for any other reason, the sentence saying why; else null.</param>
/// <param name="LeftOpen">For an area at rest whose last climb ended by lowering or clearing its goal, that climb's issues still open, by level then number; else null.</param>
public record ReadinessClimbDto(
    string State, bool Open = false, int? Level = null, string? IssueKey = null, IReadOnlyList<string>? WorkKeys = null,
    int? Place = null, string? Reason = null, IReadOnlyList<string>? LeftOpen = null);

/// <summary>A project's ladder as the readiness read carries it: its words, without its briefs and standard capabilities.</summary>
/// <param name="Version">The ladder's version, as <c>GET /api/projects/{id}/ladder</c> answers it.</param>
/// <param name="Stages">The four stages, in order.</param>
/// <param name="Levels">Levels 1 to 9, in order.</param>
public record ReadinessLadderDto(int Version, IReadOnlyList<ReadinessLadderStageDto> Stages, IReadOnlyList<ReadinessLadderLevelDto> Levels);

/// <summary>One stage as a project names it.</summary>
/// <param name="Stage">The house word, such as <c>Concept</c>.</param>
/// <param name="Name">The ladder's word for it, or the house word where the ladder is blank.</param>
public record ReadinessLadderStageDto(string Stage, string Name);

/// <summary>One level as a project's ladder says it, the house words standing where the ladder is blank.</summary>
/// <param name="Level">1 to 9.</param>
/// <param name="Name">The ladder's name for the level, or the house name.</param>
/// <param name="Meaning">The ladder's meaning for the level, or the house meaning.</param>
/// <param name="NameFromLadder">True where <paramref name="Name"/> is the ladder's.</param>
/// <param name="MeaningFromLadder">True where <paramref name="Meaning"/> is the ladder's.</param>
/// <param name="Files">What reaching for the level files: <c>none</c>, <c>epic</c> or <c>ambition</c>.</param>
/// <param name="Design">True where work towards the level is designed first.</param>
/// <param name="PreApproved">True where work towards the level is approved in advance.</param>
public record ReadinessLadderLevelDto(
    int Level, string Name, string Meaning, bool NameFromLadder, bool MeaningFromLadder, string Files, bool Design, bool PreApproved);

/// <summary>
/// One area read on its own: nothing rolls up from the areas under it. <paramref name="Level"/> and its two
/// words are null for a heading - an area with areas under it and no capability of its own.
/// </summary>
/// <param name="Level">0 to 9, or null for a heading.</param>
/// <param name="LevelName">The level's name, the project's ladder's where it names the level, or null with <paramref name="Level"/>.</param>
/// <param name="LevelStage">The level's stage in the house words, or null with <paramref name="Level"/>.</param>
/// <param name="Stops">What stops the next level, or null where nothing does: a heading, an area at 9, or one with nothing written above its level.</param>
/// <param name="Capabilities">The area's own capabilities, by level then id.</param>
/// <param name="LevelThen">The level the area stood at on <c>Since</c>, from its level history; null for a heading.</param>
/// <param name="MovedAt">When the level last changed, where that is after <c>Since</c> and the level then differs from the level now; null where it did not move, or went up and back, or for a heading.</param>
/// <param name="Note">A person's line on where the area stands, or null. A heading may carry one; the page and the CLI do not draw it.</param>
/// <param name="NoteBy">Who last saved the note.</param>
/// <param name="NoteAt">When the note was last saved.</param>
/// <param name="NoteStale">True where the note was saved before the area's level last changed.</param>
/// <param name="Goal">The person's goal for the area and the gap to it, or null where there is none and for a heading.</param>
/// <param name="Numbers">The latest value of each name posted on the area, by name; empty where it has none. A heading may carry some.</param>
/// <param name="StageName">The level's stage as the project's ladder names it, else as <paramref name="LevelStage"/>; null for a heading.</param>
/// <param name="Climb">Where the area's climb stands; absent for a heading and in a project with no ladder.</param>
/// <param name="Cost">What the area's own work has cost: every issue a climb filed for it and every epic serving one of its capabilities, each with everything beneath it, counted once. Nothing rolls up from an area under it. Split by level in <c>byLevel</c>. Present on <c>GET /api/readiness</c> only, a heading's too.</param>
public record ReadinessAreaDto(
    long Id, int ProjectId, long? ParentId, string Name, string? Summary,
    int? Level, string? LevelName, string? LevelStage,
    ReadinessStopDto? Stops, IReadOnlyList<ReadinessCapabilityDto> Capabilities,
    int? LevelThen = null, DateTimeOffset? MovedAt = null, ReadinessGoalDto? Goal = null,
    string? Note = null, string? NoteBy = null, DateTimeOffset? NoteAt = null, bool NoteStale = false,
    IReadOnlyList<ReadinessNumberDto>? Numbers = null, string? StageName = null, ReadinessShapingDto? Shaping = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessClimbDto? Climb = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessAreaCostDto? Cost = null);

/// <summary>
/// A page of <c>GET /api/readiness/areas</c>: one row for each area of the projects in scope that the narrowing leaves, and
/// the waiting pitches of those projects beside them, whether or not the project has a ladder.
/// </summary>
/// <param name="ReadAt">The instant the read was taken.</param>
/// <param name="Total">Every row the narrowing matches, not only this page.</param>
/// <param name="Rows">This page of area rows, in the order asked.</param>
/// <param name="Proposals">Every waiting pitch of the projects in scope, as a row of the same shape: by project key, then in the order the page lists them. A pitch of a project with no ladder has no level and no level name. No narrowing of the area rows and no page touches it.</param>
/// <param name="Projects">Each project with an area row on this page or a row in <paramref name="Proposals"/>, by key.</param>
public record ReadinessAreaListDto(
    DateTimeOffset ReadAt, int Total, IReadOnlyList<ReadinessRowDto> Rows, IReadOnlyList<ReadinessRowDto> Proposals,
    IReadOnlyList<ReadinessAreaProjectDto> Projects);

/// <summary>
/// What a bulk change needs to know of one project on the areas list. A project with no ladder carries
/// <paramref name="Id"/> and <paramref name="Key"/> alone.
/// </summary>
/// <param name="Id">The project.</param>
/// <param name="Key">The project's key, as a row's <c>projectKey</c> names it.</param>
/// <param name="AreasClimbingAtOnce">The project's setting: how many of its areas may climb at once.</param>
/// <param name="AreasClimbing">How many of its areas are in climb state <c>climbing</c>, whatever the filter, search or page. It may exceed <paramref name="AreasClimbingAtOnce"/>.</param>
/// <param name="LevelCosts">What each level usually costs here, as <c>GET /api/readiness</c> answers it; empty where no level has a figure.</param>
/// <param name="LevelCostDays">The window, in days before the read, that <paramref name="LevelCosts"/> covers.</param>
public record ReadinessAreaProjectDto(
    int Id, string Key,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? AreasClimbingAtOnce,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? AreasClimbing,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessUsualCostDto>? LevelCosts,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? LevelCostDays);

/// <summary>
/// <c>GET /api/readiness/areas/{id}</c>: everything one product area's page draws. The area and its project are as
/// <c>GET /api/readiness</c> reads them.
/// </summary>
/// <param name="ReadAt">The instant the read was taken.</param>
/// <param name="Levels">The nine levels of the readiness scale.</param>
/// <param name="Stages">The four stages the levels fall in.</param>
/// <param name="Area">The area asked for. It is one of <paramref name="Project"/>'s areas too.</param>
/// <param name="Project">The area's project, with its ladder and every one of its areas, not only this one: the page's presses read the areas beside and under it.</param>
/// <param name="Path">The names of the areas above this one, top first; empty for a top-level area.</param>
/// <param name="Pitch">The pitch the area was made from; left out where it was made from none, or the pitch is not there.</param>
public record ReadinessAreaPageDto(
    DateTimeOffset ReadAt, IReadOnlyList<ReadinessLevelDto> Levels, IReadOnlyList<ReadinessStageDto> Stages,
    ReadinessAreaDto Area, ReadinessProjectDto Project, IReadOnlyList<string> Path,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PitchDto? Pitch = null);

/// <summary>
/// One row of the areas list: what a row of the page draws, and nothing more. A null field is left out of the JSON. A proposal
/// row carries only its kind, pitch id, project, title as <paramref name="Name"/>, level, level name and <paramref name="Proposal"/>;
/// the level and its name are left out where the project has no ladder.
/// </summary>
/// <param name="Kind"><c>area</c> or <c>proposal</c>.</param>
/// <param name="Id">The area's id, or the pitch's.</param>
/// <param name="ProjectKey">The project's key.</param>
/// <param name="ParentId">The area above this one, or null for a top-level area.</param>
/// <param name="Path">The names of the areas above this one, top first; empty for a top-level area.</param>
/// <param name="Heading">True for an area with areas under it and nothing of its own: it has no level. False for any other area.</param>
/// <param name="Level">0 to 9, or null for a heading.</param>
/// <param name="LevelName">The level's name in the project's ladder, or the house name.</param>
/// <param name="StageName">The level's stage as the project's ladder names it.</param>
/// <param name="WaitsOn">Set where the area waits on a person; see <see cref="ReadinessWaitsOnDto"/>.</param>
/// <param name="StartedByAgent">The newest pitch a key's yes started in the last seven days that was filed as this area.</param>
/// <param name="Numbers">The latest value of each name posted on the area, each beside its values 7 and 28 days before.</param>
/// <param name="Cost">What the area's own work has cost so far.</param>
/// <param name="MovedAt">When the level last changed, from the area's level history; null for a heading, and for an area whose level was never recorded.</param>
/// <param name="Drafts">The drafted capabilities the area holds, counted at each level, lowest first; left out where it holds none.</param>
public record ReadinessRowDto(
    string Kind, long Id, string ProjectKey, long? ParentId, string Name,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Path = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Heading = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Level = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? LevelName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? StageName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessRowGoalDto? Goal = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessClimbDto? Climb = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessShapingDto? Shaping = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessWaitsOnDto? WaitsOn = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessRowStartDto? StartedByAgent = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessNumberDto>? Numbers = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessCostDto? Cost = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? MovedAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ReadinessRowProposalDto? Proposal = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadinessRowDraftDto>? Drafts = null);

/// <summary>How many of an area's capabilities a session drafted and nobody has kept or edited yet, at one level. A row carries one for each level with any.</summary>
/// <param name="Level">The level the drafts are written at, 0 to 9.</param>
/// <param name="Count">How many drafts are at that level.</param>
public record ReadinessRowDraftDto(int Level, int Count);

/// <summary>The goal an area row shows: the level, in the ladder's words, and whether it is met or past its day.</summary>
/// <param name="By">The day the goal is for, or null.</param>
public record ReadinessRowGoalDto(int Level, string LevelName, DateOnly? By, bool Met, bool PastDate);

/// <summary>Who an area waits on, and why in a sentence.</summary>
/// <param name="Who">Always <c>person</c>.</param>
public record ReadinessWaitsOnDto(string Who, string Why);

/// <summary>A pitch a key's yes started on the allowance, as a row shows it.</summary>
/// <param name="Reason">What the key said when it said yes, or null where it said nothing; left out of the JSON when null.</param>
public record ReadinessRowStartDto(
    long PitchId, string Title, string Key, string Call, DateTimeOffset At,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

/// <summary>What a proposal row says of its pitch.</summary>
/// <param name="SourceKind">As <see cref="ReadinessProposalDto"/>'s.</param>
/// <param name="Source">As <see cref="ReadinessProposalDto"/>'s.</param>
/// <param name="Asked">How many times the idea has been put.</param>
/// <param name="CreatedAt">When it was filed.</param>
/// <param name="Agents">How many keys' latest call on it is each of the three.</param>
public record ReadinessRowProposalDto(string SourceKind, string Source, int Asked, DateTimeOffset CreatedAt, PitchAgentsDto Agents);

/// <summary>One name's latest value on an area, beside what it read a week and four weeks before that day.</summary>
/// <param name="Day">The latest day the area has a value for the name.</param>
/// <param name="SevenDaysBefore">The value on exactly the day 7 before <paramref name="Day"/>, or null where there is none.</param>
/// <param name="TwentyEightDaysBefore">The value on exactly the day 28 before <paramref name="Day"/>, or null where there is none.</param>
public record ReadinessNumberDto(string Name, DateOnly Day, decimal Value, decimal? SevenDaysBefore, decimal? TwentyEightDaysBefore);

/// <summary>An area's goal, and how far the area is from it on the day of the read.</summary>
/// <param name="Level">The level aimed at, 1 to 9.</param>
/// <param name="LevelName">The goal level's name, the project's ladder's where it names the level.</param>
/// <param name="By">The day the goal is for, or null.</param>
/// <param name="Met">True where the area's level is at or above the goal.</param>
/// <param name="PastDate">True where the goal is not met and <c>By</c> is before the read's UTC day. The day itself is not past.</param>
/// <param name="NothingWritten">True where the area has no capability at the goal's level or above, so the goal cannot be met as things are written.</param>
/// <param name="Gap">The area's own capabilities that do not hold, above its level and up to the goal, by level then id.</param>
/// <param name="Board">The ambition the goal is on the board as: of those driving capabilities in the gap, the one driving most, ties to the lowest number. Null where none drives any.</param>
public record ReadinessGoalDto(
    int Level, string LevelName, DateOnly? By, bool Met, bool PastDate, bool NothingWritten, IReadOnlyList<ReadinessGapDto> Gap,
    ReadinessGoalBoardDto? Board = null);

/// <summary>The ambition a goal is on the board as: its key, its title and its stage (the word <c>AmbitionStage</c> gives).</summary>
public record ReadinessGoalBoardDto(string Key, string Title, string Stage);

/// <summary>What putting a goal's gap on the board filed: the ambition's key and title, and the capabilities it took on, in the order it took them.</summary>
public record AreaSlotDto(string Key, string Title, IReadOnlyList<long> CarriedIds);

/// <summary>A capability between an area's level and its goal that does not hold.</summary>
/// <param name="State">The newest verdict's word, or <c>not_checked</c>.</param>
/// <param name="Stage">The word <c>CapabilityStage</c> gives: delivered, not_started, planned, building or in_review.</param>
/// <param name="Covered">True where an ambition drives it or an open epic serves it: there is work behind it. False is what putting the gap on the board takes on.</param>
public record ReadinessGapDto(long CapabilityId, string ShortName, int Level, string State, string Stage, bool Covered = false);

/// <summary>What stops an area reaching the next level: the level it is stopped at (its own plus one), and the capabilities at or below it that do not hold.</summary>
public record ReadinessStopDto(int Level, string LevelName, IReadOnlyList<ReadinessBlockerDto> Blockers);

/// <summary>A capability that does not hold, and its state: <c>does_not_hold</c>, <c>cannot_tell</c> or <c>not_checked</c>.</summary>
/// <param name="Draft">As <see cref="ReadinessCapabilityDto"/>'s.</param>
public record ReadinessBlockerDto(long CapabilityId, string ShortName, string State, bool Draft = false);

/// <summary>An epic that serves a capability.</summary>
public record ReadinessServedByDto(string Key, string Title);

/// <summary>
/// One capability as the readiness read shows it.
/// </summary>
/// <param name="State">The newest verdict's word, or <c>not_checked</c> with none.</param>
/// <param name="Stage">The word <c>CapabilityStage</c> gives: delivered, not_started, planned, building or in_review.</param>
/// <param name="WaitsOnPerson">True where the capability does not hold, an open epic serves it, and every open epic serving it waits on a person: a hold-level question, a dangerous flag with an open question, or a hold.</param>
/// <param name="StoppedHoldingAt">The instant of the first verdict after its newest holding one; null where it holds, or never held.</param>
/// <param name="AmbitionKey">The ambition that drives it, or null for a loose capability.</param>
/// <param name="Name">The short name as written, or null where none was written and <c>ShortName</c> is the start of the statement.</param>
/// <param name="Draft">True where a key was the last to place it, it sits above its area's goal or in an area with no goal, and it does not hold: nobody has agreed to it yet. Worked out on each read.</param>
public record ReadinessCapabilityDto(
    long Id, string ShortName, string Statement, string HowToTell, int Level, string State, string Stage, bool WaitsOnPerson,
    CapabilityVerdictDto? NewestVerdict, DateTimeOffset? StoppedHoldingAt,
    string? AmbitionKey, string? AmbitionTitle, IReadOnlyList<ReadinessServedByDto> ServedBy, string? Name = null, bool Draft = false);

/// <summary>Puts an ambition's capabilities in a new order: every id, once, in the wanted order.</summary>
public record CapabilityOrderRequest(IReadOnlyList<long> Ids);

/// <summary>
/// One session's verdict on a capability: whether it holds, as of a sha. Not
/// the check session's verdict against a live claim - that is <c>VerdictDto</c>.
/// </summary>
public record CapabilityVerdictDto(
    long Id, long CapabilityId, string Verdict, string LookedAt, string Sha, string Author, DateTimeOffset At);

/// <summary>Records a verdict on a capability. <paramref name="Verdict"/> is one of <c>holds</c>, <c>does_not_hold</c>, <c>cannot_tell</c>.</summary>
public record CapabilityVerdictRequest(string Verdict, string LookedAt, string Sha);

/// <summary>
/// One pass at an ambition: a work log row that ran from the implementation
/// column, with the verdicts it recorded and the comments said while it ran -
/// see <c>GET /issues/{key}/passes</c>.
/// </summary>
/// <param name="RowId">The work log row this pass came from, or null for a verdict standing in no row's window.</param>
/// <param name="SessionId">The row's session id, or null with <paramref name="RowId"/>.</param>
/// <param name="CanRecordVerdicts">True where the row is typed <c>ambition</c> and ended in the column it started in; false for an <c>epic</c> row or a loose verdict.</param>
/// <param name="Sha">The sha <paramref name="Verdicts"/> share, or null where they differ or there are none.</param>
public record AmbitionPassDto(
    long? RowId, string? SessionId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    string? Title, string? Summary, bool CanRecordVerdicts, string? Sha,
    IReadOnlyList<AmbitionPassVerdictDto> Verdicts, IReadOnlyList<CommentDto> Comments);

/// <summary>One verdict within a pass - see <see cref="AmbitionPassDto"/>.</summary>
/// <param name="Changed">True where this verdict's word differs from the one the next older pass gave the same capability; false where that pass did not judge it.</param>
public record AmbitionPassVerdictDto(
    long Id, long CapabilityId, int Position, string Statement,
    string Verdict, string LookedAt, string Sha, string Author, DateTimeOffset At, bool Changed);

/// <summary>
/// One change to an ambition's capabilities: every added, edited or removed
/// event newer than the last change worked out, up to and including the
/// event that named it - see <c>GET /issues/{key}/changes</c>.
/// </summary>
/// <param name="Id">The id of the change's newest event - what a session names in <c>changeEventId</c> to work it out.</param>
/// <param name="SavedAt">When the newest event was saved.</param>
/// <param name="WorkedOut">Whether a work log row with outcome <c>worked</c> names this change.</param>
/// <param name="WorkedOutAt">When it was, or null where it was not.</param>
/// <param name="Entries">What changed, one per event, oldest first.</param>
/// <param name="Outcomes">The outcomes recorded so far, one per epic that has one.</param>
public record ChangeDto(
    long Id, DateTimeOffset SavedAt, bool WorkedOut, DateTimeOffset? WorkedOutAt,
    IReadOnlyList<ChangeEntryDto> Entries, IReadOnlyList<ChangeOutcomeDto> Outcomes);

/// <summary>
/// One event within a change - see <see cref="ChangeDto"/>. <paramref name="Kind"/>
/// is one of <c>added</c>, <c>changed</c> or <c>removed</c>. The before and
/// after lines are null on the side that does not apply - an add has no
/// before, a removal no after - and both are null where the payload will not
/// parse, a tolerant read rather than a failed one.
/// </summary>
public record ChangeEntryDto(
    long EventId, string Kind, long? CapabilityId, int? Position,
    string? StatementBefore, string? HowToTellBefore, string? StatementAfter, string? HowToTellAfter,
    string Actor, DateTimeOffset At);

/// <summary>One epic's outcome on one change - see <see cref="ChangeDto"/>.</summary>
/// <param name="Id">The outcome's own id - what <c>POST /issues/{key}/changes/outcomes/{id}/decision</c> is called with.</param>
/// <param name="EpicColumn">The epic's column now, by name - a change's outcome is a record; the column stays the board's.</param>
/// <param name="Decision">A person's decision on this outcome, or null where none has been made - see <see cref="ChangeDecisionDto"/>.</param>
public record ChangeOutcomeDto(
    long Id, long ChangeEventId, string EpicKey, string EpicTitle, string EpicColumn,
    string Outcome, string Why, string RecordedBy, DateTimeOffset RecordedAt, ChangeDecisionDto? Decision);

/// <summary>A person's decision on a recorded outcome - see <see cref="ChangeOutcomeDto"/>. <paramref name="Decision"/> is <c>shelve</c> or <c>keep</c>.</summary>
public record ChangeDecisionDto(string Decision, string DecidedBy, DateTimeOffset DecidedAt);

/// <summary>Records one epic's outcome on one change - see <c>POST /issues/{key}/changes/{eventId}/outcomes</c>.</summary>
/// <param name="Outcome">One of <c>carries_on</c>, <c>not_touched</c> or <c>serves_nothing</c>.</param>
public record ChangeOutcomeRequest(string EpicKey, string Outcome, string Why);

/// <summary>A person's decision on one outcome - see <c>POST /issues/{key}/changes/outcomes/{id}/decision</c>.</summary>
/// <param name="Decision">One of <c>shelve</c> or <c>keep</c>.</param>
public record ChangeDecisionRequest(string Decision);

/// <summary>Replaces the set of capabilities an epic serves, with the capability ids it should now carry.</summary>
public record IssueServesWriteRequest(IReadOnlyList<long> CapabilityIds);

/// <summary>
/// One capability an issue serves, with the ambition it belongs to - or, for a
/// loose capability no ambition drives, with its project alone.
/// </summary>
/// <param name="AmbitionKey">The ambition that drives it, or null for a loose capability.</param>
/// <param name="Position">Its place under the ambition, or null for a loose capability.</param>
/// <param name="State">As on <see cref="CapabilityDto"/>: the newest verdict's word, or <c>not_checked</c>.</param>
/// <param name="ProjectKey">The key of the capability's project.</param>
public record ServedCapabilityDto(string? AmbitionKey, long CapabilityId, int? Position, string Statement, string State, string ProjectKey = "");

/// <summary>Replaces the set of dreams an issue drew on, with the dream ids it should now carry.</summary>
public record IssueDreamsWriteRequest(IReadOnlyList<long> DreamIds);

/// <summary>
/// Shelve an issue and some of the open work under it into a deferred column,
/// and post a dream from it.
/// </summary>
/// <param name="StatusId">The deferred column to shelve into.</param>
/// <param name="Keys">The descendants to shelve with the root. Null or empty shelves the root alone.</param>
public record DreamRemandRequest(int StatusId, IReadOnlyList<string>? Keys = null);

/// <summary>What a remand did.</summary>
/// <param name="Dream">The dream it posted.</param>
/// <param name="Changed">The keys that moved into the column.</param>
/// <param name="Unchanged">The keys left where they were: already in the column, or in a terminal or a deferred one.</param>
public record DreamRemandResultDto(
    DreamDto Dream,
    IReadOnlyList<string> Changed,
    IReadOnlyList<string> Unchanged);

// ---- Work ----

/// <summary>
/// Everything a spawned agent needs to do one increment on one issue, decided
/// here rather than in the shell: which issue, which way it is going, what to
/// tell the agent, and how much thought to spend.
/// </summary>
/// <param name="Blocked">
/// Why no agent should be spawned, or null when one should. A sentence rather
/// than a code - it is printed at a terminal and read by a person.
/// </param>
/// <param name="ToStatus">Where the increment ends, or null when there is nowhere to go.</param>
/// <param name="Playbook">The matched row, or null when the matrix says nothing about this transition.</param>
/// <param name="Questions">
/// Every question ever asked about this issue, answered and not. Carried on the
/// dispatch rather than fetched separately because both halves are needed here
/// and for opposite reasons: an answered question is a decision the next
/// session must not re-open, and an open one is why there is no next session
/// yet - see <paramref name="Blocked"/>.
/// </param>
/// <param name="Messages">
/// The messages sent to the session working this issue that no session has read
/// yet, oldest first. Carried on the dispatch so the next session's prompt can
/// say them; the runner marks exactly these read as it spawns.
/// </param>
/// <param name="IssueUrl">
/// The absolute link to this issue's page on this Hatch, for writing into
/// places that are not Hatch - a pull request description, chiefly. Null when
/// the install has not configured a public origin, in which case the caller
/// uses the origin it reached Hatch at. Computed here when it can be because a
/// runner that reaches Hatch as <c>http://api:8080</c> cannot know the address
/// a reviewer's browser uses, and a key cannot read the shell's config to find
/// out.
/// </param>
/// <param name="Kind">
/// One of <see cref="WorkKinds"/>: whether this dispatch moves the issue on
/// (<c>advance</c>), resolves the conflict its branch has with the trunk
/// (<c>conflicts</c>), or fixes the build that fails on its branch's tip
/// (<c>build</c>). Derived and stored nowhere - the last two are exactly the
/// dispatches whose two ends are the same column, and which of them it is comes
/// from what the board holds about the branch.
/// </param>
/// <param name="Hop">
/// True where this issue is express, stands in a column marked
/// <see cref="StatusDto.ExpressSkips"/>, and has no unanswered question - so
/// the caller should carry it across itself, with
/// <c>POST /api/work/{key}/hop</c>, and spawn nothing.
/// <paramref name="Playbook"/> is always null on a hop, even where one covers
/// the move, so no client can spawn a session for it by accident.
/// </param>
/// <param name="HopKind">
/// Which of <see cref="HopKinds"/> carried this hop, or null where
/// <paramref name="Hop"/> is false - see HA-149 and HA-113.
/// </param>
/// <param name="HopUnder">
/// The key of the epic that carried this hop, when <paramref name="HopKind"/>
/// is <see cref="HopKinds.Under"/> - null for every other kind, and for every
/// client too old to read it.
/// </param>
/// <param name="LetGo">
/// How many increments in a row let this ticket go without moving it: this
/// issue's releases, newest first, whose outcome was <see cref="ClaimOutcomes.Dropped"/>,
/// counted back to the first release whose outcome was <see cref="ClaimOutcomes.Worked"/>
/// or <see cref="ClaimOutcomes.Recused"/>, a status change, a person's resume, or
/// an answer a person wrote - whichever comes first. A release with no outcome,
/// a hold, and an answer written by a lapse, are skipped rather than counted or
/// stopped at. Zero on
/// a client too old to read it.
/// </param>
/// <param name="InReview">
/// Whether <paramref name="FromStatus"/> is, right now, the board's review
/// column - computed the same way <c>AttentionController</c> counts a ticket
/// as waiting on a pull request, off <c>Columns.AwaitingReview</c> and never
/// off a column's name. False on a client too old to read it.
/// </param>
/// <param name="SentBack">
/// Set where this issue's most recent move was a send-back for an over-long
/// brief - see <see cref="SentBackDto"/>. Null where it was not, including on
/// a client too old to read it, and null too where <paramref name="Blocked"/>
/// is set: a ticket held for a person is not being dispatched on at all, so
/// a stale send-back from before the hold is not this move's reason.
/// </param>
/// <param name="Statuses">
/// Every column on the board, so a client can name the column each of
/// <paramref name="Children"/> stands in - a child's own <see cref="IssueCardDto.StatusId"/>
/// is a bare id with no name attached. Null on a client too old to read it.
/// </param>
/// <param name="ClearNote">
/// Why a row that carries no <paramref name="Blocked"/> is clear at all, where
/// that is not otherwise obvious - today, only that a stall question lapsed
/// (<c>"its stall question lapsed after 5 minutes untouched"</c>). Null on
/// every row that is clear for the ordinary reason, which is most of them.
/// </param>
/// <param name="BranchKey">
/// The key the branch for this dispatch is named for. For a task under a story
/// or bug that shares one pull request, and with no pull request of its own,
/// the parent's key: every task of that parent pushes to its branch, and the
/// parent's closeout opens the one pull request. Otherwise the issue's own key.
/// Decided here and never by the client - whether a parent shares is a live,
/// inherited fact. A task that already has an open branch of its own on origin
/// keeps it: that is a fact about git, which only a runner can see, so the
/// client applies it on top of this. Null from a server that predates it, where
/// the client reads the issue's own key.
/// </param>
/// <param name="BranchTitle">The title the branch's slug is cut from: the parent's, where <paramref name="BranchKey"/> is the parent's.</param>
/// <param name="LastCheckFindings">
/// The most recent check's findings, when the issue stands in
/// <c>Columns.Implementation</c> because that check's verdict was a
/// fail - the one case HA-557's CLI prompt reads this for. Null otherwise,
/// and for every client too old to read it.
/// </param>
/// <param name="FailStatusName">
/// <c>Columns.Implementation(statuses)</c>'s name - the column a failed
/// check sends this issue back to - carried because the CLI has no access
/// to <c>Columns.cs</c> to compute it itself. Set on every dispatch, whether
/// or not a check's verdict actually failed: it names a column that exists
/// regardless of playbook or history. Null on a client too old to read it.
/// </param>
/// <param name="PlaybookFile">
/// The repo copy the dispatch was judged against - set whenever the project
/// is repo-sourced and a copy was found, including when <see cref="Playbook"/>'s
/// own <c>Source</c> comes back <c>"board"</c> because the file had no row
/// for this transition. Null for a project that is not repo-sourced, or for
/// one where no good copy was found at all.
/// </param>
/// <param name="AsksReleaseNote">
/// True where this dispatch is the one HA-659 means by a release note being
/// due: the issue has no parent, the dispatch is not a hop, <paramref name="Kind"/>
/// is <see cref="WorkKinds.Advance"/>, and it moves into
/// <c>Columns.AwaitingReview</c> - a parentless leaf's own move into review,
/// or a parentless epic's closeout. False for a child, whose release note is
/// its story's or epic's to write, and false for any other dispatch.
/// </param>
/// <param name="NextBriefLimit">
/// Characters the *next* row's session is spawned on at most - the board
/// sends a longer brief back (<see cref="SentBackDto"/>). Null where that
/// row has none, where the dispatch is not a plain advance, or where the
/// issue has children (their briefs are the children's).
/// </param>
/// <param name="OffersNoCode">
/// True where this dispatch's destination is <c>Columns.AwaitingReview</c>
/// or a column to its right, or is terminal or deferred - where a session
/// that changed nothing may declare it with <c>hatch pr --none</c>. False
/// where the destination stands left of review, so there is no review
/// column to declare into. Null on a client too old to read it, because
/// the CLI has no access to <c>Columns.cs</c> to compute it itself (see
/// <see cref="FailStatusName"/>'s own param for the same reasoning).
/// </param>
/// <param name="ReleaseNoteFor">
/// The key of the issue this dispatch's changelog task was filed for, set
/// where the dispatched issue is a changelog task the board recorded and that
/// issue has no release note: the task's session writes it, in a
/// <c>release-note</c> block whose fence line names the key. Null for any
/// other dispatch, and where the note already exists.
/// </param>
/// <param name="Model">
/// The model the session runs on: the issue's own override, else - where the
/// ticket requires its local model, or prefers it and the asking runner runs it,
/// and the row names one - that local model, else the row's. The same value
/// as <c>Playbook.Model</c>, set beside it so a client need not open the row to
/// read it. Null on a hop, as
/// <see cref="Playbook"/> is.
/// </param>
/// <param name="ModelIsLocal">
/// True where <paramref name="Model"/> is the row's local model: the ticket
/// requires it, so the session runs on it and no other, or the ticket prefers
/// it and the asking runner is one that runs it.
/// </param>
/// <param name="ModelFellBack">
/// True where the ticket prefers a local model and the row names one, yet the
/// session runs on the row's ordinary model: no local runner was free, or
/// the asker named none. A client may say so; nothing is wrong.
/// </param>
/// <param name="BuildPast">
/// The open questions on this issue and the issues above it that a session may
/// build past: each is at <c>build</c> or <c>merge</c> and carries a recommended
/// option, so the session builds on that and does not ask again. Separate from
/// <paramref name="Questions"/>, which stays this ticket's own. Null reads as none.
/// </param>
/// <param name="Ambition">
/// The ambition standing above this issue at any depth, and its principles, so
/// a session reads what it is working toward without a separate call. Null
/// where no ambition stands above it, and on an ambition's own dispatch - an
/// ambition is not its own ambition.
/// </param>
/// <param name="Answering">
/// The question this dispatch is for, set only where <see cref="Kind"/> is
/// <see cref="WorkKinds.Answer"/>: an ambition aimed at its answering row
/// because an open <c>build</c> or <c>merge</c> question stands beneath it.
/// Null on every other dispatch.
/// </param>
/// <param name="AllowsUnsignedCommits">
/// Whether the project lets a runner that cannot sign a commit make it unsigned.
/// True by default, and absent from an older board's answer, which reads as true.
/// Where it is false a runner that cannot sign lets the ticket go rather than
/// commit unsigned.
/// </param>
/// <param name="Changing">
/// The change this dispatch is for: what an ambition's capabilities gained, lost
/// or had rewritten, and the epics beneath it to weigh against that. Null on
/// every other dispatch, and on an older board's answer.
/// </param>
/// <param name="Shaping">
/// What the person gave a draft ambition that a shaping dispatch is for: the dreams
/// recorded on it. Null on every other dispatch, and on an older board's answer.
/// Present with an empty list where the dispatch is for shaping and no dream was
/// recorded.
/// </param>
/// <param name="SinceBreakdown">
/// The earlier text of the description, and of the Specification, where a person
/// has changed either since the issue was last broken down. Set only for a move
/// that starts left of the column where code is written, on an issue that holds a
/// Specification and has a recorded breakdown. Null on every other dispatch, on a
/// hop, where neither text differs, and on an older board's answer.
/// </param>
/// <param name="KnownFailures">
/// The issue's project's active known failures, newest confirmed first and at most
/// 25: checks that fail on the trunk and are not the fault of a change. Null where
/// the project has none, and on an older board's answer; never an empty list.
/// </param>
/// <param name="Files">
/// The files the ticket's description and Specification link, each once, in the
/// order the links first appear. Null where they link none, on a hop, and on an
/// older board's answer; never an empty list.
/// </param>
/// <param name="TrunkOutages">
/// Every failing trunk among the issue's project's repositories, whoever is fixing it;
/// <c>IsThisIssue</c> marks the ones this issue fixes. Null where no trunk is failing,
/// and on an older board's answer; never an empty list. Read on a hop too.
/// </param>
/// <param name="ModelChoice">
/// Where the playbook's model and effort came from. Null on a hop, where no
/// playbook matched, and on an older board's answer.
/// </param>
/// <param name="ChatOrigin">
/// Where in chat the ticket was filed from. Null on a ticket filed any other way,
/// on a hop, and on an older board's answer.
/// </param>
/// <param name="KeysPickModels">
/// Whether the issue's project lets an API key set an issue's picks, so the prompt
/// can tell a session to make one or to send none. Null on an older board's answer,
/// and the prompt then says nothing.
/// </param>
/// <param name="Climb">
/// The area and level a climb filed the issue for, with what the level means and
/// its brief as the project's ladder reads when the answer is built. Null on a
/// hop, on an issue no climb filed, and on an older board's answer.
/// </param>
/// <param name="SplitOff">
/// The work that left this ticket in a split, one entry a split, oldest first. A
/// session is told it is not missing. Null where none did, or all of it has moved
/// back, on a hop, and on an older board's answer; never an empty list.
/// </param>
/// <param name="WhileParked">
/// The pause the ticket has come back from, for the first session on it since. Null on a ticket never paused,
/// once a claim has been taken since the pause ended, after a pause under a day that waited for no question, on
/// a hop, and on an older board's answer.
/// </param>
public record WorkDto(
    IssueDto Issue,
    StatusDto FromStatus,
    StatusDto? ToStatus,
    PlaybookDto? Playbook,
    IReadOnlyList<IssueCardDto> Children,
    IReadOnlyList<WorkRepositoryDto> Repositories,
    IReadOnlyList<QuestionDto> Questions,
    string? Blocked,
    string? IssueUrl,
    string Kind = WorkKinds.Advance,
    IReadOnlyList<CommentDto>? Messages = null,
    bool Hop = false,
    string? HopKind = null,
    string? HopUnder = null,
    int LetGo = 0,
    bool InReview = false,
    SentBackDto? SentBack = null,
    IReadOnlyList<StatusDto>? Statuses = null,
    string? ClearNote = null,
    string? Landing = null,
    bool ChecksRequired = true,
    string? BranchKey = null,
    string? BranchTitle = null,
    string? LastCheckFindings = null,
    string? FailStatusName = null,
    PlaybookFileReferenceDto? PlaybookFile = null,
    bool AsksReleaseNote = false,
    int? NextBriefLimit = null,
    bool? OffersNoCode = null,
    string? ReleaseNoteFor = null,
    string? Model = null,
    bool ModelIsLocal = false,
    bool ModelFellBack = false,
    IReadOnlyList<QuestionDto>? BuildPast = null,
    WorkAmbitionDto? Ambition = null,
    WorkQuestionDto? Answering = null,
    bool AllowsUnsignedCommits = true,
    WorkChangeDto? Changing = null,
    WorkShapingDto? Shaping = null,
    WorkSinceBreakdownDto? SinceBreakdown = null,
    IReadOnlyList<KnownFailureDto>? KnownFailures = null,
    IReadOnlyList<WorkFileDto>? Files = null,
    IReadOnlyList<WorkTrunkOutageDto>? TrunkOutages = null,
    WorkModelChoiceDto? ModelChoice = null,
    IReadOnlyList<WorkServedCapabilityDto>? Serving = null,
    WorkChatOriginDto? ChatOrigin = null,
    bool? KeysPickModels = null,
    WorkClimbLevelDto? Climb = null,
    IReadOnlyList<WorkSplitOffDto>? SplitOff = null,
    WorkWhileParkedDto? WhileParked = null);

/// <summary>
/// One capability an epic serves, for the session that verifies the epic: asked
/// to judge each. See <see cref="WorkDto.Serving"/>.
/// </summary>
/// <param name="ShortName">The written short name, or the start of the statement standing in.</param>
/// <param name="State">The newest verdict's word, or <c>not_checked</c>.</param>
public record WorkServedCapabilityDto(long Id, string ShortName, string Statement, string HowToTell, string State);

/// <summary>
/// Where the model and effort a dispatch names came from. The values themselves
/// are on <see cref="WorkDto.Playbook"/>.
/// </summary>
/// <param name="ModelFrom">The source of the model: one of <see cref="ModelSources"/>.</param>
/// <param name="EffortFrom">The source of the effort: one of <see cref="ModelSources"/>.</param>
/// <param name="RowModel">The model the playbook row names, or null.</param>
/// <param name="RowEffort">The effort the playbook row names, or null.</param>
/// <param name="PickSide">Which pick lowered a value, one of <see cref="PickSides"/>; null where neither source is <see cref="ModelSources.Pick"/>.</param>
/// <param name="PickBy">Who last changed that pick, or null where it does not say or no pick applied.</param>
public record WorkModelChoiceDto(
    string ModelFrom,
    string EffortFrom,
    string? RowModel,
    string? RowEffort,
    string? PickSide = null,
    string? PickBy = null);

/// <summary>
/// The question an answering dispatch is for: where it stands, what it says,
/// the options it offered, its level, and who asked it and when.
/// </summary>
/// <param name="IssueKey">The key of the issue the question is on, which sits beneath the dispatched ambition.</param>
/// <param name="IssueTitle">That issue's title.</param>
/// <param name="QuestionId">The question's comment id, which the work log row names once the session has answered.</param>
/// <param name="Body">The question as it was asked.</param>
/// <param name="Options">The choices it offered, or null for a question asked in prose.</param>
/// <param name="Level">Where the question stands: <c>build</c> or <c>merge</c>. Never <c>hold</c>.</param>
/// <param name="AskedBy">Who asked it.</param>
/// <param name="AskedAt">When it was asked.</param>
public record WorkQuestionDto(
    string IssueKey,
    string IssueTitle,
    long QuestionId,
    string Body,
    IReadOnlyList<QuestionOptionDto>? Options,
    string Level,
    string AskedBy,
    DateTimeOffset AskedAt);

/// <summary>
/// The change a dispatch is for: its id, what was changed, and the epics to
/// weigh against it.
/// </summary>
/// <param name="Id">The id of the change's newest event - what the session names in <c>--change</c> when it records an outcome.</param>
/// <param name="Entries">What was changed, one per event, oldest first - the entries <c>GET /issues/{key}/changes</c> returns.</param>
/// <param name="Epics">The epics beneath the ambition that the session records an outcome for.</param>
public record WorkChangeDto(
    long Id,
    IReadOnlyList<ChangeEntryDto> Entries,
    IReadOnlyList<WorkChangeEpicDto> Epics);

/// <summary>
/// What a shaping dispatch was given: the dreams recorded on the draft, newest
/// first. Read when the answer is built; nothing is stored for it. The files the
/// draft links are on <see cref="WorkDto.Files"/>, as on every other dispatch.
/// </summary>
/// <param name="Dreams">The dreams <c>GET /api/issues/{key}/dreams</c> lists.</param>
public record WorkShapingDto(IReadOnlyList<WorkDreamDto> Dreams);

/// <summary>
/// Where in chat a ticket was filed from. Its description is a message somebody
/// posted, with its thread, rather than a written request.
/// </summary>
/// <param name="Provider">The chat service, as the workspace names it.</param>
/// <param name="ChannelName">The channel's name when the ticket was filed, or null where it could not be named.</param>
public record WorkChatOriginDto(string Provider, string? ChannelName);

/// <summary>
/// The work one split took off the dispatched ticket. See <see cref="WorkDto.SplitOff"/>.
/// </summary>
/// <param name="On">When the split was made.</param>
/// <param name="Question">What the work that left waits for.</param>
/// <param name="NewKey">The epic it now sits under.</param>
/// <param name="Moved">The tickets that left, less any that are children of this ticket again.</param>
/// <param name="Shared">Those of <paramref name="Moved"/> that had begun on this ticket's branch.</param>
/// <param name="Hidden">How many more left that the caller cannot see.</param>
/// <param name="Criteria">Where this ticket was cut in two, the acceptance criteria that moved to the new half, numbered as they were, in their own words; null for any other split.</param>
/// <param name="LeftOnBranch">With <paramref name="Criteria"/>, code already written for the new half that stays on this ticket's branch; null where none was named.</param>
public record WorkSplitOffDto(
    DateTimeOffset On,
    string Question,
    string NewKey,
    IReadOnlyList<string> Moved,
    IReadOnlyList<string> Shared,
    int Hidden = 0,
    IReadOnlyList<SplitCriterionDto>? Criteria = null,
    string? LeftOnBranch = null);

/// <summary>
/// The last pause that ended on the dispatched ticket - its own, an ancestor's or its project's - and the
/// question it waited for. See <see cref="WorkDto.WhileParked"/>.
/// </summary>
/// <param name="From">When the pause began, no earlier than the ticket was filed.</param>
/// <param name="To">When it was lifted.</param>
/// <param name="WaitedForQuestion">Whether the ticket, or one above it, waited for a question.</param>
/// <param name="Question">
/// That question with its answers. Null where there is none, and where the caller cannot see the ticket it is
/// asked on - <paramref name="WaitedForQuestion"/> says which.
/// </param>
public record WorkWhileParkedDto(
    DateTimeOffset From,
    DateTimeOffset To,
    bool WaitedForQuestion = false,
    QuestionDto? Question = null);

/// <summary>
/// The area and level a climb filed the dispatched issue for, with what the level
/// means on the project's ladder. See <see cref="WorkDto.Climb"/>.
/// </summary>
/// <param name="AreaName">The area's name as it reads now.</param>
/// <param name="Level">The level the issue was filed for, 1 to 9.</param>
/// <param name="LevelName">The ladder's name for the level, else the house's.</param>
/// <param name="Meaning">The ladder's meaning for the level, else the house's.</param>
/// <param name="Brief">The ladder's brief for the level, or null where it has none.</param>
public record WorkClimbLevelDto(long AreaId, string AreaName, int Level, string LevelName, string Meaning, string? Brief);

/// <summary>
/// What a person changed since the issue was last broken down: each text as it
/// stood then. A session compares it with the text the issue holds now. At least
/// one of the two is set.
/// </summary>
/// <param name="DescriptionWas">
/// The description the last breakdown was written from, where the issue's
/// description differs from it. Empty where the description was empty then. Null
/// where it is unchanged.
/// </param>
/// <param name="SpecificationWas">
/// The Specification as a session last wrote it, where a person has changed it
/// since and it differs. Null otherwise.
/// </param>
public record WorkSinceBreakdownDto(string? DescriptionWas, string? SpecificationWas);

/// <summary>One dream recorded on a draft, in full.</summary>
/// <param name="Id">The dream's id, which the session names when it records the dreams it drew on.</param>
/// <param name="Body">What the dream says, whole.</param>
/// <param name="Source">Where it came from, or null.</param>
public record WorkDreamDto(long Id, string Body, string? Source);

/// <summary>
/// One file a ticket's description or Specification links, through
/// <c>/api/attachments/{id}</c> or <c>/api/images/{id}</c>.
/// </summary>
/// <param name="Id">The file's id, which <c>hatch attachment get</c> takes.</param>
/// <param name="FileName">The name it was stored under. Null where <paramref name="Deleted"/>.</param>
/// <param name="ContentType">Its content type. Null where <paramref name="Deleted"/>.</param>
/// <param name="Size">Its size in bytes. Null where <paramref name="Deleted"/>.</param>
/// <param name="Deleted">True where the link names a file that is no longer stored.</param>
public record WorkFileDto(Guid Id, string? FileName, string? ContentType, long? Size, bool Deleted = false);

/// <summary>
/// One epic a change dispatch asks the session to weigh: where it stands and
/// which of the ambition's capabilities it serves.
/// </summary>
/// <param name="Key">The epic's key.</param>
/// <param name="Title">The epic's title.</param>
/// <param name="Column">The name of the column the epic stands in.</param>
/// <param name="Serves">The positions of the capabilities the epic serves. Empty where it serves none.</param>
public record WorkChangeEpicDto(
    string Key,
    string Title,
    string Column,
    IReadOnlyList<int> Serves);

/// <summary>
/// The ambition standing above a dispatched issue: its key and title, and the
/// bullets under its description's <c>## Principles</c> heading, in order.
/// Empty where the description has no such heading.
/// </summary>
public record WorkAmbitionDto(string Key, string Title, IReadOnlyList<string> Principles);

/// <summary>
/// The two numbers a send-back for an over-long brief carried, and whether
/// this issue's type can take children at all - see
/// <c>EfHatchIssue.LegalParentTypes</c>, which decides it.
/// </summary>
public record SentBackDto(int Length, int Limit, bool CanTakeChildren);

/// <summary>
/// What a dispatch is for. Three, and the second and third are the only
/// dispatches that do not end in a different column: both are an issue in
/// review, and an agent's work on it is judged by the branch and not by the
/// column.
/// </summary>
public static class WorkKinds
{
    /// <summary>Move the issue from its column to the next: every dispatch there has ever been.</summary>
    public const string Advance = "advance";

    /// <summary>
    /// Resolve the merge conflict between the branch of an issue in review and
    /// the trunk. It starts and ends in the review column, so it is judged by
    /// the branch and not by the column.
    /// </summary>
    public const string Conflicts = "conflicts";

    /// <summary>
    /// Fix the build that fails on the tip of the branch of an issue in review,
    /// whose branch merges cleanly with the trunk. Judged by whether the session
    /// pushed a new tip, and the build on that tip is judged later, by the board.
    /// </summary>
    public const string Build = "build";

    /// <summary>The merge column's branch holds the trunk and its build passed - an agent merges it.</summary>
    public const string Merge = "merge";

    /// <summary>The merge column's branch merges cleanly with the trunk but does not hold its tip yet - an agent updates it.</summary>
    public const string Update = "update";

    /// <summary>The merge column cannot merge this - its branch conflicts, or its build on the tip failed - and the review column is where it is fixed, so the loop carries it back.</summary>
    public const string Pushback = "pushback";

    /// <summary>The merge column is waiting on a conflict, a build, or a runner - nothing an agent can do about it.</summary>
    public const string Hold = "hold";

    /// <summary>The merge column is waiting on the poll itself - a branch it has not checked yet, a build still running or not yet read. Not a person's row.</summary>
    public const string Pending = "pending";

    /// <summary>A trunk-landing issue in review whose landing is on the trunk and whose trunk build passes - the board carries it to Done.</summary>
    public const string Land = "land";

    /// <summary>An ambition aimed at its answering row: a session answers one open question beneath it, then the person looks it over on the Ballot.</summary>
    public const string Answer = "answer";

    /// <summary>An ambition aimed at the row that works out a change: a session weighs each open epic beneath it against what its capabilities gained, lost or had rewritten.</summary>
    public const string Change = "change";

    /// <summary>A ticket a person marked to be split, aimed at the row that splits: a session splits it where it stands, or says why not.</summary>
    public const string Split = "split";
}

/// <summary>Which of the seven reasons carried a hop - see WorkDto.HopKind.</summary>
public static class HopKinds
{
    /// <summary>An express issue, in a column marked <see cref="StatusDto.ExpressSkips"/>.</summary>
    public const string Express = "express";

    /// <summary>A child a parent pulls, in a column marked ParentPulls - see HA-149.</summary>
    public const string Parent = "parent";

    /// <summary>
    /// An epic standing in a column outside the WIP section whose next column
    /// is inside it, with something filed under it - see HA-113.
    /// </summary>
    public const string Epic = "epic";

    /// <summary>
    /// A story or bug in a ticked column whose parent is an epic standing
    /// inside the WIP section - see HA-113.
    /// </summary>
    public const string Under = "under";

    /// <summary>
    /// A childless issue whose brief is over its playbook's BriefLimit, sent back
    /// to the column that feeds the implementation column - see HA-394.
    /// </summary>
    public const string SendBack = "sendback";

    /// <summary>
    /// A pre-approved issue in review whose branch <c>MergeWork.Judge</c> would
    /// merge or bring current - see HA-560.
    /// </summary>
    public const string Approve = "approve";

    /// <summary>
    /// A pre-approved issue in review with no pull request, whose children are
    /// all done, or that declared it finished with no code - see HA-472.
    /// </summary>
    public const string Close = "close";
}

/// <summary>Who a stalled row waits on - see StalledIssueDto.Kind.</summary>
public static class StalledKinds
{
    /// <summary>Only a person can move it on: held, or stalled past the board's resume allowance.</summary>
    public const string Person = "person";

    /// <summary>The board resumes it by itself.</summary>
    public const string Loop = "loop";
}

/// <summary>Which of the eight kinds folded a row - see QueueEntryDto.BlockedKind.</summary>
public static class BlockedKinds
{
    /// <summary>The issue's own live claim, or the head of a merge train that a live runner drives (the board reads it as Building).</summary>
    public const string Working = "working";

    /// <summary>A full WIP section, or an epic at its own limit.</summary>
    public const string Wip = "wip";

    /// <summary>An unmet dependency edge, its own or an ancestor's.</summary>
    public const string Dependency = "dependency";

    /// <summary>Parked behind higher-ranking clear work, or waiting its turn in the merge train.</summary>
    public const string Turn = "turn";

    /// <summary>Waiting on a parent, a child, a sibling in flight, or a relative's claim.</summary>
    public const string Family = "family";

    /// <summary>An unanswered question, a person's assignment, a hold, a pause, a next column only a person moves work into, a review that is finished with no code and waits for a person to close it, or a clean review that waits for an owner or approver to approve it.</summary>
    public const string Person = "person";

    /// <summary>A heavy row held back while the account's session window is used past the board's threshold; the window resets by itself.</summary>
    public const string Usage = "usage";

    /// <summary>Every other fold.</summary>
    public const string Other = "other";
}

/// <summary>The two kinds of <see cref="RunnerTagSourceDto"/> - see it for what each carries.</summary>
public static class RunnerTagSourceKinds
{
    /// <summary>The issue's own project.</summary>
    public const string Project = "project";

    /// <summary>An ancestor issue, or the issue itself.</summary>
    public const string Issue = "issue";
}

/// <summary>
/// One of the project's bound remotes, as a dispatch names it - see
/// <see cref="ProjectRepositoryDto"/> for the write side. The server has
/// already done every comparison; a client maps <paramref name="MatchedRemote"/>
/// back to a path on disk and never canonicalises anything itself.
/// </summary>
/// <param name="Primary">The first entry in the project's own order - where a session starts.</param>
/// <param name="MatchedRemote">
/// The declared remote, spelled exactly as the runner sent it, whose canonical
/// form is this entry's - or null when none of the runner's declared remotes
/// matched it (including when the caller declared nothing at all).
/// </param>
/// <param name="PlaybookFilePath">
/// The fixed path (<c>.hatch/playbooks.yaml</c>) when some project reads this
/// repository's file as its own, primary repository, and null otherwise - the
/// one place a client is told the path rather than spelling it.
/// </param>
public record WorkRepositoryDto(string Remote, string Canonical, string? BaseBranch, bool Primary, string? MatchedRemote, string? PlaybookFilePath = null);

/// <summary>
/// One row of a pass: an issue the dispatcher looked at, and what it decided
/// about it.
/// </summary>
/// <remarks>
/// The fields <see cref="WorkDto"/> carries, minus the playbook prompt, the
/// children and the questions. Those three are the payload of a dispatch - one
/// agent, one issue - and loading them for every row would make a whole-board
/// read expensive for nothing, since a scan is read to find out what was
/// skipped and not to do the work.
/// </remarks>
/// <param name="Blocked">
/// Why the pass folded past this issue, or null where it did not. The first
/// entry with a null <c>Blocked</c> is the issue <c>work/next</c> returns for
/// the same arguments, because it is the same walk.
/// </param>
/// <param name="Kind">One of <see cref="WorkKinds"/>, as on <see cref="WorkDto"/>.</param>
/// <param name="Hop">As on <see cref="WorkDto"/>.</param>
/// <param name="HopKind">As on <see cref="WorkDto"/>.</param>
/// <param name="HopUnder">As on <see cref="WorkDto"/>.</param>
/// <param name="ClearNote">
/// Why a row that carries no <paramref name="Blocked"/> is clear at all, where
/// that is not otherwise obvious - today, only that a stall question lapsed
/// (<c>"its stall question lapsed after 5 minutes untouched"</c>). Null on
/// every row that is clear for the ordinary reason, which is most of them.
/// </param>
/// <param name="Model">
/// What a session dispatched for this row would run on: the issue's own
/// override, else the matched playbook's model. Null where no playbook
/// matched, and on an approve or close hop, which spends no session. Read by
/// a client that spawns, to know a row's model before it claims it.
/// </param>
/// <param name="DeniedTools">
/// The matched playbook's denied-tools rules, as written; null where no
/// playbook matched, empty where it denies nothing. Read by a client that
/// spawns, to skip a row its agent cannot honour before it claims it.
/// </param>
/// <param name="BlockedKind">
/// One of <see cref="BlockedKinds"/> naming which kind of fold <paramref
/// name="Blocked"/> is, or null exactly where <paramref name="Blocked"/> is
/// null. Lets a client group the queue without parsing the sentence.
/// </param>
/// <param name="Deadlocked">
/// True on a row no pass will ever clear on its own: it waits, through the
/// board's own folds, on rows that wait on it. Its <paramref name="Blocked"/>
/// sentence starts <c>deadlocked - </c>; <paramref name="BlockedKind"/> is
/// what the fold said and is unchanged.
/// </param>
/// <param name="Takers">
/// Names of the live runners that could take this row right now, sorted.
/// Null when the caller did not ask (<c>takers=true</c> on the queue read);
/// empty when no live runner can.
/// </param>
/// <param name="Untaken">
/// One entry per live runner that cannot take this row, each with the
/// fold's own sentence for why, filled in only when fewer than two runners
/// can take it. Null alongside a null <paramref name="Takers"/>; empty when
/// two or more can.
/// </param>
/// <param name="ProjectPriority">
/// The level of the project the issue sits in - one of
/// <see cref="ProjectPriorities.All"/>. The dispatcher works an expedited
/// project's clear rows first and never picks up a paused project's.
/// </param>
/// <param name="Answering">
/// One short sentence naming the issue and the question, set only where
/// <paramref name="Kind"/> is <see cref="WorkKinds.Answer"/>. Null on every other row.
/// </param>
/// <param name="Changing">
/// One short sentence saying what a change dispatch works out - how many epics it
/// weighs - set only where <paramref name="Kind"/> is <see cref="WorkKinds.Change"/>.
/// Null on every other row.
/// </param>
/// <param name="Design">
/// <see cref="DesignStages.Designing"/> on a clear row that is a marked issue being
/// designed, <see cref="DesignStages.Designed"/> on a marked issue whose design is
/// done, and null on every other row, marked or not.
/// </param>
public record QueueEntryDto(
    IssueDto Issue,
    StatusDto FromStatus,
    StatusDto? ToStatus,
    string? Blocked,
    string Kind = WorkKinds.Advance,
    bool Hop = false,
    string? HopKind = null,
    string? HopUnder = null,
    string? ClearNote = null,
    string? Model = null,
    IReadOnlyList<string>? DeniedTools = null,
    string? BlockedKind = null,
    bool Deadlocked = false,
    IReadOnlyList<string>? Takers = null,
    IReadOnlyList<RunnerReasonDto>? Untaken = null,
    string? TrainNote = null,
    string? ProjectPriority = null,
    string? Answering = null,
    string? Changing = null,
    string? Design = null);

/// <summary>
/// What a queue entry says about a marked issue's design - see
/// <see cref="QueueEntryDto.Design"/>.
/// </summary>
public static class DesignStages
{
    /// <summary>The row is the design row: a session designs it before it is broken down.</summary>
    public const string Designing = "designing";

    /// <summary>The design is done, so the issue takes the ordinary row.</summary>
    public const string Designed = "designed";
}

/// <summary>
/// One row of the queue as an idle runner reads it (<c>GET /api/work/queue?idle=true</c>):
/// the whole <see cref="QueueEntryDto"/> where nothing folded the row, and only
/// what a count of folded rows reads where something did.
/// </summary>
/// <remarks>
/// A folded row carries no <see cref="IssueDto"/>, which writes about a hundred
/// properties however little of it is filled. The list keeps the board's order,
/// which the runner's tiers rely on.
/// </remarks>
/// <param name="Key">The issue's key.</param>
/// <param name="Title">The issue's title.</param>
/// <param name="Priority">The issue's effective priority name, as <see cref="IssueDto.Priority"/>.</param>
/// <param name="ProjectPriority">As <see cref="QueueEntryDto.ProjectPriority"/>.</param>
/// <param name="Blocked">As <see cref="QueueEntryDto.Blocked"/>; null where the row is clear.</param>
/// <param name="BlockedKind">As <see cref="QueueEntryDto.BlockedKind"/>.</param>
/// <param name="Entry">The whole row where <paramref name="Blocked"/> is null; null where the row folded.</param>
public record IdleQueueRowDto(
    string Key,
    string Title,
    string Priority,
    string? ProjectPriority,
    string? Blocked,
    string? BlockedKind,
    QueueEntryDto? Entry);

/// <summary>
/// One live runner that cannot take a queue row right now, and why - see
/// <see cref="QueueEntryDto.Untaken"/>.
/// </summary>
/// <param name="Runner">The runner's name.</param>
/// <param name="Reason">The fold's own sentence for why that runner cannot take it.</param>
public record RunnerReasonDto(string Runner, string Reason);

/// <summary>
/// One issue in the review column that a runner holds a checkout for, and what
/// the board holds about its branch - what the runner's poll is read from.
/// </summary>
/// <remarks>
/// A fact about a branch and not work, so it is not narrowed by a claim, a
/// question, a date or an assignee: an issue somebody else is working still has
/// a branch, and whether it conflicts is still worth knowing.
/// </remarks>
/// <param name="Key">The issue's key.</param>
/// <param name="Repositories">
/// The project's bound repositories, each with <see cref="WorkRepositoryDto.MatchedRemote"/>
/// set to the runner's own spelling where the runner has a checkout of it.
/// Empty for a project that binds nothing, which is checked from the runner's
/// standing checkout.
/// </param>
/// <param name="MergeChecks">Every verdict the board holds for the issue, one per repository.</param>
/// <param name="BuildChecks">Every build verdict the board holds for the issue, one per repository. Absent from a board that predates them.</param>
/// <param name="PullRequestUrl">The pull request recorded on the issue, or null where none is. Absent from a board that predates it.</param>
/// <param name="MergeWork">
/// The judge's answer for a row in the merges column, or null for a row in
/// the review column. The client never re-derives it: the server judges,
/// and this is the judgement.
/// </param>
/// <param name="ProjectKey">
/// The issue's own project, since the driven set a heartbeat carries is
/// project keys and two projects may share a repository. Absent from a
/// board that predates it.
/// </param>
/// <param name="BranchKey">
/// The key the row's branch is named for. The row's own <paramref name="Key"/>
/// in every row this list holds: a task waiting on its parent's pull request has
/// no branch of its own to check and is left out of the list, so the key here is
/// always the one the poll should look for. Null from a server that predates it,
/// where the client reads <paramref name="Key"/>.
/// </param>
/// <param name="BranchTitle">The title the branch's slug is cut from, or null where <paramref name="BranchKey"/> is null.</param>
/// <param name="Landings">The landings the board holds for the issue, set only on a trunk-landing review row.</param>
/// <param name="LandingWork">The judge's answer for a trunk-landing review row - null on every other row, and on a board that predates it.</param>
/// <param name="PullRequestMergeState">What the board holds of the pull request's merge state - one of <see cref="MergeStates"/> - so a runner can tell whether what the forge answered is news. Null where none is held, and from a board that predates it.</param>
/// <param name="PullRequestReviewDecision">What the board holds of the pull request's review decision - one of <see cref="ReviewDecisions"/> - for the same comparison. Null where none is held, and from a board that predates it.</param>
/// <param name="PullRequestHeadSha">The head commit the board last read the pull request at, for the same comparison. Null where none is held, and from a board that predates it.</param>
/// <param name="PullRequestHeadSince">The moment the board first saw the pull request at that head - when the forge's pull request reached the branch tip, as far as the board can tell. Null where none is held, and from a board that predates it.</param>
/// <param name="Branch">The head branch of the issue's recorded pull request - from its contribution where it came from outside, else the one a runner read off the forge - which is the issue's change, and the only branch looked for in place of one named for the key. Null where no pull request is recorded, or none has been read yet, and from a board that predates it.</param>
/// <param name="WaitingPullRequest">The pull request written on the issue and not yet opened, for the project's driver to open - null where there is none, and from a board that predates it.</param>
/// <param name="BringCurrent">True on a review row whose build failed only as the trunk did, now that the trunk passes: the driver brings its branch current from the trunk, and no session is sent. False everywhere else, and from a board that predates it.</param>
/// <param name="ApproveHop">True on a review row whose move into the merges column is a clear approve hop - pre-approved, a pull request recorded, its build passing and its branch merging cleanly - as the board judges it. The driver makes the hop on its tick, so the move does not wait for a runner between two sessions. The train never works this out itself, and a board that flags a row the hop route then refuses costs one refusal. False everywhere else, and from a board that predates it.</param>
/// <param name="NoCodeDeclared">Whether the issue is declared finished with no code, so the driver declares a ticket whose pull request was closed unmerged once and not again. Null from a board that predates it, where the driver leaves a closed pull request's row alone.</param>
public record ReviewCheckDto(
    string Key,
    IReadOnlyList<WorkRepositoryDto> Repositories,
    IReadOnlyList<MergeCheckDto> MergeChecks,
    IReadOnlyList<BuildCheckDto>? BuildChecks = null,
    string? PullRequestUrl = null,
    MergeWorkDto? MergeWork = null,
    string ProjectKey = "",
    string Landing = Landings.PullRequest,
    string? BranchKey = null,
    string? BranchTitle = null,
    IReadOnlyList<LandingDto>? Landings = null,
    LandingWorkDto? LandingWork = null,
    string? PullRequestMergeState = null,
    string? PullRequestReviewDecision = null,
    string? PullRequestHeadSha = null,
    DateTimeOffset? PullRequestHeadSince = null,
    string? Branch = null,
    WaitingPullRequestDto? WaitingPullRequest = null,
    bool BringCurrent = false,
    bool ApproveHop = false,
    bool? NoCodeDeclared = null);

/// <summary>
/// A finished ticket whose recorded pull request the board still holds as open: what a runner needs to
/// look the pull request up in the open-pull-request list it already reads, and to close it where it
/// changes no files.
/// </summary>
/// <param name="Key">The ticket's key.</param>
/// <param name="ProjectKey">The ticket's project, since the driven set a heartbeat carries is project keys.</param>
/// <param name="Repositories">The project's bound repositories, with which of them the caller holds a checkout of.</param>
/// <param name="PullRequestUrl">The pull request recorded on the ticket.</param>
/// <param name="Branch">The head branch of the recorded pull request, or null before a runner has read it.</param>
public record FinishedPullRequestDto(
    string Key,
    string ProjectKey,
    IReadOnlyList<WorkRepositoryDto> Repositories,
    string PullRequestUrl,
    string? Branch = null);

/// <summary>The kind of work an issue in the merges column is, and why it is not work where it is not - see <see cref="Hatch.Api.Modules.Hatch.MergeWork.Judgement"/>.</summary>
/// <param name="IsHead">
/// Whether this row is the one the merges column's train is acting on next.
/// Defaulted true: a row with no siblings in its project's merges column is
/// already the head.
/// </param>
public record MergeWorkDto(string Kind, string Sentence, bool IsHead = true);

/// <summary>The kind of work a trunk-landing issue in review is, and why it is not work where it is not - see <see cref="Hatch.Api.Modules.Hatch.LandingWork.Judge"/>.</summary>
public record LandingWorkDto(string Kind, string Sentence);

// ---- Rollups ----

/// <summary>
/// One column's share of a subtree: how many of its leaves are sitting there.
/// </summary>
/// <remarks>
/// A status no leaf is in is absent rather than present with a zero - the
/// client already holds the column list and does not need a row that draws
/// nothing.
/// </remarks>
public record RollupSliceDto(int StatusId, int Count);

/// <summary>
/// What a subtree adds up to: the arithmetic every meter is drawn from, done
/// once on the server so the Plan page, the issue page and anything holding an
/// API key all read the same number. See <see cref="Rollup"/> for what a leaf
/// is and why it is the unit.
/// </summary>
/// <param name="Leaves">
/// The total the slices sum to - the number of issues with no children beneath
/// this one, or one when this issue is a leaf itself.
/// </param>
/// <param name="Done">Leaves sitting in a terminal column. The numerator of "how far along is this".</param>
/// <param name="Waiting">
/// Open questions on this issue and every descendant, at any depth. What says
/// an epic is blocked on a person rather than on an agent, counted through
/// <see cref="Questions.WaitingCountsAsync"/> so there is still one definition of
/// "open".
/// </param>
/// <param name="Slices">In board order (<c>sortOrder</c>, then id), empty columns absent.</param>
public record RollupDto(int Leaves, int Done, int Waiting, IReadOnlyList<RollupSliceDto> Slices);

/// <summary>One direct child of the issue asked about, with its own rollup.</summary>
/// <param name="IsLeaf">
/// Whether it has children of its own - the flag that tells a client to draw a
/// status pill rather than a bar. A field rather than something inferred from
/// <see cref="RollupDto.Leaves"/> being one, because a story with a single task
/// and a task with none must not look alike on the wire.
/// </param>
public record ChildRollupDto(IssueCardDto Issue, bool IsLeaf, RollupDto Rollup);

/// <summary>
/// One subtree and the row under it: what the issue page draws beneath an epic
/// or a story. The children are the direct ones, in rank order, each carrying
/// the rollup of everything beneath <em>it</em> - so a stack of meters agrees
/// with the one above it by construction.
/// </summary>
public record IssueRollupDto(string Key, RollupDto Rollup, IReadOnlyList<ChildRollupDto> Children);

/// <summary>
/// One epic on the Plan page: the card, what everything beneath it adds up to,
/// and the epics beneath it drawn the same way.
/// </summary>
/// <param name="Rollup">
/// The whole subtree, not only the epics in <paramref name="Children"/> - every
/// story, task and bug under it at any depth. An epic's meter would otherwise
/// read as empty until somebody filed an epic inside it.
/// </param>
/// <param name="Children">
/// The epics below this one, each appearing exactly here and not again at the
/// top level, so the page draws the tree once. Ordered by key.
/// </param>
public record PlanEntryDto(IssueCardDto Issue, bool IsLeaf, RollupDto Rollup, IReadOnlyList<PlanEntryDto> Children);

/// <summary>
/// The landscape in one request: every epic in the tracker with what it adds up
/// to, so the Plan page is a list of meters rather than a question per bar.
/// </summary>
/// <param name="Epics">The epics with no parent, each carrying the epics beneath it. Ordered by key.</param>
/// <param name="Loose">
/// The work that hangs under no epic at all - the leaves below every root issue
/// that is not an epic, and <c>leaves: 0</c> when there is none. It is here so
/// that the Plan page cannot quietly become a view that hides half the tracker:
/// an operator who files a story without a parent should be able to see that
/// they did.
/// </param>
public record PlanDto(IReadOnlyList<PlanEntryDto> Epics, RollupDto Loose);

// ---- Reports ----

/// <summary>
/// One active stretch of an issue in one column, clipped to the range asked for.
/// </summary>
/// <param name="StatusId">The column the issue stood in for the stretch.</param>
/// <param name="From">When the stretch began, or the start of the range if it began before it.</param>
/// <param name="To">
/// When the stretch ended. Null while the stretch continues past the range's
/// end - the issue is still in that column, or left it after the range closed.
/// </param>
public record TimelineSegmentDto(int StatusId, DateTimeOffset From, DateTimeOffset? To);

/// <summary>
/// One row of the timeline: an issue, when it was active in the range, and the
/// rows beneath it that were active too.
/// </summary>
/// <param name="Issue">The card the row draws.</param>
/// <param name="CreatedBy">The issue's creator; an empty string on the Other entry.</param>
/// <param name="IsLeaf">
/// The issue has no children in the tracker at all - the same meaning as
/// <see cref="PlanEntryDto.IsLeaf"/> - whether or not any of them are in
/// <paramref name="Children"/>.
/// </param>
/// <param name="Segments">
/// The issue's <em>own</em> active stretches in the range, oldest first. May be
/// empty on a child that is present only because a descendant has activity, and
/// on no top-level epic.
/// </param>
/// <param name="Children">
/// In rank order, only those with activity in the range at or below them.
/// </param>
public record TimelineEntryDto(
    IssueCardDto Issue,
    string CreatedBy,
    bool IsLeaf,
    IReadOnlyList<TimelineSegmentDto> Segments,
    IReadOnlyList<TimelineEntryDto> Children);

/// <summary>
/// When the work happened: every top-level epic that was active in a range, and
/// the work beneath each, drawn as stretches along one time axis.
/// </summary>
/// <param name="From">The start of the range the answer covers.</param>
/// <param name="To">The end of the range the answer covers.</param>
/// <param name="Epics">
/// Top-level epics with an active stretch of their own in the range, ordered by
/// the start of their first segment, then key.
/// </param>
/// <param name="Other">
/// The work under no epic as one synthetic entry (card key <c>other</c>, type
/// <c>epic</c>, title <c>Other</c>, <c>StatusId</c> 0, empty <c>ProjectKey</c>),
/// whose segments are one hull segment. Null when nothing loose was active.
/// </param>
/// <param name="Creators">
/// The distinct creators of the top-level rows of the answer <em>before</em> the
/// <c>createdBy</c> filter, sorted - so the filter's own choices do not shrink as
/// it is applied.
/// </param>
/// <param name="Unresolved">
/// Stretches in the range that named a column no longer on the board and were
/// left out.
/// </param>
public record TimelineDto(
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<TimelineEntryDto> Epics,
    TimelineEntryDto? Other,
    IReadOnlyList<string> Creators,
    int Unresolved);

/// <summary>One instant on the cumulative flow's grid, and how many issues sat in each column, and in each project, then.</summary>
/// <param name="At">The grid point, in <see cref="CumulativeFlowDto.StepMinutes"/>-sized intervals from <see cref="CumulativeFlowDto.From"/>.</param>
/// <param name="Counts">Parallel to <see cref="CumulativeFlowDto.Columns"/>: how many issues sat in each column at <paramref name="At"/>. A terminal column counts only what closed inside the window, so it starts at zero at the grid's first point rather than at whatever it already held.</param>
/// <param name="ProjectCounts">Parallel to <see cref="CumulativeFlowDto.Projects"/>: how many issues sat in each project at <paramref name="At"/>, cut from the same stretches as <paramref name="Counts"/> and so summing to the same total.</param>
public record CumulativeFlowPointDto(DateTimeOffset At, IReadOnlyList<int> Counts, IReadOnlyList<int> ProjectCounts);

/// <summary>
/// How many issues sat in each board column over time: one point per grid
/// step from <see cref="From"/> to <see cref="To"/>.
/// </summary>
/// <param name="From">The start of the range the grid covers, clamped forward to the first issue's creation and never past <see cref="To"/>.</param>
/// <param name="To">The end of the range the answer covers, as resolved.</param>
/// <param name="StepMinutes">The grid's bucket size in minutes: the finest of 1, 5, 15, 30, 60, 180, 360, 720, 1440 or 10080 that fits the point budget.</param>
/// <param name="Columns">The board's columns, in board order, deferred columns excluded — parallel to each point's <see cref="CumulativeFlowPointDto.Counts"/>.</param>
/// <param name="Projects">The project keys in scope, in <c>/api/projects</c>'s own order — parallel to each point's <see cref="CumulativeFlowPointDto.ProjectCounts"/>.</param>
/// <param name="Points">One per grid step, oldest first.</param>
/// <param name="Unresolved">Stretches in the range that named a column no longer on the board and were left out.</param>
public record CumulativeFlowDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int StepMinutes,
    IReadOnlyList<int> Columns,
    IReadOnlyList<string> Projects,
    IReadOnlyList<CumulativeFlowPointDto> Points,
    int Unresolved);

/// <summary>One bar of the board health read: a stretch of the window, what moved in it and where work stood at its end.</summary>
/// <param name="Start">The bar's first instant.</param>
/// <param name="End">The bar's end, exclusive. The last bar is read at the instant the answer was made, not here.</param>
/// <param name="Board">Moves right the board made itself in the bar: a hop, a merge, a landing or a push back.</param>
/// <param name="Runner">Moves right a runner made in the bar, under the claim it held.</param>
/// <param name="Person">Moves right everyone else made in the bar.</param>
/// <param name="Moved">The three above added up.</param>
/// <param name="Waiting">Issues standing in a column before implementation at the bar's end.</param>
/// <param name="InFlight">Issues standing from the implementation column up to, not into, a terminal one.</param>
/// <param name="Done">Issues that closed inside the window and stood closed at the bar's end.</param>
/// <param name="WaitingPullRequests">Pull requests in review waiting on a person at the bar's end.</param>
/// <param name="WaitingQuestions">Questions waiting on a person at the bar's end.</param>
/// <param name="OldestInFlightSeconds">How long the oldest issue with no children had stood in flight at the bar's end; null when none.</param>
/// <param name="OldestWaitSeconds">How long the oldest pull request or question had waited on a person; null when none.</param>
/// <param name="Ages">The in-flight issues with no children, split by how long each had stood in its column against that column's normal, at the bar's end.</param>
public record BoardHealthBarDto(
    DateTimeOffset Start,
    DateTimeOffset End,
    int Board,
    int Runner,
    int Person,
    int Moved,
    int Waiting,
    int InFlight,
    int Done,
    int WaitingPullRequests,
    int WaitingQuestions,
    long? OldestInFlightSeconds,
    long? OldestWaitSeconds,
    BoardHealthAgesDto Ages);

/// <summary>
/// Four counts of the in-flight issues with no children at one bar's end, which add up to
/// that bar's in-flight leaves (not <c>InFlight</c>, which also counts parents). Each is judged by
/// the one rule the card's age chip uses: the column's normal, the ninetieth percentile of its
/// finished stays over thirty days. An earlier bar is judged against today's normals.
/// </summary>
/// <param name="Healthy">In the column for less than half its normal.</param>
/// <param name="Aging">From half the normal up to, and including, the normal.</param>
/// <param name="PastNormal">Longer than the normal.</param>
/// <param name="NoNormal">The column has no normal yet: fewer than ten finished stays.</param>
public record BoardHealthAgesDto(int Healthy, int Aging, int PastNormal, int NoNormal);

/// <summary>
/// One issue in flight now, as the board health read lists it: who it is, where it stands and
/// how old it is against its column.
/// </summary>
/// <param name="Key">The issue's key, such as <c>AER-12</c>.</param>
/// <param name="Title">The issue's title.</param>
/// <param name="StatusId">The id of the column it stands in.</param>
/// <param name="StatusName">The name of that column.</param>
/// <param name="EnteredAt">When it entered the column, no earlier than the issue's creation.</param>
/// <param name="Seconds">How long it has stood there, in whole seconds.</param>
/// <param name="NormalSeconds">The column's normal in seconds; null when the column has none yet.</param>
/// <param name="Band">One of <c>healthy</c>, <c>aging</c>, <c>pastNormal</c> or <c>noNormal</c>.</param>
public record BoardHealthIssueDto(
    string Key,
    string Title,
    int StatusId,
    string StatusName,
    DateTimeOffset EnteredAt,
    long Seconds,
    long? NormalSeconds,
    string Band);

/// <summary>
/// The whole health of the board over a window in one read: twenty-four equal
/// bars of what moved right and who moved it, where work stood and what waited on
/// a person. Counts and durations, and one list that names the issues in flight now: it names only
/// issues the caller may already see, and narrows to <c>project</c> when that is given.
/// </summary>
/// <param name="From">The first bar's start, on the UTC clock.</param>
/// <param name="To">The last bar's end.</param>
/// <param name="BarMinutes">How wide a bar is: the window divided by twenty-four.</param>
/// <param name="Bars">The twenty-four bars, oldest first; none when no issue is in scope yet.</param>
/// <param name="Total">Moves right over the whole window.</param>
/// <param name="PreviousTotal">Moves right over the window before it, for comparison.</param>
/// <param name="PastNormal">Issues with no children standing in flight longer than their column's normal, now.</param>
/// <param name="HasWorkColumn">Whether the board has an implementation column; without one no bar counts waiting, in flight or done.</param>
/// <param name="Runners">A lane for each runner the caller may see, on the same bars, and how many are up now.</param>
/// <param name="InFlightIssues">Every issue with no children standing in flight now, longest stay first. The server caps nothing: a page that draws fewer says how many it left out.</param>
/// <param name="LastWaitedAt">The instant the latest wait on a person ended, so a page can say how long nothing has waited. Null while anything waits now, and when no issue is in scope. Looks back thirty days at most; see <paramref name="LastWaitedIsFloor"/>.</param>
/// <param name="LastWaitedIsFloor">True when nothing waited in the thirty days and <paramref name="LastWaitedAt"/> is a floor, not an event: now minus thirty days, or on a board younger than that the earliest issue in scope's creation. A page says "over" the age it gives.</param>
public record BoardHealthDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int BarMinutes,
    IReadOnlyList<BoardHealthBarDto> Bars,
    int Total,
    int PreviousTotal,
    int PastNormal,
    bool HasWorkColumn,
    BoardHealthRunnersDto Runners,
    IReadOnlyList<BoardHealthIssueDto> InFlightIssues,
    DateTimeOffset? LastWaitedAt,
    bool LastWaitedIsFloor);

/// <summary>
/// The runners' half of the board health read: one lane for each runner up at
/// any time in the window, and the counts the Runners tile heads itself with.
/// </summary>
/// <param name="Up">Lanes whose runner is not gone now.</param>
/// <param name="Paused">Of those, the ones paused now, by a person or by the board.</param>
/// <param name="WithLane">How many lanes there are: the length of <paramref name="Lanes"/>.</param>
/// <param name="Lanes">Up now first, then heard from most recently, then by name. The server caps nothing.</param>
public record BoardHealthRunnersDto(
    int Up,
    int Paused,
    int WithLane,
    IReadOnlyList<BoardHealthLaneDto> Lanes);

/// <summary>One runner over the window: who it is, how it stands now, and a cell for each bar.</summary>
/// <param name="Name">The runner's name.</param>
/// <param name="Up">Whether the runner is not gone now.</param>
/// <param name="Paused">Whether the runner is paused now, by a person or by the board.</param>
/// <param name="LastSeenAt">When the runner was last heard from.</param>
/// <param name="Cells">Twenty-four cells, oldest first, one for each of the read's bars.</param>
public record BoardHealthLaneDto(
    string Name,
    bool Up,
    bool Paused,
    DateTimeOffset LastSeenAt,
    IReadOnlyList<BoardHealthCellDto> Cells);

/// <summary>What a runner was doing in one bar.</summary>
/// <param name="State">One of <c>let-go</c>, <c>down</c>, <c>moved</c>, <c>working</c>, <c>idle</c>, <c>paused</c>, <c>off</c> or <c>blank</c>.</param>
/// <param name="Why">
/// For <c>let-go</c>: <c>dropped</c>, <c>lapsed</c>, <c>stalled</c> or <c>errored</c>. For <c>down</c>:
/// <c>out-of-usage</c>, <c>not-starting</c>, <c>signed-out</c>, or <c>agent-down</c> when the kind is not known.
/// For <c>paused</c>: <c>board</c> when the board imposed it. For <c>idle</c>: <c>wip</c> when a WIP limit held the
/// work the runner could take, <c>nothing-clear</c> when nothing was clear for it, null when no reason was kept. Otherwise null.
/// </param>
/// <param name="Until">
/// Set on an out-of-usage cell only: the latest reset among the exhausted stretches that touch the bar.
/// Null where the record has none, as in a row written before the reset was kept.
/// </param>
public record BoardHealthCellDto(string State, string? Why, DateTimeOffset? Until = null);

/// <summary>One board column's counts over a flow report's window.</summary>
/// <param name="StatusId">The column's id.</param>
/// <param name="Name">The column's name, as the board spells it.</param>
/// <param name="Entered">How many times an issue entered the column in the window.</param>
/// <param name="Left">How many times an issue left the column in the window.</param>
/// <param name="Dwelled">
/// How many stretches in the column ended in the window and have a dwell: every one of them
/// but those paused from entry to exit, so it is never more than <paramref name="Left"/>.
/// </param>
/// <param name="MedianDwellSeconds">
/// The median of those dwells, each a stretch's length less the time it was paused; null when there are none.
/// </param>
/// <param name="P90DwellSeconds">The ninetieth percentile of those dwells; null when there are none.</param>
/// <param name="Standing">How many issues stand in the column at the window's end.</param>
public record FlowColumnDto(
    int StatusId,
    string Name,
    int Entered,
    int Left,
    int Dwelled,
    long? MedianDwellSeconds,
    long? P90DwellSeconds,
    int Standing);

/// <summary>How many times one hop kind carried an issue across a flow report's window.</summary>
/// <param name="Kind">The hop kind, as the board names it.</param>
/// <param name="Count">How many hops of that kind.</param>
public record FlowHopDto(string Kind, int Count);

/// <summary>The window-wide half of a flow report.</summary>
/// <param name="Dropped">How many claims were released as dropped.</param>
/// <param name="Hops">Every hop kind with its count, in the fold's fixed order.</param>
/// <param name="SendBacks">How many moves went to an earlier column.</param>
/// <param name="QuestionsAsked">How many questions were asked in the window.</param>
/// <param name="QuestionsAnswered">How many questions a person answered in the window; a question the board answered by lapsing it is not counted here.</param>
/// <param name="QuestionsLapsed">How many questions were answered in the window by the board lapsing them, not by a person.</param>
/// <param name="MedianAnswerWaitSeconds">The median wait for a person's answer; null when no person answered.</param>
/// <param name="LongestAnswerWaitSeconds">The longest wait for a person's answer; null when no person answered.</param>
/// <param name="Sessions">How many work-log sessions ended in the window.</param>
/// <param name="SessionErrors">How many of those ended in error.</param>
public record FlowWindowDto(
    int Dropped,
    IReadOnlyList<FlowHopDto> Hops,
    int SendBacks,
    int QuestionsAsked,
    int QuestionsAnswered,
    int QuestionsLapsed,
    long? MedianAnswerWaitSeconds,
    long? LongestAnswerWaitSeconds,
    int Sessions,
    int SessionErrors);

/// <summary>
/// How work moved through the board over a range: counts and durations per
/// column, and the window-wide tallies. No member names an issue.
/// </summary>
/// <param name="From">The start of the range, clamped forward to the first issue's creation and never past <see cref="To"/>.</param>
/// <param name="To">The end of the range, as resolved.</param>
/// <param name="Columns">The board's columns, in board order, deferred columns excluded.</param>
/// <param name="Window">The tallies that belong to no one column.</param>
/// <param name="Unresolved">Stretches that named a column no longer on the board and were left out.</param>
public record FlowDto(
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<FlowColumnDto> Columns,
    FlowWindowDto Window,
    int Unresolved);

/// <summary>How many increments and epics shipped in one period, or in the whole range.</summary>
/// <param name="Increments">Issues with no children of their own that shipped.</param>
/// <param name="Epics">Issues of type epic that shipped, whatever their children.</param>
public record VelocityCountsDto(int Increments, int Epics);

/// <summary>The same two counts, divided by the range's length in periods and left unrounded.</summary>
/// <param name="Increments">Increments shipped per period.</param>
/// <param name="Epics">Epics shipped per period.</param>
public record VelocityMeanDto(double Increments, double Epics);

/// <summary>One period of the velocity read, half-open: <c>[Start, End)</c>.</summary>
/// <param name="Start">The period's start; the range's start in the first, which may be short.</param>
/// <param name="End">The period's end; the range's end in the last.</param>
/// <param name="Increments">Increments that shipped in the period.</param>
/// <param name="Epics">Epics that shipped in the period.</param>
public record VelocityBucketDto(DateTimeOffset Start, DateTimeOffset End, int Increments, int Epics);

/// <summary>
/// How many increments and epics shipped in each period of a range. No member names an issue.
/// </summary>
/// <param name="From">The start of the range, clamped forward to the first issue's creation and never past <see cref="To"/>.</param>
/// <param name="To">The end of the range, as resolved.</param>
/// <param name="BucketMinutes">The length of one period, in minutes.</param>
/// <param name="Buckets">The periods, oldest first. The last ends at <see cref="To"/>.</param>
/// <param name="Totals">The counts over the whole range.</param>
/// <param name="MeanPerBucket">Each total over the range's length in periods; a fraction where the first period is short.</param>
public record VelocityDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int BucketMinutes,
    IReadOnlyList<VelocityBucketDto> Buckets,
    VelocityCountsDto Totals,
    VelocityMeanDto MeanPerBucket);

/// <summary>An issue and how many of its sessions errored having spent nothing.</summary>
/// <param name="Key">The issue's display key, as <c>HA-12</c>.</param>
public record ReworkErroredDto(string Key, int Count);

/// <summary>
/// The pull-request half of one window of rework: the pull requests merged in it, and what getting them
/// merged took. Each ticket counts once, at its first merge.
/// </summary>
/// <param name="Merged">Tickets whose pull request merged in the window.</param>
/// <param name="FixUpSessions">Sessions on those tickets that started from the review column or past it, whenever they ran.</param>
/// <param name="FixUpCostUsd">The priced fix-up sessions' cost, in dollars. Unpriced sessions add nothing here and are counted in <paramref name="FixUpUnpriced"/>.</param>
/// <param name="FixUpUnpriced">Fix-up sessions the agent reported no price for - unpriced, not free.</param>
/// <param name="Builds">Distinct commits whose build was checked on those tickets, up to each one's merge.</param>
/// <param name="Conflicts">Times a merge check on those tickets turned to conflicting, up to each one's merge.</param>
/// <param name="FixUpSessionsPerPullRequest">Null when none merged.</param>
/// <param name="FixUpCostUsdPerPullRequest">Null when none merged.</param>
/// <param name="BuildsPerPullRequest">Null when none merged.</param>
/// <param name="ConflictsPerPullRequest">Null when none merged.</param>
public record ReworkPullRequestsDto(
    int Merged,
    int FixUpSessions,
    decimal FixUpCostUsd,
    int FixUpUnpriced,
    int Builds,
    int Conflicts,
    double? FixUpSessionsPerPullRequest,
    decimal? FixUpCostUsdPerPullRequest,
    double? BuildsPerPullRequest,
    double? ConflictsPerPullRequest);

/// <summary>One window of one row of the rework report.</summary>
/// <param name="TicketsDone">Leaf tickets whose first move into a terminal column fell in the window.</param>
/// <param name="SessionsOnDone">Every session on those tickets, whenever it ran.</param>
/// <param name="SessionsPerTicketDone">Null when no ticket is done.</param>
/// <param name="ErroredNoSpend">Sessions that errored, spent no tokens and ended in the window, on any issue.</param>
/// <param name="ErroredNoSpendTop">Up to three issues with the most of them, most first, ties by key.</param>
/// <param name="PullRequests">Null for a project that lands on the trunk, and for a board with no pull-request project: none, not zero.</param>
public record ReworkPeriodDto(
    int TicketsDone,
    int SessionsOnDone,
    double? SessionsPerTicketDone,
    int ErroredNoSpend,
    IReadOnlyList<ReworkErroredDto> ErroredNoSpendTop,
    ReworkPullRequestsDto? PullRequests);

/// <summary>One project's rework, or the board's.</summary>
/// <param name="ProjectId">Null on the board row.</param>
/// <param name="Key">The project key; null on the board row.</param>
public record ReworkRowDto(int? ProjectId, string? Key, ReworkPeriodDto Current, ReworkPeriodDto Previous);

/// <summary>
/// How much work came back, over a window and the window before it of the same length.
/// </summary>
/// <param name="From">The start of the window, as asked.</param>
/// <param name="To">The end of the window, as resolved.</param>
/// <param name="PreviousFrom">As far before <paramref name="From"/> as the window is long, and no earlier than the first issue.</param>
/// <param name="PreviousTo">Where the window before ends: <paramref name="From"/>.</param>
/// <param name="Projects">One row per project, in key order.</param>
/// <param name="Board">The projects above, summed.</param>
public record ReworkDto(
    DateTimeOffset From,
    DateTimeOffset To,
    DateTimeOffset PreviousFrom,
    DateTimeOffset PreviousTo,
    IReadOnlyList<ReworkRowDto> Projects,
    ReworkRowDto Board);

/// <summary>Who answered or approved, and how many times: a person, a key, the board itself, or a name found nowhere.</summary>
/// <param name="Name">The actor's name as the trail wrote it; <c>Hatch</c> for the board.</param>
/// <param name="Kind"><c>person</c>, <c>key</c>, <c>board</c> or <c>unknown</c>.</param>
public record DecisionActorDto(string Name, string Kind, int Count);

/// <summary>One step of the decisions-owed read: what stood waiting on a person at its end.</summary>
/// <param name="Start">Where the step begins.</param>
/// <param name="End">Where the step is read: its end, or the window's end for the last.</param>
/// <param name="Questions">Questions open at <paramref name="End"/>.</param>
/// <param name="PullRequests">Pull requests in review, recorded and not pre-approved at <paramref name="End"/>.</param>
/// <param name="OldestWaitSeconds">The longest any of them had waited at <paramref name="End"/>; null when none waited.</param>
public record DecisionsOwedStepDto(
    DateTimeOffset Start, DateTimeOffset End, int Questions, int PullRequests, long? OldestWaitSeconds);

/// <summary>The window-wide half of one row of the decisions-owed read.</summary>
/// <param name="Asked">Questions asked in the window.</param>
/// <param name="Answered">Questions a person or key first answered in the window.</param>
/// <param name="Lapsed">Questions the board let lapse in the window; a lapse is no answer.</param>
/// <param name="Settled">Questions the board settled in the window, letting the work go ahead on them.</param>
/// <param name="Overturned">Of those, the ones a person has overturned, at any time up to this read.</param>
/// <param name="MedianWaitSeconds">Median of asked-to-answered for the answered, in whole seconds; null when none.</param>
/// <param name="P90WaitSeconds">The same at the 90th percentile; null when none.</param>
/// <param name="AnsweredBy">Who wrote those answers, with counts.</param>
/// <param name="Approved">Pull requests approved in the window: moved out of review into a protected column.</param>
/// <param name="ApprovedBy">Who approved them, with counts.</param>
/// <param name="Reasons">
/// The questions asked in the window, by reason: always six entries, the five of
/// <see cref="QuestionReasons.All"/> in order and then <c>null</c> for none given, zeros included.
/// They add up to <paramref name="Asked"/>.
/// </param>
public record DecisionsOwedWindowDto(
    int Asked,
    int Answered,
    int Lapsed,
    int Settled,
    int Overturned,
    long? MedianWaitSeconds,
    long? P90WaitSeconds,
    IReadOnlyList<DecisionActorDto> AnsweredBy,
    int Approved,
    IReadOnlyList<DecisionActorDto> ApprovedBy,
    IReadOnlyList<DecisionReasonDto> Reasons);

/// <summary>How many questions were asked for one reason.</summary>
/// <param name="Reason">One of <see cref="QuestionReasons"/>, or null for the questions that gave none.</param>
/// <param name="Count">Questions asked in the window for it.</param>
public record DecisionReasonDto(string? Reason, int Count);

/// <summary>One project's decisions owed, or the board's.</summary>
/// <param name="ProjectId">Null on the board row.</param>
/// <param name="Key">The project key; null on the board row.</param>
/// <param name="Limit">The project's decisions limit as it is today, no history kept; null on the board row and where none is set.</param>
public record DecisionsOwedRowDto(
    int? ProjectId, string? Key, int? Limit, IReadOnlyList<DecisionsOwedStepDto> Steps, DecisionsOwedWindowDto Window);

/// <summary>
/// How many decisions a person owed across a window, how long the oldest waited,
/// and who answered them.
/// </summary>
/// <param name="From">The start of the window, as resolved.</param>
/// <param name="To">The end of the window, as resolved.</param>
/// <param name="StepMinutes">How wide a step is: sixty, or 1440 past forty-eight hours.</param>
/// <param name="Projects">One row per board project, in key order.</param>
/// <param name="Board">The projects above, summed.</param>
public record DecisionsOwedDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int StepMinutes,
    IReadOnlyList<DecisionsOwedRowDto> Projects,
    DecisionsOwedRowDto Board);

/// <summary>One step of the WIP report: when it is read, and the runners idle then.</summary>
/// <param name="Start">Where the step begins.</param>
/// <param name="End">Where the step is read: its end, or the window's end for the last.</param>
/// <param name="IdleRunners">Runners, whoever may see them, running or stopping at <paramref name="End"/> and holding no claim.</param>
public record WipReportStepDto(DateTimeOffset Start, DateTimeOffset End, int IdleRunners);

/// <summary>One slice at one step of the WIP report.</summary>
/// <param name="Load">Issues the slice counted at the step's end: one per line of the tree in a section column, parked ones left out.</param>
/// <param name="Parked">Parked issues that gave their slot back, one per line of the tree; <c>Load + Parked</c> is the load before parking.</param>
/// <param name="Limit">The limit as it is today, resolved against the runners at the instant where it is a multiple; null where none is set.</param>
/// <param name="PerRunner">The multiple of runners <paramref name="Limit"/> is set as; null where it is a fixed number or none is set.</param>
/// <param name="Runners">How many runners <paramref name="Limit"/> was resolved against; null where it is not a multiple.</param>
/// <param name="AtLimit">A limit is set and <paramref name="Load"/> had reached it.</param>
public record WipReportSliceStepDto(int Load, int Parked, int? Limit, int? PerRunner, int? Runners, bool AtLimit);

/// <summary>One slice of the WIP report: the issue types it counts, and a figure for each step.</summary>
public record WipReportSliceDto(IReadOnlyList<string> Types, IReadOnlyList<WipReportSliceStepDto> Steps);

/// <summary>
/// How full each WIP slice was across a window, how much of it was parked, and
/// how many runners sat idle. House-wide: no project narrows it.
/// </summary>
/// <param name="From">The start of the window, as resolved.</param>
/// <param name="To">The end of the window, as resolved.</param>
/// <param name="StepMinutes">How wide a step is: sixty, or 1440 past forty-eight hours.</param>
/// <param name="Steps">The steps, in time order; each slice's steps line up with these.</param>
/// <param name="Slices">Every slice, in the order the board prints them.</param>
public record WipReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int StepMinutes,
    IReadOnlyList<WipReportStepDto> Steps,
    IReadOnlyList<WipReportSliceDto> Slices);

/// <summary>One reason's share of a row of the time split.</summary>
/// <param name="Reason">One of <c>agent</c>, <c>person</c>, <c>dependency</c>, <c>wip</c>, <c>build</c>, <c>train</c> or <c>runner</c>.</param>
/// <param name="TotalHours">The hours the row's tickets spent on this reason, to two places.</param>
/// <param name="Share">The fraction of the row's span time this reason took, between zero and one.</param>
/// <param name="MedianHours">The median hours a ticket spent on this reason, zero where a ticket had none; null where the row has no tickets.</param>
public record TimeSplitReasonDto(string Reason, double TotalHours, double Share, double? MedianHours);

/// <summary>A project's row of the time split, or the board's.</summary>
/// <param name="ProjectId">The project's id; null on the board row.</param>
/// <param name="Key">The project's key; null on the board row.</param>
/// <param name="Tickets">How many finished tickets the row counts.</param>
/// <param name="Reasons">One entry per reason, in the order the first to hold wins.</param>
public record TimeSplitRowDto(int? ProjectId, string? Key, int Tickets, IReadOnlyList<TimeSplitReasonDto> Reasons);

/// <summary>
/// One week of the hours work waited on a person: the tickets finished in it.
/// </summary>
/// <param name="From">The Monday 00:00 UTC the week began on.</param>
/// <param name="To">The next Monday 00:00 UTC, not part of the week.</param>
/// <param name="Finished">False for the week that is not over, whose figures are so far.</param>
/// <param name="PersonHours">The hours the week's tickets waited on a person, to two places.</param>
/// <param name="Tickets">How many tickets finished in the week.</param>
/// <param name="Waited">How many of them waited on a person at all.</param>
/// <param name="Share">The fraction of those tickets' time that was waiting on a person, between zero and one.</param>
/// <param name="FirstPass">Whether the board's part made its first pass in this week. Always false for a caller who does not see the whole board.</param>
public record WaitWeekDto(
    DateTimeOffset From, DateTimeOffset To, bool Finished, double PersonHours, int Tickets, int Waited, double Share,
    bool FirstPass);

/// <summary>The last twelve weeks, oldest first, the current one last.</summary>
/// <param name="Weeks">One entry a week, a week with nothing finished among them.</param>
public record WaitWeeksDto(IReadOnlyList<WaitWeekDto> Weeks);

/// <summary>One finished ticket and how its time divided.</summary>
/// <param name="Key">The ticket's display key, such as <c>AER-12</c>.</param>
/// <param name="Title">The ticket's title.</param>
/// <param name="SpanStart">When the ticket first entered a section column.</param>
/// <param name="SpanEnd">When the ticket first entered a terminal column.</param>
/// <param name="Seconds">Whole seconds for each reason; they add up to the span's seconds less the time the ticket was parked.</param>
public record TimeSplitTicketDto(
    string Key, string Title, DateTimeOffset SpanStart, DateTimeOffset SpanEnd, IReadOnlyDictionary<string, long> Seconds);

/// <summary>
/// How the time of finished tickets split between an agent working and each kind
/// of waiting, per project and for the board.
/// </summary>
/// <param name="From">The start of the window, as resolved.</param>
/// <param name="To">The end of the window, as resolved.</param>
/// <param name="Projects">One row per project the caller sees, in key order.</param>
/// <param name="Board">The sum of the project rows, with medians read over every ticket pooled.</param>
/// <param name="Tickets">Every finished ticket counted, oldest finish first.</param>
public record TimeSplitDto(
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<TimeSplitRowDto> Projects,
    TimeSplitRowDto Board,
    IReadOnlyList<TimeSplitTicketDto> Tickets);

// ---- The work log ----

/// <summary>
/// What one model cost inside one session - the row's breakdown, one entry per
/// model the session used.
/// </summary>
/// <remarks>
/// Hatch's names, not Anthropic's. The CLI's <c>result</c> event spells these
/// <c>inputTokens</c>, <c>cacheCreationInputTokens</c>, <c>costUSD</c> and so
/// on, and the translation happens once, in the runner's stream renderer
/// (<c>src/Hatch.Cli/StreamRender.cs</c>), the same file that is the only one
/// that knows the battery's vendor spelling. Nothing downstream of the wire
/// should have to know two vocabularies.
/// </remarks>
/// <param name="CostUsd">Dollars, or null when the agent reported no price - unpriced, not free.</param>
public record WorkLogModelUseDto(
    string Model,
    long InputTokens,
    long OutputTokens,
    long CacheCreationTokens,
    long CacheReadTokens,
    decimal? CostUsd);

/// <summary>
/// One file a session read, and how many times - a path and a count, and never
/// anything else. No contents, no arguments, no line ranges.
/// </summary>
/// <param name="Path">As the agent spelled it, clipped to <c>EfHatchWorkLogEntry.MaxReadPathLength</c>.</param>
/// <param name="Count">How many times the session read it.</param>
public record WorkLogReadDto(string Path, int Count);

/// <summary>
/// One finished session, as the dispatcher reports it.
/// </summary>
/// <remarks>
/// Two fields on the stored row are deliberately absent here, and both for the
/// same reason: they are derived, and a caller that could send them is a caller
/// that could make the row disagree with itself.
///
/// The four token counts are the sum over <paramref name="Models"/>, computed by
/// the endpoint. And <c>Described</c> is whether a title or a summary actually
/// arrived - a run that died before it could say what it did still gets its row,
/// with every metric intact and the mark on the wire rather than left for a
/// client to infer from an empty string.
/// </remarks>
/// <param name="SessionId">What <c>claude --resume</c> takes.</param>
/// <param name="StartedAt">Wall clock at the spawn.</param>
/// <param name="EndedAt">Wall clock as the stream closed.</param>
/// <param name="DurationMs">The session's own <c>duration_ms</c>, which is the smaller number and the honest one.</param>
/// <param name="Title">What the session did, in a few words, or null when it never said.</param>
/// <param name="Summary">The same at length. Clipped rather than refused when it runs long - see <see cref="IssueWorkLogController"/>.</param>
/// <param name="CostUsd">Dollars, or null when the agent reported no price - unpriced, not free. Never sent as <c>0</c> to mean "unknown".</param>
/// <param name="Models">
/// The per-model breakdown. Absent on a run that fell over before the accounting
/// arrived, which records zero tokens and whatever cost was reported: a session
/// that ended badly still had an id and still cost something.
/// </param>
/// <param name="Agent">Which agent ran this session, an id like <c>claude</c>. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookKey">Which playbook the session ran under: a board or project row's id as text, or <c>"{types}:{shape}"</c> for a file row. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookFromStatusId">The column the playbook's transition leaves. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookToStatusId">The column the playbook's transition enters. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="IssueType">The issue's type when the session was dispatched. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookModel">The model the session ran on. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookEffort">The effort the session ran at. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="DispatchModel">The model dispatch chose for the move: the playbook's model, its preferred local model, or the issue's override. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="ModelPlacement">Where that model ran: <c>local</c>, <c>fallback</c> (a preferred local model was wanted and the ordinary model ran instead) or <c>cloud</c>. Null from a CLI built before this shipped, and for any other value; never guessed by the server.</param>
/// <param name="ModelDigest">The digest of a local model as the local server's model list reported it before the session started. Null unless the model ran locally.</param>
/// <param name="Reads">The files the session read, heaviest first. Capped and clipped by the endpoint rather than refused. Null from a CLI built before this shipped.</param>
/// <param name="QuestionId">The question this session answered, set only by an answering session. Once a <c>worked</c> row names a question, the board does not aim another session at it.</param>
/// <param name="ChangeEventId">The id of the change this session recorded outcomes on, set only by such a session.</param>
/// <param name="ModelFrom">What set the model the session ran on: one of <see cref="ModelSources"/>. Null from a CLI built before this shipped, and for any other value; never guessed by the server.</param>
/// <param name="EffortFrom">What set the effort, read the same way as <paramref name="ModelFrom"/>.</param>
/// <param name="RowModel">The model the playbook row named, whatever the session ran on. Null from a CLI built before this shipped, or where the row names none.</param>
/// <param name="RowEffort">The effort the playbook row named, read the same way as <paramref name="RowModel"/>.</param>
/// <param name="PickSide">Which pick lowered a value, one of <see cref="PickSides"/>. Null unless <paramref name="ModelFrom"/> or <paramref name="EffortFrom"/> is <see cref="ModelSources.Pick"/>.</param>
/// <param name="PickBy">Who set that pick. Null unless a pick lowered a value, and where the dispatch did not say.</param>
public record WorkLogEntryRequest(
    string SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    long DurationMs,
    string? Title,
    string? Summary,
    bool IsError,
    int Turns,
    decimal? CostUsd,
    IReadOnlyList<WorkLogModelUseDto>? Models,
    int? Requests = null,
    long? PeakContextTokens = null,
    int? PromptChars = null,
    string? PlaybookSource = null,
    string? PlaybookFileTrunk = null,
    string? PlaybookFileSha = null,
    string? PlaybookFileHash = null,
    string? Agent = null,
    string? PlaybookKey = null,
    int? PlaybookFromStatusId = null,
    int? PlaybookToStatusId = null,
    string? IssueType = null,
    string? PlaybookModel = null,
    string? PlaybookEffort = null,
    IReadOnlyList<WorkLogReadDto>? Reads = null,
    string? DispatchModel = null,
    string? ModelPlacement = null,
    string? ModelDigest = null,
    long? QuestionId = null,
    long? ChangeEventId = null,
    string? ModelFrom = null,
    string? EffortFrom = null,
    string? RowModel = null,
    string? RowEffort = null,
    string? PickSide = null,
    string? PickBy = null);

/// <summary>
/// One row of the work log, as the issue page draws it.
/// </summary>
/// <param name="Described">
/// Whether the session said what it did. On the wire rather than inferred from
/// an empty title, because "this run never described itself" is a fact about the
/// run and a client deducing it from an absent string is a client guessing.
/// </param>
/// <param name="TotalTokens">
/// The four counts added up, carried rather than left to the client, so the
/// headline figure has one definition.
/// </param>
/// <param name="CostUsd">Dollars, or null when the agent reported no price - unpriced, not free.</param>
/// <param name="Agent">Which agent ran this session, an id like <c>claude</c>. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookKey">Which playbook the session ran under: a board or project row's id as text, or <c>"{types}:{shape}"</c> for a file row. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookFromStatusId">The column the playbook's transition leaves. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookToStatusId">The column the playbook's transition enters. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="IssueType">The issue's type when the session was dispatched. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookModel">The model the session ran on. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="PlaybookEffort">The effort the session ran at. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="DispatchModel">The model dispatch chose for the move: the playbook's model, its preferred local model, or the issue's override. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="ModelPlacement">Where that model ran: <c>local</c>, <c>fallback</c> (a preferred local model was wanted and the ordinary model ran instead) or <c>cloud</c>. Null from a CLI built before this shipped, and for any other value; never guessed by the server.</param>
/// <param name="ModelDigest">The digest of a local model as the local server's model list reported it before the session started. Null unless the model ran locally.</param>
/// <param name="Reads">The files the session read, heaviest first. Empty for a row posted without any, including every row written before this shipped.</param>
/// <param name="Outcome">Whether the increment moved its ticket: a claim outcome such as <c>worked</c> or <c>dropped</c>, stamped by the claim release. Null for a row never stamped, including every row written before this shipped.</param>
/// <param name="Reason">Why the runner let go: <c>quiet</c>, <c>run-time</c> or <c>error</c>, stamped beside the outcome. Null where the release named none.</param>
/// <param name="QuestionId">The question an answering session answered. Null on every other row.</param>
/// <param name="ChangeEventId">The change this session recorded outcomes on. Null on every other row.</param>
/// <param name="ModelFrom">What set the model the session ran on: one of <see cref="ModelSources"/>. Null is unknown - a row written before this was recorded - and never the playbook row.</param>
/// <param name="EffortFrom">What set the effort, read the same way as <paramref name="ModelFrom"/>.</param>
/// <param name="RowModel">The model the playbook row named. Null where the row names none, or the poster did not say.</param>
/// <param name="RowEffort">The effort the playbook row named, read the same way as <paramref name="RowModel"/>.</param>
/// <param name="PickSide">Which pick lowered a value, one of <see cref="PickSides"/>; null where no pick did.</param>
/// <param name="PickBy">Who set that pick, or null where no pick applied or it did not say.</param>
public record WorkLogEntryDto(
    long Id,
    string SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    long DurationMs,
    string? Title,
    string? Summary,
    bool Described,
    bool IsError,
    int Turns,
    decimal? CostUsd,
    long InputTokens,
    long OutputTokens,
    long CacheCreationTokens,
    long CacheReadTokens,
    long TotalTokens,
    IReadOnlyList<WorkLogModelUseDto> Models,
    int? Requests,
    long? PeakContextTokens,
    int? PromptChars,
    string? PlaybookSource,
    string? PlaybookFileTrunk,
    string? PlaybookFileSha,
    string? PlaybookFileHash,
    string? Agent,
    string? PlaybookKey,
    int? PlaybookFromStatusId,
    int? PlaybookToStatusId,
    string? IssueType,
    string? PlaybookModel,
    string? PlaybookEffort,
    string? DispatchModel,
    string? ModelPlacement,
    string? ModelDigest,
    IReadOnlyList<WorkLogReadDto> Reads,
    string? Outcome,
    string? Reason,
    long? QuestionId = null,
    long? ChangeEventId = null,
    string? ModelFrom = null,
    string? EffortFrom = null,
    string? RowModel = null,
    string? RowEffort = null,
    string? PickSide = null,
    string? PickBy = null);

/// <summary>
/// What a set of sessions cost, added up. See <see cref="WorkLogRollup"/> for
/// why this addition is not the leaf rule <see cref="Rollup"/> uses.
/// </summary>
/// <param name="Sessions">How many rows are in the sum.</param>
/// <param name="Errors">How many of them ended badly. Their spend is in the totals either way.</param>
/// <param name="TotalTokens">The four counts added up - one definition of the headline, as on an entry. Unpriced sessions' tokens are in it.</param>
/// <param name="CostUsd">The priced rows' sum. An unpriced session adds nothing to it - not zero, nothing - so it is a floor whenever <paramref name="UnpricedSessions"/> is above zero.</param>
/// <param name="UnpricedSessions">
/// How many rows in the sum reported no price: their tokens are in
/// <paramref name="TotalTokens"/> and their dollars are in nothing. A client
/// says "n unpriced" beside the money rather than letting the total pass as complete.
/// </param>
/// <param name="DurationMs">Runner wall-clock time summed over the sessions, as the dispatcher measured it - not CPU time and not the claim's lease.</param>
public record WorkLogTotalsDto(
    int Sessions,
    int Errors,
    long InputTokens,
    long OutputTokens,
    long CacheCreationTokens,
    long CacheReadTokens,
    long TotalTokens,
    decimal CostUsd,
    int UnpricedSessions,
    long DurationMs);

/// <summary>
/// An issue's work log: what everything beneath it has cost, what it has cost
/// on its own, and its own sessions.
/// </summary>
/// <remarks>
/// The asymmetry is the point and is worth saying out loud: <b>entries are the
/// issue's own, totals are the subtree's.</b> An epic showing four sessions of
/// its own and 1.4M tokens is not a bug, it is the feature - and
/// <paramref name="Own"/> is here so a page can say which number is which
/// instead of letting one pass for the other.
/// </remarks>
/// <param name="Totals">This issue and every descendant, at any depth.</param>
/// <param name="Own">Only the entries on this issue.</param>
/// <param name="Entries">This issue's own sessions, newest first.</param>
public record WorkLogDto(
    string Key,
    WorkLogTotalsDto Totals,
    WorkLogTotalsDto Own,
    IReadOnlyList<WorkLogEntryDto> Entries);

/// <summary>
/// One equal slice of the work log's time axis, and what ended inside it.
/// </summary>
/// <remarks>
/// Half-open: a session belongs to the bucket with
/// <c>Start &lt;= EndedAt &lt; End</c>, so it is counted once and the buckets add
/// up to the range's own total.
///
/// A bucket with no sessions in it carries a zeroed
/// <see cref="WorkLogTotalsDto"/> rather than being left out, and that is the
/// rule worth stating: an hour in which nothing ran is an hour that cost
/// nothing, which is a measurement. A poll's history has gaps because a missing
/// reading means nobody looked; a work log has none.
/// </remarks>
public record WorkLogBucketDto(DateTimeOffset Start, DateTimeOffset End, WorkLogTotalsDto Totals);

/// <summary>
/// What the work log recorded over a range of time, in equal buckets - the
/// shape a graph is drawn from.
/// </summary>
/// <remarks>
/// <paramref name="From"/> and <paramref name="To"/> are the requested range
/// snapped outward onto whole buckets, so the range, the bucket list and
/// <paramref name="Totals"/> all describe one window and the totals are the sum
/// of the buckets by construction.
/// </remarks>
/// <param name="Bucket">The size actually used, <c>hour</c> or <c>day</c> - which may be one the server chose rather than one the caller asked for.</param>
/// <param name="Totals">The whole range, so a caller does not have to add the buckets up.</param>
/// <param name="FirstSessionAt">
/// The earliest session in the filtered log, <em>ignoring the range</em>, or
/// null when nothing has ever run under this filter. It is what lets a page
/// choose a sensible range, and tell "nothing has run yet" apart from "nothing
/// ran in the range you asked for".
/// </param>
/// <param name="LastSessionAt">The latest, read the same way.</param>
/// <param name="Buckets">Oldest first, one per bucket in the range, empty ones included.</param>
public record WorkLogHistoryDto(
    DateTimeOffset From,
    DateTimeOffset To,
    string Bucket,
    WorkLogTotalsDto Totals,
    DateTimeOffset? FirstSessionAt,
    DateTimeOffset? LastSessionAt,
    IReadOnlyList<WorkLogBucketDto> Buckets);

/// <summary>
/// One agent session as the leaderboard reads it: what it was run against, what
/// it said about itself, and what it cost.
/// </summary>
/// <remarks>
/// Deliberately narrower than <see cref="WorkLogEntryDto"/> in two places, and
/// both absences are the point. <c>Summary</c> is up to 2000 characters and this
/// answers a hundred rows - the issue page is where a session is read at length.
/// <c>Models</c> is a list per row and nothing on the leaderboard draws a
/// per-model breakdown.
/// </remarks>
/// <param name="Title">What the session said it did, or null when it never said - see <paramref name="Described"/>.</param>
/// <param name="TotalTokens">The four counts added up - one definition of the headline, as everywhere else in the module.</param>
/// <param name="Agent">Which agent ran this session, an id like <c>claude</c>. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="DispatchModel">The model dispatch chose for the move. Null from a CLI built before this shipped; never guessed by the server.</param>
/// <param name="ModelPlacement">Where that model ran: <c>local</c>, <c>fallback</c> or <c>cloud</c>. Null from a CLI built before this shipped.</param>
/// <param name="ModelDigest">The digest of a local model, read before the session started. Null unless the model ran locally.</param>
/// <param name="Outcome">How the session's claim ended - one of <c>ClaimOutcomes</c>. Null from a runner built before outcomes were recorded.</param>
/// <param name="Reason">The one-line reason the outcome gave, or null when it gave none.</param>
public record WorkLogSessionDto(
    long Id,
    string SessionId,
    string IssueKey,
    string IssueTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    long DurationMs,
    string? Title,
    bool Described,
    bool IsError,
    int Turns,
    decimal? CostUsd,
    long InputTokens,
    long OutputTokens,
    long CacheCreationTokens,
    long CacheReadTokens,
    long TotalTokens,
    int? Requests,
    long? PeakContextTokens,
    int? PromptChars,
    string? Agent,
    string? DispatchModel,
    string? ModelPlacement,
    string? ModelDigest,
    string? Outcome,
    string? Reason);

/// <summary>
/// The sessions in a range, ranked - and what that whole range cost, whether or
/// not every row of it came back.
/// </summary>
/// <remarks>
/// <paramref name="Totals"/> covers <b>the whole filter and not the returned
/// page</b>, which is what lets a capped table add up honestly; a caller tells
/// the two apart by comparing <c>Totals.Sessions</c> with the length of
/// <paramref name="Sessions"/> and says so on screen.
///
/// <paramref name="From"/> and <paramref name="To"/> are the range as given.
/// Nothing is snapped here, deliberately unlike <see cref="WorkLogHistoryDto"/>:
/// there is no bucket grid on this read to align to.
/// </remarks>
/// <param name="Sort">
/// The sort as resolved - <c>tokens</c>, <c>cost</c>, <c>ended</c>, <c>requests</c>
/// or <c>peakContext</c>.
/// </param>
/// <param name="FirstSessionAt">
/// The earliest session in the population <c>ancestorKey</c> names,
/// <em>ignoring the range</em>, or null when that population is empty. Read
/// exactly as <see cref="WorkLogHistoryDto.FirstSessionAt"/> is, and here so a
/// page can tell "nothing has ever been logged" from "nothing ran in the range
/// you asked for" without fetching the graph's data to say it.
/// </param>
/// <param name="LastSessionAt">The latest, read the same way.</param>
/// <param name="TopReads">
/// Every path read by a session in the filtered population, counts summed
/// across sessions, heaviest-count-first then path ascending, capped at
/// <see cref="WorkLogRollup.MaxTopReads"/>.
/// </param>
/// <param name="Top">
/// The heaviest sessions by total tokens, descending, whatever <paramref name="Sort"/>
/// is, when the caller asked for them; null when it did not. The same rows as
/// <paramref name="Sessions"/> and narrowed by the same filter, so a page can
/// draw its table and its ranking from one read.
/// </param>
public record WorkLogSessionsDto(
    DateTimeOffset From,
    DateTimeOffset To,
    string Sort,
    WorkLogTotalsDto Totals,
    DateTimeOffset? FirstSessionAt,
    DateTimeOffset? LastSessionAt,
    IReadOnlyList<WorkLogSessionDto> Sessions,
    IReadOnlyList<WorkLogReadDto> TopReads,
    IReadOnlyList<WorkLogSessionDto>? Top = null);

/// <summary>
/// The sessions in a range, folded by the playbook they ran under: one row per
/// distinct playbook, transition, issue type, model, effort, outcome and reason.
/// </summary>
/// <remarks>
/// <paramref name="From"/> and <paramref name="To"/> are the range as given,
/// half-open, exactly as <see cref="WorkLogSessionsDto"/> echoes it. Every group
/// in the window is answered - this is neither ranked nor capped.
/// </remarks>
/// <param name="TopReads">
/// Every path read by a session in the filtered population, counts summed
/// across sessions, heaviest-count-first then path ascending, capped at
/// <see cref="WorkLogRollup.MaxTopReads"/>.
/// </param>
public record WorkLogByPlaybookDto(
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<WorkLogByPlaybookRowDto> Rows,
    IReadOnlyList<WorkLogReadDto> TopReads);

/// <summary>
/// One playbook/transition/type/model/effort/outcome/reason/model-source combination, and what
/// its sessions cost. A row whose nine grouping fields are all null is every session an older
/// runner wrote, folded together as the unknown group.
/// </summary>
/// <param name="PlaybookKey">The stored playbook key: a row's id as text, or <c>"{types}:{shape}"</c> for a file row. Never re-read against the playbook's current prompt.</param>
/// <param name="FromStatusName">The board's <em>current</em> name for <paramref name="FromStatusId"/>, or null where the id is null or no longer names a column.</param>
/// <param name="ToStatusName">The board's current name for <paramref name="ToStatusId"/>, read the same way.</param>
/// <param name="Outcome">How the sessions' claims ended - one of <c>ClaimOutcomes</c>, or null for sessions that recorded none.</param>
/// <param name="Reason">The reason those sessions gave for the outcome, or null.</param>
/// <param name="Undescribed">Sessions that never wrote a work-log block.</param>
/// <param name="CostUsd">Notional USD summed over the priced sessions only; <paramref name="UnpricedSessions"/> counts the rest, so it reads as a floor.</param>
/// <param name="MedianPeakContextTokens">Over the sessions that reported a peak context only; null when none did.</param>
/// <param name="MaxPeakContextTokens">The largest of those, or null when none reported one.</param>
/// <param name="MedianPromptChars">Over the sessions that recorded a prompt length only; null when none did.</param>
/// <param name="ModelFrom">What set the model those sessions ran on, one of <see cref="ModelSources"/>, or null where unknown.</param>
public record WorkLogByPlaybookRowDto(
    string? PlaybookKey,
    int? FromStatusId,
    string? FromStatusName,
    int? ToStatusId,
    string? ToStatusName,
    string? IssueType,
    string? Model,
    string? Effort,
    string? Outcome,
    string? Reason,
    int Sessions,
    int Errors,
    int Undescribed,
    int Turns,
    long InputTokens,
    long OutputTokens,
    long CacheCreationTokens,
    long CacheReadTokens,
    long TotalTokens,
    decimal CostUsd,
    int UnpricedSessions,
    double? MedianPeakContextTokens,
    long? MaxPeakContextTokens,
    double? MedianPromptChars,
    string? ModelFrom = null);

// ---- Changelog ----

/// <summary>
/// The newest window of days that shipped something - see
/// <c>Changelog.ResolveWindow</c> for how the window is cut.
/// </summary>
/// <param name="Days">Newest day first; empty when nothing has ever closed in range.</param>
/// <param name="HasOlder">Whether a day older than <c>Days</c>' oldest exists at all.</param>
/// <param name="Oldest">That oldest day's own date, as <c>?before=</c> takes it; null when <c>Days</c> is empty.</param>
/// <param name="Months">Every closed month, newest first - not only the window's.</param>
public record ChangelogDto(
    IReadOnlyList<ChangelogDayDto> Days,
    bool HasOlder,
    string? Oldest,
    IReadOnlyList<ChangelogMonthDto> Months);

/// <summary>One day's worth of closes - every parentless issue that closed that day, split in two.</summary>
/// <param name="Date">That day, in UTC, as <c>yyyy-MM-dd</c>.</param>
/// <param name="Features">The epics that closed that day.</param>
/// <param name="Fixes">Every other parentless issue that closed that day - stories, bugs, tasks.</param>
public record ChangelogDayDto(
    string Date,
    IReadOnlyList<ChangelogEntryDto> Features,
    IReadOnlyList<ChangelogEntryDto> Fixes);

/// <summary>One parentless, closed issue, as a day draws it.</summary>
/// <param name="DescendantCount">Every issue below this one, at any depth - see <c>Rollup.Tree.DescendantCount</c>.</param>
public record ChangelogEntryDto(
    string Key,
    string Title,
    string Type,
    string ProjectKey,
    string? ReleaseNote,
    DateTimeOffset ClosedAt,
    int DescendantCount);

/// <summary>One calendar month and how many issues closed in it - the jump control's own count.</summary>
public record ChangelogMonthDto(string Month, int Count);

// ---- Changelog report ----

/// <summary>
/// Closed top-level epics, bucketed over a range - see <c>ChangelogReport.Fold</c>
/// for how a bucket is cut. A different shape from <see cref="ChangelogDto"/>,
/// which is the changelog feed's own answer, not this report's.
/// </summary>
/// <param name="Level">The depth this report groups at - <c>"epic"</c> or <c>"story"</c>.</param>
/// <param name="Loose">Whether work under no epic rides alongside the buckets - echoes the request.</param>
public record ChangelogReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    string Bucket,
    string Level,
    bool Loose,
    IReadOnlyList<ChangelogReportBucketDto> Buckets);

/// <summary>One bucket: the window it covers, the epics closed inside it, and the loose work beside them.</summary>
/// <param name="Groups">
/// One entry per epic closed in this bucket at <c>level=epic</c>; at <c>level=story</c>,
/// one entry per epic with a story closed in this bucket, or whose own close falls
/// in it, or both.
/// </param>
/// <param name="Loose">Closed bugs (any parent) and parentless stories here when loose=true - [] when false, and always [] at level=story.</param>
public record ChangelogReportBucketDto(
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<ChangelogReportGroupDto> Groups,
    IReadOnlyList<ChangelogReportEntryDto> Loose);

/// <summary>One closed epic, as a bucket draws it, with the work beneath it.</summary>
/// <param name="ClosedHere">
/// Whether the epic itself closed in this bucket - always true at <c>level=epic</c>;
/// at <c>level=story</c>, false is possible, when the group exists for a story
/// closing under the epic rather than the epic's own close.
/// </param>
/// <param name="DescendantCount">Every issue below this epic, at any depth - see <c>Rollup.Tree.DescendantCount</c>.</param>
/// <param name="Stories">The epic's own closed children - always empty until a later story fills it in.</param>
public record ChangelogReportGroupDto(
    IssueCardDto Epic,
    bool ClosedHere,
    int DescendantCount,
    IReadOnlyList<ChangelogReportEntryDto> Stories);

/// <summary>
/// One closed issue, as a group's <c>Stories</c> or a bucket's <c>Loose</c> will
/// draw it - settled here, on this task, though neither list is filled in until
/// the story that reads children does.
/// </summary>
public record ChangelogReportEntryDto(
    string Key,
    string Title,
    string Type,
    string ProjectKey,
    string? ReleaseNote,
    DateTimeOffset ClosedAt,
    string Priority);

// ---- Consumption report ----

/// <summary>
/// What each issue matching the filter - and everything beneath it - consumed
/// in a window: tokens, notional USD and runner time, folded by
/// <see cref="ConsumptionReport.Fold"/>.
/// </summary>
/// <param name="Type">The type filter as resolved - one of the issue types, or <c>"all"</c>.</param>
/// <param name="Sort">The sort as resolved - <c>activity</c>, <c>tokens</c>, <c>cost</c> or <c>time</c>.</param>
/// <param name="Matched">How many issues the filter matched before <paramref name="Limit"/> capped <paramref name="Rows"/> - so a page can say "the first 100 of 240".</param>
/// <param name="Totals">Every session the filter holds, beneath any matching issue, counted once.</param>
/// <param name="FirstSessionAt">The earliest session beneath any matching issue, ignoring the window - or null when none has ever run. Read the way <see cref="WorkLogHistoryDto.FirstSessionAt"/> is.</param>
/// <param name="LastSessionAt">The latest, read the same way.</param>
/// <param name="Rows">One per issue with at least one session in the window beneath it, in <paramref name="Sort"/> order, capped at <paramref name="Limit"/>.</param>
/// <param name="History">The same sessions <paramref name="Totals"/> counts, folded into equal time buckets for a graph - the window snapped outward onto the grid, the bucket size chosen by the server.</param>
/// <param name="Category">The category the sessions were narrowed to - <c>feature</c>, <c>bug</c> or <c>none</c> - or null where none was asked for.</param>
public record ConsumptionReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    string Type,
    string Sort,
    int Limit,
    int Matched,
    WorkLogTotalsDto Totals,
    DateTimeOffset? FirstSessionAt,
    DateTimeOffset? LastSessionAt,
    IReadOnlyList<ConsumptionRowDto> Rows,
    WorkLogHistoryDto History,
    string? Category = null);

/// <summary>One issue's own row: what its subtree cost inside the window.</summary>
/// <param name="ParentKey">The nearest row directly above this one, or null when its own parent is not itself a row.</param>
/// <param name="Totals">This issue and every descendant, at any depth, inside the window.</param>
/// <param name="FirstSessionAt">The earliest session in this row's own totals.</param>
/// <param name="LastSessionAt">The latest - what <c>sort=activity</c> ranks by.</param>
public record ConsumptionRowDto(
    string Key,
    string Title,
    string Type,
    string ProjectKey,
    int StatusId,
    string? ParentKey,
    WorkLogTotalsDto Totals,
    DateTimeOffset FirstSessionAt,
    DateTimeOffset LastSessionAt);

// ---- Activity report ----

/// <summary>
/// One actor's events over a range - see <c>ActivityReport.Fold</c>.
/// </summary>
/// <param name="Actor">The actor asked for, echoed as typed.</param>
/// <param name="From">The start of the range as used, clamped forward to the first event ever written.</param>
/// <param name="To">The end of the range as used.</param>
/// <param name="Total">Every event in range, after narrowing - not capped.</param>
/// <param name="Kinds">Events per kind over the whole range, most first then by name.</param>
/// <param name="Issues">One per issue touched, over the whole range, latest activity first.</param>
/// <param name="Events">The newest events, newest first, at most the activity feed's own cap.</param>
/// <param name="Truncated">Whether more events existed than <paramref name="Events"/> lists.</param>
/// <param name="Bucket">The size the server chose, <c>hour</c> or <c>day</c> - see <c>WorkLogRollup.ChooseBucketSize</c>.</param>
/// <param name="OffsetMinutes">Minutes east of UTC, as given - aligns a daily bucket to the reader's own midnight.</param>
/// <param name="Series">One point per bucket, oldest first; an empty bucket is a zero, never absent.</param>
/// <param name="Sessions">The trail bracketed into working sessions, newest <c>from</c> first.</param>
/// <param name="Estimate">The totals <paramref name="Sessions"/> add up to, beside the parameters they were computed with.</param>
public record ActivityReportDto(
    string Actor,
    DateTimeOffset From,
    DateTimeOffset To,
    int Total,
    IReadOnlyList<ActivityKindCountDto> Kinds,
    IReadOnlyList<ActivityIssueDto> Issues,
    IReadOnlyList<ActivityEventDto> Events,
    bool Truncated,
    string Bucket,
    int OffsetMinutes,
    IReadOnlyList<ActivitySeriesPointDto> Series,
    IReadOnlyList<ActivitySessionDto> Sessions,
    ActivityEstimateDto Estimate);

public record ActivityKindCountDto(string Kind, int Count);

/// <summary>One issue the actor touched, as a card with when they first and last did, and how often.</summary>
public record ActivityIssueDto(
    IssueCardDto Issue,
    DateTimeOffset First,
    DateTimeOffset Last,
    int Count,
    IReadOnlyList<ActivityKindCountDto> Kinds);

/// <summary>One bucket of the rate of work over time - see <c>ActivityReport.Fold</c>.</summary>
/// <param name="Events">Every event in this bucket.</param>
/// <param name="Hours">The estimated hours of every session that <em>starts</em> in this bucket - a session spanning a bucket edge is not split.</param>
/// <param name="RollingEvents">The trailing mean of <paramref name="Events"/> over the window, in buckets - the first buckets of the series average over what exists.</param>
/// <param name="RollingHours">The trailing mean of <paramref name="Hours"/>, read the same way.</param>
public record ActivitySeriesPointDto(DateTimeOffset At, int Events, double Hours, double RollingEvents, double RollingHours);

/// <summary>
/// A maximal run of the actor's events with no gap over <c>gap</c> minutes
/// between two consecutive ones.
/// </summary>
/// <param name="IssueKeys">Every issue touched during the session, distinct, first-seen order.</param>
/// <param name="EstimatedMinutes">
/// <c>(to - from)</c> plus the lead - a one-event session has <c>to == from</c>
/// and is worth the lead alone.
/// </param>
public record ActivitySessionDto(
    DateTimeOffset From, DateTimeOffset To, int Events, IReadOnlyList<string> IssueKeys, double EstimatedMinutes);

/// <summary>The totals <c>sessions</c> add up to, beside the parameters they were computed with - so a page can state the rule in one sentence.</summary>
public record ActivityEstimateDto(int Sessions, double Minutes, int GapMinutes, int LeadMinutes, int WindowDays);

// ---- Runners ----

/// <summary>
/// What a runner is: a loop that will ask again, or a single increment that
/// will not.
/// </summary>
/// <remarks>
/// Spelled on the contract rather than on either side of the wire, because both
/// sides act on it: the runner says which it is, and the board decides from it
/// whether to draw a control surface at all.
/// </remarks>
public static class RunnerKinds
{
    /// <summary><c>go-to-work</c>: it heartbeats every pass and obeys what comes back.</summary>
    public const string Loop = "loop";

    /// <summary><c>work</c>, and <c>go-to-work --once</c>: one heartbeat, and no second pass to apply an instruction to.</summary>
    public const string Once = "once";
}

/// <summary>
/// What a person may order a runner to do on its next loop heartbeat, from
/// the Runners page - the Runners page's own control, beside the three
/// <see cref="RunnerStates"/>. An order is a one-shot instruction, read and
/// cleared the moment the next <c>loop</c> beat answers it, rather than a
/// standing state like <see cref="RunnerStates"/>.
/// </summary>
public static class RunnerOrderKinds
{
    /// <summary>Work a named ticket next, however the loop would otherwise have picked.</summary>
    public const string Work = "work";

    /// <summary>Take one ordinary pass now, paused or running.</summary>
    public const string Pass = "pass";

    public static readonly string[] All = [Work, Pass];

    /// <summary>Room for either kind, with headroom for one nobody has invented yet.</summary>
    public const int MaxLength = 8;
}

/// <summary>
/// What a runner found when it merged an issue's branch against the trunk of
/// one repository - the four things it can say. Spelled on the contract because
/// both sides act on them: the runner writes one, and the board and the
/// dispatcher read it.
/// </summary>
public static class MergeVerdicts
{
    /// <summary>The branch merges with the trunk without conflict. Nothing for an agent to do.</summary>
    public const string Clean = "clean";

    /// <summary>The branch conflicts with the trunk, in the files the verdict names.</summary>
    public const string Conflicted = "conflicted";

    /// <summary>
/// No unmerged branch on origin is named for the issue. It may still carry a
/// branch and its sha: one on origin that adds nothing to the trunk, which the
/// board says is already in it rather than that it is not on origin.
/// </summary>
    public const string None = "none";

    /// <summary>Two or more unmerged branches on origin are named for it, and nothing here guesses which is its own.</summary>
    public const string Ambiguous = "ambiguous";

    public static readonly IReadOnlyList<string> All = [Clean, Conflicted, None, Ambiguous];
}

/// <summary>Whether a project's one-PR default binds its stories (<see cref="EfHatchProject.OnePullRequestPolicy"/>) or only suggests.</summary>
public static class OnePullRequestPolicies
{
    /// <summary>A story's one-PR choice is its own: the project default is only a default.</summary>
    public const string Optional = "optional";

    /// <summary>Every story under the project follows the project's one-PR default.</summary>
    public const string Enforced = "enforced";

    public static readonly IReadOnlyList<string> All = [Optional, Enforced];
}

/// <summary>How much a project matters to the loop (<see cref="EfHatchProject.Priority"/>).</summary>
public static class ProjectPriorities
{
    /// <summary>The project's work is set aside.</summary>
    public const string Paused = "paused";

    /// <summary>The project as nobody has touched it.</summary>
    public const string Normal = "normal";

    /// <summary>The project's work comes first.</summary>
    public const string Expedited = "expedited";

    /// <summary>The project's work is picked up only when no other project has work a runner can take.</summary>
    public const string Low = "low";

    public static readonly IReadOnlyList<string> All = [Paused, Low, Normal, Expedited];
}

/// <summary>What a project is (<see cref="EfHatchProject.Kind"/>).</summary>
public static class ProjectKinds
{
    /// <summary>A board of work, seen by whoever's scope holds it.</summary>
    public const string Board = "board";

    /// <summary>A list, left out of every read that has not been let through to it.</summary>
    public const string List = "list";

    public static readonly IReadOnlyList<string> All = [Board, List];
}

/// <summary>
/// How a project expects its work to reach the trunk - the two shapes a
/// project can require of a finished issue.
/// </summary>
public static class Landings
{
    /// <summary>A pull request, reviewed and merged by a person or the merge train.</summary>
    public const string PullRequest = "pull-request";

    /// <summary>Pushed straight to the trunk, with no pull request in between.</summary>
    public const string Trunk = "trunk";

    public static readonly IReadOnlyList<string> All = [PullRequest, Trunk];
}

/// <summary>
/// A verdict, as the runner reports it. Who took it is the credential's to say,
/// and when is the board's, so the body names neither.
/// </summary>
/// <param name="Remote">The repository as the runner spells it. The board keys the verdict on its canonical form.</param>
/// <param name="Trunk">The trunk's name, and <paramref name="TrunkSha"/> where it stood when the merge was tried.</param>
/// <param name="Verdict">One of <see cref="MergeVerdicts"/>.</param>
/// <param name="Branch">The issue's branch, and <paramref name="BranchSha"/> where it stood. Absent for <c>ambiguous</c>, and for a <c>none</c> where origin has no branch for the issue. A <c>none</c> whose branch is on origin but already in the trunk carries both.</param>
/// <param name="Files">The conflicted paths. Required for <c>conflicted</c> and ignored otherwise.</param>
/// <param name="Runner">The checkout that took it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is.</param>
/// <param name="HoldsTrunk">
/// True when the branch already had the trunk's tip - <c>--is-ancestor</c>, not a
/// merge that would work. False when it merges cleanly but does not yet hold it,
/// or when it conflicts. Null for <c>none</c> and <c>ambiguous</c>, which name no
/// branch.
/// </param>
/// <param name="PlaybookFilePath">The path of the project's playbook file (<c>.hatch/playbooks.yaml</c>) this branch's pull request changes, as the runner found it in the branch's diff. Null when it does not, or for <c>none</c> and <c>ambiguous</c>, which name no branch.</param>
/// <param name="DependencyFilePath">The path of the project's dependency file (<see cref="DependencyDeclaration.Path"/>) this branch's pull request changes, as the runner found it in the branch's diff. Null when it does not, or for <c>none</c> and <c>ambiguous</c>, which name no branch.</param>
/// <param name="DependencyFileContent">The branch's blob at <paramref name="DependencyFilePath"/>, as text. Null when <paramref name="DependencyFilePath"/> is null, when the blob could not be read, or when it is over 16 KB.</param>
public record MergeCheckRequest(
    string Remote,
    string Trunk,
    string TrunkSha,
    string Verdict,
    string? Branch,
    string? BranchSha,
    IReadOnlyList<string>? Files,
    string Runner,
    bool? HoldsTrunk = null,
    string? PlaybookFilePath = null,
    string? DependencyFilePath = null,
    string? DependencyFileContent = null);

/// <summary>
/// A runner reporting that the pull request recorded on an issue has merged.
/// </summary>
/// <param name="Url">The pull request the runner read as merged, compared against the one recorded on the issue.</param>
/// <param name="Runner">The checkout that read it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted; it rides the body for shape parity with the requests that do use it.</param>
/// <param name="MadeMerge">
/// True when the calling runner is the one that called <c>gh pr merge</c> for
/// this pull request - never when it only saw the merge on the forge. Absent
/// or false records nothing on the project's <see cref="ProjectTrainActDto"/>,
/// which is the loop's own distinction and not a person's: a merge clicked by
/// hand on the forge also leaves this absent. See <see cref="TrainActKinds.Merged"/>.
/// </param>
/// <param name="Body">
/// The pull request's description as the runner read it. The server comments its
/// <see cref="MembersSection"/> on the issue. Null or absent comments nothing.
/// </param>
public record PullRequestMergedRequest(string Url, string Runner, bool? MadeMerge = null, string? Body = null);

/// <summary>
/// A runner reporting that the pull request recorded on an issue closed
/// without merging.
/// </summary>
/// <param name="Url">The pull request the runner read as closed, compared against the one recorded on the issue.</param>
/// <param name="Runner">The checkout that read it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted; it rides the body for shape parity with the requests that do use it.</param>
public record PullRequestClosedRequest(string Url, string Runner);

/// <summary>
/// A runner reporting what the forge says of the still-open pull request
/// recorded on an issue.
/// </summary>
/// <param name="Url">The pull request the runner read, compared against the one recorded on the issue.</param>
/// <param name="HeadSha">The head commit the pull request had when it was read.</param>
/// <param name="MergeState">One of <see cref="MergeStates"/>.</param>
/// <param name="ReviewDecision">One of <see cref="ReviewDecisions"/>.</param>
/// <param name="Runner">The checkout that read it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted; it rides the body for shape parity with the requests that do use it.</param>
/// <param name="HeadBranch">The branch the pull request comes from, by name - the issue's change, wherever the board looks for it. Kept beside the state; a blank or absent one leaves what is kept.</param>
public record PullRequestStateRequest(string Url, string HeadSha, string MergeState, string ReviewDecision, string Runner, string? HeadBranch = null);

/// <summary>
/// A runner reporting that the merge train has just brought the issue's branch
/// current from the trunk, so the board keeps the train's head on that row.
/// </summary>
/// <param name="Trunk">The trunk the branch was brought current from.</param>
/// <param name="TrunkSha">The sha the trunk stood at. Must be the one the issue's own clean merge check reads for the mark to count.</param>
/// <param name="Runner">The checkout that did it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Recorded on the event only.</param>
public record BroughtCurrentRequest(string Trunk, string TrunkSha, string Runner);

/// <summary>
/// A runner reporting that the merge column has judged the issue's branch a
/// pushback - a conflict or a failed build the review column must fix.
/// </summary>
/// <param name="Url">The pull request the runner read, compared against the one recorded on the issue.</param>
/// <param name="Runner">The checkout that read it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted; it rides the body for shape parity with the requests that do use it.</param>
public record PullRequestPushbackRequest(string Url, string Runner);

/// <summary>
/// A runner reporting that the issue's pull request has nothing to merge: it is
/// open and changes no files, or it was closed unmerged and its branch adds
/// nothing to the trunk.
/// </summary>
/// <param name="Url">The pull request the runner read, compared against the one recorded on the issue.</param>
/// <param name="HeadSha">The pull request's head as the runner read it. Must be the one the issue's own merge check read for the branch.</param>
/// <param name="Runner">The checkout that read it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted.</param>
/// <param name="Closed">True where the pull request was already closed unmerged, which the reason the board records then says. <paramref name="HeadSha"/> is then the branch tip, since a closed pull request keeps the head it had. False from a runner that predates it.</param>
public record PullRequestEmptiedRequest(string Url, string HeadSha, string Runner, bool Closed = false);

/// <summary>One stored verdict: the issue's branch against one repository's trunk.</summary>
/// <param name="Remote">The remote as the runner spelled it.</param>
/// <param name="Canonical">The remote's canonical form - the verdict's identity within its issue.</param>
/// <param name="HoldsTrunk">See <see cref="MergeCheckRequest.HoldsTrunk"/>.</param>
/// <param name="CheckedAt">When the board took it.</param>
/// <param name="CheckedBy">The name of the credential it arrived under.</param>
/// <param name="PlaybookFilePath">See <see cref="MergeCheckRequest.PlaybookFilePath"/>.</param>
/// <param name="DependencyFilePath">See <see cref="MergeCheckRequest.DependencyFilePath"/>.</param>
/// <param name="DependencyFileContent">See <see cref="MergeCheckRequest.DependencyFileContent"/>.</param>
public record MergeCheckDto(
    string Remote,
    string Canonical,
    string Trunk,
    string TrunkSha,
    string Verdict,
    string? Branch,
    string? BranchSha,
    IReadOnlyList<string> Files,
    bool? HoldsTrunk,
    DateTimeOffset CheckedAt,
    string Runner,
    string CheckedBy,
    string? PlaybookFilePath = null,
    string? DependencyFilePath = null,
    string? DependencyFileContent = null);

/// <summary>
/// A landing write, as a session's own report or a runner's poll of a
/// repository sends it.
/// </summary>
/// <param name="Remote">The repository as the caller spells it. The board keys the row on its canonical form.</param>
/// <param name="Sha">The commit this issue's branch landed on <paramref name="Trunk"/> as, in hex.</param>
/// <param name="Trunk">The trunk's name - required the first time this repository is recorded for the issue, optional on every write after, which may be confirming a sha already named without renaming the trunk.</param>
/// <param name="ContainedBy">The trunk's tip, once a poll has found <paramref name="Sha"/> an ancestor of it - null on a write that is not that confirmation, and left as whatever is already stored rather than cleared.</param>
/// <param name="Runner">The checkout that sent it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is. Not validated or persisted; it rides the body for shape parity with the requests that do use it.</param>
public record LandingWriteRequest(string Remote, string Sha, string? Trunk, string? ContainedBy, string? Runner);

/// <summary>One stored landing: the issue's commit against one repository's trunk.</summary>
/// <param name="Remote">The remote as it was last spelled.</param>
/// <param name="Canonical">The remote's canonical form - the landing's identity within its issue.</param>
/// <param name="RecordedAt">When the board last took a write for this repository.</param>
/// <param name="CheckedAt">When a poll last confirmed <see cref="ContainedBy"/>, or null before that has happened.</param>
public record LandingDto(
    string Remote, string Canonical, string Trunk, string Sha,
    string? ContainedBy, DateTimeOffset RecordedAt, DateTimeOffset? CheckedAt);

/// <summary>
/// What a build on one sha of an issue's branch came to - the four things a
/// runner can say. Spelled on the contract because both sides act on them: the
/// runner writes one, and the board and the dispatcher read it.
/// </summary>
/// <remarks>
/// A verdict is about one sha, the branch's tip on origin. A build that has
/// concluded on a sha does not change, short of a re-run, and a verdict about
/// any other sha says nothing about the branch as it stands.
/// </remarks>
public static class BuildVerdicts
{
    /// <summary>Every check on the sha has concluded and none of them failed. Nothing for an agent to do.</summary>
    public const string Passed = "passed";

    /// <summary>
    /// Every check on the sha has concluded and at least one failed. A check run
    /// fails on <c>failure</c>, <c>timed_out</c> or <c>startup_failure</c>; a
    /// commit status on <c>failure</c> or <c>error</c>. Cancelled, skipped,
    /// neutral, stale and action-required are not failures.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>Something on the sha is still queued or running. A runner waits for every check to conclude, so one increment sees every failure at once.</summary>
    public const string Pending = "pending";

    /// <summary>No check ran on the sha.</summary>
    public const string None = "none";

    public static readonly IReadOnlyList<string> All = [Passed, Failed, Pending, None];
}

/// <summary>
/// The two things a check session can say about an issue - see
/// <see cref="VerdictCreateRequest"/>. Spelled on the contract, not the entity
/// side, because the CLI half that posts a verdict has no reference to
/// <c>Hatch.Api</c> and still wants to refuse a bad word before it ever
/// reaches the wire.
/// </summary>
public static class CheckVerdicts
{
    public const string Pass = "pass";
    public const string Fail = "fail";

    public static readonly IReadOnlyList<string> All = [Pass, Fail];
}

/// <summary>
/// A verdict a check session wrote about the issue it was looking at. Who took
/// it is the credential's to say, and when is the board's, so the body names
/// neither.
/// </summary>
/// <param name="Verdict">One of <see cref="CheckVerdicts"/>.</param>
/// <param name="Findings">What the session found, or null for none.</param>
public record VerdictCreateRequest(string Verdict, string? Findings);

/// <summary>
/// What a forge says a pull request's own state is - the only place that tells
/// a merged one from one closed without merging. Neither git nor the absence
/// of a branch can: a squash merge puts none of the branch's commits in the
/// trunk, and a branch only disappears where the repository is set to delete
/// it on merge.
/// </summary>
public static class PullRequestStates
{
    /// <summary>The pull request was merged. The forge reports this and never <see cref="Closed"/> for one that was.</summary>
    public const string Merged = "merged";

    /// <summary>The pull request is still open.</summary>
    public const string Open = "open";

    /// <summary>The pull request was closed without merging.</summary>
    public const string Closed = "closed";

    /// <summary>The forge named a state this does not know. Not the same as a read that failed.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Merged, Open, Closed, Unknown];
}

/// <summary>
/// What a forge says of an open pull request's standing against the trunk and
/// the repository's rules - whether it could be merged now, and if not, why.
/// </summary>
public static class MergeStates
{
    /// <summary>The forge says it is mergeable and nothing holds it.</summary>
    public const string Clean = "clean";

    /// <summary>The repository's rules hold it - required reviews or required checks.</summary>
    public const string Blocked = "blocked";

    /// <summary>The head is behind the trunk.</summary>
    public const string Behind = "behind";

    /// <summary>It conflicts with the trunk.</summary>
    public const string Dirty = "dirty";

    /// <summary>It is mergeable, but a check that is not required is failing.</summary>
    public const string Unstable = "unstable";

    /// <summary>It is a draft, and not mergeable whatever else is true.</summary>
    public const string Draft = "draft";

    /// <summary>The forge had not said yet, or named something this does not know.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Clean, Blocked, Behind, Dirty, Unstable, Draft, Unknown];
}

/// <summary>
/// The five acts a project's merge train records on its own row - see
/// <see cref="ProjectTrainActDto"/> and <c>TrainActs.RecordAsync</c>. The
/// values are the wire spellings.
/// </summary>
public static class TrainActKinds
{
    /// <summary>A pull request merged - <c>POST /work/{key}/merged</c>, only when the caller made the merge itself.</summary>
    public const string Merged = "merged";

    /// <summary>A branch brought current from the trunk - <c>PUT /issues/{key}/brought-current</c>.</summary>
    public const string BroughtCurrent = "brought-current";

    /// <summary>A branch pushed back to review - <c>POST /work/{key}/pushback</c>.</summary>
    public const string PushedBack = "pushed-back";

    /// <summary>A waiting pull request opened - <c>PATCH /issues/{key}</c>, only when the caller opened it from its own waiting text.</summary>
    public const string OpenedPullRequest = "opened-pull-request";

    /// <summary>A ticket landed on the trunk with no pull request - <c>POST /work/{key}/landed</c>.</summary>
    public const string Landed = "landed";
}

/// <summary>
/// A project's merge train's own last driver act - who did it, what it was,
/// on which ticket and when - and whether that runner was the project's
/// elected driver at the time. Null on <see cref="ProjectDto.TrainDriver"/>
/// for a project nobody has acted on.
/// </summary>
/// <param name="Runner">The calling key's name, never a name a request body carries.</param>
/// <param name="Act">One of <see cref="TrainActKinds"/>.</param>
/// <param name="IssueKey">The ticket the act was on, or null where the issue no longer resolves to a key.</param>
/// <param name="At">When the act happened.</param>
/// <param name="Elected">Whether <paramref name="Runner"/> was this project's elected driver at that moment.</param>
/// <param name="OffElectionSince">
/// The start of the current unbroken run of acts by runners that were not
/// elected, or null while the latest act was by the elected driver, or while
/// nobody has acted.
/// </param>
public record ProjectTrainActDto(
    string Runner, string Act, string? IssueKey, DateTimeOffset At, bool Elected, DateTimeOffset? OffElectionSince);

/// <summary>
/// Every merge train the caller may see, and the bounds the answer was built with - <c>GET /api/trains</c>.
/// </summary>
/// <param name="Trains">One for each project the caller's scope shows: standing, then waiting, then moving, then empty, and by project key inside each.</param>
/// <param name="Bounds">What the board used, so a client assumes none.</param>
/// <param name="Tests">The tests a runner is asked to drive a train, in the order each runner's <c>Checks</c> answers them.</param>
public record TrainsDto(IReadOnlyList<TrainDto> Trains, TrainBoundsDto Bounds, IReadOnlyList<TrainTestDto> Tests);

/// <summary>One test a runner must pass to drive a merge train.</summary>
/// <param name="Id">The test's id, stable across releases.</param>
/// <param name="Name">What to call it.</param>
public record TrainTestDto(string Id, string Name);

/// <summary>The three lengths of time the answer was built with.</summary>
/// <param name="RunnerGoneSeconds">How long a runner may go unheard from before it is not a driver.</param>
/// <param name="WatchSeconds">How long the board watches a ready head before it passes its driver over.</param>
/// <param name="ShareSeconds">How long the answer is shared between callers. A driver's liveness and last words may be this old.</param>
public record TrainBoundsDto(int RunnerGoneSeconds, int WatchSeconds, int ShareSeconds);

/// <summary>One project's merge train.</summary>
/// <param name="Project">The project's key.</param>
/// <param name="Lamp">One of <see cref="TrainLamps"/>.</param>
/// <param name="Next">One sentence: what happens next, and what it waits on.</param>
/// <param name="LandsOnTrunk">Whether the project lands on its trunk. Such a train has no approved rows, and its lamp speaks of its review rows.</param>
/// <param name="ApprovedCount">How many tickets stand in the column the board merges from, riders included.</param>
/// <param name="Trunks">One for each repository the project binds, in the project's own order.</param>
/// <param name="Driver">Who drives, or an entry with no name where nobody can.</param>
/// <param name="Approved">The approved tickets in merge order, then the tickets that ride a story.</param>
/// <param name="Review">Every ticket in review the caller may see, blocked or not: by priority, then the ticket that fixes a failing trunk, then column order.</param>
/// <param name="ReviewCount">How many tickets are in <paramref name="Review"/>.</param>
/// <param name="Boards">How a ticket boards here: any of <see cref="TrainBoardings"/>. Empty for a project that lands on its trunk, which has no train to board.</param>
/// <param name="Election">Every runner the caller may see, how long the board has watched the head, and whether the caller may change who drives.</param>
/// <param name="Parked">
/// The approved tickets a person parked, apart from the line: no place, no why, and the pause's own sentence.
/// <paramref name="ApprovedCount"/> does not count them.
/// </param>
public record TrainDto(
    string Project, string Lamp, string Next, bool LandsOnTrunk, int ApprovedCount,
    IReadOnlyList<TrainTrunkDto> Trunks, TrainDriverDto Driver, IReadOnlyList<TrainRowDto> Approved,
    IReadOnlyList<TrainRowDto> Review, int ReviewCount, IReadOnlyList<string> Boards, TrainElectionDto Election,
    IReadOnlyList<TrainRowDto>? Parked = null);

/// <summary>One repository's trunk.</summary>
/// <param name="Repository">The repository's canonical name.</param>
/// <param name="Trunk">The branch name.</param>
/// <param name="Build">One of <see cref="TrainBuilds"/>.</param>
/// <param name="Sha">The commit the trunk is at, or null where the board has not read it.</param>
/// <param name="Failing">The names of the checks that fail.</param>
/// <param name="FixKey">The ticket named as the fix of a failing trunk.</param>
/// <param name="Arrival">The last ticket to arrive. Only the project's primary repository carries it.</param>
public record TrainTrunkDto(
    string Repository, string Trunk, string Build, string? Sha, IReadOnlyList<string> Failing, string? FixKey, TrainArrivalDto? Arrival);

/// <summary>The last ticket to reach a trunk.</summary>
/// <param name="Key">The ticket.</param>
/// <param name="MergedBy">Who merged it, only where the board's stored last act is that merge.</param>
/// <param name="At">When the ticket closed.</param>
public record TrainArrivalDto(string Key, string? MergedBy, DateTimeOffset At);

/// <summary>A merge train's driver.</summary>
/// <param name="Name">The elected runner, or null for no driver.</param>
/// <param name="LastHeardAt">When the board last heard from it.</param>
/// <param name="LastAct">The project's stored last act on this train.</param>
/// <param name="NextInLine">The runner that would drive next.</param>
/// <param name="LastWords">The driver's newest comment on the head ticket.</param>
/// <param name="MergeIntervalSeconds">
/// The seconds the driver's loop waits between looks at the trains, as <c>GET /api/runners</c> answers it for that
/// runner, or null where it never said.
/// </param>
public record TrainDriverDto(
    string? Name, DateTimeOffset? LastHeardAt, ProjectTrainActDto? LastAct, string? NextInLine, TrainWordsDto? LastWords,
    int? MergeIntervalSeconds = null);

/// <summary>A comment, cut short.</summary>
public record TrainWordsDto(string Text, DateTimeOffset At);

/// <summary>Who may drive one project's train, how the board watches it, and who may change that.</summary>
/// <param name="Runners">Every runner the caller may see: the driver first, then the others that can drive, then a runner the train passed over, then the rest by name.</param>
/// <param name="Watch">How long the board has watched the head.</param>
/// <param name="Press">Whether this caller may change who drives.</param>
/// <param name="SetAside">The runners a person has set aside from this project, oldest first, each with who and when. Empty where none is.</param>
/// <param name="Restart">The newest restart, or null before the first press.</param>
/// <param name="HearSeconds">How long a loop is given to hear a restart: a third of the time a runner is given to be heard from.</param>
/// <param name="Chosen">The runner a person chose to drive this project, or null where nobody is chosen.</param>
public record TrainElectionDto(
    IReadOnlyList<TrainRunnerDto> Runners, TrainWatchDto Watch, TrainPressDto Press, TrainRestartDto? Restart = null,
    int HearSeconds = 0, IReadOnlyList<TrainAsideDto>? SetAside = null, TrainChosenDto? Chosen = null);

/// <summary>The runner a person chose to drive a project's train, and where it stands.</summary>
/// <param name="Runner">The runner's name.</param>
/// <param name="By">Who chose it.</param>
/// <param name="At">When.</param>
/// <param name="Drives">Whether it drives the project now.</param>
/// <param name="FailedTest">The id, in <see cref="TrainsDto.Tests"/>, of the first test it fails now; null where it passes every test.</param>
/// <param name="Result">The runner's standing in words, the sentence its row carries.</param>
/// <param name="Instead">The runner that drives while the chosen one does not; null where it drives, or nobody can.</param>
public record TrainChosenDto(
    string Runner, string By, DateTimeOffset At, bool Drives, string? FailedTest, string Result, string? Instead);

/// <summary>Names the runner to drive a project's train.</summary>
/// <param name="Runner">The runner's name: its key's name, as <c>GET /api/runners</c> gives it.</param>
public record TrainDriverRequest(string? Runner);

/// <summary>One runner a person set aside from a project's train.</summary>
/// <param name="Runner">The runner's name.</param>
/// <param name="By">Who set it aside.</param>
/// <param name="At">When.</param>
public record TrainAsideDto(string Runner, string By, DateTimeOffset At);

/// <summary>The newest restart of a project's train: who asked, who has heard, and what the driver did next.</summary>
/// <param name="Sequence">How many times the train has been restarted; each press replaces the one before.</param>
/// <param name="By">The person who asked.</param>
/// <param name="At">When they asked.</param>
/// <param name="Heard">The loops that said they heard it, in the order they did.</param>
/// <param name="DriverSilent">Whether the driver has not heard it in twice the time a runner is given to be heard from.</param>
/// <param name="Next">What the driver did after the restart, or null where nothing yet.</param>
public record TrainRestartDto(
    int Sequence, string By, DateTimeOffset At, IReadOnlyList<TrainHeardDto> Heard, bool DriverSilent, TrainRestartNextDto? Next);

/// <summary>A loop saying it heard a restart.</summary>
/// <param name="Sequence">The restart's number, as <see cref="TrainRestartToldDto"/> told it.</param>
public record TrainRestartHeardRequest(int Sequence);

/// <summary>One loop that heard a restart.</summary>
public record TrainHeardDto(string Runner, DateTimeOffset At);

/// <summary>What the driver did after a restart.</summary>
/// <param name="Kind"><c>act</c> for a stored train act, <c>comment</c> for the driver's newest comment on the head.</param>
/// <param name="Text">What it was, in words.</param>
/// <param name="At">When.</param>
public record TrainRestartNextDto(string Kind, string Text, DateTimeOffset At);

/// <summary>One runner's standing on one project's train.</summary>
/// <param name="Name">The runner's name.</param>
/// <param name="RunningSince">The oldest first-seen time among the rows that survived the last test it passed; null where it has never been heard from.</param>
/// <param name="LastHeardAt">When the board last heard from it, or null where it never has.</param>
/// <param name="Checks">One of <see cref="TrainChecks"/> for each of <see cref="TrainsDto.Tests"/>, in that order.</param>
/// <param name="Drives">Whether it is the elected driver.</param>
/// <param name="Result">What the checks come to, in words.</param>
/// <param name="LeavesNone">True where it passes every test now and no other runner does, so setting it aside would leave the project with nobody able to drive.</param>
/// <param name="Chosen">True where a person chose it to drive this project, whether or not it drives now.</param>
public record TrainRunnerDto(
    string Name, DateTimeOffset? RunningSince, DateTimeOffset? LastHeardAt, IReadOnlyList<string> Checks, bool Drives, string Result,
    bool LeavesNone, bool Chosen = false);

/// <summary>How the board is watching a project's head, and when it passes the driver over.</summary>
/// <param name="Watching">Whether the board is watching a head on this project.</param>
/// <param name="Sentence">One sentence saying so.</param>
/// <param name="HeadKey">The ticket at the head being watched.</param>
/// <param name="ReadySince">When the head was first seen ready to act on; it is not reset by a pass-over.</param>
/// <param name="LastPassedOver">The runner the board last passed over on this head.</param>
/// <param name="LastPassedOverAt">When it did.</param>
/// <param name="NextPassOverAt">When the board passes the driver over, were nothing to move the head first.</param>
/// <param name="PassOvers">How many times the board has passed a driver over on this head.</param>
/// <param name="BoundSeconds">How long the board waits on a head before it passes the driver over.</param>
public record TrainWatchDto(
    bool Watching, string Sentence, string? HeadKey, DateTimeOffset? ReadySince, string? LastPassedOver,
    DateTimeOffset? LastPassedOverAt, DateTimeOffset? NextPassOverAt, int PassOvers, int BoundSeconds);

/// <summary>Whether the caller may change who drives a train.</summary>
/// <param name="May">True for an owner of the project or an admin, signed in as a person; never for a key.</param>
/// <param name="Refusal">The reason, where <paramref name="May"/> is false.</param>
public record TrainPressDto(bool May, string? Refusal);

/// <summary>Where a runner stood on one test. The values are the wire spellings.</summary>
public static class TrainChecks
{
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string NotReached = "not-reached";

    public static readonly IReadOnlyList<string> All = [Passed, Failed, NotReached];
}

/// <summary>One ticket in a merge train, or in review.</summary>
/// <param name="Place">Its place in the train, or null for a ticket that rides a story.</param>
/// <param name="Priority">The name of its effective priority.</param>
/// <param name="PriorityFrom">The ticket that priority comes from, or null where it is the ticket's own.</param>
/// <param name="Tags">Any of <see cref="TrainTags"/>.</param>
/// <param name="State">One of <see cref="TrainStates"/>.</param>
/// <param name="Sentence">The board's own sentence, equal to what the work queue says for the same row.</param>
/// <param name="Next">Who moves it next: one or two.</param>
/// <param name="Landed">The commit a ticket in review landed at, for a project that lands on its trunk; null for every other row.</param>
/// <param name="Why">Where the row stands in its list and what put it there; null for a ticket that rides a story.</param>
/// <param name="Steps">What happens to the row from now until it merges, in order; null for a ticket that rides a story.</param>
/// <param name="Questions">The board's questions about the row, in the order it asks them, each answered, decided or not reached; null for a ticket that rides a story.</param>
/// <param name="Events">The row's five newest events, newest first; null for a ticket that rides a story.</param>
public record TrainRowDto(
    int? Place, string Key, string Title, string Type, string Priority, string? PriorityFrom,
    IReadOnlyList<string> Tags, string? PullRequestUrl, string State, string Sentence, IReadOnlyList<TrainMoverDto> Next,
    string? Landed = null, TrainWhyDto? Why = null, IReadOnlyList<TrainStepDto>? Steps = null,
    IReadOnlyList<TrainQuestionDto>? Questions = null, IReadOnlyList<TrainEventDto>? Events = null);

/// <summary>Where a row stands in its own list, and why.</summary>
/// <param name="Position">Its 1-based position in the list it is in: the approved list, or the review list.</param>
/// <param name="Priority">The name of its effective priority.</param>
/// <param name="PriorityFrom">The ticket that priority comes from, or null where it is the ticket's own.</param>
/// <param name="FixesTrunk">Whether a failing trunk names it as the fix.</param>
/// <param name="Sentence">What put it behind the row ahead of it, or that nothing is ahead of it.</param>
/// <param name="Facts">The three facts the board sorts by, already worded, in the board's order: priority, fixing a failing trunk, rank. Null where a caller did not work them out.</param>
public record TrainWhyDto(
    int Position, string Priority, string? PriorityFrom, bool FixesTrunk, string Sentence,
    IReadOnlyList<TrainWhyFactDto>? Facts = null);

/// <summary>One fact the board sorts a row by, and what it came to.</summary>
/// <param name="Name">What the fact is: "Priority", "Fixes a failing trunk", or the rank in its column.</param>
/// <param name="Says">What is true of this row, worded by the board.</param>
/// <param name="Effect">What that did to the row's place beside the row ahead of it, worded by the board.</param>
public record TrainWhyFactDto(string Name, string Says, string Effect);

/// <summary>One thing that happens to a row on its way to merging.</summary>
/// <param name="Actor">Who does it.</param>
/// <param name="Words">What they do, as a sentence fragment.</param>
public record TrainStepDto(TrainMoverDto Actor, string Words);

/// <summary>One question the board asks of a row, and what it found.</summary>
/// <param name="Id">The question's id, from <c>MergeQuestions</c>, <c>ReviewQuestions</c> or <c>LandingQuestions</c>, or one the train adds.</param>
/// <param name="Ask">The question, as a sentence.</param>
/// <param name="Status">One of <see cref="TrainQuestionStatuses"/>.</param>
/// <param name="Answer">What the board found, or why it never asked.</param>
/// <param name="Facts">The check the answer rests on, or null where it rests on none.</param>
public record TrainQuestionDto(string Id, string Ask, string Status, string Answer, TrainFactsDto? Facts);

/// <summary>The stored check a question's answer rests on.</summary>
/// <param name="Commit">The commit the check read.</param>
/// <param name="Branch">The branch it read.</param>
/// <param name="Runner">The runner that read it.</param>
/// <param name="At">When it was read.</param>
/// <param name="Trunk">The trunk it was read against, for a merge check.</param>
/// <param name="TrunkCommit">The trunk's commit when it was read.</param>
/// <param name="TrunkMoved">Whether the trunk has moved since; null where the board has not read the trunk, or the check names none.</param>
public record TrainFactsDto(
    string? Commit, string? Branch, string? Runner, DateTimeOffset? At, string? Trunk, string? TrunkCommit, bool? TrunkMoved);

/// <summary>One thing that happened to a row's ticket.</summary>
/// <param name="Kind">The event's kind.</param>
/// <param name="Actor">Who did it.</param>
/// <param name="At">When.</param>
/// <param name="Sentence">What happened, as the server words it.</param>
public record TrainEventDto(string Kind, string Actor, DateTimeOffset At, string Sentence);

/// <summary>What became of a question the board asks of a row. The values are the wire spellings.</summary>
public static class TrainQuestionStatuses
{
    /// <summary>The board asked it and the row passed.</summary>
    public const string Answered = "answered";

    /// <summary>The board asked it and the row stopped there.</summary>
    public const string Decided = "decided";

    /// <summary>An earlier question decided the row first.</summary>
    public const string NotReached = "not-reached";

    public static readonly IReadOnlyList<string> All = [Answered, Decided, NotReached];
}

/// <summary>One who moves a ticket next.</summary>
/// <param name="Kind">One of <see cref="TrainMovers"/>.</param>
/// <param name="Words">What to call it: a name, a key, or a phrase.</param>
public record TrainMoverDto(string Kind, string Words);

/// <summary>The four states of a train's lamp. The values are the wire spellings.</summary>
public static class TrainLamps
{
    /// <summary>The board has passed a driver over on this head, or work waits and no runner can drive.</summary>
    public const string Standing = "standing";

    /// <summary>Something is approved and the head waits on something other than a driver.</summary>
    public const string Waiting = "waiting";

    /// <summary>The head is ready to merge or to bring current and a driver is live.</summary>
    public const string Moving = "moving";

    /// <summary>Nothing is approved.</summary>
    public const string Empty = "empty";

    public static readonly IReadOnlyList<string> All = [Standing, Waiting, Moving, Empty];
}

/// <summary>
/// The states of a ticket in a merge train or in review. The values are the wire spellings. An approved row is
/// one of the first eight; a review row is one of boarding, waiting-on-checks, held-trunk, needs-approval,
/// being-fixed, pull-request-waiting, blocked or rides.
/// </summary>
public static class TrainStates
{
    public const string Ready = "ready";
    public const string BringingCurrent = "bringing-current";
    public const string WaitingOnChecks = "waiting-on-checks";
    public const string InLine = "in-line";
    public const string HeldPerson = "held-person";
    public const string HeldTrunk = "held-trunk";
    public const string GoingBack = "going-back";
    public const string Rides = "rides";

    /// <summary>A ticket in review the next pass carries to the merge train, or one that landed on its trunk and waits for a driver to close it.</summary>
    public const string Boarding = "boarding";

    /// <summary>A clean ticket in review that waits for an owner or approver.</summary>
    public const string NeedsApproval = "needs-approval";

    /// <summary>A ticket in review with conflict or build work, or a branch to bring current.</summary>
    public const string BeingFixed = "being-fixed";

    /// <summary>A ticket in review whose pull request is written and waits for a runner to open it.</summary>
    public const string PullRequestWaiting = "pull-request-waiting";

    /// <summary>A ticket in review that waits, and is none of the others.</summary>
    public const string Blocked = "blocked";

    /// <summary>A ticket a person parked: nothing acts on it until they bring it back.</summary>
    public const string Parked = "parked";

    public static readonly IReadOnlyList<string> All =
        [Ready, BringingCurrent, WaitingOnChecks, InLine, HeldPerson, HeldTrunk, GoingBack, Rides,
         Boarding, NeedsApproval, BeingFixed, PullRequestWaiting, Blocked, Parked];
}

/// <summary>How a ticket in review boards a project's merge train. The values are the wire spellings.</summary>
public static class TrainBoardings
{
    /// <summary>An owner or approver moves it.</summary>
    public const string Person = "person";

    /// <summary>The loop moves it itself, where the ticket is pre-approved.</summary>
    public const string PreApproved = "pre-approved";

    /// <summary>A passing check moves it, where the project has that on.</summary>
    public const string Check = "check";

    public static readonly IReadOnlyList<string> All = [Person, PreApproved, Check];
}

/// <summary>The seven answers to who moves a ticket next. The values are the wire spellings.</summary>
public static class TrainMovers
{
    public const string Driver = "driver";
    public const string Forge = "forge";
    public const string Runner = "runner";
    public const string Turn = "turn";
    public const string Ticket = "ticket";
    public const string Person = "person";
    public const string Nobody = "nobody";

    public static readonly IReadOnlyList<string> All = [Driver, Forge, Runner, Turn, Ticket, Person, Nobody];
}

/// <summary>The tags an approved ticket may carry. The values are the wire spellings.</summary>
public static class TrainTags
{
    public const string Head = "head";
    public const string FixesTrunk = "fixes-trunk";
    public const string PreApproved = "pre-approved";

    public static readonly IReadOnlyList<string> All = [Head, FixesTrunk, PreApproved];
}

/// <summary>What a trunk's build is. The values are the wire spellings.</summary>
public static class TrainBuilds
{
    public const string Passes = "passes";
    public const string Fails = "fails";
    public const string Runs = "runs";
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Passes, Fails, Runs, Unknown];
}

/// <summary>
/// One project's merge train a runner last acted on - a row of <see cref="RunnerDto.ActedOn"/>.
/// The stored act <see cref="ProjectTrainActDto"/> carries, read from the runner's side.
/// </summary>
/// <param name="Project">The project's key.</param>
/// <param name="Act">One of <see cref="TrainActKinds"/>.</param>
/// <param name="IssueKey">The ticket the act was on, or null where the issue no longer resolves to a key.</param>
/// <param name="At">When the act happened.</param>
public record RunnerActedOnDto(string Project, string Act, string? IssueKey, DateTimeOffset At);

/// <summary>What a forge says the reviews on a pull request add up to. The values are the wire spellings, hyphens included.</summary>
public static class ReviewDecisions
{
    /// <summary>No review has been asked for or given, or the repository does not require one.</summary>
    public const string None = "none";

    /// <summary>The reviews the repository requires have been given.</summary>
    public const string Approved = "approved";

    /// <summary>A reviewer asked for changes.</summary>
    public const string ChangesRequested = "changes-requested";

    /// <summary>The repository requires a review and none has been given yet.</summary>
    public const string ReviewRequired = "review-required";

    public static readonly IReadOnlyList<string> All = [None, Approved, ChangesRequested, ReviewRequired];
}

/// <summary>The three states of a review row's build icon - see <see cref="ReviewDto.BuildState"/>.</summary>
public static class ReviewBuildStates
{
    /// <summary>Every counted repository with a clean merge check has a build verdict on that check's own sha, and all of them passed.</summary>
    public const string Success = "success";

    /// <summary>Any counted repository's build on its clean merge check's sha failed, or is still running with a check that has already failed.</summary>
    public const string Failure = "failure";

    /// <summary>Anything else: no verdict, a build still running with nothing failed yet, no checks ran, a verdict about an older sha, or no clean merge check at all.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Success, Failure, Unknown];
}

/// <summary>One check that failed: its name, and a link to it where the forge gave one.</summary>
public record FailingCheckDto(string Name, string? Url = null);

/// <summary>
/// A build verdict, as the runner reports it. Who took it is the credential's to
/// say, and when is the board's, so the body names neither.
/// </summary>
/// <param name="Remote">The repository as the runner spells it. The board keys the verdict on its canonical form.</param>
/// <param name="Branch">The issue's branch, and <paramref name="Sha"/> its tip on origin - what the verdict is about.</param>
/// <param name="Verdict">One of <see cref="BuildVerdicts"/>.</param>
/// <param name="Failing">The checks that failed. Required for <c>failed</c> and ignored otherwise.</param>
/// <param name="Runner">The checkout that took it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is.</param>
/// <param name="PushedByIncrement">
/// True when the runner is saying that a build increment pushed
/// <paramref name="Sha"/>. A poll that only reads the build leaves it false, and
/// the board never lowers it for the same sha: it is what decides whether a
/// build that fails again is another increment's work or a question.
/// </param>
public record BuildCheckRequest(
    string Remote,
    string Branch,
    string Sha,
    string Verdict,
    IReadOnlyList<FailingCheckDto>? Failing,
    string Runner,
    bool PushedByIncrement = false);

/// <summary>One stored build verdict: the build on the tip of the issue's branch in one repository.</summary>
/// <param name="Remote">The remote as the runner spelled it.</param>
/// <param name="Canonical">The remote's canonical form - the verdict's identity within its issue.</param>
/// <param name="ShaSince">When the board first heard about <paramref name="Sha"/>. What ten minutes of asking again about <c>none</c> is counted from.</param>
/// <param name="PushedByIncrement">Whether a build increment pushed <paramref name="Sha"/>.</param>
/// <param name="CheckedAt">When the board took it.</param>
/// <param name="CheckedBy">The name of the credential it arrived under.</param>
public record BuildCheckDto(
    string Remote,
    string Canonical,
    string Branch,
    string Sha,
    DateTimeOffset ShaSince,
    string Verdict,
    IReadOnlyList<FailingCheckDto> Failing,
    bool PushedByIncrement,
    DateTimeOffset CheckedAt,
    string Runner,
    string CheckedBy);

/// <summary>
/// A trunk's build verdict, as the runner reports it - the same fact as
/// <see cref="BuildCheckRequest"/>, but about a repository's trunk rather than
/// an issue's branch, because a trunk build is nobody's issue. Who took it is
/// the credential's to say, and when is the board's, so the body names neither.
/// </summary>
/// <param name="Remote">The repository as the runner spells it. The board keys the verdict on its canonical form.</param>
/// <param name="Trunk">The trunk's name, as the runner's own workspace reported it.</param>
/// <param name="Verdict">One of <see cref="BuildVerdicts"/>.</param>
/// <param name="Failing">The checks that failed. Required for <c>failed</c> and ignored otherwise.</param>
/// <param name="Runner">The checkout that took it - <c>host:/path/to/checkout</c>, as <see cref="ClaimRequest.Runner"/> is.</param>
/// <param name="Reran">
/// True when the runner is saying it just took a re-run of <paramref name="Sha"/>'s
/// failing checks. A poll that only reads the build leaves it false; the board
/// raises the stored count by one for each request where this is true.
/// </param>
public record TrunkBuildRequest(
    string Remote,
    string Trunk,
    string Sha,
    string Verdict,
    IReadOnlyList<FailingCheckDto>? Failing,
    string Runner,
    bool Reran = false);

/// <summary>One stored trunk verdict: the build on the tip of one repository's trunk.</summary>
/// <param name="Remote">The remote as the runner spelled it.</param>
/// <param name="Canonical">The remote's canonical form - the verdict's identity across every project, not only one issue's.</param>
/// <param name="ShaSince">When the board first heard about <paramref name="Sha"/>. What ten minutes of asking again about <c>none</c> is counted from.</param>
/// <param name="CheckedAt">When the board took it.</param>
/// <param name="CheckedBy">The name of the credential it arrived under.</param>
/// <param name="BugIssueKey">The same key as <paramref name="FixIssueKey"/>, kept so a runner built before it was renamed still reads it.</param>
/// <param name="ProjectKey">
/// The project that binds this repository - the one that names it primary,
/// lowest project id first, else the lowest-id project that binds it at all.
/// Null when nothing binds it.
/// </param>
/// <param name="RerunCount">
/// How many times a runner has taken a re-run of <paramref name="Sha"/>'s
/// failing checks. Reset whenever the sha changes or the verdict passes - see
/// <see cref="EfHatchTrunkBuild.RerunCount"/>.
/// </param>
/// <param name="FixIssueKey">The issue fixing this trunk, or null when none is named - the bug filed from it, see HA-95.</param>
/// <param name="OutageChecks">
/// Every check name that has failed since the trunk began failing, sorted. Null
/// while the trunk is not in an outage.
/// </param>
/// <param name="FailingSince">When the trunk began failing, or null while it is not in an outage or where that was not kept.</param>
public record TrunkBuildDto(
    long Id,
    string Remote,
    string Canonical,
    string Trunk,
    string Sha,
    DateTimeOffset ShaSince,
    string Verdict,
    IReadOnlyList<FailingCheckDto> Failing,
    DateTimeOffset CheckedAt,
    string Runner,
    string CheckedBy,
    string? BugIssueKey,
    string? ProjectKey = null,
    int RerunCount = 0,
    string? FixIssueKey = null,
    IReadOnlyList<string>? OutageChecks = null,
    DateTimeOffset? FailingSince = null);

/// <summary>One trunk an issue is fixing, as an issue's read carries it.</summary>
/// <param name="Canonical">The repository, in its canonical form.</param>
/// <param name="Trunk">The trunk's name.</param>
/// <param name="Sha">The trunk's tip that the verdict is about.</param>
/// <param name="Since">When the trunk began failing, or null where that was not kept.</param>
/// <param name="Checks">Every check name that has failed since then - <see cref="TrunkBuildDto.OutageChecks"/>.</param>
public record TrunkFixDto(
    string Canonical,
    string Trunk,
    string Sha,
    DateTimeOffset? Since,
    IReadOnlyList<string> Checks);

/// <summary>One failing trunk in the project's repositories, as a work item carries it.</summary>
/// <param name="Remote">The repository's remote, as the board holds it.</param>
/// <param name="Canonical">The repository, in its canonical form.</param>
/// <param name="Trunk">The trunk's name.</param>
/// <param name="Sha">The trunk's tip that the verdict is about.</param>
/// <param name="Failing">The checks failing at that sha, each with its link where it has one.</param>
/// <param name="Since">When the trunk began failing, or null where that was not kept.</param>
/// <param name="FixIssueKey">The issue fixing it, or null when none is named.</param>
/// <param name="IsThisIssue">Whether the issue the work item is for is the one fixing it.</param>
/// <param name="OutageChecks">
/// Every check name that has failed since the trunk began failing, sorted - a
/// longer list than <paramref name="Failing"/> where checks have passed and
/// failed again at later shas. Null from a board that does not send it.
/// </param>
public record WorkTrunkOutageDto(
    string Remote,
    string Canonical,
    string Trunk,
    string Sha,
    IReadOnlyList<FailingCheckDto> Failing,
    DateTimeOffset? Since,
    string? FixIssueKey,
    bool IsThisIssue,
    IReadOnlyList<string>? OutageChecks = null);

/// <summary>
/// The optional body of <c>POST .../trunk-builds/{id}/bug</c>. All four
/// absent means "file as this route files today" - leftmost column,
/// expedited, not express - independently per field. <c>PreApproval</c> is
/// <c>none</c>, <c>express</c> or <c>preapproved</c>; <c>Express</c> is the
/// older spelling of the first two, honoured only where <c>PreApproval</c> is
/// absent.
/// </summary>
public record TrunkBuildBugRequest(bool? Express, string? Priority, int? StatusId, string? PreApproval = null);

/// <summary>
/// The body of <c>POST /api/goose/findings/{id}/bug</c>, every field optional.
/// <c>ProjectKey</c> is required for a finding that names no project, and for one
/// that does it can only repeat the finding's own.
/// </summary>
public record GooseFindingBugRequest(string? Priority, int? StatusId, string? PreApproval, string? ProjectKey);

/// <param name="Content">The blob's bytes, base64-encoded; null means the trunk has no file at this path.</param>
/// <param name="Url">The forge link the runner reported for the path on this trunk, or null where it has none.</param>
public record PlaybookFileRequest(
    string Remote, string Trunk, string Sha, string? Content, string? Url, string Runner);

/// <summary>
/// One playbook row as the server resolved it when it parsed the file - status
/// ids only, normalized/defaulted the same way <c>PlaybooksController.CreatePlaybook</c>
/// resolves a row before storing an <c>EfHatchPlaybook</c>. What is actually
/// persisted in <c>EfHatchPlaybookFile.Rows</c>. No status names: a column
/// rename after the parse must not change what a stored copy means.
/// </summary>
public record PlaybookFileRow(
    int FromStatusId, int ToStatusId, IReadOnlyList<string> Types, string Shape, string Prompt,
    string Model, string Effort, int? Budget, int? BriefLimit, IReadOnlyList<string> DeniedTools, bool IsCheck,
    int? QuietLimitSeconds = null, int? MaxRunSeconds = null, string? LocalModel = null);

/// <summary>PlaybookFileRow with its status ids resolved to the board's current names - the shape a client reads. Mirrors PlaybookDto minus Id/UpdatedAt/ProjectId.</summary>
public record PlaybookFileRowDto(
    int FromStatusId, string FromStatusName, int ToStatusId, string ToStatusName,
    IReadOnlyList<string> Types, string Shape, string Prompt, string Model, string Effort,
    int? Budget, int? BriefLimit, IReadOnlyList<string> DeniedTools, bool IsCheck,
    int? QuietLimitSeconds = null, string? UnreachableReason = null, int? MaxRunSeconds = null,
    string? LocalModel = null);

public record PlaybookFileDto(
    long Id, string Remote, string Canonical, string Trunk, string Sha, string State, string? Hash,
    IReadOnlyList<PlaybookFileRowDto> Rows, string? Problem, string? LastGoodSha, string? LastGoodHash,
    string? Url, DateTimeOffset CheckedAt, string Runner, string CheckedBy);

public record PlaybookFilesDto(string Path, IReadOnlyList<PlaybookFileDto> Files);

/// <param name="Content">The blob's bytes, base64-encoded; null means the trunk has no file at this path.</param>
/// <param name="Url">The forge link the runner reported for the path on this trunk, or null where it has none.</param>
public record DependencyFileRequest(
    string Remote, string Trunk, string Sha, string? Content, string? Url, string Runner);

/// <summary>DeclaredDependency with its id resolved to the current label - the shape a client reads.</summary>
public record DependencyFileEntryDto(string Id, string Label, string? Version);

public record DependencyFileDto(
    long Id, string Remote, string Canonical, string Trunk, string Sha, string State, string? Hash,
    IReadOnlyList<DependencyFileEntryDto> Entries, string? Problem, string? LastGoodSha, string? LastGoodHash,
    string? Url, DateTimeOffset CheckedAt, string Runner, string CheckedBy);

public record DependencyFilesDto(string Path, IReadOnlyList<DependencyFileDto> Files);

/// <param name="Content">The blob's exact bytes, base64-encoded; null means the trunk has no file at this path.</param>
/// <param name="Url">The forge link the runner reported for the path on this trunk, or null where it has none.</param>
public record ChangelogFileRequest(
    string Remote, string Trunk, string Sha, string? Content, string? Url, string Runner);

/// <param name="State">One of <see cref="ChangelogFile.States"/>.</param>
/// <param name="Behind">For <c>behind</c>, how many entries the file lacks or holds differently from the board's own; null otherwise.</param>
/// <param name="Problem">For <c>foreign</c>, the sentence saying why and what to do; null otherwise.</param>
public record ChangelogFileDto(
    long Id, string Remote, string Canonical, string Trunk, string Sha, string State, string? Hash,
    int? Behind, string? Problem, string? Url, DateTimeOffset CheckedAt, string Runner, string CheckedBy);

/// <param name="Path">Where the file lives in a checkout, <see cref="ChangelogFile.Path"/>.</param>
/// <param name="Elected">Every canonical remote some project currently elects for a changelog.</param>
/// <param name="Files">Every stored verdict, ordered by canonical then trunk.</param>
/// <param name="ElectedRemotes">Of the <c>remote</c> query values the caller sent, the ones whose repository is elected, spelled as the caller sent them - a runner holds its origin as its own checkout spells it and canonicalises nothing, so this is how it learns which checkouts to read. Empty when none were sent.</param>
public record ChangelogFilesDto(
    string Path, IReadOnlyList<string> Elected, IReadOnlyList<ChangelogFileDto> Files,
    IReadOnlyList<string>? ElectedRemotes = null);

/// <summary>
/// What the board would like a runner to do: carry on, hold, or finish and
/// stop.
/// </summary>
/// <remarks>
/// Three and no more, and none of them is "kill it". Nothing on the server
/// reaches into a process; every one of these is picked up by the loop itself,
/// between increments, which is what makes them work for a runner behind a
/// router nothing can reach.
/// </remarks>
public static class RunnerStates
{
    /// <summary>Take the next ticket, as ever.</summary>
    public const string Running = "running";

    /// <summary>Keep saying you are here; take nothing.</summary>
    public const string Paused = "paused";

    /// <summary>Finish whatever is in flight and exit without picking another.</summary>
    public const string Stopping = "stopping";

    /// <summary>The three, in the order a control surface should offer them.</summary>
    public static readonly string[] All = [Running, Paused, Stopping];
}

/// <summary>
/// Why a runner's own agent is paused rather than running, carried on
/// <see cref="RunnerHeartbeatRequest.AgentDownKind"/> and read back off
/// <see cref="RunnerDto.AgentDownKind"/> and <see cref="RunnerSessionDto.AgentDownKind"/>.
/// </summary>
public static class RunnerAgentDownKinds
{
    /// <summary>The agent would not start.</summary>
    public const string NotStarting = "not-starting";

    /// <summary>The agent is signed out and needs a person to sign it back in.</summary>
    public const string SignedOut = "signed-out";

    /// <summary>
    /// The board stood the session down after it dropped several tickets in a
    /// row without spending a token. Written by the board alone: a heartbeat
    /// that sends it is stored as <see cref="NotStarting"/>.
    /// </summary>
    public const string BoardPaused = "board-paused";
}

/// <summary>
/// Whether a runner's commits are signed, carried on
/// <see cref="RunnerHeartbeatRequest.Signing"/> and read back off
/// <see cref="RunnerDto.Signing"/>. The loop and the board both fold several
/// answers into one through <see cref="Worst"/>, so the rule is written once.
/// </summary>
public static class RunnerSigning
{
    /// <summary>The checkout does not ask for signed commits.</summary>
    public const string Off = "off";

    /// <summary>The checkout asks for signed commits and a trial signature succeeded.</summary>
    public const string Works = "works";

    /// <summary>The checkout asks for signed commits and a trial signature failed.</summary>
    public const string Fails = "fails";

    /// <summary>The three words the board keeps; anything else is stored as no answer.</summary>
    public static readonly string[] Words = [Off, Works, Fails];

    /// <summary>The longest <see cref="RunnerHeartbeatRequest.SigningWhy"/> the board keeps.</summary>
    public const int MaxWhyLength = 200;

    /// <summary>
    /// The worst of several answers: <see cref="Fails"/> before <see cref="Off"/>
    /// before <see cref="Works"/>, with the reason of the first one that fails.
    /// A word that is not one of <see cref="Words"/> counts as no answer; null
    /// when none of them said.
    /// </summary>
    public static (string State, string? Why)? Worst(IEnumerable<(string? State, string? Why)> answers)
    {
        (string State, string? Why)? worst = null;
        foreach (var (state, why) in answers)
        {
            if (state is null || Array.IndexOf(Words, state) < 0)
                continue;
            if (worst is null || Rank(state) < Rank(worst.Value.State))
                worst = (state, state == Fails ? why : null);
        }
        return worst;
    }

    private static int Rank(string state) => state switch
    {
        Fails => 0,
        Off => 1,
        _ => 2,
    };
}

/// <summary>
/// Whether a runner's forge sign-in works, carried on
/// <see cref="RunnerHeartbeatRequest.Forge"/> and read back off
/// <see cref="RunnerDto.Forge"/>. The loop and the board both fold several
/// answers into one through <see cref="Worst"/>, so the rule is written once.
/// </summary>
public static class RunnerForge
{
    /// <summary>The forge accepted the runner's sign-in.</summary>
    public const string Works = "works";

    /// <summary>The forge refused the runner's sign-in.</summary>
    public const string Fails = "fails";

    /// <summary>
    /// The forge answered, and said the runner's account is rate limited until
    /// a time. The sign-in itself is not refused.
    /// </summary>
    public const string Limited = "limited";

    /// <summary>The words the board keeps; anything else is stored as no answer.</summary>
    public static readonly string[] Words = [Works, Fails, Limited];

    /// <summary>The longest <see cref="RunnerHeartbeatRequest.ForgeWhy"/> the board keeps.</summary>
    public const int MaxWhyLength = 200;

    /// <summary>
    /// The worst of several answers: <see cref="Fails"/>, then <see cref="Limited"/>,
    /// then <see cref="Works"/>. Only a failure carries a reason: that of the first
    /// one that fails. A word that is not one of
    /// <see cref="Words"/> counts as no answer; null when none of them said.
    /// </summary>
    public static (string State, string? Why)? Worst(IEnumerable<(string? State, string? Why)> answers)
    {
        (string State, string? Why)? worst = null;
        foreach (var (state, why) in answers)
        {
            if (state is null || Array.IndexOf(Words, state) < 0)
                continue;
            if (state == Fails)
                return (Fails, why);
            if (state == Limited)
                worst = (Limited, null);
            else
                worst ??= (Works, null);
        }
        return worst;
    }
}

/// <summary>
/// What a runner could not do, as <see cref="RunnerFailureDto.Kind"/> names it.
/// Out of usage and the hourly token cap are not here: they end by themselves.
/// </summary>
public static class RunnerFailureKinds
{
    /// <summary>The forge refused the runner's sign-in.</summary>
    public const string Forge = "forge";

    /// <summary>Commits are meant to be signed and git could not sign one.</summary>
    public const string Signing = "signing";

    /// <summary>The runner's agent is signed out.</summary>
    public const string AgentSignedOut = "agent-signed-out";

    /// <summary>The runner's agent would not start.</summary>
    public const string AgentNotStarting = "agent-not-starting";

    /// <summary>The board stood the session down after several empty failures in a row.</summary>
    public const string BoardPaused = "board-paused";

    /// <summary>A dependency this repository needs would not install.</summary>
    public const string Install = "install";

    /// <summary>All six.</summary>
    public static readonly string[] All = [Forge, Signing, AgentSignedOut, AgentNotStarting, BoardPaused, Install];
}

/// <summary>One thing a runner could not do, from when it began to when it ended.</summary>
/// <param name="Kind">One of <see cref="RunnerFailureKinds.All"/>.</param>
/// <param name="Where">The checkout it is at; null where none was named.</param>
/// <param name="Why">What the tool said, one line of at most 200 characters. Null where it said nothing.</param>
/// <param name="BeganAt">When a beat first found it failing.</param>
/// <param name="LastReportedAt">The last beat that still found it failing.</param>
/// <param name="EndedAt">The beat that found it no longer failing. Null while it stands.</param>
public record RunnerFailureDto(
    string Kind, string? Where, string? Why, DateTimeOffset BeganAt, DateTimeOffset LastReportedAt, DateTimeOffset? EndedAt)
{
    /// <summary>
    /// Keys of the issues the runner let go because of this failure, newest first, at most twenty.
    /// Absent from an older board, so a reader takes it as none.
    /// </summary>
    public IReadOnlyList<string> Tickets { get; init; } = [];
}

/// <summary>What <c>GET /api/runners/{name}/failures</c> answers.</summary>
/// <param name="Current">Open rows at a checkout the runner is being heard from at, newest began first.</param>
/// <param name="Earlier">Ended rows, newest ended first, at most fifty.</param>
public record RunnerFailuresDto(IReadOnlyList<RunnerFailureDto> Current, IReadOnlyList<RunnerFailureDto> Earlier);

/// <summary>
/// What a person is ordering a runner to do, from the Runners page's own
/// <c>POST .../order</c>.
/// </summary>
/// <param name="Kind">One of <see cref="RunnerOrderKinds"/>.</param>
/// <param name="Key">The ticket to work, for <see cref="RunnerOrderKinds.Work"/> - absent for <see cref="RunnerOrderKinds.Pass"/>.</param>
public record RunnerOrderRequest(string Kind, string? Key = null);

/// <summary>
/// An order, as it rides a runner's row - both on <see cref="RunnerDto"/>, for
/// the page that placed it, and on <see cref="RunnerInstructionDto"/>, for the
/// loop that reads it back off its own heartbeat and acts on it once.
/// </summary>
/// <param name="Kind">One of <see cref="RunnerOrderKinds"/>.</param>
/// <param name="Key">The ticket to work, for <see cref="RunnerOrderKinds.Work"/> - null for <see cref="RunnerOrderKinds.Pass"/>.</param>
/// <param name="By">Who placed the order.</param>
/// <param name="At">When it was placed - null on the heartbeat answer, which a loop acts on once and need not date.</param>
public record RunnerOrderDto(string Kind, string? Key, string? By, DateTimeOffset? At = null);

/// <summary>
/// One runner as the board draws it: who it is, what it is doing, when it was
/// last heard from, and what it has been asked to do next.
/// </summary>
/// <remarks>
/// Nothing here is a second copy of the claim. <paramref name="ClaimKey"/> and
/// the line beside it are read live off whichever issue this runner holds at
/// the moment the request is served, so an operator who clears a claim sees the
/// runner go idle on the next poll rather than seeing a column that remembers
/// the ticket.
/// </remarks>
/// <param name="Name">What the runner calls itself - <c>host:/path/to/checkout</c>, the same string its claims carry.</param>
/// <param name="Kind">
/// <c>loop</c> for <c>go-to-work</c>, which asks for instructions between
/// increments, or <c>once</c> for a single increment that will never read one.
/// A control surface is worth drawing only for the first.
/// </param>
/// <param name="ClaimKey">The issue it holds right now, or null between increments.</param>
/// <param name="ClaimStatus">
/// The name of the column that issue sits in right now, read live off the
/// issue like <paramref name="ClaimKey"/>, so it says which step the runner is
/// on. Null whenever <paramref name="ClaimKey"/> is.
/// </param>
/// <param name="Line">
/// The last thing it said: the claim's chatter while it holds one, and its own
/// last line when it does not. One field because it is one question - what is
/// this runner doing - and which row answered it is not the reader's problem.
/// </param>
/// <param name="GoneAfterSeconds">
/// How long a runner may go unheard from before it is gone, the way a claim
/// carries its own TTL: the server honours it, so the server says what it is,
/// and a client can draw "quiet" without deciding for itself what quiet means.
/// </param>
/// <param name="Repositories">
/// The checkouts this runner is serving, canonical and in the order the last
/// heartbeat named them - a fact about the running process, so it is written
/// on every beat rather than seeded once.
/// </param>
/// <param name="Clones">Whether this runner makes a clone for itself when it lacks one.</param>
/// <param name="Mine">Whether this runner was started with `do-my-work` or `--mine` - working its owner's tickets only.</param>
/// <param name="Standing">
/// Whether this runner was started inside one of the checkouts it is
/// serving - a fact about the running process, drawn and never set from a
/// page, the same as <see cref="Clones"/> and <see cref="Mine"/>.
/// </param>
/// <param name="Where">
/// The machine and checkout this runner runs from, <c>host:/path</c> - a fact
/// about the process, drawn under its name rather than as the name, now that
/// <see cref="Name"/> is a character and not a path.
/// </param>
/// <param name="Agent">
/// The agent that spawned this process, <c>claude</c> today - a fact about
/// the process, drawn beside <see cref="Where"/>. Null for a runner that has
/// not reported one.
/// </param>
/// <param name="ExhaustedUntil">
/// This runner's own Claude account ran out of usage, and this is when it
/// expects to reset - null on an ordinary runner. A fact this runner reports
/// about itself, never a person's to set.
/// </param>
/// <param name="AgentDownUntil">
/// This runner's own agent is not starting, or is signed out, and this is
/// when it expects to be checked again - null on an ordinary runner, or
/// composed off the live session whose own value is latest and still ahead
/// of now. A fact this runner reports about itself, never a person's to set.
/// </param>
/// <param name="AgentDownKind">
/// One of <see cref="RunnerAgentDownKinds"/>, read only while
/// <see cref="AgentDownUntil"/> is set.
/// </param>
/// <param name="AgentDownLine">What the agent said, read only while <see cref="AgentDownUntil"/> is set.</param>
/// <param name="Drives">
/// The project keys this row is the elected driver for, computed off every
/// live loop's own heartbeat - see <see cref="Hatch.Api.Modules.Hatch.Runners.DriversAsync"/>.
/// Empty for a runner driving nothing, including every <c>once</c> runner.
/// </param>
/// <param name="ActedOn">
/// The projects whose merge train this runner is the last to have acted on,
/// kept beside <paramref name="Drives"/> and never replacing it: the stored act
/// (<see cref="ProjectTrainActDto"/>) read from the runner's side, limited to
/// the projects the viewer can see. Empty for a runner that has acted on none;
/// null from a Hatch too old to answer it.
/// </param>
/// <param name="DrivesTold">
/// The project keys the newest live session's last heartbeat was answered with
/// - what that loop was told, drawn beside <paramref name="Drives"/>, which is
/// the election run again on the page's read. Empty for a loop told it drives
/// nothing; null where no live session has been answered yet.
/// </param>
/// <param name="Tags">
/// This runner's own tags, normalised per <see cref="RunnerTags.Normalise"/>.
/// Empty for a runner carrying none, rather than null, so a client built
/// against the current shape reads "no tags" without a null to guard.
/// </param>
/// <param name="For">
/// Who this runner's <c>PATCH</c> belongs to - the same name
/// <see cref="RunnerInstructionDto.For"/> carries back to the runner itself -
/// or null for a runner that belongs to nobody.
/// </param>
/// <param name="CanControl">
/// Whether the caller reading this row may <c>PATCH</c> it: the wall off, the
/// runner belonging to nobody, the caller being <see cref="For"/>, or the
/// caller being an admin. True whenever the wall is off, so a client never
/// has to know the wall exists to draw its own controls.
/// </param>
/// <param name="Yours">
/// Whether this row is the caller's own: the wall off, or the caller being
/// <see cref="For"/>. Unlike <see cref="CanControl"/>, an admin does not have it
/// on someone else's row, nor anyone on a row that belongs to nobody.
/// </param>
/// <param name="Runs">
/// The increments this runner's loop has run so far, as it last reported them -
/// a fact about the process, never set by an operator. Null until a beat has
/// carried it.
/// </param>
/// <param name="Spent">The priced spend of those increments, in dollars, reported beside <see cref="Runs"/>.</param>
/// <param name="Host">The short name of the machine this runner is on, reported beside <see cref="Runs"/>.</param>
/// <param name="Order">The standing order this runner's next loop heartbeat will read and clear, or null for none.</param>
/// <param name="Revision">
/// This runner's own build identity - the full sha it was built from, or
/// "dev" for an unstamped build. Null for a runner that has never reported
/// one (an older CLI).
/// </param>
/// <param name="Sequence">This runner's own commit count at build time, read beside <see cref="Revision"/>.</param>
/// <param name="BuiltAt">When this runner's binary was written, read beside <see cref="Revision"/>.</param>
/// <param name="Standby">
/// Only read on a <see cref="Fresh"/> loop beat: this start asks to be paused,
/// and the row is written <c>paused</c> on that beat, whatever state it was in.
/// Absent, or on any other beat, leaves the state alone.
/// </param>
/// <param name="BoardDrift">
/// Where this runner's own build sits relative to the board's - the same
/// comparison the board makes for its own web clients
/// (<c>Hatch.Api.Models.HatchRevision.RevisionComparison</c>), computed
/// server-side since a contract with no reference to the API cannot carry
/// that type across the wire itself.
/// </param>
/// <param name="SourceDrift">
/// Where this runner's own build sits relative to its own checkout's source
/// - the same comparison as <paramref name="BoardDrift"/>, with the reference
/// the sha the runner reported for its checkout rather than the board's.
/// <c>Unknown</c> for a runner whose checkout holds no source of its own.
/// </param>
/// <param name="Projects">
/// The project keys this runner is bound to, in the order given - empty where
/// it is bound to none. Re-applied by a fresh <c>loop</c> beat and moved by
/// <c>PATCH</c>, unlike <see cref="Tags"/>.
/// </param>
/// <param name="RefusesDangerous">
/// Whether this runner refuses work flagged dangerous. Seeded once from its
/// first heartbeat that says, and from then on only <c>PATCH</c> moves it.
/// Never null on the wire: a row that was never told reads false.
/// </param>
/// <param name="Models">
/// The models this runner says it can run, normalised per
/// <see cref="RunnerModels.Normalise"/> and in the order it gave them. A fact
/// the runner reports about itself, never a person's to set. Empty for a
/// runner that has said none, rather than null.
/// </param>
/// <param name="Has">
/// The dependencies this runner says it has, normalised per
/// <see cref="DependencySet.Normalise"/> and in the order it gave them. A fact
/// the runner reports about itself, never a person's to set. Empty for a
/// runner that has said none, rather than null.
/// </param>
/// <param name="RotatedAt">
/// When the runner's key last had its secret replaced - null while it never
/// has been, or there is no key at all.
/// </param>
/// <param name="RetiredAt">When this row was retired - null for one that is not.</param>
/// <param name="SupersededBy">The name of the row that superseded this one, read beside <paramref name="RetiredAt"/> - null for a row that is not retired.</param>
/// <param name="Image">
/// The image this runner was started from, baked in by <c>hatch image build</c>
/// - a fact about the running process, on the terms <see cref="Host"/> has:
/// written when a beat names one, and cleared only by a fresh <c>loop</c> beat
/// that names none. Null for a runner from the generic image, or an older one
/// that never said.
/// </param>
/// <param name="AcceleratorMemoryBytes">
/// The accelerator memory this runner reports, in bytes, total across its
/// devices - a fact the runner reports about itself, carried on every beat, on
/// the terms <see cref="Image"/> has. Null where it never reported one, or
/// where its Ollama is hosted elsewhere.
/// </param>
/// <param name="AcceleratorDeviceCount">How many accelerator devices this runner reports, on the same terms as <see cref="AcceleratorMemoryBytes"/>.</param>
/// <param name="AcceleratorBackend">The accelerator's backend - <c>cuda</c>, <c>metal</c>, <c>rocm</c> or <c>none</c> - on the same terms as <see cref="AcceleratorMemoryBytes"/>.</param>
/// <param name="Hold">
/// The local-models table's own ids this runner's own machine fits, in the
/// table's order - <c>Hatch.Api.Modules.Hatch.LocalModelFit.Hold</c>. Empty
/// unless this runner's agent is Ollama and it has reported accelerator
/// memory. Never null.
/// </param>
/// <param name="Pulling">Whether this runner's loop is pulling a model, on the terms <see cref="RunnerHeartbeatRequest.Pulling"/> has.</param>
/// <param name="LauncherVersion">
/// The version of the launcher that started this runner's loop, as its last
/// beat said. Null for a loop with no launcher, and for a runner built before
/// the field existed.
/// </param>
/// <param name="LauncherBehind">
/// Whether <paramref name="LauncherVersion"/> is lower than the launcher
/// version of the board's own build (<see cref="Hatch.Contracts.LauncherVersion.Current"/>).
/// The board makes the comparison; the page only reads it. False where no
/// version was reported.
/// </param>
/// <param name="MergeIntervalSeconds">
/// The seconds this runner's loop waits between looks at the merge trains, as
/// its last loop beat said (<see cref="RunnerHeartbeatRequest.MergeIntervalSeconds"/>).
/// On a keyed runner with no legacy row, the newest live loop session's. Null
/// where no loop has reported one.
/// </param>
/// <param name="Signing">
/// Whether this runner's commits are signed - one of <see cref="RunnerSigning.Words"/>,
/// the worst over the checkouts it serves, read off its live sessions as
/// <see cref="Models"/> and <see cref="Has"/> are. Null where it never said.
/// </param>
/// <param name="SigningWhy">What git said, where <paramref name="Signing"/> is <c>fails</c> - one line of at most 200 characters, keys masked. Null otherwise.</param>
/// <param name="Forge">
/// Whether this runner can sign in to its forge - one of <see cref="RunnerForge.Words"/>,
/// the worst over its live loop sessions, read as <see cref="Signing"/> is.
/// Null where it never said.
/// </param>
/// <param name="ForgeWhy">What the forge said, where <paramref name="Forge"/> is <c>fails</c> - one line of at most 200 characters, keys masked. Null otherwise.</param>
/// <param name="ForgeUntil">Where <paramref name="Forge"/> is <c>limited</c>: the latest time any of its live loops says the forge lifts the limit. Null otherwise.</param>
/// <param name="Failures">
/// What this runner cannot do right now: its open failure rows at a checkout it
/// is being heard from at, newest began first. Empty for a runner gone quiet,
/// and for one that never failed.
/// </param>
/// <param name="ConversationsOff">The owner switched conversations off for this runner.</param>
/// <param name="CanSwitchConversations">The caller may switch them: the runner is theirs and its key is live.</param>
/// <param name="TakenOver">
/// Who holds this runner's machine through a conversation, while a takeover is open and held; null
/// otherwise, and for one only asked for.
/// </param>
public record RunnerDto(
    string Name,
    string Kind,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset? LastSeenAt,
    string? ClaimKey,
    string? Line,
    DateTimeOffset? LineAt,
    string State,
    string? Under,
    int? MaxRuns,
    decimal? MaxSpend,
    DateTimeOffset? UntilAt,
    int GoneAfterSeconds,
    string[] Repositories,
    bool? Clones,
    bool? Mine,
    bool? Standing,
    string? Where,
    string? Agent,
    DateTimeOffset? ExhaustedUntil = null,
    IReadOnlyList<string>? Drives = null,
    IReadOnlyList<string> Tags = null!,
    string? For = null,
    bool CanControl = true,
    RunnerOrderDto? Order = null,
    string? Revision = null,
    int? Sequence = null,
    DateTimeOffset? BuiltAt = null,
    RunnerBoardDrift BoardDrift = RunnerBoardDrift.Unknown,
    RunnerBoardDrift SourceDrift = RunnerBoardDrift.Unknown,
    IReadOnlyList<string> Projects = null!,
    bool Yours = false,
    int? Runs = null,
    decimal? Spent = null,
    string? Host = null,
    string? ClaimStatus = null,
    bool RefusesDangerous = false,
    long? MaxTokens = null,
    long? MaxTokensPerHour = null,
    string MaxTokensSource = "none",
    string MaxTokensPerHourSource = "none",
    long? TokensUsed = null,
    long? TokensLastHour = null,
    DateTimeOffset? ThrottledUntil = null,
    IReadOnlyList<string> Models = null!,
    IReadOnlyList<string> Has = null!,
    Guid? ApiKeyId = null,
    string? Prefix = null,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? LastUsedAt = null,
    DateTimeOffset? RevokedAt = null,
    Guid? OwnerPersonId = null,
    IReadOnlyList<RunnerSessionDto> Sessions = null!,
    DateTimeOffset? RotatedAt = null,
    DateTimeOffset? RetiredAt = null,
    string? SupersededBy = null,
    IReadOnlyList<string>? DrivesTold = null,
    string? Image = null,
    IReadOnlyList<string> RefusedModels = null!,
    string StatusMode = RunnerStatusMode.All,
    IReadOnlyList<int> StatusIds = null!,
    DateTimeOffset? AgentDownUntil = null,
    string? AgentDownKind = null,
    string? AgentDownLine = null,
    long? AcceleratorMemoryBytes = null,
    int? AcceleratorDeviceCount = null,
    string? AcceleratorBackend = null,
    IReadOnlyList<string> Hold = null!,
    bool Pulling = false,
    int? LauncherVersion = null,
    bool LauncherBehind = false,
    int? MergeIntervalSeconds = null,
    bool Preferred = false,
    string? Signing = null,
    string? SigningWhy = null,
    string? Forge = null,
    string? ForgeWhy = null,
    IReadOnlyList<RunnerFailureDto> Failures = null!,
    IReadOnlyList<RunnerActedOnDto>? ActedOn = null,
    IReadOnlyList<TrainRestartToldDto>? Restarts = null,
    bool ConversationsOff = false,
    bool CanSwitchConversations = false,
    RunnerTakenOverDto? TakenOver = null,
    DateTimeOffset? ForgeUntil = null)
{
    // A default parameter value must be a compile-time constant, so the
    // empty-rather-than-null default lives here instead of on the parameter.
    public IReadOnlyList<string> Tags { get; init; } = Tags ?? [];
    public IReadOnlyList<string> Models { get; init; } = Models ?? [];
    public IReadOnlyList<string> Has { get; init; } = Has ?? [];
    public IReadOnlyList<string> Projects { get; init; } = Projects ?? [];
    public IReadOnlyList<RunnerSessionDto> Sessions { get; init; } = Sessions ?? [];
    public IReadOnlyList<string> RefusedModels { get; init; } = RefusedModels ?? [];
    public IReadOnlyList<int> StatusIds { get; init; } = StatusIds ?? [];
    public IReadOnlyList<string> Hold { get; init; } = Hold ?? [];
    public IReadOnlyList<RunnerFailureDto> Failures { get; init; } = Failures ?? [];
}

/// <summary>A conversation holding a runner's machine, as the runners read tells it (HA-3606).</summary>
/// <param name="By">The name of the person whose conversation holds it; <c>someone</c> where it has none.</param>
/// <param name="Since">When the machine was taken: the moment every loop on it had stood down.</param>
/// <param name="State"><c>held</c>, or <c>returning</c> once it has been given back and the loops are putting their trees right.</param>
/// <param name="CanGiveBack">The caller may give it back: the runner's owner or an admin, never a key.</param>
/// <param name="ConversationId">The conversation, for its own person only; null for everyone else.</param>
/// <param name="ConversationTitle">The conversation's title, for its own person only; null for everyone else.</param>
public record RunnerTakenOverDto(
    string By,
    DateTimeOffset Since,
    string State,
    bool CanGiveBack,
    Guid? ConversationId,
    string? ConversationTitle);

/// <summary>
/// One stretch of a runner's record: the state it was in, from when to when.
/// </summary>
/// <param name="State">One of running, paused, stopping, exhausted, agent-down or gone.</param>
/// <param name="Kind">Why the agent was down, on an agent-down stretch. Null on every other.</param>
/// <param name="From">When the runner came to be in this state, even if that was before the range asked for.</param>
/// <param name="To">When the next state began, or null while this one still stands.</param>
/// <param name="Until">
/// When the account was due back, on an exhausted stretch. Null on every other, and on
/// a stretch written before it was kept.
/// </param>
/// <param name="Window">
/// The usage window that ran out, <c>session</c> or <c>weekly</c>, on an exhausted
/// stretch. Null on every other, on a stretch written before it was kept, and where
/// an older loop sent none.
/// </param>
public record RunnerStateStretchDto(
    string State, string? Kind, DateTimeOffset From, DateTimeOffset? To,
    DateTimeOffset? Until = null, string? Window = null);

/// <summary>
/// One session an api key behind a runner has open, read beside the key's
/// own fields on <see cref="RunnerDto"/>. The three accelerator fields are the
/// facts this session's runner reports about itself on every beat, as on
/// <see cref="RunnerDto"/>: memory is the total across its devices.
/// </summary>
/// <param name="Forge">
/// Whether this session's loop can sign in to its forge - one of
/// <see cref="RunnerForge.Words"/>, as its last beat said. Null where it never said.
/// </param>
/// <param name="ForgeWhy">What the forge said, where <paramref name="Forge"/> is <c>fails</c> - one line of at most 200 characters, keys masked. Null otherwise.</param>
/// <param name="ForgeUntil">Where <paramref name="Forge"/> is <c>limited</c>: when the forge lifts the limit, as the last beat said. Null otherwise.</param>
/// <param name="Conversations">Whether this session can hold a conversation, as its last beat said. Null where it never said.</param>
/// <param name="ConversationsWhy">Why it cannot, where <paramref name="Conversations"/> is false. Null otherwise.</param>
/// <param name="Passes">Whether this session can take a pass of the board's part, as its last beat said. Null where it never said.</param>
/// <param name="PassesWhy">Why it cannot, where <paramref name="Passes"/> is false. Null otherwise.</param>
public record RunnerSessionDto(
    int Id,
    string? Where,
    string Kind,
    string? Host,
    string State,
    DateTimeOffset StartedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? EndedAt,
    string? ClaimKey = null,
    string? Line = null,
    DateTimeOffset? LineAt = null,
    string? ClaimStatus = null,
    string? Under = null,
    int? MaxRuns = null,
    decimal? MaxSpend = null,
    long? MaxTokens = null,
    long? MaxTokensPerHour = null,
    DateTimeOffset? UntilAt = null,
    int? Runs = null,
    decimal? Spent = null,
    long? TokensUsed = null,
    long? TokensLastHour = null,
    DateTimeOffset? ExhaustedUntil = null,
    DateTimeOffset? ThrottledUntil = null,
    string? Usage = null,
    DateTimeOffset? UsageReadAt = null,
    string? UsageSource = null,
    string? UsageProbeOff = null,
    IReadOnlyList<string>? Remotes = null,
    bool? Clones = null,
    bool? Mine = null,
    bool? Standing = null,
    string? Agent = null,
    string? Revision = null,
    int? Sequence = null,
    DateTimeOffset? BuiltAt = null,
    string? SourceRevision = null,
    int? SourceSequence = null,
    IReadOnlyList<string>? Projects = null,
    bool? RefusesDangerous = null,
    string? OrderKind = null,
    string? OrderKey = null,
    string? OrderedBy = null,
    DateTimeOffset? OrderedAt = null,
    string? Os = null,
    string? Arch = null,
    string? AgentVersion = null,
    bool? Container = null,
    string? Username = null,
    DateTimeOffset? ProcessStartedAt = null,
    string? Ip = null,
    string? Image = null,
    DateTimeOffset? AgentDownUntil = null,
    string? AgentDownKind = null,
    string? AgentDownLine = null,
    long? AcceleratorMemoryBytes = null,
    int? AcceleratorDeviceCount = null,
    string? AcceleratorBackend = null,
    bool Pulling = false,
    int? LauncherVersion = null,
    int? MergeIntervalSeconds = null,
    string? Forge = null,
    string? ForgeWhy = null,
    bool? Conversations = null,
    string? ConversationsWhy = null,
    bool? Passes = null,
    string? PassesWhy = null,
    DateTimeOffset? ForgeUntil = null)
{
    public IReadOnlyList<string> Remotes { get; init; } = Remotes ?? [];
    public IReadOnlyList<string> Projects { get; init; } = Projects ?? [];
}

/// <summary>
/// A freshly minted runner key, answered once at creation - the only time
/// the secret itself is readable.
/// </summary>
public record RunnerMintedDto(RunnerDto Runner, string Secret);

/// <summary>
/// What mints a runner. No name is refused; no owner reads as the caller;
/// no tags reads as none.
/// </summary>
public record CreateRunnerRequest(string? Name, Guid? OwnerPersonId = null, IReadOnlyList<string>? Tags = null);

/// <summary>
/// Changes or clears an existing runner's owner. A record with one nullable
/// field rather than a bare Guid in the URL, the same shape
/// <c>LinkPersonRequest</c> takes and for the same reason: "nobody" is
/// something the API can be told, not the absence of being told anything.
/// </summary>
public record RunnerOwnerRequest(Guid? PersonId);

/// <summary>
/// Where a runner's own reported build sits relative to the board's -
/// <c>Hatch.Api.Models.HatchRevision.RevisionDrift</c>'s four answers, kept as
/// a wire enum of its own since <see cref="RunnerDto"/> cannot reference that
/// type across the module boundary. Same four names, same order.
/// </summary>
public enum RunnerBoardDrift
{
    Unknown,
    Current,
    Behind,
    Ahead,
}

/// <summary>
/// Still here, and what should I do next - the one call a runner makes about
/// itself.
/// </summary>
/// <remarks>
/// The six bounds are <em>reported</em>, not requested: they are what this
/// process started with, and they are written only when the row is being
/// created. A restart of the same loop sends them again and the server ignores
/// them, which is what stops a restart from undoing an operator's edit.
/// </remarks>
/// <param name="Kind">
/// <see cref="RunnerDto.Kind"/>, and the runner is what knows it: a loop asks
/// again, a single increment does not.
/// </param>
/// <param name="Line">
/// What it is doing right now, on the terms
/// <see cref="ClaimHeartbeatRequest.Chatter"/> has: absent leaves the last one
/// alone, <c>""</c> clears it, and anything longer than
/// <see cref="ClaimRequest.MaxChatterLength"/> is truncated rather than
/// refused.
/// </param>
/// <param name="Where">
/// The machine and checkout this runner runs from, <c>host:/path</c> - a fact
/// about the process, written on every beat like <see cref="Remotes"/>. Absent
/// from an older client, which is never refused on that account alone.
/// </param>
/// <param name="Agent">
/// The agent that spawned this process, <c>claude</c> today - a fact about
/// the process, on the same terms as <see cref="Where"/>: absent leaves the
/// row alone.
/// </param>
/// <param name="Exhausted">
/// This runner's own account ran out of Claude usage - or, sent false, it is
/// not. Absent (an older CLI, or <c>hatch work</c>'s single beat, which knows
/// nothing about the account it ran under) leaves whatever the row already
/// says alone. A <c>DateTimeOffset?</c> alone cannot tell "leave alone" from
/// "clear", so this carries the tri-state and <see cref="ExhaustedUntil"/>
/// carries the value.
/// </param>
/// <param name="ExhaustedUntil">When the account resets, read only when <see cref="Exhausted"/> is true.</param>
/// <param name="ExhaustedWindow">
/// The usage window that ran out, <c>session</c> or <c>weekly</c>, read only when
/// <see cref="Exhausted"/> is true. Absent from an older loop, and where the loop
/// knows when the account resets but not which window; anything else reads as absent.
/// </param>
/// <param name="AgentDown">
/// This runner's own agent is not starting, or is signed out - or, sent
/// false, it is neither. Absent (an older CLI, or <c>hatch work</c>'s single
/// beat, which sends null so it can never clear a loop's own pause) leaves
/// whatever the row already says alone, the same tri-state convention as
/// <see cref="Exhausted"/> and <see cref="ExhaustedUntil"/> carries the value.
/// </param>
/// <param name="AgentDownUntil">When to check again, read only when <see cref="AgentDown"/> is true.</param>
/// <param name="AgentDownKind">
/// One of <see cref="RunnerAgentDownKinds"/>, read only when <see cref="AgentDown"/>
/// is true - anything else sent is stored as <see cref="RunnerAgentDownKinds.NotStarting"/>.
/// </param>
/// <param name="AgentDownLine">What the agent said, read only when <see cref="AgentDown"/> is true.</param>
/// <param name="Usage">
/// The account's usage windows, as this runner's own session last read them -
/// Hatch's own vocabulary, the same fields <c>UtilizationLimit</c> carries
/// minus the tone, which is the server's to decide. Absent or empty leaves
/// whatever the row already holds alone: a reading never becomes wrong, only
/// old, so a runner that has not yet seen a <c>rate_limit_event</c> - one that
/// has just restarted mid-night - sends nothing rather than blanking it.
/// </param>
/// <param name="UsageReadAt">
/// When this runner read <see cref="Usage"/>, its own word for it - stored as
/// reported, so an idle runner re-sending an hour-old reading on every poll
/// does not make it look new.
/// </param>
/// <param name="UsageSource">
/// Where <see cref="Usage"/> came from, in the sender's own words. It travels
/// with <see cref="UsageProbeOff"/>, the way <see cref="AgentDown"/> and its
/// three fields do: a beat that names a source is authoritative for both on
/// that beat, so <see cref="UsageProbeOff"/> null means the probe is not off
/// and a reason means it is. A beat with no source - an older CLI, or one with
/// nothing to say about it - leaves both stored values alone, whether or not it
/// carries a reading. A source with no reading is not stored: the source
/// describes a reading, so it rides with one.
/// </param>
/// <param name="UsageProbeOff">
/// Why this runner's usage probe is off, read only when <see cref="UsageSource"/>
/// is present. Null alongside a source says the probe works, which clears a
/// reason stored earlier.
/// </param>
/// <param name="Tags">
/// Ignored; a runner's tags are never taken off a beat, the old route or the
/// session route alike. A tag is a decision and a heartbeat is not the one to
/// make it - only <see cref="RunnerPatchRequest.Tags"/> moves them. Kept on
/// the wire so an older CLI still sending it is not refused for the sake of it.
/// </param>
/// <param name="Projects">
/// The project keys this runner is bound to (<c>--project</c>) - a fact about
/// the process, like <see cref="Remotes"/>: carried on every beat, overwritten
/// each time, never a seed-once field. None given clears it. Normalised
/// server-side (trimmed, upper-cased, de-duplicated); a key is not checked
/// against the projects here, since dispatch is where one is judged.
/// </param>
/// <param name="Standing">
/// Whether this runner was started inside one of the checkouts it is
/// serving - a fact about the process, on the terms <see cref="Mine"/>
/// already has: absent leaves the row alone, true or false sets or clears it.
/// </param>
/// <param name="Fresh">
/// True only on the first answered beat of a loop process that carried no
/// night state, i.e. one typed by hand or the first start under a supervisor:
/// the six bounds in this body are then the flags it was started with, and
/// they overwrite the row's. Absent (an older CLI, <c>hatch work</c>, a
/// supervisor restart) leaves the row's bounds alone.
/// </param>
/// <param name="Revision">
/// This runner's own build identity - the full sha it was built from, or
/// "dev" for an unstamped build. Absent (an older CLI) leaves whatever the
/// row already holds alone, the same tri-state convention as <see
/// cref="Where"/> and <see cref="Agent"/>: a fact about the running process,
/// not a bound the server would ever read back.
/// </param>
/// <param name="Sequence">This runner's own commit count at build time, read beside <see cref="Revision"/>.</param>
/// <param name="BuiltAt">When this runner's binary was written, read beside <see cref="Revision"/>.</param>
/// <param name="Runs">
/// The increments this runner's loop has run so far - a fact about the
/// process, written on every beat with none of the gating the five bounds have.
/// Absent leaves the row's value alone.
/// </param>
/// <param name="Spent">The priced spend of those increments, in dollars, on the terms <see cref="Runs"/> has.</param>
/// <param name="Host">The short name of the machine this runner is on, on the terms <see cref="Runs"/> has.</param>
/// <param name="RefusesDangerous">
/// Whether this runner refuses dangerous work - a fact about the process,
/// like <see cref="Remotes"/>: carried on every beat, overwritten each time,
/// never a seed-once field. Absent leaves the row alone.
/// </param>
/// <param name="ThrottledUntil">
/// This runner is over its own <c>--max-tokens-per-hour</c> and expects to be
/// under it at this instant; null otherwise. A fact the runner reports about
/// itself, never a person's to set.
/// </param>
/// <param name="MaxTokens">The cap on tokens for the whole run, read only on a fresh <c>loop</c> beat, with the other bounds.</param>
/// <param name="MaxTokensPerHour">The cap on tokens per hour, on the same terms as <see cref="MaxTokens"/>.</param>
/// <param name="TokensUsed">The tokens those increments have used so far, on the terms <see cref="Runs"/> has.</param>
/// <param name="TokensLastHour">The tokens used in the last hour, on the terms <see cref="Runs"/> has.</param>
/// <param name="Models">
/// The models this runner can run - a fact about the process, written on
/// every beat like <see cref="Remotes"/>, never seeded once and never a
/// <c>PATCH</c> field. Absent leaves the row's list alone; present is refused
/// whole, or kept whole, per <see cref="RunnerModels.Normalise"/>.
/// </param>
/// <param name="Has">
/// The dependencies this runner has - a fact about the process, written on
/// every beat like <see cref="Remotes"/>, never seeded once and never a
/// <c>PATCH</c> field. Absent leaves the row's list alone; present is refused
/// whole, or kept whole, per <see cref="DependencySet.Normalise"/>.
/// </param>
/// <param name="Os">
/// The operating system this process runs on - a fact about the process,
/// written on every beat, on the terms <see cref="Host"/> has: absent leaves
/// the session's value alone.
/// </param>
/// <param name="Arch">The CPU architecture this process runs on, on the same terms as <see cref="Os"/>.</param>
/// <param name="AgentVersion">The agent CLI's own version string, on the same terms as <see cref="Os"/>.</param>
/// <param name="Container">Whether this process is running inside a container, on the same terms as <see cref="Os"/>.</param>
/// <param name="Username">The OS username this process runs as, on the same terms as <see cref="Os"/>.</param>
/// <param name="ProcessStartedAt">When this process itself started, on the same terms as <see cref="Os"/>.</param>
/// <param name="Image">
/// The image reference this process was started from, read off the baked
/// <c>/etc/hatch/dependencies.json</c>'s container and <c>HATCH_IMAGE</c> - a
/// fact about the process, written when sent; a <see cref="Fresh"/> <c>loop</c>
/// beat writes it exactly as sent, null included, so a restart onto the
/// generic image does not keep a stale name.
/// </param>
/// <param name="AcceleratorMemoryBytes">
/// The accelerator memory this machine has, in bytes - a fact about the process,
/// written on every beat, on the terms <see cref="Os"/> has: absent leaves the
/// session's value alone. Null where the machine has none, or where the runner's
/// Ollama is hosted elsewhere and this machine's accelerator is not the one in use.
/// </param>
/// <param name="AcceleratorDeviceCount">How many accelerator devices this machine has, on the same terms as <see cref="AcceleratorMemoryBytes"/>.</param>
/// <param name="AcceleratorBackend">The accelerator's backend - <c>cuda</c>, <c>metal</c>, <c>rocm</c> or <c>none</c> - on the same terms as <see cref="AcceleratorMemoryBytes"/>.</param>
/// <param name="Pulling">
/// True while the loop is pulling a model, written on every loop beat; null
/// or false clears it. A <c>once</c> beat leaves it alone.
/// </param>
/// <param name="LauncherVersion">
/// The version of the launcher that started this loop, from the child's own
/// <c>HATCH_LAUNCHER_VERSION</c>. Absent for a loop with no launcher and for a
/// runner built before the field existed; a board built before it ignores it.
/// Absent leaves a stored value alone, except on a fresh <c>loop</c> beat, where
/// it clears it. The board compares it with its own build's launcher version;
/// the sender never says whether it is behind.
/// </param>
/// <param name="Rid">
/// The platform this build was published for - <c>win-x64</c>, <c>osx-arm64</c>,
/// <c>osx-x64</c> or <c>linux-x64</c> - on the terms <see cref="Os"/> has, except
/// that it is never stored: the board reads it on the beat that sent it, to
/// answer <see cref="RunnerBoardBuildDto.Download"/>, and keeps nothing.
/// <see cref="Os"/> is a shortened description and cannot name a build. Null for
/// a machine whose platform is not one of the four, and for an older runner.
/// </param>
/// <param name="Signing">
/// Whether this loop's commits are signed - one of <see cref="RunnerSigning.Words"/>,
/// the worst over the checkouts it serves. Written on every loop beat; a <c>once</c>
/// beat and an older runner send none. Absent leaves a stored value alone; a word the
/// board does not know is stored as no answer, and the beat is still accepted.
/// </param>
/// <param name="SigningWhy">
/// What git said, where <paramref name="Signing"/> is <c>fails</c> - the first line,
/// scrubbed of keys and cut to 200 characters. Read only with that word.
/// </param>
/// <param name="Forge">
/// Whether this loop can sign in to its forge - one of <see cref="RunnerForge.Words"/>.
/// Written on every loop beat that sends it; a <c>once</c> beat and an older runner send none.
/// Absent leaves a stored value alone; a word the board does not know is stored as no
/// answer, and the beat is still accepted.
/// </param>
/// <param name="ForgeWhy">
/// What the forge said, where <paramref name="Forge"/> is <c>fails</c> - the first line,
/// scrubbed of keys and cut to 200 characters. Read only with that word.
/// </param>
/// <param name="ForgeUntil">
/// Where <paramref name="Forge"/> is <c>limited</c>: when the forge lifts the limit.
/// A limit with no time, or one already past, is stored as no answer. Read only with that word.
/// </param>
/// <param name="Install">
/// The dependency id this beat checked - e.g. <c>dotnet</c>. Present with
/// <paramref name="InstallWhy"/> null or empty means this beat found the tool
/// present or just installed it; present with <paramref name="InstallWhy"/> set
/// means it still fails. Absent leaves a stored row alone.
/// </param>
/// <param name="InstallWhy">The tool's last line, where it still fails. Present only then.</param>
/// <param name="MergeIntervalSeconds">
/// The seconds the loop waits between looks at the merge trains, reported on
/// every loop beat. Absent (an older CLI, or any <c>once</c> beat) leaves the
/// stored value alone.
/// </param>
/// <param name="Conversations">
/// Whether this session can hold a conversation (HA-3601). Absent leaves a stored answer alone.
/// </param>
/// <param name="ConversationsWhy">Why it cannot, where <paramref name="Conversations"/> is false: one line of at most 200 characters.</param>
/// <param name="Takeovers">
/// Whether this session's loop can stand down for a takeover (HA-3605), whether or not it holds
/// conversations. Absent leaves a stored answer alone.
/// </param>
/// <param name="Passes">
/// Whether this session can take a pass of the board's part (HA-4005). Absent leaves a stored answer alone.
/// </param>
/// <param name="PassesWhy">Why it cannot, where <paramref name="Passes"/> is false: one line of at most 200 characters.</param>
public record RunnerHeartbeatRequest(
    string? Kind = null,
    string? Line = null,
    string? Under = null,
    int? MaxRuns = null,
    decimal? MaxSpend = null,
    DateTimeOffset? UntilAt = null,
    IReadOnlyList<string>? Remotes = null,
    bool? Clones = null,
    bool? Mine = null,
    bool? Standing = null,
    string? Where = null,
    string? Agent = null,
    bool? Exhausted = null,
    DateTimeOffset? ExhaustedUntil = null,
    bool? AgentDown = null,
    DateTimeOffset? AgentDownUntil = null,
    string? AgentDownKind = null,
    string? AgentDownLine = null,
    IReadOnlyList<RunnerUsageWindowDto>? Usage = null,
    DateTimeOffset? UsageReadAt = null,
    string? UsageSource = null,
    string? UsageProbeOff = null,
    IReadOnlyList<string>? Tags = null,
    bool? Fresh = null,
    string? Revision = null,
    int? Sequence = null,
    DateTimeOffset? BuiltAt = null,
    string? SourceRevision = null,
    int? SourceSequence = null,
    bool? Standby = null,
    IReadOnlyList<string>? Projects = null,
    int? Runs = null,
    decimal? Spent = null,
    string? Host = null,
    bool? RefusesDangerous = null,
    DateTimeOffset? ThrottledUntil = null,
    long? MaxTokens = null,
    long? MaxTokensPerHour = null,
    long? TokensUsed = null,
    long? TokensLastHour = null,
    IReadOnlyList<string>? Models = null,
    IReadOnlyList<string>? Has = null,
    string? Os = null,
    string? Arch = null,
    string? AgentVersion = null,
    bool? Container = null,
    string? Username = null,
    DateTimeOffset? ProcessStartedAt = null,
    string? Image = null,
    long? AcceleratorMemoryBytes = null,
    int? AcceleratorDeviceCount = null,
    string? AcceleratorBackend = null,
    bool? Pulling = null,
    int? LauncherVersion = null,
    string? Rid = null,
    string? Signing = null,
    string? SigningWhy = null,
    string? Forge = null,
    string? ForgeWhy = null,
    string? Install = null,
    string? InstallWhy = null,
    int? MergeIntervalSeconds = null,
    string? ExhaustedWindow = null,
    bool? Conversations = null,
    string? ConversationsWhy = null,
    bool? Takeovers = null,
    bool? Passes = null,
    string? PassesWhy = null,
    DateTimeOffset? ForgeUntil = null);

/// <summary>
/// One usage window off a runner's own session stream, or off its own CLI's
/// login between sessions - Hatch's own vocabulary, the same four fields
/// <c>UtilizationLimit</c> carries minus the tone, which the server decides
/// from the percentage alone.
/// </summary>
/// <param name="Window">
/// <c>session</c>, <c>weekly</c>, <c>weeklyModel</c> or <c>extra</c> - a
/// window Hatch has never seen is still kept as sent.
/// </param>
/// <param name="Label">What the runner's own console calls this window.</param>
/// <param name="Percent">0-100, clamped on the way in.</param>
/// <param name="ResetsAt">When this window resets, if the account said so.</param>
public record RunnerUsageWindowDto(
    string Window,
    string Label,
    int Percent,
    DateTimeOffset? ResetsAt = null);

/// <summary>
/// What the board would like this runner to do, answered to its own heartbeat
/// and read by nobody else.
/// </summary>
/// <remarks>
/// The loop folds all seven into its bounds before its next pick, so a person
/// editing a row changes what that loop does from the next ticket onward -
/// never in the middle of one. That is not a check anywhere: the heartbeat
/// happens at the top of a pass, which is the one moment no claim is held.
/// </remarks>
/// <param name="For">
/// The person this runner works for, resolved the same way a <c>--mine</c>
/// dispatch pass is: the calling key's owner, or the local person where the
/// wall is off. A key with no owner falls back to the key's own name, the same
/// fallback the claim's own "for &lt;name&gt;" already makes. Absent from a
/// Hatch too old to answer with it, which the console reads the same way as
/// a key belonging to nobody.
/// </param>
/// <param name="Drives">
/// The project keys this row is the elected driver for - <see cref="RunnerDto.Drives"/>,
/// answered back on the same heartbeat that asked.
/// </param>
/// <param name="Tags">
/// The row's tags as they stand, <see cref="RunnerDto.Tags"/> - never taken
/// off a beat, only a <c>PATCH</c> moves them, so a later beat reads back
/// what the board set rather than what it just said.
/// </param>
/// <param name="Order">
/// The order this heartbeat picked up and is clearing by answering it - null
/// where there was none, or where this beat was not a <c>loop</c> beat (see
/// <see cref="Hatch.Api.Modules.Hatch.RunnersController.Heartbeat"/>).
/// </param>
/// <param name="RefusedModels">
/// The calling key's own held list, <see cref="RunnerDto.RefusedModels"/> -
/// null for a Hatch too old to answer it, the same way <see cref="Tags"/>
/// tells "unanswered" from "empty"; a loop that sees null leaves its own
/// list alone rather than clearing it.
/// </param>
/// <param name="Hold">
/// <see cref="RunnerDto.Hold"/>, answered back on the same beat - null for a
/// Hatch too old to answer it, the same way <see cref="RefusedModels"/> tells
/// "unanswered" from "empty".
/// </param>
/// <param name="BoardBuild">
/// Present exactly when this beat sent a stamped <c>Revision</c> and
/// <c>Sequence</c>, the board is stamped, and the two revisions differ - null
/// otherwise, and null from a Hatch too old to answer it, which a runner reads
/// as nothing to do. A downloaded loop that finds itself behind asks its
/// launcher for this build at the top of its next pass, and one told something
/// else holds for ten minutes first; a loop with no launcher only reads it.
/// </param>
/// <param name="Part">
/// True where the calling key is the runner of the board's part; null for every
/// other caller and while the part is off. Never false.
/// </param>
public record RunnerInstructionDto(
    string State,
    string? Under,
    int? MaxRuns,
    decimal? MaxSpend,
    DateTimeOffset? UntilAt,
    string? For = null,
    IReadOnlyList<string>? Drives = null,
    IReadOnlyList<string>? Tags = null,
    RunnerOrderDto? Order = null,
    long? MaxTokens = null,
    long? MaxTokensPerHour = null,
    string? RunnerName = null,
    int? SessionId = null,
    IReadOnlyList<string>? RefusedModels = null,
    IReadOnlyList<string>? Hold = null,
    RunnerBoardBuildDto? BoardBuild = null,
    IReadOnlyList<TrainRestartToldDto>? Restarts = null,
    bool? Part = null);

/// <summary>
/// A restart of a project's merge train that a loop holding a checkout has not yet said it heard.
/// </summary>
/// <param name="Project">The project's key.</param>
/// <param name="Sequence">The restart's number; the loop sends it back to say it heard.</param>
public record TrainRestartToldDto(string Project, int Sequence);

/// <summary>
/// The board's own build, as a runner running a different one is told of it
/// on its heartbeat reply - the board's side of the comparison, and where to get it.
/// </summary>
/// <param name="Revision">The board's full git sha.</param>
/// <param name="Sequence">The board's commit count, beside <paramref name="Revision"/>.</param>
/// <param name="Compare">
/// Where the runner's build sits against the board's: one of
/// <see cref="RunnerBuildComparisons"/>. A string, not an enum, so a word an
/// older runner has never seen does not fail its parse. The board decides it;
/// the runner compares nothing.
/// </param>
/// <param name="Download">
/// The route, on this board, that serves the build for the platform the beat
/// named - what <c>GET /api/runner</c> lists as that platform's download. Null
/// for a beat that named no platform, one the board does not publish, or an
/// image that published nothing.
/// </param>
/// <param name="Sha256">The sha256 of the bytes <paramref name="Download"/> serves, null exactly when it is.</param>
public record RunnerBoardBuildDto(
    string Revision,
    int Sequence,
    string Compare,
    string? Download,
    string? Sha256);

/// <summary>The words <see cref="RunnerBoardBuildDto.Compare"/> takes, beside <see cref="RunnerStates"/>.</summary>
public static class RunnerBuildComparisons
{
    /// <summary>The runner's build is older than the board's.</summary>
    public const string Behind = "behind";

    /// <summary>The runner's build is newer than the board's.</summary>
    public const string Ahead = "ahead";

    /// <summary>Two different commits with the same count: two branches at one depth, not an ordering.</summary>
    public const string Diverged = "diverged";
}

/// <summary>
/// The operator's half: keep going, pause, stop after this one - and the bounds
/// that were flags on the command line.
/// </summary>
/// <remarks>
/// Every field is a string on the wire, and absent / <c>""</c> / a value are
/// leave alone / clear / set, which is the convention the two dates on
/// <see cref="IssuePatchRequest"/> already established. The numbers wear the
/// same clothes rather than inventing a second tri-state for themselves - a
/// nullable number can say "leave it" or "set it" but not "take the cap off".
/// </remarks>
/// <param name="State">One of <c>running</c>, <c>paused</c>, <c>stopping</c>. Not clearable - a runner is always in one of the three.</param>
/// <param name="UntilAt">An instant (<c>2026-09-12T17:00:00Z</c>), read by <c>IssueMoment</c> the way a ready date is.</param>
/// <param name="Tags">
/// Absent leaves the row's tags alone, an empty list clears the board, a
/// list sets it - <see cref="RunnerTags.Normalise"/>'s rule. Unlike the
/// heartbeat's own tags, this is the one write that reaches a row after its
/// first beat has seeded it.
/// </param>
/// <param name="StatusMode">
/// <see cref="RunnerStatusMode.All"/>, <c>Except</c> or <c>Only</c> - taken
/// together with <see cref="StatusIds"/>, never alone: one present with the
/// other absent is refused. <c>all</c> keeps the ids an empty list
/// regardless of what was sent.
/// </param>
/// <param name="StatusIds">The column ids <see cref="StatusMode"/> reads against, judged against the board's own columns.</param>
/// <param name="Preferred">
/// Whether the runner takes work before unmarked runners. Absent leaves it
/// alone; true or false sets it. Only a person may send it - a key is refused -
/// and only for a name with a key, since the flag lives on the key's config row.
/// </param>
public record RunnerPatchRequest(
    string? State = null,
    string? Under = null,
    string? MaxRuns = null,
    string? MaxSpend = null,
    string? UntilAt = null,
    IReadOnlyList<string>? Tags = null,
    string? MaxTokens = null,
    string? MaxTokensPerHour = null,
    string? StatusMode = null,
    IReadOnlyList<int>? StatusIds = null,
    bool? Preferred = null);

/// <summary>
/// The body of <c>PUT /runners/{name}/refused-models</c>. <paramref name="Models"/>
/// replaces the held list whole - absent (JSON null) is a refusal, since
/// clearing it is <c>[]</c> and not leaving the field out, unlike
/// <see cref="RunnerPatchRequest.Tags"/>'s tri-state.
/// </summary>
public record RunnerRefusedModelsWriteRequest(IReadOnlyList<string>? Models);

/// <summary>The body of <c>PUT /runners/{name}/conversations</c>. <paramref name="On"/> is required.</summary>
public record RunnerConversationsRequest(bool? On);

/// <summary>
/// Sets one session's state, by its id - <see cref="RunnerPatchRequest"/>'s
/// own <c>State</c>, narrowed to the one session a session control route
/// names rather than the whole key.
/// </summary>
/// <param name="State">One of <c>running</c>, <c>paused</c>, <c>stopping</c>. Not clearable - a session is always in one of the three.</param>
public record RunnerSessionPatchRequest(string? State = null);

/// <summary>
/// An agent's credential as this Hatch holds it, wrapped for the wire.
/// </summary>
/// <remarks>
/// <para>The one place in Hatch where a live secret is handed back out of the
/// API on purpose, and it exists for one caller: the container runner's
/// entrypoint, which has to authenticate an agent CLI it starts itself and has
/// nowhere else to read the credential from. Every other secret-valued setting
/// is redacted on read, and the route that answers this one refuses outright
/// wherever the wall is up - see docs/hatch.md, "API surface".</para>
///
/// <para>Wrapped rather than plain because it crosses a network. The wire is
/// <c>v1</c> on purpose and is not how Hatch stores anything: storage may change
/// its scheme, the wire may not, because every container image already built
/// reads it. That is a courtesy
/// and not a lock: the algorithm is a fixed XOR key both sides carry, which is
/// exactly what lets a container holding nothing but <c>git</c> and this
/// binary reverse it without a second round trip. A credential that has to be
/// safe in transit needs TLS, which is the operator's to put in front of Hatch.</para>
///
/// <para><c>credentials/{agent}</c> answers it for each supported agent, and
/// the older <c>claude-token</c> route answers the same record for Claude, so
/// a container built before the first still reads it.</para>
/// </remarks>
/// <param name="ProtectedToken">The credential on the <c>v1</c> wire: <c>v1:&lt;base64&gt;</c>, the credential XORed with a fixed key. Not how Hatch stores it.</param>
public record CredentialDto(string ProtectedToken);

/// <summary>
/// Who is at the browser, or what is calling in its place, as the nav strip
/// needs them.
/// </summary>
/// <param name="Kind">
/// <c>person</c> (a grant holds a person), <c>local</c> (the wall is off and
/// the machine's own person is speaking), <c>none</c> (the wall is off and
/// nobody local answered either), or <c>key</c> (an API key).
/// </param>
/// <param name="Name">What events written from this caller will say.</param>
/// <param name="Role">
/// <c>user</c> or <c>admin</c> for a person; for <c>key</c>, the key owner's
/// <c>PersonRole</c> lowercased, or null with no owner; null for every other
/// kind, which has no role to gate on.
/// </param>
/// <param name="Configured">
/// Whether anybody actually said so. False means the name is the built-in
/// default and the strip explains what to set - which is the one thing an
/// operator who has just started Hatch for the first time needs told, and the
/// one thing no amount of correct behaviour would tell them. Always true for a
/// person, who is named because they enrolled.
/// </param>
/// <param name="CanSignOut">Whether there is a grant to end. False for local.</param>
/// <param name="CanSignIn">
/// Whether an authority is configured to sign in with. False for a person,
/// who already holds a grant and so has nothing to sign in to.
/// </param>
/// <param name="Owner">The key's owner's name, for <c>key</c> with an owner. Null for every other kind.</param>
/// <param name="Scope">
/// Which projects the caller reaches - a key reads its owner's. Null only on
/// the 204 and from a server that predates it, which a client reads as
/// "carry on as before".
/// </param>
/// <param name="Home">
/// The caller's chosen home screen, <c>board</c> or <c>ambitions</c> - a key
/// reads its owner's. <c>board</c> when there is no row. Absent from a server
/// that predates it, which a client reads as <c>board</c>.
/// </param>
/// <param name="Clock">
/// Whether the caller's Peck clock is on - a key reads its owner's. True when
/// there is no row. Absent from a server that predates it, which a client
/// reads as on.
/// </param>
/// <param name="AwayUntil">
/// When the caller is away until - a key reads its owner's. Null when they are
/// not away, and once the time has passed.
/// </param>
public record MeDto(
    string Kind, string Name, string? Role, bool Configured, bool CanSignOut, bool CanSignIn,
    string? Owner = null, MeScopeDto? Scope = null, string Home = "board", bool Clock = true,
    DateTimeOffset? AwayUntil = null);

/// <summary>The body of <c>PUT /api/me/away</c>.</summary>
/// <param name="Until">
/// The instant the caller is away until: after now, and no more than
/// <see cref="PersonAway.MaxDays"/> days ahead. Anything else, or nothing, is a 400.
/// </param>
public record PutAwayRequest(DateTimeOffset? Until);

/// <summary>The bounds of an away time, shared by the API and the web.</summary>
public static class PersonAway
{
    /// <summary>The furthest ahead a person may say they are away until, in days.</summary>
    public const int MaxDays = 60;
}

/// <summary>The body of <c>PUT /api/me/clock</c>.</summary>
/// <param name="On">
/// <c>true</c> or <c>false</c>. Anything else, or nothing, is a 400.
/// </param>
public record PutClockRequest(bool? On);

/// <summary>One work session, as the <c>/api/me/work-sessions</c> routes answer it.</summary>
/// <param name="Id">The session's id.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="EndedAt">When it ended; null while it is running.</param>
/// <param name="Purpose">What it was for, in a few words; null where nobody has said.</param>
/// <param name="Entries">What was written during it, oldest first; empty for a new session.</param>
/// <param name="Seconds">Its exact length in whole seconds, rounded down; null while it is running.</param>
/// <param name="Hours">
/// Its length in hours at the person's rounding step, to two places; null while it is running. A
/// total is the sum of these.
/// </param>
/// <param name="Tickets">
/// The board issues the session's purpose or notes name, once each, in order of first
/// appearance.
/// </param>
/// <param name="Focus">
/// How much of the session the person spent in Focus (HA-3254), and on which todos; null where
/// none of it was. Adds nothing to <see cref="Seconds"/> or <see cref="Hours"/> - Focus and a
/// session are counted apart, so the same minute is never counted twice.
/// </param>
public record WorkSessionDto(
    Guid Id, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string? Purpose, IReadOnlyList<WorkSessionEntryDto> Entries,
    long? Seconds, decimal? Hours, IReadOnlyList<WorkSessionTicketDto> Tickets, WorkSessionFocusDto? Focus = null);

/// <summary>What <c>GET /api/me/work-sessions</c> answers.</summary>
/// <param name="Sessions">The sessions that started in the days asked for, newest first; a running one is first.</param>
/// <param name="Rounding">The step in force: <c>none</c>, <c>quarter</c> or <c>half</c>, even for an empty list.</param>
public record WorkSessionsDto(IReadOnlyList<WorkSessionDto> Sessions, string Rounding);

/// <summary>The body of <c>PUT /api/me/work-sessions/rounding</c>.</summary>
/// <param name="Step"><c>none</c>, <c>quarter</c> or <c>half</c>, lower case. Anything else, or nothing, is a 400.</param>
public record PutWorkRoundingRequest(string? Step);

/// <summary>What <c>PUT /api/me/work-sessions/rounding</c> answers.</summary>
/// <param name="Step">The step now in force.</param>
public record WorkRoundingDto(string Step);

/// <summary>One line in a work session's log.</summary>
/// <param name="Id">The entry's id; for a note, the one the device made.</param>
/// <param name="Kind">What it is: <c>note</c>, <c>todo_made</c> or <c>todo_done</c>.</param>
/// <param name="At">When it happened.</param>
/// <param name="Text">What was written; null for a kind with no text, which a todo line is.</param>
/// <param name="Todo">The todo a todo line is about, as it stands now. Null on a note, and on a todo line whose todo the caller can no longer see.</param>
public record WorkSessionEntryDto(Guid Id, string Kind, DateTimeOffset At, string? Text, WorkSessionTodoDto? Todo = null);

/// <summary>The todo a work-session line is about, read as it stands now.</summary>
/// <param name="Key">The todo's key, such as <c>TODO-12</c>.</param>
/// <param name="Title">Its title now, so a rename shows.</param>
/// <param name="ListKey">The key of the list it is in now.</param>
/// <param name="ListName">The name of that list.</param>
public record WorkSessionTodoDto(string Key, string Title, string ListKey, string ListName);

/// <summary>
/// How much of a session the person spent in Focus (HA-3254): the seconds in all, and the
/// seconds for each todo it was on, the most time first.
/// </summary>
/// <param name="Seconds">The Focus seconds that fall inside the session, in all.</param>
/// <param name="Todos">
/// The todos Focus time falls on, most seconds first; ties by the todo's key, with the
/// "can no longer see" row, if there is one, last of a tie.
/// </param>
public record WorkSessionFocusDto(long Seconds, IReadOnlyList<WorkSessionFocusTodoDto> Todos);

/// <summary>One todo's share of a session's Focus time, or the share of every todo the caller can no longer see.</summary>
/// <param name="Seconds">The Focus seconds spent on this todo (or, on the hidden row, on every todo the caller can no longer see) that fall inside the session.</param>
/// <param name="Todo">The todo, as it stands now; null for the one row holding every todo the caller can no longer see.</param>
public record WorkSessionFocusTodoDto(long Seconds, WorkSessionTodoDto? Todo);

/// <summary>
/// One board issue a work session's purpose or a note names, read as it stands now. A ticket the
/// caller may not see has an empty <see cref="Key"/>, <see cref="Title"/>, <see cref="Type"/> and
/// <see cref="Column"/>, and <see cref="Landed"/> false.
/// </summary>
/// <param name="Key">The ticket's key, such as <c>HA-12</c>; empty where the caller may not see it.</param>
/// <param name="Title">Its title now, so a rename shows; empty where hidden.</param>
/// <param name="Type">Its issue type, such as <c>story</c> or <c>task</c>; empty where hidden.</param>
/// <param name="Column">The name of the column it stands in now; empty where hidden.</param>
/// <param name="Landed">Whether its column is terminal or deferred; false where hidden.</param>
public record WorkSessionTicketDto(string Key, string Title, string Type, string Column, bool Landed);

/// <summary>One board ticket a month's work sessions named, read as it stands now.</summary>
/// <param name="Key">The ticket's key, such as <c>HA-12</c>.</param>
/// <param name="Title">Its title now, so a rename shows.</param>
/// <param name="Type">Its issue type, such as <c>story</c> or <c>task</c>.</param>
/// <param name="Column">The name of the column it stands in now.</param>
/// <param name="Landed">Whether its column is terminal or deferred.</param>
/// <param name="Days">The distinct days, <c>YYYY-MM-DD</c>, oldest first, of the sessions that named it; a session's day is the day it started.</param>
public record WorkSessionMonthTicketDto(string Key, string Title, string Type, string Column, bool Landed, IReadOnlyList<string> Days);

/// <summary>What <c>GET /api/me/work-sessions/tickets</c> answers.</summary>
/// <param name="Month">The month asked for, <c>YYYY-MM</c>.</param>
/// <param name="Tickets">Each ticket the month's sessions named, once, in the order first named, running session included.</param>
/// <param name="Hidden">How many distinct tickets named that month the caller may not see; none of them is named here.</param>
public record WorkSessionMonthTicketsDto(string Month, IReadOnlyList<WorkSessionMonthTicketDto> Tickets, int Hidden);

/// <summary>The body of <c>POST /api/me/work-sessions/{id}/entries</c>.</summary>
/// <param name="Id">A GUID the device made; it becomes the note's id. Missing or all zeros is a 400.</param>
/// <param name="Text">The note. Trimmed; blank or over 100,000 characters is a 400.</param>
/// <param name="At">When it was written, from the session's start to its end (or now); now when absent, or the end of an ended session.</param>
public record AddWorkSessionEntryRequest(Guid? Id, string? Text, DateTimeOffset? At);

/// <summary>What the work-session entry routes answer.</summary>
/// <param name="Entry">The note, as written now or as written before.</param>
public record WorkSessionEntryAnswerDto(WorkSessionEntryDto Entry);

/// <summary>What <c>GET /api/me/work-sessions/running</c> answers.</summary>
/// <param name="Session">The running session, or null when the person is not clocked in.</param>
public record RunningWorkSessionDto(WorkSessionDto? Session);

/// <summary>What the clock routes answer: the session they left or found.</summary>
/// <param name="Session">The session.</param>
public record WorkSessionAnswerDto(WorkSessionDto Session);

/// <summary>The body of <c>POST /api/me/work-sessions/clock-in</c>.</summary>
/// <param name="StartedAt">When the session started; now when absent.</param>
public record ClockInRequest(DateTimeOffset? StartedAt);

/// <summary>One note of <see cref="AddWorkSessionRequest"/>.</summary>
/// <param name="Text">The note. Trimmed; blank or over 100,000 characters is a 400.</param>
/// <param name="At">When it was written, from the session's start to its end; the session's end when absent.</param>
public record AddWorkSessionNote(string? Text, DateTimeOffset? At);

/// <summary>The body of <c>POST /api/me/work-sessions</c>: a whole session added after the fact.</summary>
/// <param name="Id">A GUID the device made; it becomes the session's id. Missing or all zeros is a 400. Sent again on the caller's own session it answers that session and writes nothing.</param>
/// <param name="StartedAt">When it started. Required.</param>
/// <param name="EndedAt">When it ended: not before it started, not in the future, at most 24 hours on. Required; a session with no end is made by clocking in.</param>
/// <param name="Purpose">What it was for; at most 300 characters. Optional.</param>
/// <param name="Notes">Up to 200 notes, written in the same save.</param>
/// <param name="OffsetMinutes">Minutes east of UTC, so a refusal words the other session's times in the person's own clock. Default 0, which words them in UTC.</param>
public record AddWorkSessionRequest(
    Guid? Id, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? Purpose,
    IReadOnlyList<AddWorkSessionNote>? Notes, int OffsetMinutes = 0);

/// <summary>The body of <c>POST /api/me/work-sessions/clock-out</c>.</summary>
/// <param name="EndedAt">When the session ended; now when absent.</param>
public record ClockOutRequest(DateTimeOffset? EndedAt);

/// <summary>The body of <c>PATCH /api/me/work-sessions/{id}</c>.</summary>
/// <remarks>
/// Not positional, because <see cref="EndedAt"/> has to say whether the body named it:
/// an absent <c>startedAt</c> or <c>purpose</c> and an explicit null both mean "leave it", but
/// <c>"endedAt": null</c> is a request to start the session again, which is refused.
/// </remarks>
public record WorkSessionPatchRequest
{
    private DateTimeOffset? endedAt;

    /// <summary>The new start, or absent (or null) to leave it.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>The new end, or absent to leave it. On a running session it ends it.</summary>
    public DateTimeOffset? EndedAt
    {
        get => endedAt;
        init
        {
            endedAt = value;
            EndedAtGiven = true;
        }
    }

    /// <summary>True where the body named <c>endedAt</c>, even as null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EndedAtGiven { get; private init; }

    /// <summary>What the session was for. Line breaks become spaces; blank clears it; at most 300 characters. Absent (or null) leaves it.</summary>
    public string? Purpose { get; init; }
}

/// <summary>The body of <c>PATCH /api/me/work-sessions/{id}/entries/{entryId}</c>.</summary>
/// <param name="Text">The new text of a note. Trimmed; blank or over 100,000 characters is a 400. Absent leaves it.</param>
/// <param name="At">The new time, from the session's start to its end (or now). Absent leaves it.</param>
public record WorkSessionEntryPatchRequest(string? Text, DateTimeOffset? At);

/// <summary>The body of <c>PUT /api/me/home</c>.</summary>
/// <param name="Home">
/// <c>board</c> or <c>ambitions</c>. Anything else, or nothing, is a 400.
/// </param>
public record PutHomeRequest(string? Home);

/// <summary>One saved view of the Steer list.</summary>
/// <param name="Id">The view's own id.</param>
/// <param name="Name">What the person calls it.</param>
/// <param name="Query">
/// The narrowing and order it holds, as the query string of <c>GET /api/readiness/areas</c> with no leading <c>?</c>,
/// normalised. Empty narrows nothing and keeps the default order.
/// </param>
public record ReadinessViewDto(Guid Id, string Name, string Query);

/// <summary>What every route under <c>/api/me/readiness-views</c> answers: the caller's own views.</summary>
/// <param name="Views">In the order they were saved.</param>
/// <param name="Opens">The view the list opens with, <c>saved:&lt;id&gt;</c> or <c>built:&lt;slug&gt;</c>, or null for none.</param>
public record ReadinessViewListDto(IReadOnlyList<ReadinessViewDto> Views, string? Opens);

/// <summary>The body of <c>POST /api/me/readiness-views</c>.</summary>
/// <param name="Name">Trimmed, 1 to 60 characters, unique for the person in any case.</param>
/// <param name="Query">The list's own query string. Absent or empty narrows nothing.</param>
public record PostReadinessViewRequest(string? Name, string? Query);

/// <summary>The body of <c>PATCH /api/me/readiness-views/{id}</c>. It names one of the two or both.</summary>
/// <param name="Name">The new name. Absent (or null) leaves it.</param>
/// <param name="Query">The new query string. Absent (or null) leaves it; empty clears it.</param>
public record PatchReadinessViewRequest(string? Name, string? Query);

/// <summary>The body of <c>PUT /api/me/readiness-views/opens</c>.</summary>
/// <param name="Open"><c>saved:&lt;id&gt;</c>, <c>built:&lt;slug&gt;</c>, or null for none.</param>
public record PutReadinessViewOpensRequest(string? Open);

/// <summary>
/// The caller's own scope, as <c>GET /api/me</c> reports it.
/// </summary>
/// <param name="Mode">
/// <c>all</c> (unbounded), <c>none</c> (bounded, and no project left in it) or
/// <c>some</c>. Read from what the caller can actually see, not the stored row,
/// so a <c>some</c> whose projects are all gone reads <c>none</c>.
/// </param>
/// <param name="ProjectIds">
/// The ids, ascending, for <c>some</c>. Empty for <c>all</c> and <c>none</c>:
/// <c>all</c> does not list every project - <c>GET /api/projects</c> does.
/// </param>
public record MeScopeDto(string Mode, IReadOnlyList<int> ProjectIds);

/// <summary>
/// One row of the goose's record: a run of sweeps that all reached the same
/// conclusions. <c>GET /api/goose/runs</c> lists these without the per-check
/// detail; <see cref="GooseRunDetailDto"/> carries it.
/// </summary>
/// <param name="Id">The run's id.</param>
/// <param name="FirstRanAt">When the first sweep of the run started.</param>
/// <param name="LastRanAt">When the latest sweep folded into the run started.</param>
/// <param name="Sweeps">How many sweeps the run holds.</param>
/// <param name="LongestMs">The longest any of them took, in milliseconds.</param>
/// <param name="Checks">How many checks the run's entries hold, so a list can say it without a call per run.</param>
/// <param name="ChecksFailed">How many of those threw.</param>
public record GooseRunDto(
    long Id, DateTimeOffset FirstRanAt, DateTimeOffset LastRanAt, int Sweeps, long LongestMs,
    int Checks = 0, int ChecksFailed = 0);

/// <summary>
/// One run with what each check looked at and concluded, in the order the
/// checks ran. The entries are the latest sweep's: sweeps folded into a run
/// differ only in what was looked at, never in what was concluded.
/// </summary>
public record GooseRunDetailDto(
    long Id, DateTimeOffset FirstRanAt, DateTimeOffset LastRanAt, int Sweeps, long LongestMs,
    IReadOnlyList<GooseEntryDto> Entries);

/// <summary>
/// What one check did in a sweep. <paramref name="Looked"/> and
/// <paramref name="Concluded"/> are free-form text; <paramref name="Failed"/>
/// means the check threw, and <paramref name="Error"/> is what it said.
/// </summary>
public record GooseEntryDto(string Check, string Looked, string Concluded, bool Failed, string? Error);

/// <summary>One label and value a check reported about a <see cref="GooseFindingDto"/>, in the order the check gave them.</summary>
public record GooseFindingEvidenceDto(string Label, string Value);

/// <summary>
/// One row of <c>GET /api/goose/findings</c>: a condition a check watched
/// stand longer than its own bound - see HA-2496.
/// </summary>
/// <param name="Id">The finding's id.</param>
/// <param name="Check">The check's own name, e.g. <c>train-ready</c>.</param>
/// <param name="Subject">What the condition is about - a project's key, for <c>train-ready</c>.</param>
/// <param name="ProjectKey">The project the finding names, or null where the check names none.</param>
/// <param name="Sentence">A sentence a person can act on.</param>
/// <param name="Evidence">What the check saw, in the order it gave it.</param>
/// <param name="BeganAt">When the condition began - never changes once the finding opens.</param>
/// <param name="OpenedAt">When the condition had stood long enough that this row was written.</param>
/// <param name="ClosedAt">When a sweep stopped seeing the condition, or null while it is still open.</param>
/// <param name="BugIssueKey">The bug filed from this finding, or null until one is.</param>
public record GooseFindingDto(
    long Id, string Check, string Subject, string? ProjectKey, string Sentence,
    IReadOnlyList<GooseFindingEvidenceDto> Evidence,
    DateTimeOffset BeganAt, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, string? BugIssueKey);

/// <summary>
/// One row of <c>GET /api/goose/actions</c>: something the board did by itself
/// that a person may want to look at - a pause it set on a runner, or a
/// question it asked about a ticket. See HA-3444.
/// </summary>
/// <param name="Kind"><c>pause</c> or <c>question</c>.</param>
/// <param name="At">When the pause began, or when the question was asked.</param>
/// <param name="State"><c>standing</c> or <c>ended</c> for a pause; <c>open</c>, <c>answered</c> or <c>settled</c> (the board settled it and nobody answered) for a question.</param>
/// <param name="Line">One line saying what it is: the pause's reason, or the question's first line.</param>
/// <param name="Runner">The runner a pause is on, or null for a question.</param>
/// <param name="Where">The checkout a pause is at, or null for a question.</param>
/// <param name="EndedAt">When an ended pause was last seen standing, or null.</param>
/// <param name="IssueKey">The ticket a question is about, or null for a pause.</param>
/// <param name="IssueTitle">That ticket's title, or null for a pause.</param>
/// <param name="Runners">The runners a question quotes, or null for a pause.</param>
/// <param name="Answer">The latest answer to a question, or what the board settled it on where <c>settled</c>, or null while it is open.</param>
/// <param name="AnsweredBy">Who gave that answer, or the board where <c>settled</c>, or null while it is open.</param>
public record GooseActionDto(
    string Kind, DateTimeOffset At, string State, string Line, string? Runner, string? Where, DateTimeOffset? EndedAt,
    string? IssueKey, string? IssueTitle, IReadOnlyList<string>? Runners, string? Answer, string? AnsweredBy);

// ---- Conversations (HA-3601) ----

/// <summary>Starts a conversation on a runner the caller owns.</summary>
/// <param name="Runner">The runner's name, as the Runners page spells it.</param>
public record ConversationStartRequest(string? Runner = null);

/// <summary>A conversation that was just started.</summary>
public record ConversationStartedDto(Guid Id);

/// <summary>What a person sends: one message, which becomes a turn.</summary>
/// <param name="Text">What the person typed.</param>
/// <param name="Subject">The key of the issue the person has in view. Used only on a conversation's first message: it is added to what the runner is handed, never to the transcript.</param>
public record ConversationMessageRequest(string? Text = null, string? Subject = null);

/// <summary>One line of a transcript. <paramref name="Id"/> is the cursor a reader passes as <c>after</c>.</summary>
/// <param name="Kind">
/// <c>user</c>, <c>activity</c>, <c>text</c>, <c>error</c>, <c>stopped</c>, <c>cut</c>, <c>offer</c>,
/// <c>takeover</c> or <c>returned</c>.
/// </param>
/// <param name="TurnId">The turn the line belongs to; empty on a <c>takeover</c> or <c>returned</c> line.</param>
public record ConversationEventDto(long Id, Guid TurnId, string Kind, string Body, DateTimeOffset At);

/// <summary>
/// One change a turn made to the board, read from the board's own record of it, never from what the agent said.
/// </summary>
/// <param name="TurnId">The turn that was open when it happened; null where none was.</param>
/// <param name="Verb"><c>Filed</c>, <c>Commented on</c>, <c>Asked a question on</c>, <c>Wrote the Specification of</c> or <c>Moved</c>.</param>
/// <param name="IssueKey">The ticket's key, as the board spells it.</param>
/// <param name="Type">The ticket's type, as it is today.</param>
/// <param name="Title">The ticket's title, as it is today.</param>
public record ConversationReceiptDto(long Id, Guid? TurnId, string Verb, string IssueKey, string Type, string Title, DateTimeOffset At);

/// <summary>A conversation, and its transcript where the read asks for it.</summary>
/// <param name="State"><c>idle</c> with no turn open, <c>queued</c> while a turn waits for a runner, <c>running</c> while a runner has it.</param>
/// <param name="StopRequested">A person asked the open turn to stop and the runner has not yet ended it.</param>
/// <param name="Tokens">Tokens spent over every ended turn.</param>
/// <param name="Cost">What every ended turn cost.</param>
/// <param name="Events">The transcript, oldest first. Null on the list.</param>
/// <param name="Title">What the person calls it; the first message's start until they rename it. Empty before a first message.</param>
/// <param name="RunnerState"><c>idle</c> where a live session of the runner can take a turn, <c>working</c> where every one is busy on a ticket, <c>off</c> where none offers conversations.</param>
/// <param name="RunnerClaimKey">The ticket a working runner is on; null otherwise.</param>
/// <param name="Machine">The machine the conversation lives on; null until a turn is taken.</param>
/// <param name="Agent">The agent a live session of the runner runs; null where unknown.</param>
/// <param name="Unseen">A turn has finished since the person last looked.</param>
/// <param name="RunnerFacts">The runner as this conversation sees it; null where no key answers to it.</param>
/// <param name="CutOff">A runner took the open turn and has gone: no answer is coming.</param>
/// <param name="Takeover">This conversation's open takeover of the runner's machine; null where it has none.</param>
/// <param name="HostClaimKey">
/// The ticket longest held on the machine a takeover would take from its loop; null where it holds none.
/// </param>
/// <param name="HostClaimedAt">When that ticket was claimed.</param>
public record ConversationDto(
    Guid Id,
    string Runner,
    string State,
    bool StopRequested,
    long Tokens,
    decimal Cost,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ConversationEventDto>? Events = null,
    string Title = "",
    string RunnerState = "off",
    string? RunnerClaimKey = null,
    string? Machine = null,
    string? Agent = null,
    bool Unseen = false,
    ConversationRunnerDto? RunnerFacts = null,
    bool CutOff = false,
    ConversationTakeoverDto? Takeover = null,
    string? HostClaimKey = null,
    DateTimeOffset? HostClaimedAt = null);

/// <summary>A conversation's open takeover of its runner's machine.</summary>
/// <param name="State">
/// <c>asked</c> while a loop there has yet to stand down, <c>held</c> once every one has,
/// <c>returning</c> while it is being given back.
/// </param>
/// <param name="When"><c>after</c> the ticket the loop holds, or <c>now</c>.</param>
/// <param name="HeldAt">When every loop had stood down; null before that.</param>
public record ConversationTakeoverDto(string State, string When, DateTimeOffset AskedAt, DateTimeOffset? HeldAt);

/// <summary>Asks to take over the machine a conversation runs on.</summary>
/// <param name="When"><c>after</c> the ticket the loop holds, or <c>now</c>.</param>
public record ConversationTakeoverRequest(string? When = null);

/// <summary>A takeover as the loop it stands down reads it.</summary>
/// <param name="State"><c>asked</c>, <c>held</c> or <c>returning</c>.</param>
/// <param name="When"><c>after</c> or <c>now</c>.</param>
public record RunnerTakeoverDto(Guid Id, Guid ConversationId, string State, string When);

/// <summary>A loop saying it has stood down.</summary>
/// <param name="Where">The machine and checkout it runs from.</param>
public record ConversationTakeoverStandingRequest(string? Where = null);

/// <summary>A loop saying it has gone back to its own work.</summary>
/// <param name="Where">The machine and checkout it runs from.</param>
/// <param name="Report">What it left and where, for the transcript.</param>
public record ConversationTakeoverReturnedRequest(string? Where = null, string? Report = null);

/// <summary>A new name for a conversation.</summary>
public record ConversationRenameRequest(string? Title = null);

/// <summary>How many of the caller's conversations have an answer they have not seen.</summary>
public record ConversationUnseenDto(int Count, IReadOnlyList<string>? Holding = null);

/// <summary>A runner the caller can start a conversation on.</summary>
/// <param name="State"><c>idle</c>, <c>working</c> or <c>off</c>.</param>
/// <param name="Where">The machine of a live session; null where none is live.</param>
/// <param name="Agent">The agent that session runs.</param>
/// <param name="ClaimKey">The ticket a working runner is on.</param>
/// <param name="Why">Why a runner that is off does not offer conversations.</param>
/// <param name="LastSeenAt">When a loop of the runner was last heard from, at the conversation's machine where it has one.</param>
/// <param name="Live">A session is answering.</param>
/// <param name="Paused">Every session offering conversations is paused.</param>
/// <param name="ExhaustedUntil">The earliest time usage is back, where every offering session is out of it; else null.</param>
/// <param name="AgentDownKind"><c>signed-out</c> or <c>not-starting</c>, where every offering session's agent is down; else null.</param>
/// <param name="Revoked">The runner's key is revoked.</param>
public record ConversationRunnerDto(
    string Name, string State, string? Where, string? Agent, string? ClaimKey, string? Why,
    DateTimeOffset? LastSeenAt = null, bool Live = false, bool Paused = false,
    DateTimeOffset? ExhaustedUntil = null, string? AgentDownKind = null, bool Revoked = false);

/// <summary>The turn a runner was handed.</summary>
/// <param name="AgentSessionId">The agent's own session id from an earlier turn, to resume; null on the first.</param>
/// <param name="Writes">This conversation holds the runner's machine, so the turn may change the checkout.</param>
public record ConversationTurnDto(Guid TurnId, Guid ConversationId, string Prompt, string? AgentSessionId, bool Writes = false);

/// <summary>One piece of an answer.</summary>
/// <param name="Kind"><c>activity</c>, <c>text</c> or <c>error</c>.</param>
public record ConversationPieceDto(string? Kind = null, string? Body = null);

/// <summary>A runner posting what the agent has done so far.</summary>
/// <param name="AgentSessionId">The agent's session id, kept where the conversation has none yet.</param>
public record ConversationPiecesRequest(string? AgentSessionId = null, IReadOnlyList<ConversationPieceDto>? Pieces = null);

/// <summary>What a runner is told after each post.</summary>
/// <param name="Stop">A person asked this turn to stop; end it with outcome <c>stopped</c>.</param>
public record ConversationPiecesResponse(bool Stop);

/// <summary>A runner ending its turn.</summary>
/// <param name="Outcome"><c>done</c>, <c>failed</c> or <c>stopped</c>.</param>
/// <param name="Tokens">Tokens this turn spent.</param>
/// <param name="Cost">What this turn cost.</param>
/// <param name="AgentSessionId">The agent's session id, kept where the conversation has none yet.</param>
/// <param name="Error">One line to put in the transcript, if the turn went wrong.</param>
public record ConversationEndRequest(
    string? Outcome = null, long Tokens = 0, decimal Cost = 0, string? AgentSessionId = null, string? Error = null);

// ---- The board's part ----

/// <summary>The board's part and how it is set. No row reads as the defaults, off.</summary>
/// <param name="Name">The part's name; today only <c>board</c>.</param>
/// <param name="Runner">The name of the runner's key that works it, or null when it is off.</param>
/// <param name="GlanceModel">The model for the cheap look.</param>
/// <param name="LookModel">The model for the closer look.</param>
/// <param name="GapMinutes">The least time between two passes, in minutes.</param>
/// <param name="PassesPerDay">The most passes in a day.</param>
/// <param name="AskedAt">When a person asked for a look that no pass has taken yet, or null.</param>
/// <param name="AskedBy">Who asked.</param>
/// <param name="LastPass">The newest pass that has ended, or null.</param>
/// <param name="OpenPass">The pass that has not ended, or null.</param>
/// <param name="LastLookAt">When the part last looked at the board, whether or not it made a pass; null before the first.</param>
/// <param name="RunnerTakes">Whether the part's runner takes passes; null while the part is off.</param>
/// <param name="State">Whether the part is on and whether it has stopped - see <see cref="PartStateDto"/>. Defaults to null so an older client still reads.</param>
public record PartDto(
    string Name, string? Runner, string? GlanceModel, string? LookModel, int GapMinutes, int PassesPerDay,
    DateTimeOffset? AskedAt, string? AskedBy,
    PartPassRowDto? LastPass = null, PartPassRowDto? OpenPass = null, DateTimeOffset? LastLookAt = null,
    PartStateDto? State = null,
    PartRunnerDto? RunnerTakes = null);

/// <summary>Whether the part's runner takes passes, read from its live sessions.</summary>
/// <param name="State">
/// <c>takes</c> where a live session can, <c>cannot</c> where none can and one says why,
/// <c>too-old</c> where its live sessions never said, or <c>away</c> where it has none.
/// </param>
/// <param name="Why">Why it cannot, set only for <c>cannot</c>.</param>
public record PartRunnerDto(string State, string? Why = null);

/// <summary>
/// The board's judgement of its part, made in one place: on, or stopped, and why.
/// A part that is off is not stopped.
/// </summary>
/// <param name="On">Whether a runner is named. False for no part row, or no runner.</param>
/// <param name="Stopped">Whether the part is on and has stopped: its runner is gone, its job has stopped looking, or no runner finishes the passes made.</param>
/// <param name="Why">A sentence saying why it has stopped, or null when it has not.</param>
/// <param name="LastLookAt">When the part last looked at the board, whether or not it made a pass; null before the first.</param>
/// <param name="LastPassAt">When the newest pass was made; null before the first.</param>
public record PartStateDto(bool On, bool Stopped, string? Why, DateTimeOffset? LastLookAt, DateTimeOffset? LastPassAt);

/// <summary>A full replace of the part's settings. A null number is its default; a null runner is off.</summary>
/// <param name="Runner">The name of a live key, or null.</param>
/// <param name="GlanceModel">Needed with <paramref name="LookModel"/> whenever there is a runner.</param>
/// <param name="LookModel">Needed with <paramref name="GlanceModel"/> whenever there is a runner.</param>
/// <param name="GapMinutes">1 to 1440, or null for 15.</param>
/// <param name="PassesPerDay">1 to 1000, or null for 48.</param>
public record PartWriteRequest(
    string? Runner = null, string? GlanceModel = null, string? LookModel = null, int? GapMinutes = null, int? PassesPerDay = null);

/// <summary>One thing the part is watching.</summary>
/// <param name="Id">The thread's id.</param>
/// <param name="Ticket">The ticket's key, or null when it is a free-standing thing.</param>
/// <param name="Thing">The thing, or null when it is a ticket.</param>
/// <param name="Watching">What the part is watching.</param>
/// <param name="Expects">What it expects to happen.</param>
/// <param name="LookAt">When it will look again.</param>
/// <param name="CorrectedBy">The person who last changed what it says, or null.</param>
/// <param name="CorrectedAt">When they did.</param>
/// <param name="ClosedAt">When the part closed it, or null while it is open.</param>
public record PartThreadDto(
    long Id, string? Ticket, string? Thing, string Watching, string Expects, DateTimeOffset LookAt,
    string? CorrectedBy, DateTimeOffset? CorrectedAt, DateTimeOffset? ClosedAt);

/// <summary>A person's correction to a thread. A field left out is left as it is.</summary>
public record PartThreadPatchRequest(string? Watching = null, string? Expects = null, DateTimeOffset? LookAt = null);

/// <summary>One reason a pass was made.</summary>
/// <param name="Kind"><c>change</c>, <c>time</c> or <c>person</c>.</param>
/// <param name="Sentence">What woke it, in a few words.</param>
public record PartWakeDto(string Kind, string Sentence);

/// <summary>One pass, without its texts.</summary>
/// <param name="Id">The pass's id.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="WokeBy">Why it was made.</param>
/// <param name="Stage"><c>glance</c>, or <c>look</c> once the glance asked for a closer one.</param>
/// <param name="TakenAt">When a runner took the current stage.</param>
/// <param name="EndedAt">When it ended, or null while it is open.</param>
/// <param name="Outcome"><c>done</c>, <c>refused</c>, <c>failed</c> or <c>lost</c>; null while it is open.</param>
/// <param name="Why">Why it did not end <c>done</c>.</param>
/// <param name="GlanceModel">The model the glance was meant for.</param>
/// <param name="GlanceTokens">Tokens the glance spent.</param>
/// <param name="GlanceCost">What the glance cost.</param>
/// <param name="LookModel">The model the longer look was meant for.</param>
/// <param name="LookTokens">Tokens the longer look spent.</param>
/// <param name="LookCost">What the longer look cost.</param>
public record PartPassRowDto(
    long Id, DateTimeOffset CreatedAt, IReadOnlyList<PartWakeDto> WokeBy, string Stage,
    DateTimeOffset? TakenAt, DateTimeOffset? EndedAt, string? Outcome, string? Why,
    string? GlanceModel, long GlanceTokens, decimal GlanceCost, string? LookModel, long LookTokens, decimal LookCost);

/// <summary>One pass with everything it holds, its texts exactly as stored.</summary>
/// <param name="Pass">What the lists show of it.</param>
/// <param name="Head">The glance's text without the notebook.</param>
/// <param name="GlanceText">The glance's whole text.</param>
/// <param name="GlanceAnswer">The glance's answer as it came.</param>
/// <param name="LookText">The longer look's text.</param>
/// <param name="LookAnswer">The longer look's answer as it came.</param>
/// <param name="NotebookBefore">The open threads the pass was given, as JSON.</param>
/// <param name="NotebookAfter">The open threads once its answer was applied, as JSON.</param>
/// <param name="Say">What it had to say.</param>
/// <param name="Proposals">What it proposed.</param>
/// <param name="Read">The tickets it asked to read in full.</param>
/// <param name="Seen">The ids of the items on the waiting list when it was made.</param>
/// <param name="SeenEventId">The newest issue event when it was made.</param>
public record PartPassDetailDto(
    PartPassRowDto Pass, string Head, string GlanceText, string? GlanceAnswer, string? LookText, string? LookAnswer,
    string NotebookBefore, string? NotebookAfter, string? Say, string? Proposals, string? Read,
    IReadOnlyList<string> Seen, long SeenEventId);

/// <summary>A pass as the part's runner is handed it.</summary>
/// <param name="Id">The pass's id.</param>
/// <param name="Stage"><c>glance</c> or <c>look</c>.</param>
/// <param name="Model">The model to give the text to.</param>
/// <param name="Text">What to give it, whole.</param>
public record PartPassDto(long Id, string Stage, string? Model, string Text);

/// <summary>A runner ending a pass's current stage.</summary>
/// <param name="Stage">The stage it was handed.</param>
/// <param name="Outcome"><c>answered</c>, <c>failed</c> or <c>lost</c>.</param>
/// <param name="Answer">What the model said, as it said it; needed with <c>answered</c>.</param>
/// <param name="Error">Why it failed or was lost.</param>
/// <param name="Tokens">Tokens the stage spent.</param>
/// <param name="Cost">What the stage cost, in dollars.</param>
public record PartPassEndRequest(
    string? Stage, string? Outcome, string? Answer = null, string? Error = null, long Tokens = 0, decimal Cost = 0);

/// <summary>How a pass stands once an end has been taken.</summary>
/// <param name="Outcome"><c>done</c>, <c>refused</c>, <c>failed</c> or <c>lost</c>; null while it is open.</param>
/// <param name="Why">Why it did not end <c>done</c>.</param>
/// <param name="LongerLook">Whether a longer look is now to be taken or is being taken.</param>
public record PartPassEndDto(string? Outcome, string? Why, bool LongerLook);

/// <summary>A run of looks that made no pass.</summary>
/// <param name="Id">The row's id.</param>
/// <param name="FirstAt">The first look of the run.</param>
/// <param name="LastAt">The last one.</param>
/// <param name="Looks">How many there were.</param>
public record PartLookDto(long Id, DateTimeOffset FirstAt, DateTimeOffset LastAt, int Looks);

/// <summary>What the part did with one kind of action in the last 30 days.</summary>
/// <param name="Pressed">Proposals a person pressed <c>Do</c> on.</param>
/// <param name="Refused">Proposals a person answered <c>No</c> to.</param>
/// <param name="RanOut">Proposals that ended unpressed: after three days, already as asked, or the ticket had moved on.</param>
/// <param name="DoneAlone">Actions the part took by itself, at a level that lets it.</param>
/// <param name="Undone">Actions a person put back.</param>
public record PartActionCountsDto(int Pressed, int Refused, int RanOut, int DoneAlone, int Undone);

/// <summary>One kind of action the part may propose, and how far it may go on its own.</summary>
/// <param name="Kind">The name a pass proposes it by, for example <c>set-human-work</c>.</param>
/// <param name="Words">What the button says.</param>
/// <param name="Undoable">Whether a person can put it back in one press. An action that cannot be undone stays at <c>propose</c>.</param>
/// <param name="Level"><c>say</c>, <c>propose</c>, <c>do-and-report</c> or <c>do</c>. A kind with no level set reads <c>propose</c>.</param>
/// <param name="SetBy">The admin who set the level, or null where none has.</param>
/// <param name="SetAt">When they did.</param>
/// <param name="Last30Days">What came of it in the last 30 days.</param>
public record PartActionDto(
    string Kind, string Words, bool Undoable, string Level, string? SetBy, DateTimeOffset? SetAt, PartActionCountsDto Last30Days);

/// <summary>The level an admin sets for one kind of action.</summary>
/// <param name="Level"><c>say</c>, <c>propose</c>, <c>do-and-report</c> or <c>do</c>.</param>
public record PartLevelRequest(string? Level);

/// <summary>One thing the part proposed that a person could do.</summary>
/// <param name="Id">The proposal's id.</param>
/// <param name="Kind">The kind of action.</param>
/// <param name="Words">What the button says.</param>
/// <param name="Ticket">The ticket's key, or null for a proposal about a project, a runner or a finding.</param>
/// <param name="Title">The ticket's title, or empty where there is no ticket: the sentence says what it is about.</param>
/// <param name="Sentence">What it would do, starting with the thing to do.</param>
/// <param name="Reason">Why the part proposed it.</param>
/// <param name="ForPerson">The person it is meant for, or null where it is for anybody who may do it.</param>
/// <param name="State"><c>open</c>, <c>pressed</c>, <c>declined</c>, <c>expired</c>, <c>stale</c>, <c>done-alone</c> or <c>undone</c>.</param>
/// <param name="CreatedAt">When it was proposed.</param>
/// <param name="ExpiresAt">When an open one runs out.</param>
/// <param name="EndedAt">When it left <c>open</c>.</param>
/// <param name="EndedBy">Who pressed it, refused it or put it back.</param>
/// <param name="EndedWhy">Why it ended, where a person did not end it.</param>
public record PartProposalDto(
    long Id, string Kind, string Words, string? Ticket, string Title, string Sentence, string Reason, Guid? ForPerson, string State,
    DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? EndedAt, string? EndedBy, string? EndedWhy);

/// <summary>A person's answer to a proposal.</summary>
/// <param name="Choice"><c>do</c> or <c>no</c>.</param>
public record PartProposalPressRequest(string? Choice);

/// <summary>How a proposal stands after a press.</summary>
/// <param name="Done">Whether this press did what was proposed.</param>
/// <param name="Why">Why it did nothing, or what a refusal means.</param>
/// <param name="Proposal">The proposal as it now stands.</param>
public record PartProposalPressDto(bool Done, string? Why, PartProposalDto Proposal);
