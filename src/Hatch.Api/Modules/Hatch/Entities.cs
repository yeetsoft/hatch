using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project, which is really just a key namespace: it exists so that issues
/// can be called <c>AER-12</c> instead of <c>#4471</c>, and so that two efforts
/// can number themselves independently.
///
/// It is deliberately not a container. The board (docs/hatch.md, "Goals")
/// shows every issue from every project at once, because the operator has one
/// pair of hands and switching boards to find out what is next is the thing
/// markdown files already do badly.
/// </summary>
[Table("Projects")]
[Index(nameof(Key), IsUnique = true)]
public class EfHatchProject
{
    /// <summary>
    /// <c>AER</c>, <c>OPS</c>. Upper case, starts with a letter, two to six
    /// characters - short because it is typed into a chat window and read in a
    /// card corner.
    /// </summary>
    public const string KeyPattern = "^[A-Z][A-Z0-9]{1,5}$";

    public const int MaxKeyLength = 6;
    public const int MaxNameLength = 120;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// The prefix of every issue key in this project. Changeable, behind a
    /// speed bump, and the cost of that is worth stating: every <c>AER-12</c>
    /// written into a commit message, a chat log, or a branch name goes dead,
    /// because those are references this database has never seen and cannot
    /// rewrite.
    /// </summary>
    /// <remarks>
    /// What does <em>not</em> break is the part that matters: parentage is a
    /// foreign key on <see cref="EfHatchIssue.ParentId"/>, and issue numbers are
    /// their own column, so a rekeyed project keeps every story under its epic
    /// and every task under its story - <c>AER-12</c> becomes <c>OPS-12</c>,
    /// same issue, same tree. Only text that spelled the old key out loud is
    /// left pointing at nothing.
    /// </remarks>
    [MaxLength(MaxKeyLength)]
    public required string Key { get; set; }

    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    /// <summary>
    /// What the project is - one of <see cref="ProjectKinds"/>. A board unless
    /// made otherwise, and no route changes it. <see cref="HatchContext"/>'s
    /// query filters leave a list, and every row that reaches one, out of every
    /// read whose <see cref="RequestScope.AllowedLists"/> does not name it.
    /// </summary>
    public string Kind { get; set; } = ProjectKinds.Board;

    /// <summary>
    /// The number the next issue in this project will take. Kept as a column
    /// rather than derived from <c>MAX(Number) + 1</c> because a deleted issue
    /// must not hand its number to the next one: <c>AER-12</c> in an old chat
    /// log should be a dead link, never a different ticket.
    /// </summary>
    /// <remarks>
    /// <see cref="ConcurrencyCheckAttribute"/> is what makes the mint safe
    /// without a lock or a sequence. Two concurrent creates both read 12, and
    /// the second <c>SaveChanges</c> finds the row no longer holding what it
    /// read and throws <c>DbUpdateConcurrencyException</c> - which the create
    /// path catches and retries (docs/hatch.md, "Issue numbering"). The
    /// unique index on <c>(ProjectId, Number)</c> is the backstop underneath,
    /// so the worst case is a refused request rather than two issues wearing
    /// the same key.
    /// </remarks>
    [ConcurrencyCheck]
    public int NextIssueNumber { get; set; } = 1;

    public required DateTimeOffset CreatedAt { get; set; }

    public ICollection<EfHatchIssue> Issues { get; set; } = [];

    /// <summary>The remotes bound to this project, in <see cref="EfHatchProjectRepository.SortOrder"/>.</summary>
    public ICollection<EfHatchProjectRepository> Repositories { get; set; } = [];

    public static bool IsValidKey(string? key) =>
        key is not null && Regex.IsMatch(key, KeyPattern, RegexOptions.None, TimeSpan.FromSeconds(1));

    public const int MaxColorLength = 7;
    public const int MaxIconLength = 40;

    /// <summary>
    /// The project's colour, as <c>#rrggbb</c>, or null if nobody has chosen one
    /// yet. Nullable with no default - unlike <see cref="EfHatchStatus.Color"/> -
    /// because "no colour chosen yet" is a fact worth keeping, not a
    /// <c>--muted</c> the browser can paint instead. See HA-216's "Decisions"
    /// table.
    /// </summary>
    [MaxLength(MaxColorLength)]
    public string? Color { get; set; }

    /// <summary>
    /// A slug naming one of a closed set of stock icons the browser owns; the
    /// server stores the slug and does not know the set. See HA-216.
    /// </summary>
    [MaxLength(MaxIconLength)]
    public string? Icon { get; set; }

    public static bool IsValidColor(string? color) => HexColor.IsValid(color);
    public static string NormalizeColor(string color) => HexColor.Normalize(color);

    public const string IconPattern = "^[a-z0-9-]{1,40}$";

    public static bool IsValidIcon(string? icon) =>
        icon is not null && Regex.IsMatch(icon, IconPattern, RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>One of <see cref="Landings"/>.</summary>
    public string Landing { get; set; } = Landings.PullRequest;

    public bool ChecksRequired { get; set; } = true;

    /// <summary>
    /// Whether the merge train brings a pull request's branch current with the
    /// trunk before merging it. On by default, which is the train as it has
    /// always been: a branch that does not hold the trunk is updated, its build
    /// runs again, and only then is it merged. Off, a branch that merges cleanly
    /// with the trunk and whose build passes is merged as it stands, behind or
    /// not - the trunk is built after the merge instead, and a break there is
    /// fixed forward. A person's call, made per project, written by
    /// <see cref="ProjectsController.PutLanding"/> and nowhere else; read by
    /// <see cref="MergeWork.Judge"/>.
    /// </summary>
    public bool UpdateBeforeMerge { get; set; } = true;

    /// <summary>
    /// Whether a story's or bug's tasks share its branch and one pull request
    /// - the project default, which a story's own
    /// <see cref="EfHatchIssue.OnePullRequest"/> overrides. Off unless a
    /// person turns it on: it changes how every story under the project is
    /// worked, so it is an owner's call, written by
    /// <see cref="ProjectsController.PutLanding"/> and nowhere else. Changing it
    /// first fixes every story that has started work and reads it
    /// (<see cref="OnePrLock.StartedInheritingAsync"/>), so it never moves under
    /// tasks already begun.
    /// </summary>
    public bool OnePullRequest { get; set; }

    /// <summary>
    /// Whether the one-PR default (<see cref="OnePullRequest"/>) binds the
    /// project's stories - <see cref="OnePullRequestPolicies.Enforced"/> - or
    /// is only a default a story may override -
    /// <see cref="OnePullRequestPolicies.Optional"/>, today's behaviour.
    /// Written only by <see cref="ProjectsController.PutOnePrPolicy"/>.
    /// </summary>
    public string OnePullRequestPolicy { get; set; } = OnePullRequestPolicies.Optional;

    /// <summary>
    /// Who last changed <see cref="OnePullRequestPolicy"/>, as a name rather
    /// than a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null
    /// until the first change. Written only by <see cref="ProjectsController.PutOnePrPolicy"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? OnePullRequestPolicyBy { get; set; }

    /// <summary>
    /// When <see cref="OnePullRequestPolicy"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutOnePrPolicy"/>.
    /// </summary>
    public DateTimeOffset? OnePullRequestPolicyAt { get; set; }

    /// <summary>
    /// How much the project matters to the loop: paused, low, normal or
    /// expedited. Normal for a project nobody has set it on. The dispatcher and
    /// the board's order read it. Written only by <see cref="ProjectsController.PutPriority"/>.
    /// </summary>
    public string Priority { get; set; } = ProjectPriorities.Normal;

    /// <summary>
    /// Who last changed <see cref="Priority"/>, as a name rather than a foreign
    /// key - the same shape as <see cref="OnePullRequestPolicyBy"/>. Null until
    /// the first change. Written only by <see cref="ProjectsController.PutPriority"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? PriorityBy { get; set; }

    /// <summary>
    /// When <see cref="Priority"/> was last changed. Null until the first
    /// change. Written only by <see cref="ProjectsController.PutPriority"/>.
    /// </summary>
    public DateTimeOffset? PriorityAt { get; set; }

    /// <summary>
    /// Whether a trunk failure files a bug at all - off, which is today's
    /// behaviour, so a project nobody has touched this setting on keeps
    /// filing exactly as it always has. Written only by
    /// <see cref="ProjectsController.PutLanding"/>.
    /// </summary>
    public bool AutoHealBugEnabled { get; set; }

    /// <summary>The priority a trunk-failure bug is filed at - see <see cref="PriorityLevels"/>. Default emergency.</summary>
    public int AutoHealBugPriority { get; set; } = PriorityLevels.Emergency;

    /// <summary>The pre-approval level a trunk-failure bug is born at - see <see cref="PreApprovalLevels"/>. Default express, settled on HA-784.</summary>
    public int AutoHealBugPreApproval { get; set; } = PreApprovalLevels.Express;

    /// <summary>
    /// The model a trunk-failure bug's increments run on - copied onto the bug's
    /// <see cref="EfHatchIssue.ModelOverride"/> as it is filed. A trunk failure is
    /// the hardest kind of bug to diagnose, so the default is
    /// <see cref="TrunkBugDefaults.Model"/>. Validated like a playbook's model.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)]
    public string AutoHealBugModel { get; set; } = TrunkBugDefaults.Model;

    /// <summary>The thinking budget for a trunk-failure bug - see <see cref="AutoHealBugModel"/>. Default <see cref="TrunkBugDefaults.Effort"/>.</summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)]
    public string AutoHealBugEffort { get; set; } = TrunkBugDefaults.Effort;

    /// <summary>
    /// The column a trunk-failure bug is born in, or null to track
    /// <see cref="Columns.SendBack"/> - the column that feeds implementation,
    /// which is what the manual dialog's own default already picks.
    /// </summary>
    public int? AutoHealBugStatusId { get; set; }

    /// <summary>
    /// How often this project reflects, in whole days - null turns reflection
    /// off, so a project nobody has touched this setting on keeps filing
    /// exactly as it always has. Written only by
    /// <see cref="ProjectsController.PutReflection"/>.
    /// </summary>
    public int? ReflectionCadenceDays { get; set; }

    /// <summary>
    /// The start of the last period this project reflected on - null means it
    /// has never reflected. Read by <see cref="ReflectionCadence.NextDue"/>;
    /// written only by the reflection job, never by
    /// <see cref="ProjectsController.PutReflection"/>.
    /// </summary>
    public DateTimeOffset? ReflectionLastPeriodStart { get; set; }

    /// <summary>
    /// The reflection this project's reflect-now press last filed, or null when
    /// none is standing - HA-931. A scheduled reflection never sets this; only
    /// a press does.
    /// </summary>
    public long? ReflectNowIssueId { get; set; }
    public EfHatchIssue? ReflectNowIssue { get; set; }

    /// <summary>
    /// Whether this project's playbooks are sourced from its repository rather
    /// than written on the board. Off by default, so a project nobody has
    /// touched this setting on keeps filing exactly as it always has. Written
    /// only by <see cref="ProjectsController.PutPlaybooksSource"/>.
    /// </summary>
    public bool RepoSourced { get; set; }

    /// <summary>
    /// Who turned <see cref="RepoSourced"/> on or off, as a name rather than a
    /// foreign key - the same column shape <see cref="EfHatchIssue.ClaimedBy"/>
    /// takes, and for the same reason: the trail has to keep reading after the
    /// person or the key it named is gone. Null until the first write. Written
    /// only by <see cref="ProjectsController.PutPlaybooksSource"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? RepoSourcedBy { get; set; }

    /// <summary>
    /// When <see cref="RepoSourced"/> was last set. Null until the first write.
    /// Written only by <see cref="ProjectsController.PutPlaybooksSource"/>.
    /// </summary>
    public DateTimeOffset? RepoSourcedAt { get; set; }

    /// <summary>
    /// The runner this project's merge train has passed over for stalling its
    /// head - see <see cref="TrainWatch.Observe"/> - or null while nobody has
    /// been. A name rather than a foreign key, the same shape as
    /// <see cref="RepoSourcedBy"/>: the trail has to keep reading after the
    /// runner it named is gone. Written only by <see cref="RunnersController"/>.
    /// It stands until another eligible runner has been passed over in turn,
    /// or no other is live when this one heartbeats, or the head changes -
    /// a beat alone does not clear it while somebody else could take the head.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? TrainStalledDriver { get; set; }

    /// <summary>
    /// Every runner this project's merge train has passed over while
    /// <see cref="TrainWatchedIssueId"/> stayed on one issue, as a jsonb array
    /// in the order they were passed over - what the attention page judges an
    /// exhausted train by. <see cref="TrainStalledDriver"/> is only the latest
    /// of them and can clear when that runner heartbeats with nobody else live;
    /// this does not, so a driver that keeps checking in cannot hide that it
    /// never acted. Emptied
    /// whenever the watch is cleared or the head moves on. Empty, not null, the
    /// way <see cref="RunnerTags"/> is.
    /// </summary>
    public string TrainStalledDrivers { get; set; } = "[]";

    /// <summary>
    /// The merges-column head this project's train last saw acting - see
    /// <see cref="TrainWatch.Observe"/> - or null while its head is not
    /// <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/>. No
    /// foreign key: the issue it names may move on from under it, which is
    /// itself the signal that the clock below should restart.
    /// </summary>
    public long? TrainWatchedIssueId { get; set; }

    /// <summary>
    /// When <see cref="TrainWatchedIssueId"/> was first seen acting, or last
    /// given a fresh window - by a clear, or by the runner it named being
    /// passed over. Null exactly when <see cref="TrainWatchedIssueId"/> is.
    /// </summary>
    public DateTimeOffset? TrainWatchedSince { get; set; }

    /// <summary>
    /// When <see cref="TrainWatchedIssueId"/> was first seen acting, and never
    /// given a fresh window: <see cref="TrainWatchedSince"/> is reset to the
    /// moment of every pass-over, so it cannot say how long the head has been
    /// ready. Set with a new head, left alone while no runner can drive it,
    /// null exactly when <see cref="TrainWatchedIssueId"/> is. Written only by
    /// <see cref="TrainWatch"/>.
    /// </summary>
    public DateTimeOffset? TrainReadySince { get; set; }

    /// <summary>
    /// How many times an owner or admin has restarted this project's merge
    /// train. Moves up by one on every press, so a second press replaces the
    /// first and a loop can say which one it heard. Zero before the first.
    /// Written only by <see cref="TrainsController.Restart"/>.
    /// </summary>
    public int TrainRestartSeq { get; set; }

    /// <summary>
    /// Who pressed the restart <see cref="TrainRestartSeq"/> counts, as a name
    /// rather than a foreign key. Null until the first press, exactly when
    /// <see cref="TrainRestartAt"/> is.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? TrainRestartBy { get; set; }

    /// <summary>
    /// When the restart <see cref="TrainRestartSeq"/> counts was pressed. Null
    /// until the first press.
    /// </summary>
    public DateTimeOffset? TrainRestartAt { get; set; }

    /// <summary>
    /// The loops that have said they heard the restart <see cref="TrainRestartSeq"/>
    /// counts, as a json array of <c>{ runner, at }</c> in the order they said
    /// so, a runner once. Emptied by each press. Empty, not null, the way
    /// <see cref="TrainStalledDrivers"/> is.
    /// </summary>
    public string TrainRestartHeard { get; set; } = "[]";

    /// <summary>
    /// The runner an owner or admin chose to drive this project's train, by name,
    /// ahead of the one running longest. Null when nobody is chosen. It stays
    /// stored while the runner cannot drive: the usual rule fills in until it
    /// passes every test again. Written only by <see cref="TrainsController"/>.
    /// </summary>
    [MaxLength(240)]
    public string? TrainChosenDriver { get; set; }

    /// <summary>
    /// Who chose <see cref="TrainChosenDriver"/>, as a name rather than a
    /// foreign key. Null exactly when the choice is.
    /// </summary>
    [MaxLength(240)]
    public string? TrainChosenBy { get; set; }

    /// <summary>When <see cref="TrainChosenDriver"/> was chosen. Null exactly when the choice is.</summary>
    public DateTimeOffset? TrainChosenAt { get; set; }

    /// <summary>
    /// Whether a passing check on this project's pull request counts as the
    /// approval that lets it merge. Off by default. The close arm of
    /// <see cref="Dispatch.HopKind"/> reads it.
    /// Written only by <see cref="ProjectsController.PutCheckApprovesMerge"/>.
    /// </summary>
    public bool CheckApprovesMerge { get; set; }

    /// <summary>
    /// Who last changed <see cref="CheckApprovesMerge"/>, as a name rather than
    /// a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null until
    /// the first change. Written only by <see cref="ProjectsController.PutCheckApprovesMerge"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? CheckApprovesMergeBy { get; set; }

    /// <summary>
    /// When <see cref="CheckApprovesMerge"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutCheckApprovesMerge"/>.
    /// </summary>
    public DateTimeOffset? CheckApprovesMergeAt { get; set; }

    /// <summary>
    /// Whether a no-code declaration on an issue closes it outright, rather
    /// than leaving it for a person. Off by default. The close arm of
    /// <see cref="Dispatch.HopKind"/> reads it.
    /// Written only by <see cref="ProjectsController.PutNoCodeCloses"/>.
    /// </summary>
    public bool NoCodeCloses { get; set; }

    /// <summary>
    /// Who last changed <see cref="NoCodeCloses"/>, as a name rather than
    /// a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null until
    /// the first change. Written only by <see cref="ProjectsController.PutNoCodeCloses"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? NoCodeClosesBy { get; set; }

    /// <summary>
    /// When <see cref="NoCodeCloses"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutNoCodeCloses"/>.
    /// </summary>
    public DateTimeOffset? NoCodeClosesAt { get; set; }

    /// <summary>
    /// Whether a runner works a contribution's branch - an issue whose
    /// <see cref="EfHatchContribution"/> carries a pull request - when it
    /// conflicts with the trunk or its build fails. Off by default: such a
    /// branch is somebody else's, and the dispatcher holds it for a person
    /// instead. <see cref="ReviewWork.HeldContribution"/> reads it.
    /// Written only by <see cref="ProjectsController.PutRunnersWorkContributions"/>.
    /// </summary>
    public bool RunnersWorkContributions { get; set; }

    /// <summary>
    /// Who last changed <see cref="RunnersWorkContributions"/>, as a name rather
    /// than a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null
    /// until the first change. Written only by <see cref="ProjectsController.PutRunnersWorkContributions"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? RunnersWorkContributionsBy { get; set; }

    /// <summary>
    /// When <see cref="RunnersWorkContributions"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutRunnersWorkContributions"/>.
    /// </summary>
    public DateTimeOffset? RunnersWorkContributionsAt { get; set; }

    /// <summary>
    /// Whether the board files its repositories' outside pull requests - ones
    /// from a branch no issue here names - as contributions in its review
    /// column. Off by default: a project that has never set it files nothing.
    /// On, the project's elected driver files an open pull request nobody on the
    /// board knows as a task in review; off, the project is left alone.
    /// Written only by <see cref="ProjectsController.PutFilesContributions"/>.
    /// </summary>
    public bool FilesContributions { get; set; }

    /// <summary>
    /// Who last changed <see cref="FilesContributions"/>, as a name rather
    /// than a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null
    /// until the first change. Written only by <see cref="ProjectsController.PutFilesContributions"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? FilesContributionsBy { get; set; }

    /// <summary>
    /// When <see cref="FilesContributions"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutFilesContributions"/>.
    /// </summary>
    public DateTimeOffset? FilesContributionsAt { get; set; }

    /// <summary>
    /// Whether this project allows commits that are not signed. On by default:
    /// a project that has never set it allows them. The dispatch carries it as
    /// <c>WorkDto.AllowsUnsignedCommits</c>, and a runner honours it.
    /// Written only by <see cref="ProjectsController.PutAllowsUnsignedCommits"/>.
    /// </summary>
    public bool AllowsUnsignedCommits { get; set; } = true;

    /// <summary>
    /// Who last changed <see cref="AllowsUnsignedCommits"/>, as a name rather
    /// than a foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null
    /// until the first change. Written only by <see cref="ProjectsController.PutAllowsUnsignedCommits"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? AllowsUnsignedCommitsBy { get; set; }

    /// <summary>
    /// When <see cref="AllowsUnsignedCommits"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutAllowsUnsignedCommits"/>.
    /// </summary>
    public DateTimeOffset? AllowsUnsignedCommitsAt { get; set; }

    /// <summary>
    /// Whether the board files a bug for a test of this project that keeps needing a second try - see
    /// <see cref="SecondTriesController"/>. On until an owner turns it off. Written only by
    /// <see cref="ProjectsController.PutFilesSecondTryTickets"/>.
    /// </summary>
    public bool FilesSecondTryTickets { get; set; } = true;

    /// <summary>
    /// Who last changed <see cref="FilesSecondTryTickets"/>, as a name rather than a key, and null
    /// until the first change. Written only by <see cref="ProjectsController.PutFilesSecondTryTickets"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? FilesSecondTryTicketsBy { get; set; }

    /// <summary>
    /// When <see cref="FilesSecondTryTickets"/> was last changed. Null until the
    /// first change. Written only by <see cref="ProjectsController.PutFilesSecondTryTickets"/>.
    /// </summary>
    public DateTimeOffset? FilesSecondTryTicketsAt { get; set; }

    /// <summary>
    /// Whether an API key may set an issue's picks in this project, and then
    /// only where there is none or lower than the one held. On by default, and
    /// an owner can turn it off. The rule is <see cref="PickWrites"/>. Written
    /// only by <see cref="ProjectsController.PutKeysPickModels"/>.
    /// </summary>
    public bool KeysPickModels { get; set; } = true;

    /// <summary>
    /// Who last changed <see cref="KeysPickModels"/>, as a name rather than a
    /// foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null until
    /// the first change. Written only by <see cref="ProjectsController.PutKeysPickModels"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? KeysPickModelsBy { get; set; }

    /// <summary>
    /// When <see cref="KeysPickModels"/> was last changed. Null until the first
    /// change. Written only by <see cref="ProjectsController.PutKeysPickModels"/>.
    /// </summary>
    public DateTimeOffset? KeysPickModelsAt { get; set; }

    /// <summary>
    /// Whether runners may read this project's pitches from outside, giving each
    /// a yes or a no with a reason. On for every project, existing or new; a
    /// person still decides. Changed only by an owner, through
    /// <see cref="ProjectsController.PutScreening"/>. The job that obeys it reads
    /// this column. No who-and-when columns: the log line names who changed it.
    /// </summary>
    public bool ScreensPitches { get; set; } = true;

    /// <summary>
    /// How many decisions this project may owe a person at once, or null for no
    /// limit. A decision is a question waiting on an answer, or a pull request
    /// waiting on an approver. The board reads how many a limited project owes
    /// (<c>DecisionsOwed</c>); nothing is held by it yet.
    /// Written only by <see cref="ProjectsController.PutDecisionsLimit"/>.
    /// </summary>
    public int? DecisionsLimit { get; set; }

    /// <summary>
    /// Who last changed <see cref="DecisionsLimit"/>, a clear included, as a name
    /// rather than a foreign key - the same shape as <see cref="RepoSourcedBy"/>.
    /// Null until the first change. Written only by <see cref="ProjectsController.PutDecisionsLimit"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? DecisionsLimitBy { get; set; }

    /// <summary>
    /// When <see cref="DecisionsLimit"/> was last changed. Null until the first
    /// change. Written only by <see cref="ProjectsController.PutDecisionsLimit"/>.
    /// </summary>
    public DateTimeOffset? DecisionsLimitAt { get; set; }

    /// <summary>
    /// How many minutes an easy question may wait for a person before the board
    /// settles it, or null where an easy question is never settled. Between
    /// <c>QuestionClock.MinMinutes</c> and <c>QuestionClock.MaxMinutes</c>. Nothing
    /// acts on it yet. Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    public int? QuestionClockEasyMinutes { get; set; }

    /// <summary>
    /// How many minutes a hard question may wait for a person before the board
    /// settles it, or null where a hard question is never settled. Same bounds as
    /// <see cref="QuestionClockEasyMinutes"/>. Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    public int? QuestionClockHardMinutes { get; set; }

    /// <summary>
    /// How many minutes an easy question may wait while every owner of the project
    /// is away, or null to use <see cref="QuestionClockEasyMinutes"/> then too. Same
    /// bounds. Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    public int? QuestionClockAwayEasyMinutes { get; set; }

    /// <summary>
    /// The same for a hard question, beside <see cref="QuestionClockHardMinutes"/>.
    /// Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    public int? QuestionClockAwayHardMinutes { get; set; }

    /// <summary>
    /// The level an easy question settles to when its wait runs out: <c>build</c> or
    /// <c>merge</c> (see <c>QuestionLevels</c>). A hard one settles to it too where
    /// <see cref="QuestionClockHardLevel"/> is null. Null only where every wait is
    /// null. Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    [MaxLength(16)]
    public string? QuestionClockLevel { get; set; }

    /// <summary>
    /// The level a hard question settles to where it differs from
    /// <see cref="QuestionClockLevel"/>, or null to use that one. Written only by
    /// <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    [MaxLength(16)]
    public string? QuestionClockHardLevel { get; set; }

    /// <summary>
    /// Who last changed the question clock, a clear included, as a name rather
    /// than a foreign key. Null until the first change. Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? QuestionClockBy { get; set; }

    /// <summary>
    /// When the question clock was last changed. Null until the first change.
    /// Written only by <see cref="ProjectsController.PutQuestionClock"/>.
    /// </summary>
    public DateTimeOffset? QuestionClockAt { get; set; }

    /// <summary>
    /// The lowest number of open tickets this project wants waiting in the
    /// feed's columns before a brainstorm is filed, or null for a feed that is
    /// off. Read by <see cref="FeedJob"/>. Written only by <see cref="ProjectsController.PutFeed"/>.
    /// </summary>
    public int? FeedFloor { get; set; }

    /// <summary>
    /// How many tickets one feed files at once. Written only by <see cref="ProjectsController.PutFeed"/>.
    /// </summary>
    public int FeedBatchSize { get; set; } = ProjectFeed.DefaultBatchSize;

    /// <summary>
    /// The columns the feed counts, as a jsonb array of status ids, sorted and
    /// distinct; read and written through <see cref="RunnerStatusIdsColumn"/>.
    /// Written only by <see cref="ProjectsController.PutFeed"/>.
    /// </summary>
    public string FeedColumnIds { get; set; } = "[]";

    /// <summary>
    /// What the feed is told to file about, in the person's words. Empty until
    /// written. Written only by <see cref="ProjectsController.PutFeed"/>.
    /// </summary>
    [MaxLength(ProjectFeed.BriefMaxChars)]
    public string FeedBrief { get; set; } = "";

    /// <summary>
    /// How many feeds this project may file in a day. Written only by <see cref="ProjectsController.PutFeed"/>.
    /// </summary>
    public int FeedDailyLimit { get; set; } = ProjectFeed.DefaultDailyLimit;

    /// <summary>
    /// How many area shapings the board files for this project in a day. Written only by
    /// <see cref="ProjectsController.PutShaping"/>; read by <see cref="ShapingJob"/>.
    /// </summary>
    public int ShapingDailyLimit { get; set; } = ProjectShaping.DefaultDailyLimit;

    /// <summary>
    /// How many areas of this project climb at once. Written only by
    /// <see cref="ProjectsController.PutClimbs"/>; read by <see cref="ClimbStanding"/>.
    /// </summary>
    public int AreasClimbingAtOnce { get; set; } = ProjectClimbs.DefaultAtOnce;

    /// <summary>
    /// How many pitches a day an agent's yes may start in this project; 0 means agents only advise.
    /// Written only by <see cref="ProjectsController.PutAgentAllowance"/>;
    /// spent by <see cref="PitchVerdictsController"/>.
    /// </summary>
    public int AgentAllowancePerDay { get; set; } = ProjectAgentAllowance.DefaultPerDay;

    /// <summary>
    /// The person who last changed <see cref="AgentAllowancePerDay"/>, or null until the first change.
    /// A person id and not a name, unlike the other <c>*By</c> columns: a start is on that owner's
    /// authority, so whether they still own the project is asked each time it is read. A bare
    /// <see cref="Guid"/> and not a foreign key, as <see cref="EfHatchProjectMember.PersonId"/> is.
    /// Written only by <see cref="ProjectsController.PutAgentAllowance"/>.
    /// </summary>
    public Guid? AgentAllowanceSetBy { get; set; }

    /// <summary>
    /// Whether this project binds the tracker's own repository - the project a
    /// session standing in some other project's repository reads to find the
    /// tracker's. At most one project on a board has it on, which the filtered
    /// unique index in <c>HatchContext</c> holds even against a race. Off by
    /// default. Written only by <see cref="ProjectsController.PutBindsTracker"/>.
    /// </summary>
    public bool BindsTracker { get; set; }

    /// <summary>
    /// Who last changed <see cref="BindsTracker"/> on this row, turning it on or
    /// off or having it taken by another project, as a name rather than a
    /// foreign key - the same shape as <see cref="RepoSourcedBy"/>. Null until
    /// the first write. Written only by <see cref="ProjectsController.PutBindsTracker"/>.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? BindsTrackerBy { get; set; }

    /// <summary>
    /// When <see cref="BindsTracker"/> was last changed on this row. Null until
    /// the first write. Written only by <see cref="ProjectsController.PutBindsTracker"/>.
    /// </summary>
    public DateTimeOffset? BindsTrackerAt { get; set; }

    /// <summary>
    /// Which runners may implement this project's work, as a jsonb array in the
    /// order they were written - normalised, case folded and deduplicated by
    /// <see cref="Hatch.Contracts.RunnerTags"/> before a tag ever reaches this
    /// column. Empty, not null, so a project nobody has tagged reads back "[]"
    /// the same way <c>EnsureCreated</c> and every migrated row do - unlike
    /// <see cref="EfHatchPlaybook.DeniedTools"/>, which leaves "nothing" as null;
    /// RunnerTags needs a real default because <see cref="HatchContext"/> must
    /// mirror it (see the comment above the project's other `HasDefaultValue`
    /// calls). Written only by <see cref="ProjectsController.PutRunnerTags"/>.
    /// </summary>
    public string RunnerTags { get; set; } = "[]";

    /// <summary>
    /// Whether this project's stories show on their epics. Off by default.
    /// Carries no <c>*By</c>/<c>*At</c> audit columns. Written only by
    /// <see cref="ProjectsController.PutStoriesOnEpics"/>.
    /// </summary>
    public bool StoriesOnEpics { get; set; }

    /// <summary>
    /// The runner whose act this project's merge train last recorded - see
    /// <see cref="TrainActs"/> and <see cref="Hatch.Contracts.TrainActKinds"/>.
    /// A name rather than a foreign key, the same shape as
    /// <see cref="RepoSourcedBy"/>. Null until the first act. The five act
    /// fields below it are written together, in one <see cref="TrainActs.RecordAsync"/>
    /// call, and the next act replaces every one of them whole.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? TrainActBy { get; set; }

    /// <summary>
    /// Which of <see cref="Hatch.Contracts.TrainActKinds"/> <see cref="TrainActBy"/>
    /// last did. Null exactly when <see cref="TrainActBy"/> is.
    /// </summary>
    public string? TrainActKind { get; set; }

    /// <summary>
    /// The issue <see cref="TrainActBy"/>'s last act was on. No foreign key,
    /// the same reason <see cref="TrainWatchedIssueId"/> carries none: the
    /// issue it names may be deleted or moved to another project, and the
    /// record still reads as "the last thing this runner did", not as a live
    /// pointer. Null exactly when <see cref="TrainActBy"/> is.
    /// </summary>
    public long? TrainActIssueId { get; set; }

    /// <summary>When <see cref="TrainActBy"/>'s last act happened. Null exactly when <see cref="TrainActBy"/> is.</summary>
    public DateTimeOffset? TrainActAt { get; set; }

    /// <summary>
    /// Whether <see cref="TrainActBy"/> was this project's elected driver -
    /// <see cref="Runners.ProjectDriversAsync"/> - at the moment of its last
    /// act. Null exactly when <see cref="TrainActBy"/> is.
    /// </summary>
    public bool? TrainActElected { get; set; }

    /// <summary>
    /// The start of the current unbroken run of acts by runners that were not
    /// this project's elected driver - cleared the moment an act by the
    /// elected driver lands, and set to that act's own instant the moment a
    /// not-elected runner's act follows one that was elected or follows none.
    /// Null while the run is empty, which includes every project nobody has
    /// acted on.
    /// </summary>
    public DateTimeOffset? TrainOffElectionSince { get; set; }
}

/// <summary>
/// One git remote bound to a project, at its position in the ordered list -
/// the first is the primary. Readable by every client; writable only by a
/// person, because a runner that could bind one could point every runner on
/// the board at a repository nobody chose.
///
/// Two projects may bind the same remote: a monorepo with two key namespaces
/// is a real shape, and nothing here says a repository belongs to one project.
/// </summary>
[Table("ProjectRepositories")]
[Index(nameof(ProjectId), nameof(Canonical), IsUnique = true)]
public class EfHatchProjectRepository
{
    public const int MaxRemoteLength = 500;
    public const int MaxBaseBranchLength = 120;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>The remote as typed. Never canonicalised on the way in by anything but this server - see <see cref="RemoteIdentity"/>.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Remote { get; set; }

    /// <summary>
    /// <see cref="RemoteIdentity.Canonical"/> of <see cref="Remote"/> - the
    /// matching identity, and the unique index's other half.
    /// </summary>
    [MaxLength(MaxRemoteLength)]
    public required string Canonical { get; set; }

    /// <summary>The branch a checkout of this remote starts from, or null for whatever the remote calls its default.</summary>
    [MaxLength(MaxBaseBranchLength)]
    public string? BaseBranch { get; set; }

    /// <summary>True when this repository takes a changelog file; an owner elects it, and it is off until then.</summary>
    public bool Changelog { get; set; }

    /// <summary>
    /// Position in the list; the first is the primary. A plain 0-based index
    /// is enough - the whole list is replaced together on every write, so
    /// there is no gap ever to insert into.
    /// </summary>
    public int SortOrder { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The roles a person can hold on a project, and nothing else.</summary>
public static class ProjectMemberRole
{
    public const string Owner = "owner";
    public const string Approver = "approver";

    /// <summary>A list's plain member: reads the list and changes nothing about it. Never held on a board.</summary>
    public const string Member = "member";

    public static bool IsKnown(string? role) => role is Owner or Approver or Member;

    /// <summary>The roles a board project allows. A board's roles are these two and no others.</summary>
    public static bool IsBoardRole(string? role) => role is Owner or Approver;

    /// <summary>The roles a list allows: its owner, and a member who only reads.</summary>
    public static bool IsListRole(string? role) => role is Owner or Member;
}

/// <summary>
/// One person's role on one project - who may own it or approve on it, which
/// <see cref="ProjectAccess"/> is the one place that answers.
/// </summary>
[Table("ProjectMembers")]
[Index(nameof(ProjectId), nameof(PersonId), IsUnique = true)]
public class EfHatchProjectMember
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="EfHatchIssue.AssigneePersonId"/> is one: Hatch owns its own
    /// schema and its own migration history, and a constraint from a module
    /// into <c>public.People</c> is the compile-time coupling Modules/README.md
    /// exists to prevent.
    /// </summary>
    public Guid PersonId { get; set; }

    [MaxLength(20)]
    public required string Role { get; set; }

    /// <summary>
    /// The forge account this member's pull requests come from, as typed and trimmed, or null.
    /// A member's outside pull requests are known by this account. No two members of one project
    /// hold the same account, compared ignoring case: <see cref="ProjectsController.PutMember"/>
    /// checks it, and a unique index on the project and the lower-cased account backs it.
    /// </summary>
    [MaxLength(ContributionRequest.MaxAuthorLoginLength)]
    public string? ForgeLogin { get; set; }

    /// <summary>
    /// Whether this member's outside pull requests are approved in advance. Needs a
    /// <see cref="ForgeLogin"/>. <see cref="IssueContributionController"/> reads it: a pull
    /// request filed under that account is pre-approved for this member.
    /// </summary>
    public bool PreApprovesPullRequests { get; set; }

    /// <summary>
    /// Who last changed <see cref="PreApprovesPullRequests"/>, as a name rather than a foreign
    /// key - the same shape as <see cref="EfHatchProject.RunnersWorkContributionsBy"/>. Null until
    /// the first change.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? PreApprovesPullRequestsBy { get; set; }

    /// <summary>When <see cref="PreApprovesPullRequests"/> was last changed. Null until the first change.</summary>
    public DateTimeOffset? PreApprovesPullRequestsAt { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The one key a member of a list has let into it, as their agent. A row says the member meant it and
/// does not say the key reaches: <see cref="ListAgents"/> keeps a row only while the key is live, still
/// its owner's, and its owner is still a member. Letting a key in gives it nothing to read.
/// </summary>
[Table("ListAgents")]
[Index(nameof(ProjectId), nameof(PersonId), IsUnique = true)]
[Index(nameof(ApiKeyId))]
public class EfHatchListAgent
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>The member who let the key in. A bare <see cref="Guid"/>, for the reason <see cref="EfHatchProjectMember.PersonId"/> is one.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The key let in. A bare <see cref="Guid"/>, as <see cref="EfHatchIssue.AssigneeApiKeyId"/> is: a module never points a foreign key into <c>public</c>.</summary>
    public Guid ApiKeyId { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One member's today line in one list's rank: it sits just under <see cref="AfterTodoId"/>, and every todo at or above that
/// one is what the member means to do today. A row exists only while the line sits under a todo - the top is no row. It is
/// stored as the todo and not as a rank number, so a renumber of the column never leaves it stale; see <c>TodayLines</c>.
/// </summary>
[Table("ListTodayLines")]
[Index(nameof(ProjectId), nameof(PersonId), IsUnique = true)]
public class EfHatchListTodayLine
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>A bare <see cref="Guid"/> and not a foreign key, for the reason <see cref="EfHatchProjectMember.PersonId"/> is one.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The todo the line sits under.</summary>
    public long AfterTodoId { get; set; }

    public EfHatchIssue? AfterTodo { get; set; }
}

/// <summary>
/// A stretch of a person's time against a todo: when it started, how many seconds the clock ran and how many of those counted. Kept by
/// the <c>time</c> change of the queue (<see cref="TodoChangeKinds.TimeTodoChange"/>) and read by <c>GET /issues/{key}/time</c>, the
/// whole-list read and a list's report (<see cref="ListReport"/>).
/// </summary>
/// <remarks>
/// Not an issue event: a stretch writes no event and does not touch the todo's <see cref="EfHatchIssue.UpdatedAt"/>, so nothing built for
/// the board - the board, the plan, the reports, the changelog, search, a chat room - reads this table. The person is always the caller
/// who kept it, and is a bare <see cref="Guid"/> for the reason <see cref="EfHatchProjectMember.PersonId"/> is one. The person's own
/// <see cref="ChangeId"/> is unique with the person and the start, so a resend is the same rows even where the queue's own record is not there to say so.
/// A person's stretches never overlap: what a stretch covers of time already kept is cut out where it arrives.
/// </remarks>
[Table("TodoTimes")]
// The todo's page: this todo's stretches, newest first.
[Index(nameof(IssueId), nameof(StartedAt))]
// What a person has kept over a period, across todos: the reads that come after this one go by person and time.
[Index(nameof(PersonId), nameof(StartedAt))]
// A resend is one row per piece: a stretch cut in two is kept as two, and pieces of one change cannot share a start.
[Index(nameof(PersonId), nameof(ChangeId), nameof(StartedAt), IsUnique = true)]
public class EfHatchTodoTime
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The person whose time it is: the caller who sent it, never another.</summary>
    public Guid PersonId { get; set; }

    /// <summary>When the stretch started, taken as the server's time where the phone's was ahead of it.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>How many whole seconds the clock ran. At least 1, and never past the server's clock.</summary>
    public long RanSeconds { get; set; }

    /// <summary>How many whole seconds counted. At least 1 and never more than <see cref="RanSeconds"/>.</summary>
    public long CountedSeconds { get; set; }

    /// <summary>The id the phone gave the change that kept this stretch.</summary>
    public Guid ChangeId { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>
/// A change a queue has written, kept so that the same change sent again is answered and not written twice. The sender and the
/// change's id together name it: the same id from another sender is another change.
/// </summary>
/// <remarks>
/// Only a written change has a row, so <see cref="Key"/> is the whole answer. A row has no foreign key to the todo or the list it
/// was about, on purpose: it must outlive the todo, so a change that made a todo that was later deleted cannot make a second one.
/// Nothing prunes the rows, because a phone keeps its queue through any number of launches. Keys are never reused.
/// </remarks>
[Table("TodoChanges")]
[Index(nameof(SenderKind), nameof(SenderId), nameof(ChangeId), IsUnique = true)]
public class EfHatchTodoChange
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>An <c>ActorKind</c>: a person, or a key where a key sends.</summary>
    [MaxLength(8)]
    public string SenderKind { get; set; } = "";

    /// <summary>A bare <see cref="Guid"/> and not a foreign key, for the reason <see cref="EfHatchProjectMember.PersonId"/> is one.</summary>
    public Guid SenderId { get; set; }

    /// <summary>The id the sender gave the change.</summary>
    public Guid ChangeId { get; set; }

    /// <summary>The kind the change carried.</summary>
    [MaxLength(32)]
    public string Kind { get; set; } = "";

    /// <summary>The key the first answer carried: the new todo's for a make, the list's for a today line.</summary>
    [MaxLength(32)]
    public string Key { get; set; } = "";

    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>
    /// When the sender said this change happened, clamped by <see cref="TodoChangeQueue"/>. Null where the
    /// change named none: the server's clock is the only time it has, the same as <see cref="ReceivedAt"/>.
    /// </summary>
    public DateTimeOffset? HappenedAt { get; set; }

    /// <summary>
    /// What the change answered, besides its key: the JSON list of fields a <c>clash</c> held back, so a change sent again is
    /// answered the same and a person's <c>pick</c> can read what was held; or, for a <c>pick</c> itself, the JSON object naming
    /// the held change and field it picked, so a later pick of the same one reads as already written. Told apart by their first
    /// character, <c>[</c> or <c>{</c>. Null where nothing of either kind was written. Plain text and not <c>jsonb</c>: it is read
    /// whole and never queried.
    /// </summary>
    public string? Answer { get; set; }
}

/// <summary>The three things a person's scope can be, and nothing else.</summary>
public static class PersonScopeMode
{
    public const string None = "none";
    public const string All = "all";
    public const string Some = "some";

    public static bool IsKnown(string? mode) => mode is None or All or Some;
}

/// <summary>
/// What one person may see of the projects. A person with no row sees every
/// project, which is what <see cref="CallerScope"/> reads and what makes the
/// table safe to add to an installation that has people already.
/// </summary>
[Table("PersonScopes")]
public class EfHatchPersonScope
{
    /// <summary>
    /// A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="EfHatchProjectMember.PersonId"/> is one.
    /// </summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    /// <summary>One of <see cref="PersonScopeMode"/>.</summary>
    [MaxLength(10)]
    public required string Mode { get; set; }

    /// <summary>Who last set it, by the name the audit trail carries.</summary>
    [MaxLength(240)]
    public required string UpdatedBy { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One project a <see cref="PersonScopeMode.Some"/> scope names. Only rows for a
/// person whose mode is <c>some</c> exist: writing <c>all</c> or <c>none</c> deletes them.
/// </summary>
[Table("PersonScopeProjects")]
[Index(nameof(PersonId), nameof(ProjectId), IsUnique = true)]
public class EfHatchPersonScopeProject
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>A bare <see cref="Guid"/>, as <see cref="EfHatchPersonScope.PersonId"/> is.</summary>
    public Guid PersonId { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }
}

/// <summary>The home screens a person can choose, and nothing else.</summary>
public static class PersonHomeValue
{
    public const string Board = "board";
    public const string Ambitions = "ambitions";
    public const string Readiness = "readiness";

    /// <summary>What a person with no row, or a row nobody recognises, gets.</summary>
    public const string Default = Board;

    public static bool IsKnown(string? home) => home is Board or Ambitions or Readiness;
}

/// <summary>
/// The screen one person opens Hatch on. A person with no row gets
/// <see cref="PersonHomeValue.Board"/>, which is what makes the table safe to
/// add to an installation that has people already.
/// </summary>
[Table("PersonHomes")]
public class EfHatchPersonHome
{
    /// <summary>
    /// A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="EfHatchPersonScope.PersonId"/> is one.
    /// </summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    /// <summary>One of <see cref="PersonHomeValue"/>.</summary>
    [MaxLength(10)]
    public required string Home { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One view of the Steer list a person saved: a name, and the list's own query string. A row each, so two tabs saving
/// at once do not overwrite each other.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonReadinessViews")]
[Index(nameof(PersonId), nameof(NameKey), IsUnique = true)]
public class EfHatchPersonReadinessView
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    [MaxLength(ReadinessViewQuery.MostName)]
    public required string Name { get; set; }

    /// <summary><see cref="Name"/> lower-cased, so the database holds a name unique for the person in any case.</summary>
    [MaxLength(ReadinessViewQuery.MostName)]
    public required string NameKey { get; set; }

    /// <summary>Normalised by <see cref="ReadinessViewQuery.Normalise"/>. Empty narrows nothing.</summary>
    [MaxLength(ReadinessViewQuery.MostQuery)]
    public required string Query { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// The view one person's Steer list opens with. A person with no row has chosen none.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonReadinessOpens")]
public class EfHatchPersonReadinessOpens
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    /// <summary><c>saved:&lt;id&gt;</c> or <c>built:&lt;slug&gt;</c>.</summary>
    [MaxLength(46)]
    public required string Open { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Whether one person's Peck clock is on. A person with no row has it on, which is
/// what makes the table safe to add to an installation that has people already.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonClocks")]
public class EfHatchPersonClock
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    public required bool ClockOn { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Until when one person is away. A person with no row is present, which is what
/// makes the table safe to add to an installation that has people already. A time
/// that has passed means the same as no row: away is read against now, never
/// stored as a state.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonAways")]
public class EfHatchPersonAway
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    public required DateTimeOffset Until { get; set; }

    public required DateTimeOffset SetAt { get; set; }

    /// <summary>
    /// When this stretch of being away began, or null for a row made before this column existed - a
    /// stretch <see cref="AwayReturnJob"/> never tells of, since it has no window to read. Kept while the
    /// row is still away (<see cref="MeAwayController.PutAway"/> extends the same stretch); set to now where
    /// it was not.
    /// </summary>
    public DateTimeOffset? SpellStartedAt { get; set; }

    /// <summary>
    /// When <see cref="AwayReturnJob"/> last told, or stamped with nothing to tell, about the stretch that ended
    /// at <see cref="Until"/>. Null while the person is still away, or while this stretch has not been told yet.
    /// Cleared on every <see cref="MeAwayController.PutAway"/>, so an extended or a fresh stretch is told again.
    /// </summary>
    public DateTimeOffset? ReturnToldAt { get; set; }
}

/// <summary>
/// One decision listed on the "one message on return" <see cref="AwayReturnJob"/> sends - see
/// docs/hatch-in-slack.md, "While you are away". Written when the message is queued, so a later press of
/// <em>Keep all</em> answers exactly the decisions that were shown, however the Ballot has moved on since.
/// Unique on <see cref="Subject"/> and <see cref="QuestionId"/>, so a second run for the same message never
/// doubles a row.
/// </summary>
[Table("AwayReturnDecisions")]
public class EfHatchAwayReturnDecision
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The person the message was sent to.</summary>
    public required Guid PersonId { get; set; }

    /// <summary>The return message's own subject - see <see cref="AwayReturnJob.SubjectOf"/>.</summary>
    [MaxLength(EfHatchChatSubject.MaxSubjectLength)]
    public required string Subject { get; set; }

    public required long QuestionId { get; set; }

    /// <summary>When <em>Keep all</em> answered this one, or null while it is still open to a press.</summary>
    public DateTimeOffset? KeptAt { get; set; }
}

/// <summary>
/// One stretch of one person's work: from a clock-in to its clock-out. A row with
/// no <see cref="EndedAt"/> is the running session, and a person has at most one.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter. A person with no rows is not clocked in, which is what makes the
/// table safe to add to an installation that has people already. The one-running rule
/// is a unique partial index in <see cref="HatchContext"/>, so the database holds it.
/// </remarks>
[Table("WorkSessions")]
public class EfHatchWorkSession
{
    [Key]
    public Guid Id { get; set; }

    public required Guid PersonId { get; set; }

    public required DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>What the session was for, in a few words; null until a person says (HA-3247).</summary>
    [MaxLength(300)]
    public string? Purpose { get; set; }

    /// <summary>What the person wrote or did during the session; empty for a new one.</summary>
    public ICollection<EfHatchWorkSessionEntry> Entries { get; set; } = [];
}

/// <summary>The kinds of line a work session's log holds.</summary>
public static class WorkSessionEntryKind
{
    public const string Note = "note";

    public const string TodoMade = "todo_made";

    public const string TodoDone = "todo_done";

    public const int MaxLength = 16;
}

/// <summary>
/// One line in a work session's log: a note the person wrote while clocked in, or a todo
/// they made or finished. The id of a note is made by the device that wrote it, so a post
/// sent twice lands once.
/// </summary>
/// <remarks>
/// Deleting the session deletes its entries (a cascade in <see cref="HatchContext"/>), and
/// so does deleting the todo a line names. A line is the person's own, so it has no query
/// filter: it must outlast the todo leaving their sight. What the todo is called is read
/// through the filtered issues, so a todo they cannot see reads as none (HA-3280).
/// </remarks>
[Table("WorkSessionEntries")]
public class EfHatchWorkSessionEntry
{
    [Key]
    public Guid Id { get; set; }

    public required Guid WorkSessionId { get; set; }

    public EfHatchWorkSession? WorkSession { get; set; }

    [MaxLength(WorkSessionEntryKind.MaxLength)]
    public required string Kind { get; set; }

    public required DateTimeOffset At { get; set; }

    [MaxLength(EfHatchComment.MaxBodyLength)]
    public string? Text { get; set; }

    /// <summary>The todo a <c>todo_made</c> or <c>todo_done</c> line is about; null on a note.</summary>
    public long? TodoId { get; set; }

    public EfHatchIssue? Todo { get; set; }
}

/// <summary>The steps a person can have each session's hours rounded to (HA-3255).</summary>
public static class WorkRoundingStep
{
    public const string None = "none";

    public const string Quarter = "quarter";

    public const string Half = "half";

    public const int MaxLength = 16;

    public static bool IsKnown(string? step) => step is None or Quarter or Half;

    /// <summary>The step in whole seconds; 0 for <see cref="None"/>.</summary>
    public static int Seconds(string step) => step switch
    {
        Quarter => 900,
        Half => 1800,
        _ => 0,
    };
}

/// <summary>
/// The step one person has each session's hours rounded to. A person with no row
/// rounds nothing, which is what makes the table safe to add to an installation that
/// has people already.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonRoundings")]
public class EfHatchPersonRounding
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid PersonId { get; set; }

    /// <summary>One of <see cref="WorkRoundingStep"/>.</summary>
    [MaxLength(WorkRoundingStep.MaxLength)]
    public required string Step { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>The pages Hatch remembers a person's last visit to, and nothing else.</summary>
public static class PersonVisitPage
{
    public const string Ambitions = "ambitions";

    public const string Readiness = "readiness";

    public const int MaxLength = 32;
}

/// <summary>
/// When one person last opened one page. Written by <c>PUT /api/me/visits/ambitions</c>,
/// read by the Ambitions page's "since you last looked" section. A person with no
/// row has not looked yet, which is what makes the table safe to add to an
/// installation that has people already.
/// </summary>
/// <remarks>
/// Keyed by person and page, set with <c>HasKey</c> in <see cref="HatchContext"/>.
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one; it names no project, so it has no
/// query filter.
/// </remarks>
[Table("PersonVisits")]
public class EfHatchPersonVisit
{
    public Guid PersonId { get; set; }

    /// <summary>One of <see cref="PersonVisitPage"/>.</summary>
    [MaxLength(PersonVisitPage.MaxLength)]
    public required string Page { get; set; }

    public required DateTimeOffset VisitedAt { get; set; }
}

/// <summary>
/// One project's logo, stored as bytes in Postgres rather than as a path into a
/// volume.
///
/// The size argument that usually rules this out does not apply: these are
/// small images, one per project, in a household. What does apply is that a
/// row and a file on a PVC can disagree - a restored database pointing at a
/// logo that is not there is a failure mode with no obvious symptom - whereas
/// bytes in the row ride the existing backup and the disaster-recovery path
/// unchanged. No new volume, no new backup story.
///
/// Its own table, keyed by ProjectId, so that listing projects never drags the
/// blobs along: EF has no way to project a column out of an entity that is
/// always loaded, and the Projects page reads every row.
/// </summary>
[Table("ProjectLogos")]
public class EfHatchProjectLogo
{
    /// <summary>Both the primary key and the foreign key - one logo per project, enforced by the schema rather than by the code that writes it.</summary>
    [Key]
    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>The image exactly as it was accepted. Not re-encoded: what was validated is what is served, so there is no second format to reason about.</summary>
    public required byte[] Bytes { get; set; }

    /// <summary>
    /// Sniffed from the bytes, never taken from the request's Content-Type. A
    /// client that says PNG and sends HTML is describing an attack, not a
    /// picture.
    /// </summary>
    [MaxLength(64)]
    public required string ContentType { get; set; }

    /// <summary>
    /// When these bytes were stored. Serves as the logo's ETag, which is what
    /// lets the board point an &lt;img&gt; at a stable URL and still see a
    /// new upload immediately.
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One project's ladder: its stages and levels, each as the JSON text a
/// <see cref="global::Hatch.Contracts.LadderDto"/> serialises to. One row per
/// project, keyed the way <see cref="EfHatchProjectLogo"/> is.
/// </summary>
[Table("ProjectLadders")]
public class EfHatchProjectLadder
{
    /// <summary>Both the primary key and the foreign key - one ladder per project, enforced by the schema.</summary>
    [Key]
    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>jsonb; a <see cref="global::Hatch.Contracts.LadderDto.Stages"/> dictionary, serialised.</summary>
    public required string Stages { get; set; }

    /// <summary>jsonb; a <see cref="global::Hatch.Contracts.LadderDto.Levels"/> dictionary, serialised.</summary>
    public required string Levels { get; set; }

    /// <summary>
    /// Rises by one on every write. A concurrency token: a write naming a
    /// version that is no longer current loses its <c>SaveChanges</c> to
    /// <c>DbUpdateConcurrencyException</c> rather than a race, the same way
    /// <see cref="EfHatchProject.NextIssueNumber"/> protects the issue mint.
    /// </summary>
    [ConcurrencyCheck]
    public required int Version { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Who last wrote it, kept as text so it still reads after the person or key is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string UpdatedBy { get; set; }
}

/// <summary>
/// A request to change one project's ladder, filed by a session that may not write it and waiting for an owner
/// to decide. It holds the whole ladder proposed and the one it was based on, so a later page can say what was
/// asked for after the ladder has moved on, and it outlives the ticket that prompted it (<see cref="IssueId"/>
/// goes null with the ticket).
/// </summary>
[Table("LadderProposals")]
[Index(nameof(ProjectId), nameof(State), nameof(CreatedAt))]
public class EfHatchLadderProposal
{
    public const int MaxStateLength = EfHatchPlaybookProposal.MaxStateLength;

    public const string Pending = EfHatchPlaybookProposal.Pending;
    public const string Approved = EfHatchPlaybookProposal.Approved;
    public const string Rejected = EfHatchPlaybookProposal.Rejected;

    public static readonly string[] States = EfHatchPlaybookProposal.States;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    public required string Reason { get; set; }

    /// <summary>The ticket the session was working, or null once it is deleted - the proposal stays.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    [MaxLength(MaxStateLength)]
    public required string State { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null while <see cref="State"/> is <see cref="Pending"/>.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public string? DecidedBy { get; set; }

    /// <summary>jsonb; the whole ladder proposed, a <see cref="global::Hatch.Contracts.LadderDto"/> serialised, normalised.</summary>
    public required string Proposed { get; set; }

    /// <summary>jsonb; the ladder it was based on, or null for none.</summary>
    public string? Before { get; set; }

    /// <summary>The ladder's version the proposer read, 0 for none. The proposal is out of date once the ladder is at another.</summary>
    public required int BasedOnVersion { get; set; }
}

/// <summary>
/// What a person wrote for one project's progress report. The report is built
/// from figures and is never stored; this is the one thing in it a person
/// writes. One per project and no history: saving replaces it, and clearing it
/// removes the row.
/// </summary>
[Table("ProjectReportNotes")]
public class EfHatchProjectReportNote
{
    /// <summary>Both the primary key and the foreign key - one note per project, enforced by the schema.</summary>
    [Key]
    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>Plain text, trimmed, and served as stored. No reader renders it as markdown or HTML.</summary>
    [MaxLength(global::Hatch.Contracts.ProjectReportNoteRequest.MaxLength)]
    public required string Note { get; set; }

    /// <summary>The name of the person who last saved it, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string WrittenBy { get; set; }

    /// <summary>When it was last saved, also where the words did not change. A report carries the note only where this falls inside its period.</summary>
    public required DateTimeOffset WrittenAt { get; set; }
}

/// <summary>
/// A check that fails on a project's trunk and is not the fault of a change: a
/// session records it so the next one need not rediscover it. Many per project.
/// A record is never deleted - retiring stamps the three Retired fields, and a
/// retired record stays readable.
/// </summary>
[Table("ProjectKnownFailures")]
public class EfHatchProjectKnownFailure
{
    [Key]
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>The test or check named, one line, trimmed. Unique among a project's active records, ignoring case; the controller keeps that.</summary>
    [MaxLength(global::Hatch.Contracts.KnownFailureRequest.MaxName)]
    public required string Name { get; set; }

    /// <summary>Plain text: what it looks like and why it is unrelated to a change. Served as stored; no reader renders it as markdown or HTML.</summary>
    [MaxLength(global::Hatch.Contracts.KnownFailureRequest.MaxSummary)]
    public required string Summary { get; set; }

    /// <summary>The platform or environment it fails on, where it is not everywhere.</summary>
    [MaxLength(global::Hatch.Contracts.KnownFailureRequest.MaxWhere)]
    public string? Where { get; set; }

    /// <summary>How it was confirmed, for instance a ticket key and a command.</summary>
    [MaxLength(global::Hatch.Contracts.KnownFailureRequest.MaxEvidence)]
    public required string Evidence { get; set; }

    /// <summary>Who last recorded or re-confirmed it, kept as text so it still reads after the person or key is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string ConfirmedBy { get; set; }

    /// <summary>When it was last recorded or re-confirmed.</summary>
    public required DateTimeOffset ConfirmedAt { get; set; }

    /// <summary>Who retired it. Null while it is active.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? RetiredBy { get; set; }

    /// <summary>When it was retired. Null while it is active - this is what makes a record active.</summary>
    public DateTimeOffset? RetiredAt { get; set; }

    /// <summary>Why it was retired, where a reason was given.</summary>
    [MaxLength(global::Hatch.Contracts.KnownFailureRetireRequest.MaxNote)]
    public string? RetiredNote { get; set; }
}

/// <summary>
/// One test that needed a second try in one run of a project's checks. See <see cref="SecondTriesController"/>:
/// the rows are what says a test has done it twice, and which ticket holds it. Never pruned.
/// </summary>
[Table("SecondTries")]
[Index(nameof(Canonical), nameof(Case), nameof(RunId), IsUnique = true)]
[Index(nameof(ProjectId), nameof(Case))]
[Index(nameof(IssueId))]
public class EfHatchSecondTry
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The project the repository bound when the run was reported.</summary>
    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>The repository, in <see cref="RemoteIdentity"/>'s form.</summary>
    public required string Canonical { get; set; }

    [MaxLength(global::Hatch.Contracts.SecondTryCase.MaxName)]
    public required string Case { get; set; }

    [MaxLength(global::Hatch.Contracts.SecondTriesRequest.MaxRunId)]
    public required string RunId { get; set; }

    [MaxLength(global::Hatch.Contracts.SecondTriesRequest.MaxRunUrl)]
    public required string RunUrl { get; set; }

    [MaxLength(global::Hatch.Contracts.SecondTriesRequest.MaxBranch)]
    public string? Branch { get; set; }

    [MaxLength(global::Hatch.Contracts.SecondTryCase.MaxError)]
    public string? Error { get; set; }

    /// <summary>When the run finished, as reported, in UTC.</summary>
    public required DateTimeOffset RanAt { get; set; }

    /// <summary>When the board stored the row.</summary>
    public required DateTimeOffset RecordedAt { get; set; }

    /// <summary>The ticket this run is on. Null until there is one, and again if that ticket is deleted.</summary>
    public long? IssueId { get; set; }

    public EfHatchIssue? Issue { get; set; }

    /// <summary>Whether storing this row filed a new bug. One row per bug, which is what the daily limit counts.</summary>
    public bool Filed { get; set; }
}

/// <summary>
/// A person set a runner aside from one project's train: it may not drive that
/// project until a person puts it back, which deletes the row. Unlike a
/// pass-over, which the board forgets when the head changes, this lasts, and
/// it holds when no other runner can drive. One row per project and runner.
/// </summary>
[Table("ProjectRunnerAsides")]
public class EfHatchProjectRunnerAside
{
    [Key]
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>The runner's name, as its key names it - the name the election uses.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string Runner { get; set; }

    /// <summary>Who set it aside, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string SetBy { get; set; }

    /// <summary>When it was set aside.</summary>
    public required DateTimeOffset SetAt { get; set; }
}

/// <summary>
/// One file pasted or uploaded into a description or a comment, stored as
/// bytes in Postgres for the same reason <see cref="EfHatchProjectLogo"/> is:
/// bytes in the row ride the existing backup and the disaster-recovery path
/// unchanged, and a row cannot disagree with a file on a volume.
///
/// Belongs to no issue. The New issue dialog accepts a paste before the issue
/// has a key, so a file gets an id of its own and the markdown or the issue
/// that names it is the only pointer to it. Nothing collects an orphan.
/// </summary>
[Table("Attachments")]
public class EfHatchAttachment
{
    [Key]
    public Guid Id { get; set; }

    /// <summary>The file exactly as it was accepted. Not re-encoded: what was validated is what is served.</summary>
    public required byte[] Bytes { get; set; }

    /// <summary>
    /// Sniffed for an image, declared otherwise - see
    /// <see cref="EfHatchProjectLogo.ContentType"/>.
    /// </summary>
    [MaxLength(255)]
    public required string ContentType { get; set; }

    /// <summary>The name it is served under. For an image, <c>image.&lt;ext&gt;</c>, from the sniffed type.</summary>
    [MaxLength(255)]
    public required string FileName { get; set; }

    /// <summary>The byte count, kept alongside the bytes rather than computed, so a listing never has to load them.</summary>
    public required long Size { get; set; }

    /// <summary>
    /// A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="EfHatchIssue.AssigneePersonId"/> is one: Hatch owns its own
    /// schema and its own migration history, and a constraint from a module
    /// into <c>public.People</c> is the compile-time coupling Modules/README.md
    /// exists to prevent.
    /// </summary>
    public Guid? CreatedById { get; set; }

    /// <summary>The project this attachment belongs to, or null - see this type's own <c>ProjectId</c>/<c>Project</c> FK config in HatchContext.</summary>
    public int? ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One column on the board. Global rather than per-project - the board shows
/// every project at once, so a per-project status set would have no column to
/// put a foreign issue in.
///
/// Rows rather than an enum because the operator reorders and renames them from
/// the Statuses page, and an enum would make "add a review column" a deploy.
/// </summary>
internal static class HexColor
{
    private static readonly Regex Shape =
        new("^#[0-9a-f]{6}$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    public static bool IsValid(string? color) => color is not null && Shape.IsMatch(color);

    public static string Normalize(string color) => color.Trim().ToLowerInvariant();
}

[Table("Statuses")]
[Index(nameof(Name), IsUnique = true)]
public class EfHatchStatus
{
    public const int MaxNameLength = 60;
    public const int MaxColorLength = 7;

    /// <summary>What a column with nothing said about it wears: the neutral grey of a fact, not of a warning.</summary>
    public const string DefaultColor = "#6b7280";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    /// <summary>
    /// Left-to-right column order. Sparse on purpose (the seed is 10/20/30/40)
    /// so inserting a column between two is a single write rather than a
    /// renumber - the same trick <see cref="EfHatchIssue.Rank"/> plays a size
    /// up.
    /// </summary>
    public required int SortOrder { get; set; }

    /// <summary>
    /// Whether landing here means the work shipped. Nothing in the MVP reads
    /// this for behaviour except the importer (a checked box lands terminal);
    /// it is carried because "how much did we finish in March" is a query
    /// against the event log plus this flag, and a flag added later would be
    /// blank for every row that already exists.
    /// </summary>
    public bool IsTerminal { get; set; }

    /// <summary>
    /// Whether landing here means the work is parked: shelved, not shipped, and
    /// not coming back on its own.
    ///
    /// <para>A deferred column is not drawn on the board and has no drop target,
    /// so the only way into one is the issue page's status bar. That is
    /// deliberate: parking a ticket is a decision somebody makes about a
    /// particular ticket, not a lane work drifts into, and a column nobody can
    /// drag to is a column nothing lands in by accident.</para>
    ///
    /// <para>Separate from <see cref="IsTerminal"/> rather than a flavour of it
    /// because the two answer different questions. Terminal is "this shipped",
    /// which is what a dependency waits for and what a quarter is counted by.
    /// Deferred is "stop counting this", which takes the work out of the
    /// denominator without ever claiming it was done - see
    /// <see cref="Rollup"/>.</para>
    ///
    /// <para>Both flags on one column is not refused. It would mean a column
    /// that ships work and hides it from the board at once, which is a strange
    /// thing to want and an easy thing to undo; the reads that care take
    /// deferred first, so such a column behaves as a parked one.</para>
    /// </summary>
    public bool IsDeferred { get; set; }

    /// <summary>
    /// Whether this column is in the WIP section: the lane the operator wants
    /// bounded. Read only where the column is neither <see cref="IsDeferred"/>
    /// nor <see cref="IsTerminal"/> - see <see cref="Wip"/>, which is the one
    /// place that says which columns count - and written only by
    /// <see cref="WipController"/>, never through <see cref="StatusPatchRequest"/>
    /// or <see cref="StatusCreateRequest"/>: the key-writable status route must
    /// not be able to reach a flag the WIP limit is measured against.
    /// </summary>
    public bool IsWip { get; set; }

    /// <summary>
    /// Whether an express issue standing here is carried on to the next column
    /// with no session, as long as it has no unanswered question - see
    /// <see cref="EfHatchIssue.PreApproval"/>.
    ///
    /// <para>Not a "whose column is this" flag: that stays derived from the
    /// playbook matrix, for the reasons <c>docs/hatch.md</c> (<em>Status</em>)
    /// argues. This box only says which columns an express issue is carried
    /// past; who works the columns it lands in is unaffected.</para>
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutExpressSkips"/>) for the same reason
    /// as <see cref="EfHatchIssue.PreApproval"/>: it decides which gates the loop
    /// may pass unattended, and that is a playbook's kind of power.</para>
    /// </summary>
    public bool ExpressSkips { get; set; }

    /// <summary>
    /// Whether a child standing here is carried on to the next column with no
    /// session while its parent stands in the implementation column - see
    /// <see cref="EfHatchIssue"/>'s parent/child relationship.
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutParentPulls"/>) for the same reason as
    /// <see cref="ExpressSkips"/>: it decides which gates the loop may pass
    /// unattended, and that is a playbook's kind of power.</para>
    /// </summary>
    public bool ParentPulls { get; set; }

    /// <summary>
    /// The column an issue filed by a program is born in, rather than the
    /// leftmost one - see HA-195, the first thing that reads it. At most one
    /// column holds this; <see cref="StatusesController.PutAgentFiles"/> clears
    /// every other row when it sets one.
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutAgentFiles"/>) for the same reason as
    /// <see cref="ParentPulls"/>: it decides where a program's own issues enter
    /// the board, and that is a playbook's kind of power.</para>
    /// </summary>
    public bool AgentFiles { get; set; }

    /// <summary>
    /// The column where code gets written - see HAT-4, the first thing that
    /// reads it, through <c>Columns.Implementation</c>. At most one column holds
    /// this; <see cref="StatusesController.PutImplementation"/> clears every
    /// other row when it sets one. It is read only where the column is neither
    /// deferred nor terminal, so a tick left on a column that became either is
    /// carried as stored and ignored.
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutImplementation"/>) for the same reason
    /// as <see cref="AgentFiles"/>: it decides which move a dependency gates,
    /// and that is a playbook's kind of power.</para>
    /// </summary>
    public bool IsImplementation { get; set; }

    /// <summary>
    /// Who may move work into this column: an owner or approver of the
    /// issue's project - never a key, never a hop, never a dispatch. That gate
    /// is HA-293's own question; this flag only carries it.
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutProtected"/>) for the same reason as
    /// <see cref="ParentPulls"/>: it decides who may move work past this door,
    /// and that is a playbook's kind of power.</para>
    /// </summary>
    public bool IsProtected { get; set; }

    /// <summary>
    /// Whether the runner's poll merges an issue's pull request once it stands
    /// here, current and green, with no session - HA-289's epic.
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="StatusesController.PutMergesPullRequest"/>) for the same
    /// reason as <see cref="IsProtected"/>: it decides whose code merges
    /// unattended, and that is a playbook's kind of power. Ticking it requires
    /// <see cref="IsProtected"/> already on, enforced by the routes, not by
    /// this entity.</para>
    /// </summary>
    public bool MergesPullRequest { get; set; }

    /// <summary>
    /// Which runners may implement work standing in this column, as a jsonb
    /// array in the order they were written - normalised, case folded and
    /// deduplicated by <see cref="Hatch.Contracts.RunnerTags"/> before a tag
    /// ever reaches this column, the same way <see cref="EfHatchProject.RunnerTags"/>
    /// and <see cref="EfHatchIssue.RunnerTags"/> do. Empty, not null, so a
    /// column nobody has tagged reads back "[]" the same way <c>EnsureCreated</c>
    /// and every migrated row do. This is the column's *own* list, written
    /// only by the runner-tags route on the status (a later task of this
    /// ticket's parent), once that task lands - never a value inherited from
    /// a project or an issue.
    /// </summary>
    public string RunnerTags { get; set; } = "[]";

    /// <summary>
    /// The column's colour, as <c>#rrggbb</c>. A row rather than a lookup in
    /// the frontend for the same reason the name is a row: the operator invents
    /// columns, and a palette keyed on the four names shipped here would leave
    /// "review" grey forever and would lose a column's colour the moment it was
    /// renamed.
    /// </summary>
    /// <remarks>
    /// Stored as a hex string rather than as a token name because the value has
    /// to survive a theme the operator has not chosen yet, and because a status
    /// picker that offers eight token names is a picker that says no to the
    /// ninth colour somebody wants.
    /// </remarks>
    [MaxLength(MaxColorLength)]
    public string Color { get; set; } = DefaultColor;

    /// <summary>
    /// Whether a string is a colour this will store. Six digits and a hash,
    /// deliberately narrow: three-digit shorthands, <c>rgb()</c> and named
    /// colours would all have to be normalised somewhere before a stylesheet or
    /// a contrast calculation could read them, and one shape stored is one
    /// shape to reason about.
    /// </summary>
    public static bool IsValidColor(string? color) => HexColor.IsValid(color);

    /// <summary>The stored form of a colour a client sent: lower case, so two spellings of one colour compare equal.</summary>
    public static string NormalizeColor(string color) => HexColor.Normalize(color);
}

/// <summary>
/// A unit of work - an epic, a story, a task, or a bug. The board's card, the
/// detail page's subject, and the thing Claude is handed a link to.
/// </summary>
/// <remarks>
/// The display key (<c>AER-12</c>) is deliberately not a column. It is
/// <c>Project.Key + "-" + Number</c>, computed at the edge, so there is exactly
/// one fact about a key stored anywhere and no chance of the two disagreeing
/// after a project rename that should never have been allowed anyway.
/// </remarks>
[Table("Issues")]
// The numbering backstop: whatever the retry loop in the create path does, the
// database will not hold two AER-12s.
[Index(nameof(ProjectId), nameof(Number), IsUnique = true)]
// The board's one query - every issue, ordered by column then rank.
[Index(nameof(StatusId), nameof(Rank))]
// The terminal columns' own query - what closed lately, column by column.
[Index(nameof(StatusId), nameof(ClosedAt))]
// The go-to lookup: a number prefix across every project reads one range per digit
// length, and the (ProjectId, Number) index above cannot serve a read with no project.
[Index(nameof(Number))]
public class EfHatchIssue
{
    public const int MaxTitleLength = 300;
    public const int MaxDescriptionLength = 200_000;
    /// <summary>The same limit as a description: it is a second text of the same kind.</summary>
    public const int MaxSpecificationLength = MaxDescriptionLength;
    public const int MaxTypeLength = 16;

    /// <summary>
    /// Room for a pull request URL. Generous against the forge URLs anybody
    /// actually pastes - a long branch name on a long repository path is a
    /// couple of hundred characters - and short enough that the column is not
    /// somewhere a description ends up by mistake.
    /// </summary>
    public const int MaxPullRequestUrlLength = 500;

    /// <summary>Room for the longest of <see cref="SourceKinds"/> and for one added later.</summary>
    public const int MaxSourceKindLength = 20;

    /// <summary>A few paragraphs of what was said: enough to recognise the ask, and no place to keep a transcript.</summary>
    public const int MaxSourceQuoteLength = 2_000;

    public const int MaxSourceLinkLength = 500;

    /// <summary>The meeting, channel or thread it came from: a name, not a transcript.</summary>
    public const int MaxSourceNameLength = 200;

    /// <summary>Where a todo's ask can have come from, as written on the wire.</summary>
    public static readonly string[] SourceKinds = ["meeting", "slack", "email", "other"];

    /// <summary>
    /// Room for <c>host:/path/to/checkout</c>, which is how a runner names
    /// itself. The same 240 a person's name takes, because it is the same kind
    /// of thing: a label somebody reads in a refusal.
    /// </summary>
    public const int MaxClaimRunnerLength = ClaimRequest.MaxRunnerLength;

    /// <summary>
    /// Room for a line of chatter. A sentence, not a log - what is stored is
    /// what a card draws under "working on it", and anything longer is
    /// truncated to this.
    /// </summary>
    public const int MaxClaimChatterLength = ClaimRequest.MaxChatterLength;

    /// <summary>
    /// The types, in the order a picker should offer them: every type but the
    /// todo, which is added to a list and is never filed, retyped or picked.
    /// Where "every type" is meant - a playbook that speaks for all of them, a
    /// report's filter - it is this set that is meant. Declared before
    /// <see cref="Types"/>, which is built from it.
    /// </summary>
    public static readonly string[] BoardTypes = ["ambition", "epic", "reflection", "brainstorm", "screening", "shaping", "work", "story", "task", "bug"];

    /// <summary>
    /// The types a changelog leaves out: they ship nothing, so closing one is
    /// no news. Every place that lists, announces or files for a changelog asks
    /// this one rule. In a query use <c>!LeftOutOfChangelog.Contains(i.Type)</c>,
    /// which translates to SQL; <see cref="InChangelog"/> is for a loaded row.
    /// </summary>
    public static readonly string[] LeftOutOfChangelog = ["screening", "shaping"];

    /// <summary>Whether a changelog lists an issue of this type.</summary>
    public static bool InChangelog(string? type) => type is null || !LeftOutOfChangelog.Contains(type);

    /// <summary>The type of an issue that lives on a list and never on a board.</summary>
    public const string Todo = "todo";

    /// <summary>Every type an issue row can hold: the board's own and the todo.</summary>
    public static readonly string[] Types = [.. BoardTypes, Todo];

    /// <summary>Whether this is one of <see cref="BoardTypes"/>.</summary>
    public static bool IsBoardType(string? type) => type is not null && BoardTypes.Contains(type);

    /// <summary>
    /// Which parents each type may take. Advisory shape rather than a
    /// hierarchy: every issue may also have no parent at all, which is the
    /// ordinary state of a freshly captured bug. A task may also hang directly
    /// under an epic: the model permits more than the planning habit (an epic
    /// takes stories, a story takes tasks) uses.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> LegalParentTypes =
        new Dictionary<string, string[]>
        {
            ["ambition"] = [],
            // A brainstorm files epics by filedFromKey, never as children: it hangs under nothing, and no type lists it.
            ["brainstorm"] = [],
            // A screening reads pitches from outside and files nothing under itself: it hangs under nothing, and no type lists it.
            ["screening"] = [],
            // A shaping drafts an area's next levels and files nothing under itself: it hangs under nothing, and no type lists it.
            ["shaping"] = [],
            // A work ticket hangs under another work ticket at any depth, or under an epic or a reflection.
            ["work"] = ["work", "epic", "reflection"],
            ["epic"] = ["epic", "reflection", "ambition"],
            ["reflection"] = ["epic"],
            ["story"] = ["work", "epic", "reflection"],
            ["task"] = ["work", "story", "bug", "epic", "reflection"],
            ["bug"] = ["work", "epic", "story", "reflection"],
            // A todo hangs under nothing, and no type lists it as a parent.
            ["todo"] = [],
        };

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>The <c>12</c> in <c>AER-12</c>, serial within the project and never reused.</summary>
    public required int Number { get; set; }

    [MaxLength(MaxTypeLength)]
    public required string Type { get; set; }

    [MaxLength(MaxTitleLength)]
    public required string Title { get; set; }

    /// <summary>
    /// Markdown, stored exactly as typed. Rendered by the client
    /// (<c>marked</c> + <c>dompurify</c>, the pair the docs app already
    /// bundles), never by the server - so what the database holds is what
    /// somebody wrote, and a change of renderer is a frontend change.
    /// </summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// A second text on the issue, for what Hatch has to say about it, kept
    /// apart from <see cref="Description"/> so a session never edits what a
    /// person wrote. Markdown, empty by default. Like the description it is
    /// left out of a scan and read only where the description is.
    /// </summary>
    public string Specification { get; set; } = "";

    /// <summary>
    /// Who last wrote <see cref="Description"/> - a person's or a key's name.
    /// Null means written before this column existed, composed by the board,
    /// or empty. It says who wrote the text last, and nothing of who wrote it
    /// first.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? DescriptionWrittenBy { get; set; }

    /// <summary>
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Person"/> or
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Key"/>: which kind of
    /// caller last wrote <see cref="Description"/>. Null wherever
    /// <see cref="DescriptionWrittenBy"/> is.
    /// </summary>
    [MaxLength(EfHatchComment.MaxAuthorKindLength)]
    public string? DescriptionWrittenByKind { get; set; }

    /// <summary>
    /// Who last wrote <see cref="Specification"/> - a person's or a key's
    /// name. Null means written before this column existed, or empty.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? SpecificationWrittenBy { get; set; }

    /// <summary>
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Person"/> or
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Key"/>: which kind of
    /// caller last wrote <see cref="Specification"/>. Null wherever
    /// <see cref="SpecificationWrittenBy"/> is.
    /// </summary>
    [MaxLength(EfHatchComment.MaxAuthorKindLength)]
    public string? SpecificationWrittenByKind { get; set; }

    /// <remarks>
    /// A concurrency token: every <c>UPDATE</c> of an issue row carries
    /// <c>AND "StatusId" = &lt;the value read&gt;</c>, so a request that read the
    /// column, and then wrote after another request had moved the issue, matches
    /// no row and throws <c>DbUpdateConcurrencyException</c>. The whole
    /// <c>SaveChanges</c> rolls back, so the loser writes no event and moves no
    /// task. Only this column, not the whole row (<c>xmin</c>): claim
    /// heartbeats, rank writes and <c>UpdatedAt</c> touches are not moves and
    /// must not refuse one. The merged route catches the loser and answers the
    /// gate's own 409 (<c>WorkController.MergedWork</c>); every other route's
    /// loser reaches <c>ConcurrentMoveFilter</c>, which answers a 409 too.
    /// </remarks>
    [ConcurrencyCheck]
    public required int StatusId { get; set; }
    public EfHatchStatus? Status { get; set; }

    /// <summary>
    /// The instant this issue last entered a terminal column, null while it stands
    /// in any other. A column kept by every write that changes <see cref="StatusId"/>
    /// - see <see cref="Columns.ClosedAt"/> - not a read computed from the event
    /// trail: the trail stays the record of history, and this is the board's and
    /// the search's fast answer.
    /// </summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>
    /// When a todo entered its list's inbox, null once it is placed in the rank (and always null on a board issue).
    /// A time, not a column: the todo stays in its open column and keeps its <see cref="Rank"/>, so the board and
    /// the list never disturb each other's order.
    /// </summary>
    public DateTimeOffset? InboxAt { get; set; }

    /// <summary>
    /// Titles this issue once had and no longer does, oldest first, one per
    /// line - see <see cref="Retitle"/>. Weighted B in <see cref="EfHatchIssueSearch.SearchVector"/>
    /// beside <see cref="Description"/>, so a search for words from a title
    /// this issue used to have still finds it. Never holds the current
    /// <see cref="Title"/>, and never the same title twice.
    /// </summary>
    public string PreviousTitles { get; set; } = "";

    /// <summary>
    /// The search vectors, on a split entity over this same row. Read only
    /// inside a search predicate or rank, as <c>i.Search!.SearchVector</c>;
    /// a whole load never selects them. Never assigned in code: it exists so a
    /// query can name the vectors, and EF drops the join for a table split.
    /// </summary>
    public EfHatchIssueSearch? Search { get; private set; }

    /// <summary>
    /// The epic above this story, or the story above this task. Nullable and
    /// usually null; validated server-side for existence, legal type
    /// pairing, and no cycles. It may stand in another project, except that a task
    /// cannot leave the project of a story or bug that shares one pull request.
    /// </summary>
    public long? ParentId { get; set; }
    public EfHatchIssue? Parent { get; set; }
    public ICollection<EfHatchIssue> Children { get; set; } = [];

    /// <summary>
    /// The issue whose session filed this one. Provenance only: nothing that
    /// gates work reads it, so it never holds, orders or blocks anything. It
    /// may name an issue in another project, as a dependency may, and a
    /// deleted source leaves it null.
    /// </summary>
    public long? FiledFromId { get; set; }
    public EfHatchIssue? FiledFrom { get; set; }
    public ICollection<EfHatchIssue> Filed { get; set; } = [];

    /// <summary>
    /// Position within the column. Sparse integers with 1024-sized gaps, so a
    /// drop between two cards is the midpoint and costs one UPDATE; when the
    /// gap closes the whole column is renumbered (see <c>RankService</c>).
    /// Lexorank strings were considered and rejected - string midpoint maths
    /// has sharp edges, and a column here holds tens of cards, not millions.
    /// </summary>
    public required long Rank { get; set; }

    /// <summary>
    /// The day this becomes workable, and nothing about it before then. An
    /// issue whose <c>ReadyAt</c> is in the future is folded off the board
    /// (<c>BoardPage</c>), which is what lets a ticket be filed the moment it is
    /// thought of rather than the moment it can be started: buy a certificate in
    /// September and the renewal appears next August on its own.
    /// </summary>
    /// <remarks>
    /// A gate, not a schedule. Nothing refuses to move a card that is not ready
    /// yet, and nothing checks this against <see cref="DueAt"/> - an issue ready
    /// after it is due is a mistake worth seeing on screen, not one worth a 400.
    /// </remarks>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Whether <see cref="ReadyAt"/>'s time of day was meant - see <see cref="IssueMoment"/>.</summary>
    public bool ReadyAtHasTime { get; set; }

    /// <summary>
    /// When it is owed. Drawn on the card as a chip that warms as the date
    /// approaches, and the field the eventual automatic prioritisation will
    /// sort on.
    /// </summary>
    /// <remarks>
    /// A date in the past is accepted without comment. Half of what a tracker
    /// is for is recording that something was due last Tuesday, and a form that
    /// argues about it is a form people stop telling the truth to.
    /// </remarks>
    public DateTimeOffset? DueAt { get; set; }

    /// <summary>Whether <see cref="DueAt"/>'s time of day was meant - see <see cref="IssueMoment"/>.</summary>
    public bool DueAtHasTime { get; set; }

    /// <summary>
    /// Where the work is being reviewed: an absolute http(s) URL, or null until
    /// something opens one. Held here so that "show me the pull request" is a
    /// link on the issue rather than a search through the comments for a URL
    /// somebody remembered to paste.
    /// </summary>
    /// <remarks>
    /// One URL rather than a list, deliberately. The field answers "where is
    /// this being reviewed <em>now</em>", and the question "what has it been"
    /// is already answered by the event log, which keeps every value this
    /// column has ever held. A list would be a second history beside that one,
    /// and worse than it.
    ///
    /// Not a foreign key to anything and not parsed for a host: Hatch has no
    /// opinion about whose forge an operator uses, and a column that only
    /// accepted one would be a fact about exactly one installation
    /// (docs/ethos.md).
    /// </remarks>
    [MaxLength(MaxPullRequestUrlLength)]
    public string? PullRequestUrl { get; set; }

    /// <summary>
    /// Who recorded <see cref="PullRequestUrl"/> - a person's or a key's name.
    /// Null means recorded before this column existed, or no url held.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? PullRequestRecordedBy { get; set; }

    /// <summary>
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Person"/> or
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Key"/>: which kind of
    /// caller recorded <see cref="PullRequestUrl"/>. Null means recorded
    /// before this column existed, or no url held.
    /// </summary>
    [MaxLength(EfHatchComment.MaxAuthorKindLength)]
    public string? PullRequestRecordedByKind { get; set; }

    /// <summary>
    /// When the pull request recorded on this issue was read as closed without
    /// merging, or null until it is. Set once and left alone - a runner's poll
    /// calls <c>/closed</c> every pass until a person acts, and the route that
    /// sets this must not write a duplicate event every time it is told the
    /// same thing twice.
    /// </summary>
    public DateTimeOffset? PullRequestClosedAt { get; set; }

    /// <summary>
    /// What the forge last said about whether the pull request recorded on this
    /// issue can merge, in Hatch's words (<see cref="MergeStates"/>) - or null
    /// until a runner has read an open pull request. Cleared with the url: what
    /// was read from one pull request says nothing about another.
    /// </summary>
    [MaxLength(16)]
    public string? PullRequestMergeState { get; set; }

    /// <summary>
    /// What the forge last said about reviews of the pull request recorded on
    /// this issue, in Hatch's words (<see cref="ReviewDecisions"/>) - or null
    /// until a runner has read an open pull request.
    /// </summary>
    [MaxLength(24)]
    public string? PullRequestReviewDecision { get; set; }

    /// <summary>
    /// The commit the pull request's branch stood at when it was last read, or
    /// null until a runner has read an open pull request. Says which commit the
    /// merge state and review decision are about.
    /// </summary>
    [MaxLength(EfHatchMergeCheck.MaxShaLength)]
    public string? PullRequestHeadSha { get; set; }

    /// <summary>
    /// The branch the pull request comes from, as a runner read it off the
    /// forge, or null until one has. The pull request is the only pointer to an
    /// issue's change, so this is the branch the merge check, the review and the
    /// merge look at - a branch merely named for the key is not looked for once
    /// it is known. Fixed for a pull request, so it moves only with the url:
    /// cleared with it, and never by a repeat read that says nothing.
    /// </summary>
    [MaxLength(ContributionRequest.MaxHeadBranchLength)]
    public string? PullRequestHeadBranch { get; set; }

    /// <summary>
    /// The branch the issue's pull request is on, which is the issue's change:
    /// the one its contribution recorded where it came from outside - but only
    /// while the contribution's pull request is the one recorded - else the one
    /// a runner read off the forge. Null before either is known, when the
    /// check falls back to a branch named for the key - the one case it does.
    /// Not stored; needs <see cref="Contribution"/> loaded to see a contribution's.
    /// </summary>
    public string? RecordedBranch =>
        RecordedBranches.Of(PullRequestUrl, Contribution?.PullRequestUrl, Contribution?.HeadBranch, PullRequestHeadBranch);

    /// <summary>
    /// When the head of the pull request last became the sha held in
    /// <see cref="PullRequestHeadSha"/>, or null until a runner has read an open
    /// pull request. Moves only with the sha, never with a repeat read, and is
    /// cleared with the url.
    /// </summary>
    public DateTimeOffset? PullRequestHeadSince { get; set; }

    /// <summary>
    /// When the pull request recorded on this issue was last read, or null until
    /// a runner has read an open pull request. Refreshed on a repeat, so a
    /// reader can tell a state that is current from one nobody has looked at
    /// since.
    /// </summary>
    public DateTimeOffset? PullRequestReadAt { get; set; }

    /// <summary>
    /// When the merge train last brought this issue's branch current, or null
    /// until it has. The train re-elects its head on every read, so this is how
    /// the board learns which row a build is running for. A mark only counts
    /// while <see cref="BroughtCurrentTrunkSha"/> is still the trunk sha the
    /// issue's own clean merge check reads - see <see cref="Dispatch.Train"/>.
    /// </summary>
    public DateTimeOffset? BroughtCurrentAt { get; set; }

    /// <summary>The trunk sha the branch was brought current to.</summary>
    [MaxLength(EfHatchMergeCheck.MaxShaLength)]
    public string? BroughtCurrentTrunkSha { get; set; }

    /// <summary>
    /// The model every agent increment dispatched for this issue runs on,
    /// whichever playbook speaks for the move - or null, which is every issue
    /// on a stock board and means "whatever the playbook says".
    /// </summary>
    /// <remarks>
    /// A playbook prices a transition, and that is the right unit almost
    /// always. What it cannot say is that <em>this</em> story is the hard one:
    /// the knob for that used to be a flag on one command at a terminal, which
    /// is no use at three in the morning when the loop is the only thing
    /// typing. So the fact lives on the ticket somebody looked at.
    ///
    /// It reaches this issue and nothing beneath it. An epic set to
    /// <c>opus</c> does not spend <c>opus</c> on its stories - a task that
    /// needs the big model says so itself, and the alternative is an
    /// expensive decision made once at the top of a tree and inherited by
    /// work nobody weighed.
    ///
    /// Sized by the playbook's own constants because it holds the playbook's
    /// own values, and validated by
    /// <see cref="EfHatchPlaybook.IsValidModel"/> - one definition of a legal
    /// model, so what an issue may be set to and what a playbook may be set
    /// to cannot drift apart. Writing it is closed to an API key
    /// (<see cref="IssuePlaybookController"/>) for the same reason writing a
    /// playbook is.
    /// </remarks>
    [MaxLength(EfHatchPlaybook.MaxModelLength)]
    public string? ModelOverride { get; set; }

    /// <summary>
    /// The thinking budget those increments run at, or null for the
    /// playbook's - independent of <see cref="ModelOverride"/> in both
    /// directions, because "this one is subtle" and "this one is large" are
    /// different complaints about a ticket.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)]
    public string? EffortOverride { get; set; }

    /// <summary>
    /// A pick of model tier for the moves that leave a column left of the
    /// implementation column - the planning side. A tier word, one of
    /// <see cref="ModelLadder.Picks"/>, or null for none. Dispatch runs such a
    /// move on it only where it is lower than the playbook row's model - see
    /// <see cref="Dispatch.Resolve"/>.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)]
    public string? PlanningModel { get; set; }

    /// <summary>The effort of the planning pick, or null for none. See <see cref="PlanningModel"/>.</summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)]
    public string? PlanningEffort { get; set; }

    /// <summary>Who last changed either planning field, as a name. Null until the first change.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? PlanningPickBy { get; set; }

    /// <summary>
    /// A person's pick of model tier for the moves that leave the
    /// implementation column or one right of it - the coding side. See
    /// <see cref="PlanningModel"/>.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)]
    public string? CodingModel { get; set; }

    /// <summary>The effort of the coding pick, or null for none. See <see cref="CodingModel"/>.</summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)]
    public string? CodingEffort { get; set; }

    /// <summary>Who last changed either coding field, as a name. Null until the first change.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? CodingPickBy { get; set; }

    /// <summary>
    /// <em>This one first.</em> Set by a person, honoured by both halves of
    /// Hatch: the board floats the card to the top of its column, and the
    /// dispatcher considers every issue at a higher level before anything at a
    /// lower one - see <see cref="Hatch.Contracts.PriorityLevels"/> for the
    /// six levels and their order.
    /// </summary>
    /// <remarks>
    /// <para>A sort key, not a gate. Every fold still applies exactly as it
    /// applies to any other issue - an open question, an unmet dependency, a
    /// ready date in the future, a live claim, a missing playbook, a person's
    /// name on the ticket and a terminal column all fold an expedited or
    /// emergency issue the same (<see cref="WorkController"/>). This changes
    /// the order candidates are <em>considered</em> in, and nothing else.</para>
    ///
    /// <para>Inheritance. Null is inherit: a level set on an ancestor is live
    /// on everything beneath that ancestor that sets none of its own - every
    /// child, every grandchild, down to the first descendant that carries a
    /// level of its own, where the walk stops. It is live, not copied: nothing
    /// is ever written onto a descendant's own row because an ancestor's
    /// changed, and nothing is written onto a child's row at filing because
    /// its parent happened to be Emergency that day. A real Normal is a level
    /// like any other and stops the walk the same as Emergency does; only
    /// inherit (null) passes through to the next ancestor.</para>
    ///
    /// <para>It is derived at read, not stored. <c>PriorityTree.Effective</c>
    /// walks this column live, on every <c>GetIssue</c> and every
    /// <c>SearchIssues</c>, to the nearest ancestor - including the issue
    /// itself - whose own level is set. Reparenting changes what an
    /// issue inherits at once, both ways: moved under an emergency epic, it
    /// reads emergency on the next request with no write of its own; moved back
    /// out, it reads whatever it reads next. There is nothing to reconcile,
    /// because there is nothing stored to be stale.</para>
    ///
    /// <para>Writing it is closed to an API key
    /// (<see cref="IssueExpediteController"/>) for the reason writing an
    /// assignee and a playbook is: priority decides what the loop reaches for
    /// first, so a key that could set one could put its own ticket at the front
    /// of every night. Reading is open, like everything else a dispatch needs -
    /// an agent is entitled to know why it was sent where it was sent.</para>
    /// </remarks>
    public int? Priority { get; set; }

    /// <summary>
    /// The person who set <see cref="Priority"/>, a bare <see cref="Guid"/> as
    /// <see cref="EfHatchProjectMember.PersonId"/> is. Null where the level is
    /// inherit, or where no person set it - a level set before this was
    /// recorded. A priority found on an ancestor in another project is honoured
    /// only while this person is live (<see cref="SetterAuthority"/>); inside
    /// its own project it is honoured with or without one.
    /// </summary>
    public Guid? PrioritySetBy { get; set; }

    /// <summary>
    /// The question a parked ticket waits for, or null. It may be on this ticket or on one below it.
    /// Cleared when the ticket is paused, so an old question is never shown for a new pause; lifting the
    /// pause leaves it. Cleared by the database where the question's comment is deleted.
    /// </summary>
    public long? WaitsForQuestionId { get; set; }
    public EfHatchComment? WaitsForQuestion { get; set; }

    /// <summary>
    /// The day a person meant to look at this parked ticket again, at UTC midnight, or null. It reads only while
    /// this ticket is paused and still has <see cref="WaitsForQuestionId"/>; it is set and cleared by
    /// <c>PUT .../look-again</c>. Cleared when the pause is lifted and when the ticket is paused again, so a day
    /// is never shown for a new pause. An answered question keeps it: the ticket is still parked.
    /// </summary>
    public DateTimeOffset? LookAgainOn { get; set; }

    /// <summary>
    /// When a session split this ticket off and parked it, while no person has seen it yet; null otherwise, and
    /// null for a split a person made. While it is set, the question in <see cref="WaitsForQuestionId"/> is on
    /// the Ballot though the ticket is parked. See <see cref="SplitUnseen"/>.
    /// </summary>
    public DateTimeOffset? SplitUnseenAt { get; set; }

    /// <summary>
    /// True while this ticket's pause is one a session made by splitting, and nobody has moved the priority since.
    /// Such a pause is honoured on a moved ticket in another project though no person stands behind it; no other
    /// keyless pause is. Separate from <see cref="SplitUnseenAt"/>, which clears once a person has seen the split
    /// while the pause stays. Cleared wherever the priority changes; undoing a part's lift of the pause brings it back.
    /// </summary>
    public bool PrioritySetBySplit { get; set; }

    /// <summary>
    /// When a person marked this ticket to be split, or null while it is not marked. Set and cleared by
    /// <see cref="IssueSplitRequestController"/>; ended by <see cref="SplitRequests.End"/> in the same save as
    /// whatever ended it. Never copied: a ticket made from this one by a split starts unmarked.
    /// </summary>
    public DateTimeOffset? SplitAskedAt { get; set; }

    /// <summary>
    /// The open question on this ticket that the mark names - the one the person wants answered by a split.
    /// Null exactly when <see cref="SplitAskedAt"/> is. Cleared by the database where the question is deleted.
    /// </summary>
    public long? SplitAskedQuestionId { get; set; }
    public EfHatchComment? SplitAskedQuestion { get; set; }

    /// <summary>
    /// A gate-passer, not a sort key - the opposite shape from
    /// <see cref="Priority"/>. An issue at <see cref="PreApprovalLevels.Express"/>
    /// or above is carried past a column marked <see cref="EfHatchStatus.ExpressSkips"/>
    /// with no session, as long as it has no unanswered question; every other
    /// fold still holds it exactly as it holds any other issue
    /// (<see cref="WorkController"/>). It changes no order, on the board or in
    /// the queue.
    /// </summary>
    /// <remarks>
    /// <para>Set by a person
    /// (<see cref="IssuePreApprovalController"/>), for the same reason as
    /// <see cref="Priority"/>: it decides which gates the loop may pass
    /// unattended, and a key that could set it could carry its own ticket
    /// through the night unattended. Setting <see cref="PreApprovalLevels.PreApproved"/>
    /// is an approver's own act, so a key that could set it could approve its
    /// own ticket in advance - and lowering from it needs the same approver,
    /// because it is undoing that act.</para>
    ///
    /// <para>Inheritance. Null is inherit: a level set on an ancestor is live
    /// on everything beneath that ancestor that sets none of its own - every
    /// child, every grandchild, down to the first descendant that carries a
    /// level of its own, where the walk stops. It is live, not copied: nothing
    /// is ever written onto a descendant's own row because an ancestor's
    /// changed, and nothing is written onto a child's row at filing because
    /// its parent happened to be Express that day. A real None is a level like
    /// any other and stops the walk the same as Express does, so a ticket set
    /// to None by hand opts out from under an Express or Pre-approved parent;
    /// only inherit (null) passes through to the next ancestor.</para>
    ///
    /// <para>It is derived at read, not stored. <c>PriorityTree.EffectivePreApproval</c>
    /// walks this column live, on every <c>GetIssue</c> and every
    /// <c>SearchIssues</c>, to the nearest ancestor - including the issue
    /// itself - whose own level is set. Reparenting changes what an issue
    /// inherits at once, both ways: moved under a pre-approved epic, it reads
    /// pre-approved on the next request with no write of its own; moved back
    /// out, it reads whatever it reads next.</para>
    /// </remarks>
    public int? PreApproval { get; set; }

    /// <summary>
    /// The person who set <see cref="PreApproval"/>, a bare <see cref="Guid"/>
    /// as <see cref="EfHatchProjectMember.PersonId"/> is. Null where the level
    /// is inherit, or where no person set it: a level set before this was
    /// recorded, a trunk-failure bug's and a changelog task's. A real None records
    /// its setter like any other level. A level found on
    /// an ancestor in another project is honoured only while this person could
    /// set the same level on the descendant (<see cref="SetterAuthority"/>);
    /// inside its own project it is honoured with or without one.
    /// </summary>
    public Guid? PreApprovalSetBy { get; set; }

    /// <summary>
    /// The person who first moved this issue rightward across
    /// <see cref="Hatch.Api.Modules.Hatch.Columns.SendBack"/> - the column
    /// work gets started in. Null for a key's move, and null on an issue
    /// started before this was recorded: an event carries an actor's name,
    /// not an id, so there is nothing to backfill from.
    /// </summary>
    /// <remarks>
    /// The latest crossing overwrites it, both ways: sent back to To Do and
    /// started again, by the same person or another, this becomes whoever
    /// started it the second time. Set by <see cref="Starts"/>, the one
    /// helper every writer of <see cref="StatusId"/> that can move an issue
    /// right calls.
    /// </remarks>
    public Guid? StartedBy { get; set; }

    /// <summary>
    /// When this issue last crossed <see cref="Hatch.Api.Modules.Hatch.Columns.SendBack"/>
    /// rightward - set alongside <see cref="StartedBy"/> by every crossing,
    /// including a key's, which clears <see cref="StartedBy"/> but still
    /// starts the clock. Null only where no crossing has ever been recorded.
    /// </summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>
    /// Whether this issue's work prefers or requires a local model - a
    /// <see cref="Hatch.Contracts.LocalModelLevels"/> value: None, Prefer or
    /// Require. Its own row's level only; what the issue reads is the nearest
    /// ancestor's, including its own, that is not None.
    /// </summary>
    /// <remarks>
    /// <para>Inheritance. A level set here is live on everything beneath this
    /// issue that sets none of its own, down to the first descendant that
    /// carries a level of its own. It is live, not copied: nothing is written
    /// onto a descendant's row because an ancestor's changed. None on the way
    /// up is not a stop; the walk passes through it to the next ancestor.
    /// <c>PriorityTree.EffectiveLocalModel</c> does the walk, at read.</para>
    ///
    /// <para>Nothing in dispatch reads it yet: it is stored, served and shown,
    /// and no runner is chosen by it.</para>
    /// </remarks>
    public int LocalModel { get; set; }

    /// <summary>
    /// Whether a person has marked this issue for design - an idea they want
    /// designed before it is broken down. False until they do.
    /// </summary>
    /// <remarks>
    /// The issue's own and never inherited: a child under a designed parent
    /// reads false, so there is no effective value and no ancestor to name.
    /// Only a person sets it, through <see cref="IssueDesignController"/> or by
    /// naming it at filing. Nothing in dispatch reads it yet: it is stored and
    /// served.
    /// </remarks>
    public bool Design { get; set; }

    /// <summary>
    /// When <see cref="Design"/> was last turned on; null exactly when it is
    /// off.
    /// </summary>
    public DateTimeOffset? DesignedAt { get; set; }

    /// <summary>
    /// When the design for a <see cref="Design"/>-marked issue was finished;
    /// null while it is still to be designed. <see cref="DesignedAt"/> is when
    /// the issue was <em>marked</em>, so it cannot also say this.
    /// </summary>
    /// <remarks>
    /// Set by <c>POST /api/issues/{key}/designed</c>. Cleared when the mark is
    /// turned off, so a re-marked issue is designed again, and when a person
    /// changes the description, since the design answered the old one. A
    /// session's write to the Specification leaves it alone.
    /// </remarks>
    public DateTimeOffset? DesignDoneAt { get; set; }

    /// <summary>
    /// How far a session may change this issue's title - a
    /// <see cref="Hatch.Contracts.TitleLevels"/> value: Tidy, Rewrite or Locked.
    /// Tidy is zero, so every row that exists, and every row a filing that
    /// names no level writes, reads Tidy.
    /// </summary>
    /// <remarks>
    /// The issue's own and never inherited: a child under a locked parent reads
    /// Tidy. Only a person sets it, through its own route or by naming it at filing.
    /// Nothing keeps to it yet - it is stored,
    /// served and shown.
    /// </remarks>
    public int TitleLevel { get; set; }

    /// <summary>
    /// What the ticket is, whatever its type: a
    /// <see cref="Hatch.Contracts.Categories"/> value - none, feature or bug.
    /// None is zero, so every row filed before this existed reads none.
    /// </summary>
    /// <remarks>
    /// The issue's own. It is taken once at filing
    /// (<see cref="Hatch.Contracts.Categories.AtFiling"/>): changing a parent's
    /// category, or moving a ticket under another parent, changes no child. A
    /// person or a key sets it. A todo carries none.
    /// </remarks>
    public int Category { get; set; }

    /// <summary>
    /// True while this issue still carries a title the board composed itself -
    /// a weave's, a shaped draft's, a reflection's, a changelog task's, an
    /// overturn task's, a trunk-build bug's or a finding bug's - and nobody has
    /// retitled it since. False on every other issue, and on every row filed
    /// before the mark existed.
    /// </summary>
    /// <remarks>
    /// Set only at filing, by the eight paths that compose a title. Cleared by
    /// <see cref="Retitle"/> the first time the title actually changes, and never
    /// set again. It is no level: <see cref="TitleLevel"/> and this are
    /// independent, and setting one leaves the other as it was.
    /// </remarks>
    public bool TitleStandIn { get; set; }

    /// <summary>
    /// The chat service this issue was filed from, as the workspace names it, or
    /// null where it was filed any other way. Its brief says the description is a
    /// chat message rather than a written request.
    /// </summary>
    /// <remarks>
    /// Set only at filing, by <see cref="ChatMentionFiler"/>. Null on every row
    /// filed before the column existed.
    /// </remarks>
    [MaxLength(EfHatchChatWorkspace.MaxProviderLength)]
    public string? ChatProvider { get; set; }

    /// <summary>
    /// The name of the channel it was filed from, as it read then. Null wherever
    /// <see cref="ChatProvider"/> is, and where neither the service nor the room
    /// could name the channel.
    /// </summary>
    [MaxLength(MaxChatChannelNameLength)]
    public string? ChatChannelName { get; set; }

    public const int MaxChatChannelNameLength = 200;

    /// <summary>
    /// Why the upgrade left this issue's description whole - one of the words in
    /// <see cref="Hatch.Contracts.LeftWholeReasons"/> - or null. Null on every
    /// issue filed so far and on every issue any path files.
    /// </summary>
    /// <remarks>
    /// No route sets it; only the upgrade writes it. Cleared, with
    /// <see cref="LeftWholeName"/>, by <see cref="ClearLeftWhole"/> the first time
    /// a person changes the description.
    /// </remarks>
    [MaxLength(32)]
    public string? LeftWholeReason { get; set; }

    /// <summary>
    /// The name in the history that made the upgrade leave the description whole.
    /// Set beside <c>unknown_writer</c> and <c>shared_name</c>, null beside the
    /// other two reasons and wherever <see cref="LeftWholeReason"/> is null.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? LeftWholeName { get; set; }

    /// <summary>
    /// Takes the left-whole mark off. Called where a person changes the
    /// description, in the same save as the <c>redescribed</c> event, and only
    /// once the text has actually changed. It assigns no description.
    /// </summary>
    public void ClearLeftWhole()
    {
        LeftWholeReason = null;
        LeftWholeName = null;
    }

    /// <summary>
    /// Which runners may implement this issue, as a jsonb array in the order
    /// they were written - normalised, case folded and deduplicated by
    /// <see cref="Hatch.Contracts.RunnerTags"/> before a tag ever reaches this
    /// column, the same way <see cref="EfHatchProject.RunnerTags"/> does. Empty,
    /// not null, so an issue nobody has tagged reads back "[]" the same way
    /// <c>EnsureCreated</c> and every migrated row do. This is the issue's
    /// *own* list, written only by the runner-tags route on the issue (a later
    /// task of this ticket's parent) - never a value inherited from the
    /// project and copied into the column.
    /// </summary>
    public string RunnerTags { get; set; } = "[]";

    /// <summary>
    /// Whether this story's or bug's tasks share its branch and one pull
    /// request. Null inherits the project's default
    /// (<see cref="EfHatchProject.OnePullRequest"/>), true is on, false is off.
    /// Meaningful on a story or a bug only; <see cref="IssueOnePrController"/> refuses
    /// any other type.
    /// </summary>
    /// <remarks>
    /// Open to agent keys, unlike <see cref="Priority"/> and
    /// <see cref="PreApproval"/>: it decides how work is branched, not which
    /// gates the loop may pass unattended, and a story's author is the one who
    /// knows whether its tasks build on one another. It is locked once any
    /// descendant has started (<see cref="IssueOnePrController"/>): work begun
    /// on one branch cannot be moved onto the other.
    ///
    /// Derived at read, never copied: <c>PriorityTree.EffectiveOnePr</c> walks
    /// to the nearest story or bug at or above an issue and answers with that parent's
    /// own value, else the project's.
    /// </remarks>
    public bool? OnePullRequest { get; set; }

    /// <summary>
    /// A person's override of who works this issue: null inherits the
    /// nearest ancestor's own value, else agent. True is human - a person
    /// does this one, and no runner picks it up - false is agent, which
    /// stops the walk even under a human ancestor so a child can opt back
    /// out. See <see cref="IssueHumanWorkController"/> and
    /// <c>PriorityTree.EffectiveHumanWork</c>, which derives the live value
    /// at read and never copies it: reparenting changes it at once.
    /// </summary>
    public bool? HumanWork { get; set; }

    /// <summary>
    /// True only beside <see cref="HumanWork"/> true, else null: the person
    /// who set it says it is worked locally, outside the runners. Every reader
    /// that asks only "is it human work" is right about a local issue without
    /// a change; the name <c>local</c> and its sentence read this mark. Written
    /// only by <c>HumanWorkWrites.Stage</c>, which keeps the two in step.
    /// </summary>
    public bool? HumanWorkLocal { get; set; }

    /// <summary>
    /// What to do, on a ticket a person will do: one or two sentences, trimmed, up to
    /// <see cref="HumanNoteDto.MaxDo"/> characters. Null where nobody wrote it. One of three
    /// parts of the human note, written together by <c>HumanNoteWrites</c>. Information and not
    /// permission: it changes nothing about who works the ticket, and the ticket keeps it when it
    /// stops being human work.
    /// </summary>
    public string? HumanNoteDo { get; set; }

    /// <summary>
    /// About how long it takes a person, in minutes, <see cref="HumanNoteDto.MinMinutes"/> to
    /// <see cref="HumanNoteDto.MaxMinutes"/>, or null where nobody said. Part of the human note.
    /// </summary>
    public int? HumanNoteMinutes { get; set; }

    /// <summary>
    /// What the ticket is done with, up to <see cref="HumanNoteDto.MaxWith"/> characters, or null:
    /// tickets of one project with the same words, in any case, are done in one sitting. Part of
    /// the human note.
    /// </summary>
    public string? HumanNoteWith { get; set; }

    /// <summary>
    /// The sentence or two the changelog shows for this issue when it is
    /// finished, or null where nobody has written one. Markdown, stored as
    /// typed and trimmed. Written by a person at any time, or by a key under
    /// the issue's live claim - <see cref="IssueReleaseNoteController"/> is the
    /// only way in, and <c>IssuePatchRequest</c> deliberately carries no
    /// field for it. The cap is the API's (<c>ReleaseNoteRequest.MaxLength</c>),
    /// not the column's.
    /// </summary>
    public string? ReleaseNote { get; set; }

    /// <summary>
    /// Why running this issue (and everything beneath it) is dangerous, or null
    /// where it is not flagged - there is no separate boolean. Trimmed. Written
    /// only by <see cref="IssueDangerousController"/>; <c>IssuePatchRequest</c>,
    /// create and the bulk endpoint carry no field for it. The cap is the API's
    /// (<c>DangerousRequest.MaxLength</c>), not the column's. A row reads the
    /// nearest flagged ancestor's reason when it has none of its own - see
    /// <c>PriorityTree.EffectiveDangerous</c>.
    /// </summary>
    public string? Dangerous { get; set; }

    /// <summary>
    /// Why this issue finished with no code, or null where it has not declared
    /// that - there is no separate boolean. Trimmed. Written only by
    /// <see cref="IssueNoCodeController"/>, and cleared by the rules in
    /// <see cref="NoCode"/>; <c>IssuePatchRequest</c>, create and the bulk
    /// endpoint carry no field for it. The cap is the API's
    /// (<c>NoCodeRequest.MaxLength</c>), not the column's.
    /// </summary>
    public string? NoCode { get; set; }

    /// <summary>When <see cref="NoCode"/> was declared; null exactly when it is.</summary>
    public DateTimeOffset? NoCodeAt { get; set; }

    /// <summary>
    /// Why this issue's plan only buys time, or null where it is not marked a
    /// stopgap - there is no separate boolean. Trimmed. Written only by
    /// <see cref="IssueStopgapController"/>; <c>IssuePatchRequest</c>, create
    /// and the bulk endpoint carry no field for it. The cap is the API's
    /// (<c>StopgapRequest.MaxLength</c>), not the column's. Moving the ticket
    /// does not clear it. See <see cref="Stopgap"/>.
    /// </summary>
    public string? Stopgap { get; set; }

    /// <summary>
    /// The issue that fixes the cause a stopgap only covers. Null on an issue
    /// that is not a stopgap, and on a stopgap with no cause yet; a deleted
    /// cause leaves it null. Always the issue's own priority, never itself.
    /// </summary>
    public long? StopgapCauseId { get; set; }
    public EfHatchIssue? StopgapCause { get; set; }

    /// <summary>
    /// The title of a pull request that is written and waiting to be opened, or
    /// null where there is none. The <c>WaitingPr*</c> columns are one record:
    /// set together and cleared together. Written only by
    /// <see cref="IssueWaitingPullRequestController"/>, and cleared by
    /// <see cref="WaitingPullRequest"/> when a pull request url is recorded.
    /// The caps are the API's, not the columns'.
    /// </summary>
    public string? WaitingPrTitle { get; set; }

    /// <summary>The body of the waiting pull request, up to the GitHub body limit.</summary>
    public string? WaitingPrBody { get; set; }

    /// <summary>The branch the waiting pull request is to be opened from.</summary>
    public string? WaitingPrBranch { get; set; }

    /// <summary>The commit the branch stood at when the pull request was written.</summary>
    public string? WaitingPrSha { get; set; }

    /// <summary>The remote of the repository the branch is in, as <c>hatch landed</c> sends it; a project can bind several.</summary>
    public string? WaitingPrRemote { get; set; }

    /// <summary>The name that wrote it: the caller of the write, never sent by the client.</summary>
    public string? WaitingPrRunner { get; set; }

    /// <summary>Why it could not be opened where it was written.</summary>
    public string? WaitingPrWhy { get; set; }

    /// <summary>When the waiting pull request was last written or replaced.</summary>
    public DateTimeOffset? WaitingPrAt { get; set; }

    /// <summary>
    /// When an increment last left this ticket where it found it. Null for
    /// the overwhelming majority of issues.
    /// </summary>
    public DateTimeOffset? StalledAt { get; set; }

    /// <summary>
    /// One sentence saying why, capped the way <see cref="ClaimChatter"/> is.
    /// </summary>
    [MaxLength(MaxClaimChatterLength)]
    public string? StalledWhy { get; set; }

    /// <summary>
    /// A person has said the loop is to keep off this ticket until they say
    /// otherwise.
    /// </summary>
    public bool Held { get; set; }

    /// <summary>
    /// How many of an epic's stories may be in progress at once. Means
    /// something on an epic and nothing on any other type; null is no
    /// limit - as many at once as the board's other rules allow.
    /// </summary>
    /// <remarks>
    /// Written only through <see cref="IssueWipLimitController"/>, by a person
    /// and never a key - the same reason <see cref="WipController"/>'s limits
    /// are: a key that could raise its own epic's ceiling could pull more of
    /// its own stories into progress at once. HA-112 is what holds stories to
    /// it; this field is only the setting.
    /// </remarks>
    public int? WipLimit { get; set; }

    /// <summary>
    /// What an ambition may cost, in dollars to the cent. Means something on an
    /// ambition and nothing else; null is no budget, and nothing asks for one.
    /// </summary>
    /// <remarks>
    /// Written only through <see cref="IssueBudgetController"/>, by a person and
    /// never a key: a key that could raise its own ceiling is no ceiling. What
    /// has been spent is not held here - <see cref="AmbitionBudget"/> adds it up
    /// on each read.
    /// </remarks>
    public decimal? BudgetUsd { get; set; }

    // ---- The claim ----
    //
    // A lease on this issue held by a running dispatcher: taken before an
    // increment, refreshed while it runs, released after it, and expiring on
    // its own when the runner dies. Seven columns on the issue row rather than
    // a table of their own, because a claim is a fact about the issue with at
    // most one of it at a time - and because taking one is then a single
    // conditional UPDATE against a row the dispatcher is already reading.
    //
    // Expiry is lazy and there is no sweeper. A claim is dead when
    // <see cref="ClaimHeartbeatAt"/> is older than the TTL, which is a
    // predicate every reader evaluates (see IssueClaims.IsLive); nothing has to
    // run for a dead runner's ticket to become claimable again. The columns are
    // left as they are until somebody takes the lease over, so the trail of who
    // last held it survives the lease itself.
    //
    // There is deliberately no index on ClaimHeartbeatAt, and nobody should add
    // one on a hunch. The predicate is only ever evaluated against rows already
    // selected by the board's own (StatusId, Rank) index or by primary key, and
    // this table holds hundreds of rows.

    /// <summary>
    /// The fencing token, or null where nothing holds this issue. A heartbeat
    /// or a release presenting a token that is not this one is refused, which
    /// is what keeps a runner whose lease expired mid-increment from clearing
    /// the lease that replaced it.
    /// </summary>
    /// <remarks>
    /// Never leaves the server on a board read - see <see cref="IssueClaimDto"/>.
    /// It is a capability, not a fact about the issue, and a card carrying it
    /// would let anyone holding a board read steal or refresh a lease.
    /// </remarks>
    public Guid? ClaimToken { get; set; }

    /// <summary>
    /// Who holds it, as a name rather than a foreign key - the same column
    /// shape <see cref="CreatedBy"/> and <see cref="EfHatchIssueEvent.Actor"/>
    /// take, and for the same reason: the trail has to keep reading after the
    /// person or the key it named is gone.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? ClaimedBy { get; set; }

    /// <summary>
    /// Which checkout is holding it - <c>host:/path/to/checkout</c>, as the
    /// runner names itself. A claim answers "who" and "from where" separately
    /// because two checkouts on one box under one key are the case the whole
    /// feature exists for.
    /// </summary>
    [MaxLength(MaxClaimRunnerLength)]
    public string? ClaimRunner { get; set; }

    /// <summary>When the lease was taken. Not moved by a heartbeat - "how long has this been running" is a question about this column.</summary>
    public DateTimeOffset? ClaimedAt { get; set; }

    /// <summary>When the holder was last heard from. The lease is over when this is older than the TTL.</summary>
    public DateTimeOffset? ClaimHeartbeatAt { get; set; }

    /// <summary>
    /// A line the holder is carrying: what it is doing right now, replaced
    /// whole by each heartbeat that names one. Cosmetic, and truncated rather
    /// than refused - killing a live lease because a terminal printed something
    /// wide would be the wrong trade.
    /// </summary>
    [MaxLength(MaxClaimChatterLength)]
    public string? ClaimChatter { get; set; }

    /// <summary>When that line arrived, so a stale one reads as stale.</summary>
    public DateTimeOffset? ClaimChatterAt { get; set; }

    /// <summary>
    /// Which playbook this claim was taken under, or null where none was
    /// named. Set at take time, replaced by a heartbeat that names another, and
    /// cleared at release exactly like the other claim columns - a bare id,
    /// with no navigation property, matching the shape of the rest of this row.
    /// A table row only: a repo-sourced file row's id is transient and never
    /// stored here, so its window is carried by <see cref="ClaimQuietLimitSeconds"/>
    /// alone.
    /// </summary>
    public int? ClaimPlaybookId { get; set; }

    /// <summary>
    /// The quiet window this claim was taken under, in seconds, or null to use
    /// the board's own - see <see cref="IssueClaims.WindowFor"/>. Copied from the
    /// playbook the take, or a heartbeat that attaches one, names - a table row
    /// or a repo-sourced file row - and not joined back to it, so editing or
    /// deleting that playbook later does not move a running claim's window.
    /// Cleared at release exactly like the other claim columns.
    /// </summary>
    public int? ClaimQuietLimitSeconds { get; set; }

    /// <summary>
    /// The hard cap on this claim's run, in seconds from
    /// <see cref="ClaimedAt"/>, or null for none - see
    /// <see cref="IssueClaims.IsOverRun"/>. A null or non-positive value is no
    /// cap. Copied from the playbook the take names and not joined back to it,
    /// like <see cref="ClaimQuietLimitSeconds"/>, so editing that playbook later
    /// does not move a running claim's cap. Cleared at release exactly like the
    /// other claim columns.
    /// </summary>
    public int? ClaimMaxRunSeconds { get; set; }

    /// <summary>
    /// The person this issue belongs to, or null. At most one of this and
    /// <see cref="AssigneeApiKeyId"/> is ever set - the controller clears the
    /// other on every write, and a check constraint refuses a row wearing both.
    /// </summary>
    /// <remarks>
    /// <para>A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="CreatedBy"/> is a name: Hatch owns its own schema and its own
    /// migration history, and a constraint from a module into
    /// <c>public.People</c> is the compile-time coupling Modules/README.md
    /// exists to prevent.</para>
    ///
    /// <para>What <c>ON DELETE SET NULL</c> would have bought is bought instead
    /// by a predicate every reader applies: an id that does not resolve to a
    /// live identity reads as unassigned, in the DTO, on the card, in the filter
    /// and at the dispatcher, at the same instant and with nothing to sweep. See
    /// <see cref="Services.Auth.IActorDirectory"/>, which owns that rule.</para>
    ///
    /// <para>Deliberately not a claim. A claim is a machine lease that comes and
    /// goes with an increment; this is a durable statement about who owns the
    /// ticket, written by a person and surviving every restart - which is why
    /// writing it is closed to an API key
    /// (<see cref="AssigneeController"/>).</para>
    /// </remarks>
    public Guid? AssigneePersonId { get; set; }

    /// <summary>
    /// Who asked for a todo, as written, or null where it does not say. Only a
    /// todo holds one. A name rather than a reference, because most people who
    /// ask have no Hatch login.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? AskedByName { get; set; }

    /// <summary>
    /// The person <see cref="AskedByName"/> names, where one was picked, or null.
    /// A bare <see cref="Guid"/> and not a foreign key, for the reason
    /// <see cref="AssigneePersonId"/> is: an id that no longer resolves to a live
    /// person is left out of the read, and the name stays. It shows that person
    /// nothing - only membership of the list does.
    /// </summary>
    public Guid? AskedByPersonId { get; set; }

    /// <summary>
    /// Whether a person has said this todo needs a ticket filed for it. Only a
    /// todo holds one; false everywhere else and for a todo nobody has flagged.
    /// It files nothing and nothing here clears it.
    /// </summary>
    public bool NeedsTicket { get; set; }

    /// <summary>
    /// Whether a person has said this todo is left out of the client's report.
    /// Only a todo holds one; false everywhere else and for a todo nobody has
    /// flagged. It hides nothing from the list and nothing here clears it.
    /// </summary>
    public bool LeftOutOfReport { get; set; }

    /// <summary>
    /// Where a todo's ask came from, one of <see cref="SourceKinds"/>, or null
    /// where it does not say. <see cref="SourceQuote"/> and
    /// <see cref="SourceLink"/> are set only beside it.
    /// </summary>
    [MaxLength(MaxSourceKindLength)]
    public string? SourceKind { get; set; }

    /// <summary>What was said, as plain text stored as typed, or null. Nothing renders it as markdown.</summary>
    [MaxLength(MaxSourceQuoteLength)]
    public string? SourceQuote { get; set; }

    /// <summary>An <c>http</c> or <c>https</c> address to go back to, or null.</summary>
    [MaxLength(MaxSourceLinkLength)]
    public string? SourceLink { get; set; }

    /// <summary>The meeting, channel or thread it came from, as plain text, or null.</summary>
    [MaxLength(MaxSourceNameLength)]
    public string? SourceName { get; set; }

    /// <summary>
    /// The API key this issue belongs to, or null - the same column for the
    /// other kind of actor, and mutually exclusive with
    /// <see cref="AssigneePersonId"/>.
    ///
    /// A revoked key still has a row (<see cref="Ef.EfApiKey.RevokedAt"/>), so this
    /// pointing at one is not an error and is not cleaned up: it reads as
    /// unassigned, and the <c>assignee_changed</c> event still names who it was.
    /// </summary>
    public Guid? AssigneeApiKeyId { get; set; }

    /// <summary>
    /// The person who gave this todo to whoever holds it now, or null - see
    /// <see cref="TodoGiving"/>. Set by every write that gives a todo to a
    /// person other than the giver, and cleared when a person takes a todo
    /// for themselves or it is set to nobody's. Mutually exclusive with
    /// <see cref="GivenByApiKeyId"/>, and null wherever <see cref="AssigneePersonId"/>
    /// and <see cref="AssigneeApiKeyId"/> are both null: there is nobody to have
    /// been given it to.
    /// </summary>
    public Guid? GivenByPersonId { get; set; }

    /// <summary>
    /// The same, for a key - mutually exclusive with <see cref="GivenByPersonId"/>.
    /// Nothing writes this column today: only a person caller is recorded as a
    /// giver, and a key giving a todo away leaves it cleared instead.
    /// </summary>
    public Guid? GivenByApiKeyId { get; set; }

    /// <summary>When it was given, the server's clock - null wherever the giver is.</summary>
    public DateTimeOffset? GivenAt { get; set; }

    /// <summary>
    /// The note that came with the hand-off, as a comment's id, or null where
    /// there was none. Set once, beside <see cref="GivenByPersonId"/> or
    /// <see cref="GivenByApiKeyId"/>, and never pointed at a later comment.
    /// </summary>
    public long? GivenCommentId { get; set; }

    /// <summary>
    /// Who filed it, as a name rather than a foreign key. The audit trail wants
    /// to read the same after a person row is deleted, and Phase 6 puts API key
    /// names in this column beside human ones - neither of which a
    /// <c>People</c> FK from a module schema could express (Modules/README.md).
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string CreatedBy { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// When anything last happened on the issue: the greatest of its creation, its last change to <see cref="UpdatedAt"/>
    /// and the time of its last event. Never moves backward. Kept by <see cref="HatchContext"/>'s save, so no writer sets it;
    /// the go-to lookup lists issues by it, newest first. A claim's heartbeat writes neither a time nor an event, and leaves it.
    /// </summary>
    public DateTimeOffset ActivityAt { get; set; }

    public ICollection<EfHatchComment> Comments { get; set; } = [];
    public ICollection<EfHatchIssueEvent> Events { get; set; } = [];
    public ICollection<EfHatchMergeCheck> MergeChecks { get; set; } = [];
    public ICollection<EfHatchBuildCheck> BuildChecks { get; set; } = [];
    public ICollection<EfHatchLanding> Landings { get; set; } = [];

    /// <summary>Set when the issue came from outside - see <see cref="EfHatchContribution"/>.</summary>
    public EfHatchContribution? Contribution { get; set; }
    public ICollection<EfHatchVerdict> Verdicts { get; set; } = [];
    public ICollection<EfHatchWorkLogEntry> WorkLog { get; set; } = [];
    public ICollection<EfHatchIssueRunnerOmission> RunnerOmissions { get; set; } = [];

    public static bool IsValidType(string? type) => type is not null && Types.Contains(type);

    /// <summary>
    /// The only place <see cref="Title"/> changes. Moves the old title onto
    /// <see cref="PreviousTitles"/>, unless it is already there or equal to
    /// the new one - so the list holds each title once and never the current
    /// one, and retitling A to B and back to A leaves only B on it. A line
    /// break in either title is folded to a space first, so a title is
    /// always one line. The first change of the title also clears
    /// <see cref="TitleStandIn"/>; sending the same title back is no change and
    /// leaves it.
    /// </summary>
    public void Retitle(string to)
    {
        if (to != Title) TitleStandIn = false;

        var fromLine = OneLine(Title);
        var toLine = OneLine(to);

        var kept = PreviousTitlesNewestFirst().Where(t => t != toLine).Reverse().ToList();
        if (fromLine != toLine && !kept.Contains(fromLine)) kept.Add(fromLine);

        Title = to;
        PreviousTitles = string.Join('\n', kept);
    }

    /// <summary>This issue's previous titles, newest first - the reverse of how <see cref="PreviousTitles"/> stores them.</summary>
    public IReadOnlyList<string> PreviousTitlesNewestFirst() =>
        PreviousTitles.Length == 0
            ? []
            : PreviousTitles.Split('\n').Reverse().ToList();

    private static string OneLine(string title) => Regex.Replace(title, "[\r\n]+", " ");
}

/// <summary>
/// A comment on an issue. Markdown, like the description, and rendered the same
/// way.
///
/// Most comments are notes - a commit sha, a summary for a reviewer, a change
/// of mind. Two of them are not, and those two carry a <see cref="Kind"/>: a
/// <see cref="Question"/> is an agent saying it cannot proceed without a
/// decision only the operator can make, and an <see cref="Answer"/> is that
/// decision, bound to the question it settles by <see cref="AnswersId"/>.
/// </summary>
/// <remarks>
/// A question is a row rather than a heading in a comment body for the same
/// reason a ready date is a column rather than a line saying "not until March":
/// something has to be able to act on it. An unanswered question is why a
/// ticket cannot move, so <see cref="WorkController"/> reads these to refuse a
/// run and the board reads them to say which cards are waiting on a person.
/// Prose in a thread can be searched; it cannot be counted.
/// </remarks>
[Table("Comments")]
[Index(nameof(IssueId), nameof(CreatedAt))]
[Index(nameof(AnswersId))]
public class EfHatchComment
{
    public const int MaxBodyLength = 100_000;
    public const int MaxKindLength = 16;
    public const int MaxAuthorKindLength = 16;

    /// <summary>An ordinary comment. The empty string rather than null, so the column never has two ways to say "nothing special".</summary>
    public const string Note = "";

    /// <summary>A decision being asked for. Open until some comment answers it.</summary>
    public const string Question = "question";

    /// <summary>A decision being given, pointing at the question it settles.</summary>
    public const string Answer = "answer";

    /// <summary>
    /// Something said to whichever session is working the issue. Not every
    /// comment is one: the server cannot tell an operator's comment from the
    /// session's own, so delivering all of them would feed a session its own
    /// notes. A message is the one kind that is written to be read now, by the
    /// agent, and is the only kind that carries <see cref="DeliveredAt"/>.
    /// </summary>
    public const string Message = "message";

    /// <summary>
    /// A verdict a check session wrote - see <see cref="EfHatchVerdict"/>.
    /// Nothing writes this kind here: HA-555's apply endpoint writes the row
    /// directly, in-process, and this constant exists only so that row is a
    /// legal <see cref="Kind"/> and reads back through <c>GetComments</c>.
    /// </summary>
    public const string Verdict = "verdict";

    /// <summary>
    /// Somebody asked for a todo again. Only a todo takes one; it carries who asked and the meeting's name on the
    /// <see cref="EfHatchIssueEvent.RepeatAsked"/> event it writes.
    /// </summary>
    public const string Repeat = "repeat";

    /// <summary>
    /// What an agent wrote for a person, kept on a todo and never sent anywhere by Hatch. Only a key posts one, only on a todo it has,
    /// and posting it hands the todo back to the key's owner - see <see cref="TodoHandBack"/> and
    /// <see cref="EfHatchIssueEvent.Drafted"/>.
    /// </summary>
    public const string Draft = "draft";

    public static bool IsValidKind(string kind) => kind is Note or Question or Answer or Message or Verdict or Repeat or Draft;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>
    /// Not <c>required</c>, unlike most of what a row needs: a comment added
    /// through <see cref="EfHatchIssue.Comments"/> has this filled in by EF's
    /// fixup, which is what lets an issue and its first rows be written in one
    /// <c>SaveChanges</c>.
    /// </summary>
    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    public required string Body { get; set; }

    /// <summary>
    /// The search vector, on a split entity over this same row. Read only
    /// inside a search predicate or rank, as <c>x.Search!.SearchVector</c>;
    /// a whole load never selects it. Never assigned in code.
    /// </summary>
    public EfHatchCommentSearch? Search { get; private set; }

    /// <summary>
    /// <see cref="Note"/>, <see cref="Question"/> or <see cref="Answer"/>.
    /// Defaulted rather than required: every comment written before this column
    /// existed is a note, and so is every comment written by a client that does
    /// not know about the other two.
    /// </summary>
    [MaxLength(MaxKindLength)]
    public string Kind { get; set; } = Note;

    /// <summary>
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Person"/> or
    /// <see cref="Hatch.Api.Services.Auth.ActorKind.Key"/>: which kind of
    /// caller wrote this. Null on everything the board writes in its own
    /// voice - <see cref="Deferrals"/>, the stall note in
    /// <see cref="IssueClaimController"/>, the dispatcher notes in
    /// <see cref="WorkController"/> - and on every comment written before this
    /// column existed.
    /// </summary>
    [MaxLength(MaxAuthorKindLength)]
    public string? AuthorKind { get; set; }

    /// <summary>
    /// When a person said this draft was sent, and <see cref="SentBy"/> who. Null on everything but a <see cref="Draft"/> that was
    /// marked, and on a draft nobody has marked. Written once: marking again changes neither. Hatch sends nothing - this is only what
    /// a person said they did.
    /// </summary>
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>The person who said this draft was sent. Set with <see cref="SentAt"/>, and never alone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? SentBy { get; set; }

    /// <summary>
    /// The question this answers, on the same issue. Null on everything else.
    /// </summary>
    /// <remarks>
    /// The link points from the answer to the question and not the other way
    /// round, which is what lets a question be answered twice without an edit -
    /// somebody refining a decision writes a second answer, and the first stays
    /// where it was said. "Open" is therefore a question with no answers
    /// pointing at it, computed and never stored, so the two can never disagree.
    /// </remarks>
    public long? AnswersId { get; set; }
    public EfHatchComment? Answers { get; set; }

    /// <summary>
    /// The question that took this one's place, on any ticket, or null. A question with this set was not decided:
    /// it was asked again elsewhere, so it is not open and it is no decision either (<see cref="Questions.StillOpen"/>).
    /// Written only by <see cref="QuestionSetAside"/>, and cleared by the database where the newer question is
    /// deleted, which opens this one again. Null on everything that is not a question.
    /// </summary>
    public long? AskedAgainId { get; set; }
    public EfHatchComment? AskedAgain { get; set; }

    /// <summary>The answers to this question, if it is one.</summary>
    public ICollection<EfHatchComment> AnsweredBy { get; set; } = [];

    /// <summary>
    /// The answers a question offers, as <c>jsonb</c>: a small ordered list of
    /// <see cref="QuestionOptionDto"/>. Null on a question asked in prose, and
    /// on everything that is not a question.
    /// </summary>
    /// <remarks>
    /// A column rather than a convention in the body, for the reason the kind
    /// is a column: something has to be able to act on it. An agent asking
    /// "leaf-weighted or child-weighted?" is not writing an essay, it is
    /// offering a choice - and a choice the reader can press is a decision made
    /// in one gesture instead of a paragraph parsed by eye. Prose in a body can
    /// be read; it cannot be clicked.
    ///
    /// <c>jsonb</c> and not a table of its own, on the same grounds as
    /// <see cref="EfHatchIssueEvent.Payload"/>: this is a closed list read whole
    /// with the row that owns it and never queried across, so a table would buy
    /// a join and a cascade in exchange for nothing.
    ///
    /// Which option was taken is deliberately not stored. An answer's body is
    /// the option's label, which is the sentence a person reads six months
    /// later and the sentence the next agent's prompt carries - and a second
    /// column saying the same thing in numbers is a second thing that can come
    /// to disagree with the first.
    /// </remarks>
    public string? Options { get; set; }

    /// <summary>The <see cref="OnAnswer"/> that sets the issue's own human work.</summary>
    public const string OnAnswerHumanWork = "human-work";

    public const int MaxOnAnswerLength = 16;

    /// <summary>
    /// What answering this question does besides saying so: <see cref="OnAnswerHumanWork"/>, or null. Written only by the board when it
    /// asks - nothing in a request sets it - and read by <see cref="QuestionAnswers"/>.
    /// </summary>
    [MaxLength(MaxOnAnswerLength)]
    public string? OnAnswer { get; set; }

    /// <summary>
    /// Which of <see cref="Options"/>, by place, is the answer that does <see cref="OnAnswer"/>. Stored rather than read from the
    /// option's words, so rewording an option cannot make another answer act. Null where <see cref="OnAnswer"/> is.
    /// </summary>
    public int? OnAnswerOption { get; set; }

    public const int MaxLevelLength = 16;

    /// <summary>
    /// How far work may go on the issue before this question is answered: one of
    /// <see cref="QuestionLevels.ByStrictness"/>. Null on every non-question and
    /// on every question asked before the column existed - both read as
    /// <see cref="QuestionLevels.HoldName"/> through <see cref="QuestionLevels.Normalise"/>.
    /// Set by a person through <c>PUT /api/issues/{key}/questions/{id}/level</c>.
    /// </summary>
    [MaxLength(MaxLevelLength)]
    public string? Level { get; set; }

    public const int MaxUndoLength = 8;

    /// <summary>
    /// How hard the question's recommendation is to undo: one of
    /// <see cref="QuestionUndo"/>. Null on every non-question, on every question
    /// asked before the column existed, and on one whose asker said nothing -
    /// all of which read as nothing said. Set by whoever asks, never after.
    /// </summary>
    [MaxLength(MaxUndoLength)]
    public string? Undo { get; set; }

    public const int MaxReasonLength = 16;

    /// <summary>
    /// Why the question is a person's: one of <see cref="QuestionReasons"/>. Null on every
    /// non-question, on every question asked before the column existed, and on one whose asker
    /// gave none - all of which the decisions report counts as none given. Set by whoever asks,
    /// never after, and kept when a question is asked again elsewhere.
    /// </summary>
    [MaxLength(MaxReasonLength)]
    public string? Reason { get; set; }

    /// <summary>
    /// When the board settled this question - moved it to its project's question-clock level because
    /// it waited past the project's time with nobody answering - or null where it never did. Written
    /// once, by <see cref="QuestionSettleJob"/>, together with <see cref="Level"/> and one
    /// <see cref="EfHatchIssueEvent.QuestionLevelChanged"/> event. A question with this set and no answer
    /// reads as a look back at <c>build</c> and <c>merge</c>: the board decided, and a person may keep or
    /// overturn it. Null on every non-question.
    /// </summary>
    public DateTimeOffset? SettledAt { get; set; }

    /// <summary>
    /// The label of the option the board settled this question on: the recommended one, or where
    /// that needs a person, the one that goes on without one. Written with <see cref="SettledAt"/> and
    /// cleared with it. Null on every non-question, on one whose settle does not stand, and on one settled
    /// before the column existed - those were settled on the recommendation.
    /// </summary>
    [MaxLength(QuestionOptionDto.MaxLabelLength)]
    public string? SettledOn { get; set; }

    /// <summary>
    /// When a person last changed this question's level, or null where none has. Written by
    /// <see cref="QuestionLevelController"/> only, together with a clear of <see cref="SettledAt"/>: a level a
    /// person set is theirs, so the board's settling no longer stands, and <see cref="QuestionSettleJob"/>
    /// never settles a question that has this. Null on every non-question.
    /// </summary>
    public DateTimeOffset? PersonLevelAt { get; set; }

    /// <summary>
    /// When a person stopped this question's clock - see
    /// <see cref="QuestionClockController"/> and <see cref="QuestionClockStop"/>. Null while
    /// running. A stopped clock never settles (<see cref="QuestionSettling.Forecast"/>) and is
    /// never restarted - the only way past it is an answer. Null on every non-question.
    /// </summary>
    public DateTimeOffset? ClockStoppedAt { get; set; }

    /// <summary>
    /// The wait, in minutes, the question actually settled on - the clock grade's wait at the
    /// moment <see cref="QuestionSettleJob"/> settled it. Null on everything not settled, and on
    /// a question settled before this column existed.
    /// </summary>
    public int? SettledWaitMinutes { get; set; }

    /// <summary>
    /// When a person overturned this question, or null where nobody has. Written by
    /// <see cref="QuestionOverturnController"/> in the same save as the overturning answer, since
    /// that answer reads like any other and nothing else says the two apart. Read by the decisions
    /// report. Null on every non-question.
    /// </summary>
    public DateTimeOffset? OverturnedAt { get; set; }

    /// <summary>
    /// When a <see cref="Message"/> was put in front of a session, or null while
    /// it has not been. Written once, by a conditional <c>UPDATE</c> whose
    /// <c>WHERE</c> repeats "and still null" - see
    /// <see cref="IssueThreadController"/> - so two checks that race deliver it
    /// once between them. Null on everything that is not a message.
    /// </summary>
    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>
    /// The runner that was holding the issue when it was delivered, or the
    /// caller's name where nothing held it. Null while undelivered.
    /// </summary>
    [MaxLength(ClaimRequest.MaxRunnerLength)]
    public string? DeliveredTo { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A talk between a person and an agent on a runner the person owns (HA-3601). The board only stores
/// it and serves it: the person's messages become turns, a runner's key takes each turn and posts the
/// answer back in pieces.
/// </summary>
/// <remarks>
/// <see cref="ApiKeyId"/> is the runner's key, with no foreign key, as <see cref="EfHatchRunnerSession.ApiKeyId"/>
/// has none: a key lives in another store. <see cref="PersonId"/> is null only where the wall is off.
/// </remarks>
[Table("Conversations")]
[Index(nameof(PersonId), nameof(CreatedAt))]
public class EfHatchConversation
{
    public Guid Id { get; set; }

    /// <summary>Who started it; null where the wall is off, which makes it everyone's.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>The key of the runner it runs on.</summary>
    public required Guid ApiKeyId { get; set; }

    /// <summary>The agent's own session id, which the runner reports so the next turn can resume it. Null until a turn says.</summary>
    [MaxLength(EfHatchConversationTurn.MaxAgentSessionIdLength)]
    public string? AgentSessionId { get; set; }

    /// <summary>The machine that took the first turn, and so every later one: an agent session lives on one disk. Null until a turn is taken.</summary>
    [MaxLength(EfHatchConversationTurn.MaxMachineLength)]
    public string? Machine { get; set; }

    /// <summary>Tokens spent over every ended turn.</summary>
    public long Tokens { get; set; }

    /// <summary>What every ended turn cost.</summary>
    public decimal Cost { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }

    /// <summary>What the person calls it. Set from the first message, or by a rename; null until either.</summary>
    [MaxLength(MaxTitleLength)]
    public string? Title { get; set; }

    /// <summary>When the person last marked it seen; null if never. A finished turn after it (or after <see cref="CreatedAt"/>) is unseen.</summary>
    public DateTimeOffset? SeenAt { get; set; }

    public const int MaxTitleLength = 120;
}

/// <summary>
/// One message of a conversation, and the runner's answer to it. At most one is open
/// (<see cref="Queued"/> or <see cref="Claimed"/>) per conversation, which a filtered unique index holds.
/// </summary>
[Table("ConversationTurns")]
public class EfHatchConversationTurn
{
    public const int MaxPromptLength = 100_000;
    public const int MaxAgentSessionIdLength = 200;
    public const int MaxMachineLength = 200;
    public const int MaxStateLength = 8;
    public const int MaxOutcomeLength = 8;

    /// <summary>Waiting for a runner to take it.</summary>
    public const string Queued = "queued";

    /// <summary>A runner has it.</summary>
    public const string Claimed = "claimed";

    /// <summary>Finished, one way or another; see <see cref="Outcome"/>.</summary>
    public const string Ended = "ended";

    public const string Done = "done";
    public const string Failed = "failed";
    public const string Stopped = "stopped";

    public static readonly string[] Outcomes = [Done, Failed, Stopped];

    public Guid Id { get; set; }

    public required Guid ConversationId { get; set; }

    public EfHatchConversation? Conversation { get; set; }

    [MaxLength(MaxPromptLength)]
    public required string Prompt { get; set; }

    [MaxLength(MaxStateLength)]
    public string State { get; set; } = Queued;

    /// <summary>How it ended; null until it has.</summary>
    [MaxLength(MaxOutcomeLength)]
    public string? Outcome { get; set; }

    /// <summary>A person asked it to stop; the runner learns on its next post.</summary>
    public bool StopRequested { get; set; }

    public long Tokens { get; set; }

    public decimal Cost { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When a runner took it; null while it is queued. With the newest line, its last sign of
    /// life: a turn that waited in the queue has an old line.
    /// </summary>
    public DateTimeOffset? ClaimedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>One line of a transcript. The <see cref="Id"/> is the cursor a reader asks "after" of.</summary>
[Table("ConversationEvents")]
[Index(nameof(ConversationId), nameof(Id))]
public class EfHatchConversationEvent
{
    public const int MaxBodyLength = 100_000;
    public const int MaxKindLength = 8;

    /// <summary>What the person said.</summary>
    public const string User = "user";

    /// <summary>What the agent was doing: a tool it ran, a file it read.</summary>
    public const string Activity = "activity";

    /// <summary>What the agent said.</summary>
    public const string Text = "text";

    /// <summary>Something that went wrong.</summary>
    public const string Error = "error";

    /// <summary>A turn was stopped.</summary>
    public const string Stopped = "stopped";

    /// <summary>The agent offered to take over from the runner's loop; on the open turn.</summary>
    public const string Offer = "offer";

    /// <summary>The runner's loop stood down for this conversation. Belongs to no turn.</summary>
    public const string Takeover = "takeover";

    /// <summary>A takeover ended and the runner went back to its loop. Belongs to no turn.</summary>
    public const string Returned = "returned";

    /// <summary>A turn was cut off: the runner that had it stopped answering. The board's own line, never a runner's piece.</summary>
    public const string Cut = "cut";

    public static readonly string[] PieceKinds = [Activity, Text, Error];

    public long Id { get; set; }

    public required Guid ConversationId { get; set; }

    public required Guid TurnId { get; set; }

    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    [MaxLength(MaxBodyLength)]
    public required string Body { get; set; }

    public required DateTimeOffset At { get; set; }
}

/// <summary>
/// A conversation taking a runner's machine from its loop (HA-3605): asked for, held once every loop
/// there has stood down, and ended. The row is kept after it ends.
/// </summary>
/// <remarks>
/// <see cref="EndingAt"/> is set where a held takeover is being given back and <see cref="EndedAt"/>
/// once no loop holds it. The rules that move it on are <see cref="RunnerTakeovers"/>'.
/// </remarks>
[Table("RunnerTakeovers")]
[Index(nameof(ConversationId))]
public class EfHatchRunnerTakeover
{
    /// <summary>Asked to wait for the ticket the loop holds.</summary>
    public const string After = "after";

    /// <summary>Asked to set that ticket aside.</summary>
    public const string Now = "now";

    /// <summary>A person or the agent called it off before every loop stood down.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>A person or the agent gave it back.</summary>
    public const string Given = "given";

    /// <summary>Nothing was said for <see cref="RunnerTakeovers.Quiet"/>.</summary>
    public const string Quiet = "quiet";

    /// <summary>The conversation's machine stopped answering.</summary>
    public const string Gone = "gone";

    public const int MaxWordLength = 16;
    public const int MaxClaimKeyLength = 32;

    public required Guid Id { get; set; }

    /// <summary>The runner's key. A bare <see cref="Guid"/>, as <see cref="EfHatchRunnerSession.ApiKeyId"/> is.</summary>
    public required Guid ApiKeyId { get; set; }

    public required Guid ConversationId { get; set; }

    public EfHatchConversation? Conversation { get; set; }

    /// <summary>The machine taken, as <see cref="EfHatchRunner.Host"/>; empty where its session named none.</summary>
    [MaxLength(EfHatchRunner.MaxHostLength)]
    public required string Host { get; set; }

    /// <summary><see cref="After"/> or <see cref="Now"/>.</summary>
    [MaxLength(MaxWordLength)]
    public required string When { get; set; }

    /// <summary>The oldest ticket the machine's loops held when it was asked; null where they held none.</summary>
    [MaxLength(MaxClaimKeyLength)]
    public string? AskedKey { get; set; }

    public required DateTimeOffset AskedAt { get; set; }

    /// <summary>When every live loop on the machine had stood down.</summary>
    public DateTimeOffset? HeldAt { get; set; }

    /// <summary>When giving it back began.</summary>
    public DateTimeOffset? EndingAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary><see cref="Cancelled"/>, <see cref="Given"/>, <see cref="Quiet"/> or <see cref="Gone"/>; null while it has not begun to end.</summary>
    [MaxLength(MaxWordLength)]
    public string? EndWhy { get; set; }
}

/// <summary>
/// A half-thought, not yet an issue - see docs/hatch.md, "Dream". No event
/// trail: <see cref="UpdatedAt"/> is its whole history.
/// </summary>
[Table("Dreams")]
public class EfHatchDream
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required string Body { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    [MaxLength(500)]
    public string? Source { get; set; }

    /// <summary>The project this dream leans toward, or null. A lean, not a home - see this type's own <c>ProjectId</c>/<c>Project</c> FK config in HatchContext.</summary>
    public int? ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// The search vector, on a split entity over this same row. Read only
    /// inside a search predicate or rank, as <c>x.Search!.SearchVector</c>;
    /// a whole load never selects it. Never assigned in code.
    /// </summary>
    public EfHatchDreamSearch? Search { get; private set; }

    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One dream read as drawn on by one issue - see docs/hatch.md, "Dream".
/// </summary>
/// <remarks>
/// No <c>[Key]</c> on either FK - a composite key cannot be expressed with
/// data annotations, so <see cref="HatchContext.OnModelCreating"/> carries
/// it. No inverse navigation on either end - two collections told apart
/// only by name, and nothing reads them, the same choice
/// <see cref="EfHatchIssueDependency"/> already made for the same reason.
/// </remarks>
[Table("DreamThreads")]
public class EfHatchDreamThread
{
    public required long DreamId { get; set; }
    public EfHatchDream? Dream { get; set; }

    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    public required DateTimeOffset At { get; set; }
}

/// <summary>
/// One dream read as remanded from one issue - see docs/hatch.md, "Dream".
/// </summary>
/// <remarks>
/// Its own table rather than a flag on <see cref="EfHatchDreamThread"/>: a
/// thread says what an issue drew on, and a remand says what an issue was
/// shelved into, and one dream can be both for the same issue. The same
/// composite key and the same missing inverse navigations as the thread.
/// </remarks>
[Table("DreamRemands")]
public class EfHatchDreamRemand
{
    public required long DreamId { get; set; }
    public EfHatchDream? Dream { get; set; }

    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    public required DateTimeOffset At { get; set; }

    /// <summary>True for the issue the remand was made from; false for the descendants shelved with it.</summary>
    public bool Root { get; set; }
}

/// <summary>The states of a pitch - see docs/hatch.md, "Pitch".</summary>
public static class PitchStates
{
    public const string Waiting = "waiting";
    public const string TurnedDown = "turned_down";
    public const string Filed = "filed";

    public static readonly IReadOnlyList<string> All = [Waiting, TurnedDown, Filed];
}

/// <summary>Where a pitch came from.</summary>
public static class PitchSourceKinds
{
    public const string Brainstorm = "brainstorm";
    public const string Person = "person";
    public const string Key = "key";

    /// <summary>Sent in bulk by a program outside Hatch, under a source name.</summary>
    public const string Outside = "outside";

    public static readonly IReadOnlyList<string> All = [Brainstorm, Person, Key, Outside];
}

/// <summary>The caps on a batch of pitches sent to <c>POST /api/pitches/batch</c>.</summary>
public static class PitchBatchLimits
{
    public const int MaxBatchSize = 100;
    public const int MaxBodyLength = 20_000;
    public const int MaxRefLength = 2000;
    public const int MinAsked = 1;
    public const int MaxAsked = 1_000_000;
    public const string SourcePattern = "^[a-z0-9-]{1,40}$";
}

/// <summary>The cap on a batch of verdicts sent to <c>POST /api/pitches/verdicts/batch</c>.</summary>
public static class PitchVerdictBatchLimits
{
    public const int MaxBatchSize = 100;
}

/// <summary>The cap on the seeds one pitch names it drew on.</summary>
public static class PitchSeedLimits
{
    public const int Max = 20;
}

/// <summary>What a batch did with one pitch it was sent.</summary>
public static class PitchBatchOutcomes
{
    public const string Created = "created";
    public const string Raised = "raised";
    public const string Unchanged = "unchanged";
}

/// <summary>The calls a person or key can make on a waiting pitch.</summary>
public static class PitchCalls
{
    public const string Yes = "yes";
    public const string YesDesign = "yes_design";
    public const string No = "no";

    public static readonly IReadOnlyList<string> All = [Yes, YesDesign, No];
}

/// <summary>The orders the pitch list can take. No order at all is the default: waiting first.</summary>
public static class PitchOrders
{
    public const string Oldest = "oldest";
    public const string Agents = "agents";
    public const string Asked = "asked";

    public static readonly IReadOnlyList<string> All = [Oldest, Agents, Asked];
}

/// <summary>
/// An idea put to a project for a yes or a no, before it is an issue - see
/// docs/hatch.md, "Pitch". Filed <c>waiting</c>; the verdict moves it on.
/// <see cref="UpdatedAt"/> is the time of the last verdict once it is decided.
/// </summary>
[Table("Pitches")]
[Index(nameof(ProjectId), nameof(State))]
public class EfHatchPitch
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    [MaxLength(EfHatchIssue.MaxTitleLength)]
    public required string Title { get; set; }

    public required string Body { get; set; }

    /// <summary>One of <see cref="PitchSourceKinds"/>.</summary>
    [MaxLength(20)]
    public required string SourceKind { get; set; }

    /// <summary>
    /// The brainstorm's key for <c>brainstorm</c>, the sender's own source name
    /// for <c>outside</c>, else the name of who filed it.
    /// </summary>
    [MaxLength(500)]
    public required string Source { get; set; }

    /// <summary>How many times the idea has been put. A repeat sent in bulk raises it.</summary>
    public int Asked { get; set; } = 1;

    /// <summary>For <c>outside</c> only: the normalised ref, or title, a repeat is matched on.</summary>
    [MaxLength(PitchBatchLimits.MaxRefLength)]
    public string? MatchKey { get; set; }

    /// <summary>For <c>outside</c> only: the hex SHA-256 of <see cref="MatchKey"/>, which the unique index holds.</summary>
    [MaxLength(64)]
    public string? MatchHash { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string FiledBy { get; set; }

    /// <summary>True when a key filed it, not a person.</summary>
    public bool FiledByKey { get; set; }

    /// <summary>One of <see cref="PitchStates"/>.</summary>
    [MaxLength(20)]
    public required string State { get; set; }

    /// <summary>The issue a yes filed, or null.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>
    /// For <c>key</c> only: the issue whose claim the key held when it filed,
    /// or null. That key may give no call on the pitch while it holds the claim.
    /// </summary>
    public long? FiledDuringIssueId { get; set; }
    public EfHatchIssue? FiledDuringIssue { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One call made on one pitch. A pitch may carry several, newest last.</summary>
[Table("PitchVerdicts")]
public class EfHatchPitchVerdict
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required long PitchId { get; set; }
    public EfHatchPitch? Pitch { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    public bool ByKey { get; set; }

    /// <summary>One of <see cref="PitchCalls"/>.</summary>
    [MaxLength(20)]
    public required string Call { get; set; }

    public const int MaxReasonLength = 500;

    [MaxLength(MaxReasonLength)]
    public string? Reason { get; set; }

    /// <summary>The issue the verdict says the pitch repeats, or null. Cleared if that issue is deleted.</summary>
    public long? SameAsIssueId { get; set; }
    public EfHatchIssue? SameAsIssue { get; set; }

    public required DateTimeOffset At { get; set; }

    /// <summary>
    /// A key's call that started the pitch on the project's agent allowance. These are what
    /// <see cref="EfHatchProject.AgentAllowancePerDay"/> counts. Never set on a person's call.
    /// </summary>
    public bool Started { get; set; }
}

/// <summary>
/// One pitch drew on one seed: a waiting pitch from outside the project that
/// a brainstorm read and used. The seed's own state is never touched by it.
/// </summary>
[Table("PitchSeeds")]
public class EfHatchPitchSeed
{
    public required long PitchId { get; set; }
    public EfHatchPitch? Pitch { get; set; }

    public required long SeedId { get; set; }
    public EfHatchPitch? Seed { get; set; }
}

/// <summary>
/// One pitch handed to one screening: a row the job writes when it files the
/// screening, naming the pitches that screening is to judge. A screening with no
/// row at all is one a person filed by hand, and is given the project's unread
/// pitches instead. A row never changes a pitch's own state.
/// </summary>
[Table("ScreeningPitches")]
public class EfHatchScreeningPitch
{
    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    public required long PitchId { get; set; }
    public EfHatchPitch? Pitch { get; set; }
}

/// <summary>
/// One time an area's shaping was asked for: which area, who asked and when, and the
/// <c>shaping</c> ticket filed for it once there is one. A session on that ticket reads
/// its area from this row, so a shaping with no row names no area. The row goes when its
/// area or its ticket goes.
/// </summary>
[Table("AreaShapings")]
public class EfHatchAreaShaping
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    public required long AreaId { get; set; }
    public EfHatchArea? Area { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string RequestedBy { get; set; }

    public required DateTimeOffset RequestedAt { get; set; }

    /// <summary>The ticket, or null until one is filed.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>
    /// When the ticket was filed, or null with <see cref="IssueId"/>. A concurrency token: a second
    /// filing of one row fails its <c>UPDATE ... WHERE FiledAt IS NULL</c>, and its ticket rolls back with it.
    /// </summary>
    [ConcurrencyCheck]
    public DateTimeOffset? FiledAt { get; set; }
}

/// <summary>
/// What a runner found when it merged an issue's branch against the trunk of
/// one repository, and what it was looking at when it did.
///
/// One row per issue per repository, keyed on <see cref="Canonical"/>: a
/// project may bind several repositories and a branch is entered in every
/// checkout that has one, so a single verdict on the issue would let a clean
/// repository overwrite a conflicted one. An issue conflicts if any of its rows
/// does. A second write for the same pair replaces the first.
/// </summary>
/// <remarks>
/// The shas are what make a verdict comparable: the branch is unchanged, and so
/// is the verdict, for as long as both refs still name what they named here.
/// <see cref="Verdict"/> <c>ambiguous</c> carries no branch and no sha - there is
/// no one branch to name - and neither does a <c>none</c> where origin has no
/// branch for the issue. That is deliberate: the poll keeps what it saw for
/// those in memory rather than asking the board for a fingerprint of something
/// that is not there. A <c>none</c> whose branch is on origin but already in the
/// trunk carries the branch and its sha, so the board can say so; the poll still
/// never vouches for it.
/// </remarks>
[Table("MergeChecks")]
[Index(nameof(IssueId), nameof(Canonical), IsUnique = true)]
public class EfHatchMergeCheck
{
    public const int MaxRemoteLength = EfHatchProjectRepository.MaxRemoteLength;
    public const int MaxRefLength = 200;

    /// <summary>Wide enough for a SHA-256 object name; a SHA-1 one is 40.</summary>
    public const int MaxShaLength = 64;
    public const int MaxVerdictLength = 16;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The remote as the runner spelled it.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Remote { get; set; }

    /// <summary><see cref="RemoteIdentity.Canonical"/> of <see cref="Remote"/> - the identity, and the unique index's other half.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Canonical { get; set; }

    /// <summary>The trunk the branch was merged against, and where it stood.</summary>
    [MaxLength(MaxRefLength)]
    public required string Trunk { get; set; }

    [MaxLength(MaxShaLength)]
    public required string TrunkSha { get; set; }

    /// <summary>The issue's branch, and where it stood. Null for <c>none</c> and <c>ambiguous</c>.</summary>
    [MaxLength(MaxRefLength)]
    public string? Branch { get; set; }

    [MaxLength(MaxShaLength)]
    public string? BranchSha { get; set; }

    /// <summary>One of <see cref="MergeVerdicts"/>.</summary>
    [MaxLength(MaxVerdictLength)]
    public required string Verdict { get; set; }

    /// <summary>The conflicted paths, newline-joined the way <see cref="EfHatchRunner.Remotes"/> is. Null when there are none.</summary>
    public string? Files { get; set; }

    /// <summary>See <see cref="MergeCheckRequest.HoldsTrunk"/>. Null for <c>none</c> and <c>ambiguous</c>, and on a verdict stored before this field existed.</summary>
    public bool? HoldsTrunk { get; set; }

    /// <summary>See <see cref="MergeCheckRequest.PlaybookFilePath"/>. Null for <c>none</c> and <c>ambiguous</c>, and on a verdict stored before this field existed.</summary>
    [MaxLength(MaxRefLength)] public string? PlaybookFilePath { get; set; }

    /// <summary>See <see cref="MergeCheckRequest.DependencyFilePath"/>. Null for <c>none</c> and <c>ambiguous</c>, and on a verdict stored before this field existed.</summary>
    [MaxLength(MaxRefLength)] public string? DependencyFilePath { get; set; }

    /// <summary>See <see cref="MergeCheckRequest.DependencyFileContent"/>.</summary>
    [MaxLength(DependencyDeclaration.MaxReportedContentLength)] public string? DependencyFileContent { get; set; }

    /// <summary>When the board took it. The board's clock, not the runner's, so verdicts from two machines are ordered by one.</summary>
    public required DateTimeOffset CheckedAt { get; set; }

    /// <summary>The checkout that took it, as it names itself.</summary>
    [MaxLength(ClaimRequest.MaxRunnerLength)]
    public required string Runner { get; set; }

    /// <summary>The name of the credential it arrived under - a name and not an id, for the reason <see cref="EfHatchIssue.CreatedBy"/> is.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string CheckedBy { get; set; }

    public static string? JoinFiles(IReadOnlyList<string> files) => files.Count == 0 ? null : string.Join('\n', files);

    public static IReadOnlyList<string> SplitFiles(string? files) =>
        files?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
}

[Table("Landings")]
[Index(nameof(IssueId), nameof(Canonical), IsUnique = true)]
public class EfHatchLanding
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(EfHatchMergeCheck.MaxRemoteLength)]
    public required string Remote { get; set; }

    [MaxLength(EfHatchMergeCheck.MaxRemoteLength)]
    public required string Canonical { get; set; }

    [MaxLength(EfHatchMergeCheck.MaxRefLength)]
    public required string Trunk { get; set; }

    [MaxLength(EfHatchMergeCheck.MaxShaLength)]
    public required string Sha { get; set; }

    [MaxLength(EfHatchMergeCheck.MaxShaLength)]
    public string? ContainedBy { get; set; }

    public required DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string RecordedBy { get; set; }
}

/// <summary>
/// The fact that an issue came from outside: a pull request somebody else
/// opened, or the mirror of an issue on another Hatch. One record per issue,
/// written by a runner through its own route and never by editing the issue.
/// </summary>
/// <remarks>
/// <para>Write-once. The first write is the record; a write that repeats its
/// pull request URL changes nothing, and a different one is refused. The
/// pull request URL is unique across records, so one pull request is one
/// issue. It is null on a mirrored ancestor, which has an origin and no pull
/// request of its own, and so is <see cref="HeadBranch"/>. Postgres treats
/// nulls as distinct, so the unique index needs no filter.</para>
///
/// <para><see cref="AuthorAssociation"/> is the forge's own word for how the
/// author relates to the repository, stored as given and never interpreted
/// here. <see cref="OriginInstance"/> is stored without a trailing slash so
/// that an exact match finds it. The (<see cref="OriginInstance"/>,
/// <see cref="OriginKey"/>) index is for the find-or-create that mirroring an
/// originating tree does. <see cref="EnvelopeVersion"/> and
/// <see cref="EnvelopeNote"/> say what became of the envelope the pull request
/// carried: which version was read, or why none could be.</para>
/// </remarks>
[Table("Contributions")]
[Index(nameof(IssueId), IsUnique = true)]
[Index(nameof(PullRequestUrl), IsUnique = true)]
[Index(nameof(OriginInstance), nameof(OriginKey))]
public class EfHatchContribution
{
    public const int MaxPullRequestUrlLength = ContributionRequest.MaxPullRequestUrlLength;
    public const int MaxHeadBranchLength = ContributionRequest.MaxHeadBranchLength;
    public const int MaxAuthorLoginLength = ContributionRequest.MaxAuthorLoginLength;
    public const int MaxAuthorAssociationLength = ContributionRequest.MaxAuthorAssociationLength;
    public const int MaxOriginInstanceLength = ContributionRequest.MaxOriginInstanceLength;
    public const int MaxOriginProjectKeyLength = ContributionRequest.MaxOriginProjectKeyLength;
    public const int MaxOriginKeyLength = ContributionRequest.MaxOriginKeyLength;
    public const int MaxEnvelopeNoteLength = ContributionRequest.MaxEnvelopeNoteLength;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(MaxPullRequestUrlLength)]
    public string? PullRequestUrl { get; set; }

    [MaxLength(MaxHeadBranchLength)]
    public string? HeadBranch { get; set; }

    [MaxLength(MaxAuthorLoginLength)]
    public required string AuthorLogin { get; set; }

    [MaxLength(MaxAuthorAssociationLength)]
    public required string AuthorAssociation { get; set; }

    public required DateTimeOffset FiledAt { get; set; }

    /// <summary>The name of the credential it was filed under - a name and not an id, for the reason <see cref="EfHatchIssue.CreatedBy"/> is.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string FiledBy { get; set; }

    [MaxLength(MaxOriginInstanceLength)]
    public string? OriginInstance { get; set; }

    [MaxLength(MaxOriginProjectKeyLength)]
    public string? OriginProjectKey { get; set; }

    [MaxLength(MaxOriginKeyLength)]
    public string? OriginKey { get; set; }

    public int? EnvelopeVersion { get; set; }

    [MaxLength(MaxEnvelopeNoteLength)]
    public string? EnvelopeNote { get; set; }

    /// <summary>
    /// The person the issue was pre-approved for when this record was written:
    /// the project member whose forge login opened the pull request and whose
    /// switch was on. Null where nobody was. Stored as an id, like
    /// <see cref="EfHatchIssue.PreApprovalSetBy"/>, and read back as a name.
    /// </summary>
    public Guid? PreApprovedFor { get; set; }
}

/// <summary>
/// What the build on the tip of an issue's branch came to in one repository,
/// and which sha it is about.
///
/// One row per issue per repository, keyed on <see cref="Canonical"/> for the
/// reason <see cref="EfHatchMergeCheck"/> is: a project may bind several
/// repositories, and a single verdict would let a passing one overwrite a
/// failing one. An issue's build failed if any of its rows says so. A second
/// write for the same pair replaces the first.
/// </summary>
/// <remarks>
/// <para>The sha is what makes a verdict comparable. A build that has concluded
/// on a sha does not change, short of a re-run, so a verdict about any other
/// sha says nothing about the branch as it stands now, and the dispatcher
/// treats it as not read yet.</para>
///
/// <para><see cref="ShaSince"/> is when the board first heard about the sha,
/// and the runner counts ten minutes of asking again about <c>none</c> from
/// it: a push's checks take a few seconds to appear, so a <c>none</c> straight
/// after a push is usually premature. <see cref="PushedByIncrement"/> is what
/// tells a build that fails on an agent's own fix - which is a question - from
/// one that fails on somebody else's push, which is new work.</para>
/// </remarks>
[Table("BuildChecks")]
[Index(nameof(IssueId), nameof(Canonical), IsUnique = true)]
public class EfHatchBuildCheck
{
    public const int MaxRemoteLength = EfHatchMergeCheck.MaxRemoteLength;
    public const int MaxRefLength = EfHatchMergeCheck.MaxRefLength;
    public const int MaxShaLength = EfHatchMergeCheck.MaxShaLength;
    public const int MaxVerdictLength = EfHatchMergeCheck.MaxVerdictLength;

    /// <summary>The most failing checks one verdict carries. Past this the list is not one anybody reads, and the log is where the rest is.</summary>
    public const int MaxFailing = 100;
    public const int MaxCheckNameLength = 200;
    public const int MaxCheckUrlLength = 2000;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The remote as the runner spelled it.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Remote { get; set; }

    /// <summary><see cref="RemoteIdentity.Canonical"/> of <see cref="Remote"/> - the identity, and the unique index's other half.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Canonical { get; set; }

    /// <summary>The issue's branch, and the sha of its tip that the verdict is about.</summary>
    [MaxLength(MaxRefLength)]
    public required string Branch { get; set; }

    [MaxLength(MaxShaLength)]
    public required string Sha { get; set; }

    /// <summary>When the board first heard about <see cref="Sha"/>. Kept across writes for the same sha; the board's clock, as <see cref="CheckedAt"/> is.</summary>
    public required DateTimeOffset ShaSince { get; set; }

    /// <summary>One of <see cref="BuildVerdicts"/>.</summary>
    [MaxLength(MaxVerdictLength)]
    public required string Verdict { get; set; }

    /// <summary>The failing checks as <c>[{ name, url }]</c>, sorted by name. jsonb, as <see cref="EfHatchComment.Options"/> is.</summary>
    public string? Failing { get; set; }

    /// <summary>Whether a build increment pushed <see cref="Sha"/>. Once set it stays set for the same sha.</summary>
    public bool PushedByIncrement { get; set; }

    public required DateTimeOffset CheckedAt { get; set; }

    /// <summary>The checkout that took it, as it names itself.</summary>
    [MaxLength(ClaimRequest.MaxRunnerLength)]
    public required string Runner { get; set; }

    /// <summary>The name of the credential it arrived under - a name and not an id, for the reason <see cref="EfHatchIssue.CreatedBy"/> is.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string CheckedBy { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? WriteFailing(IReadOnlyList<FailingCheckDto> failing) =>
        failing.Count == 0 ? null : JsonSerializer.Serialize(failing, Json);

    /// <summary>The stored list, or empty. A row that will not parse reads as empty rather than throwing the verdict away.</summary>
    public static IReadOnlyList<FailingCheckDto> ReadFailing(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<FailingCheckDto>>(stored, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// What the build on the tip of a repository's trunk came to - the same fact as
/// <see cref="EfHatchBuildCheck"/>, but keyed on the repository and its trunk
/// rather than on an issue's branch, because a trunk build is nobody's issue.
///
/// One row per repository per trunk, keyed on <see cref="Canonical"/> and
/// <see cref="Trunk"/>: two projects may bind one repository with different
/// base branches, and a single verdict would let one project's trunk overwrite
/// another's. A second write for the same pair replaces the first.
/// </summary>
/// <remarks>
/// The sha is what makes a verdict comparable, for the reason
/// <see cref="EfHatchBuildCheck"/>'s is - a verdict about any other sha says
/// nothing about the trunk as it stands now. <see cref="FixIssueId"/> is the
/// issue fixing this trunk - the bug filed while it was failing (HA-95): it
/// stays attached across new failing shas, because a fix that fails again is
/// the same outage. It is let go the moment a build on this trunk passes, so
/// the next failure offers the button again; when the issue moves to a deferred
/// column; and when a failing verdict arrives for a sha first heard after the
/// issue reached a terminal column. A merged fix stays named while the sha that
/// follows it is still building. Every change writes
/// <see cref="EfHatchIssueEvent.TrunkFixChanged"/> on the issue named and on the
/// issue let go.
/// </remarks>
[Table("TrunkBuilds")]
[Index(nameof(Canonical), nameof(Trunk), IsUnique = true)]
public class EfHatchTrunkBuild
{
    public const int MaxRemoteLength = EfHatchBuildCheck.MaxRemoteLength;
    public const int MaxRefLength = EfHatchBuildCheck.MaxRefLength;
    public const int MaxShaLength = EfHatchBuildCheck.MaxShaLength;
    public const int MaxVerdictLength = EfHatchBuildCheck.MaxVerdictLength;
    public const int MaxFailing = EfHatchBuildCheck.MaxFailing;
    public const int MaxCheckNameLength = EfHatchBuildCheck.MaxCheckNameLength;
    public const int MaxCheckUrlLength = EfHatchBuildCheck.MaxCheckUrlLength;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The remote as the runner spelled it.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Remote { get; set; }

    /// <summary><see cref="RemoteIdentity.Canonical"/> of <see cref="Remote"/> - half of the unique index.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Canonical { get; set; }

    /// <summary>The trunk's name, as the runner's workspace reported it - the other half of the unique index.</summary>
    [MaxLength(MaxRefLength)]
    public required string Trunk { get; set; }

    /// <summary>The trunk's tip that the verdict is about.</summary>
    [MaxLength(MaxShaLength)]
    public required string Sha { get; set; }

    /// <summary>When the board first heard about <see cref="Sha"/>. Kept across writes for the same sha; the board's clock, as <see cref="CheckedAt"/> is.</summary>
    public required DateTimeOffset ShaSince { get; set; }

    /// <summary>One of <see cref="BuildVerdicts"/>.</summary>
    [MaxLength(MaxVerdictLength)]
    public required string Verdict { get; set; }

    /// <summary>The failing checks as <c>[{ name, url }]</c>, sorted by name. jsonb, as <see cref="EfHatchBuildCheck.Failing"/> is.</summary>
    public string? Failing { get; set; }

    public required DateTimeOffset CheckedAt { get; set; }

    /// <summary>The checkout that took it, as it names itself.</summary>
    [MaxLength(ClaimRequest.MaxRunnerLength)]
    public required string Runner { get; set; }

    /// <summary>The name of the credential it arrived under - a name and not an id, for the reason <see cref="EfHatchIssue.CreatedBy"/> is.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string CheckedBy { get; set; }

    /// <summary>The issue fixing this trunk, or null when none is named - see this type's own summary.</summary>
    public long? FixIssueId { get; set; }
    public EfHatchIssue? FixIssue { get; set; }

    /// <summary>
    /// The names of every check that has failed since <see cref="FailingSince"/>,
    /// as a JSON array sorted ordinally - added to on each failing verdict
    /// (<see cref="TrunkBuildFailing.Is"/>) and null when a verdict passes.
    /// jsonb, as <see cref="Failing"/> is. Read it with <see cref="ReadOutageChecks"/>.
    /// </summary>
    public string? OutageChecks { get; set; }

    /// <summary>
    /// What the last outage that ended had failed: <see cref="OutageChecks"/> as it stood
    /// when a build passed, kept rather than cleared, so a branch that failed only as the
    /// trunk did can be judged against it. Same shape as <see cref="OutageChecks"/>. Null
    /// until an outage has ended; the next outage's pass replaces it, and a pass with no
    /// outage leaves it as it was.
    /// </summary>
    public string? EndedChecks { get; set; }

    /// <summary>The trunk's sha that passed and ended the outage <see cref="EndedChecks"/> is about; null where none has ended.</summary>
    [MaxLength(MaxShaLength)]
    public string? EndedSha { get; set; }

    /// <summary>When the board heard that pass, by its own clock; null where no outage has ended.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    private static readonly JsonSerializerOptions OutageJson = new(JsonSerializerDefaults.Web);

    /// <summary>The stored names, or empty. A row that will not parse reads as empty.</summary>
    public static IReadOnlyList<string> ReadOutageChecks(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<string>>(stored, OutageJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The names as stored: deduplicated and sorted ordinally, or null where there are none.</summary>
    public static string? WriteOutageChecks(IEnumerable<string> names)
    {
        var sorted = names.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return sorted.Count == 0 ? null : JsonSerializer.Serialize(sorted, OutageJson);
    }

    /// <summary>
    /// How many times a runner has taken a re-run of <see cref="Sha"/>'s failing
    /// checks. Reset whenever <see cref="Sha"/> changes or <see cref="Verdict"/>
    /// becomes <c>passed</c> - a new build, or an outage that is over, gets its
    /// own budget. What the poll's own cap (HA-794) is spent against.
    /// </summary>
    public int RerunCount { get; set; }

    /// <summary>
    /// When the trunk began failing, as the board heard it; null while it is not
    /// failing (or was failing before this was kept - see <c>TrunkBuildMessages</c>).
    /// It names the chat message that announced the failure, so it is read back
    /// from the saved row, never rebuilt from a clock.
    /// </summary>
    public DateTimeOffset? FailingSince { get; set; }

    /// <summary>
    /// Why <see cref="FixIssueId"/> was named, as one of <see cref="TrunkFixReasons"/> (<c>filed</c>, <c>elected</c> or
    /// <c>ticked</c>); null where none is named, or where it was named before this was kept. Only an <c>elected</c> issue is
    /// let go by the clock: a bug filed for the trunk, or an issue a person named, is not.
    /// </summary>
    [MaxLength(16)]
    public string? FixWhy { get; set; }

    /// <summary>When <see cref="FixIssueId"/> was named, by the board's clock; null where none is named or it was named before this was kept.</summary>
    public DateTimeOffset? FixNamedAt { get; set; }

    /// <summary>
    /// True once an elected issue was let go because no runner worked it (<see cref="TrunkFixReasons.Quiet"/>): no
    /// other issue is elected for this outage, so the next failing call files a bug. Cleared when a build passes.
    /// </summary>
    public bool ElectionClosed { get; set; }

    /// <summary>
    /// When the people who can act were told that the named issue has had no runner on it
    /// (<see cref="TrunkFixQuiet.Window"/>); null until they were. Cleared when the fix is named or let go.
    /// </summary>
    public DateTimeOffset? FixQuietToldAt { get; set; }
}

/// <summary>
/// What a repository's trunk holds at <see cref="PlaybookFile.Path"/>, as of
/// the last time something checked - the parsed rows, or why there are none.
/// One row per repository per trunk, keyed on <see cref="Canonical"/> and
/// <see cref="Trunk"/>, the same reason <see cref="EfHatchTrunkBuild"/> is: a
/// playbooks file is nobody's issue, so there are no navigation properties and
/// no foreign key here either.
/// </summary>
[Table("PlaybookFiles")]
[Index(nameof(Canonical), nameof(Trunk), IsUnique = true)]
public class EfHatchPlaybookFile
{
    public const int MaxRemoteLength = EfHatchTrunkBuild.MaxRemoteLength;
    public const int MaxRefLength = EfHatchTrunkBuild.MaxRefLength;
    public const int MaxShaLength = EfHatchTrunkBuild.MaxShaLength;
    public const int MaxHashLength = 64; // lower-hex SHA-256
    public const int MaxUrlLength = EfHatchTrunkBuild.MaxCheckUrlLength;
    public const int MaxProblemLength = 2000;

    public const string ParsedState = "parsed";
    public const string AbsentState = "absent";
    public const string InvalidState = "invalid";
    public static readonly string[] States = [ParsedState, AbsentState, InvalidState];

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(MaxRemoteLength)] public required string Remote { get; set; }
    [MaxLength(MaxRemoteLength)] public required string Canonical { get; set; }
    [MaxLength(MaxRefLength)] public required string Trunk { get; set; }
    [MaxLength(MaxShaLength)] public required string Sha { get; set; }

    [MaxLength(10)] public required string State { get; set; } // one of States

    [MaxLength(MaxHashLength)] public string? Hash { get; set; }

    /// <summary>jsonb; see <see cref="ReadRows"/>/<see cref="WriteRows"/> below. Null when <see cref="State"/> is not <see cref="ParsedState"/>.</summary>
    public string? Rows { get; set; }

    [MaxLength(MaxProblemLength)] public string? Problem { get; set; }

    [MaxLength(MaxShaLength)] public string? LastGoodSha { get; set; }
    [MaxLength(MaxHashLength)] public string? LastGoodHash { get; set; }

    [MaxLength(MaxUrlLength)] public string? Url { get; set; }

    public required DateTimeOffset CheckedAt { get; set; }
    [MaxLength(ClaimRequest.MaxRunnerLength)] public required string Runner { get; set; }
    [MaxLength(Common.PersonName.MaxChars)] public required string CheckedBy { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? WriteRows(IReadOnlyList<PlaybookFileRow> rows) =>
        rows.Count == 0 ? null : JsonSerializer.Serialize(rows, Json);

    /// <summary>The stored list, or empty. A row that will not parse reads as empty rather than throwing the verdict away.</summary>
    public static IReadOnlyList<PlaybookFileRow> ReadRows(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<PlaybookFileRow>>(stored, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// A task the board filed to bring one repository's changelog file current,
/// recorded so the file never lists it - see <see cref="ChangelogTasks"/>.
/// One row per task, keyed on the task and on <see cref="Canonical"/> rather
/// than on a binding, because a write of the repository list replaces every
/// binding row with a new id.
/// </summary>
[Table("ChangelogTasks")]
[Index(nameof(IssueId), IsUnique = true)]
[Index(nameof(Canonical))]
public class EfHatchChangelogTask
{
    public const int MaxRemoteLength = EfHatchProjectRepository.MaxRemoteLength;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The task itself. The record goes with it.</summary>
    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>
    /// The issue whose close filed it. Null once that issue is deleted: the
    /// record stays, so the task stays out of the file.
    /// </summary>
    public long? SourceIssueId { get; set; }
    public EfHatchIssue? SourceIssue { get; set; }

    /// <summary><see cref="RemoteIdentity.Canonical"/> of the repository the task brings current.</summary>
    [MaxLength(MaxRemoteLength)]
    public required string Canonical { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// What a repository's trunk holds at <see cref="DependencyDeclaration.Path"/>,
/// as of the last time something checked - the parsed entries, or why there
/// are none. One row per repository per trunk, keyed on <see cref="Canonical"/>
/// and <see cref="Trunk"/>, the same shape <see cref="EfHatchPlaybookFile"/> is.
/// </summary>
[Table("DependencyFiles")]
[Index(nameof(Canonical), nameof(Trunk), IsUnique = true)]
public class EfHatchDependencyFile
{
    public const int MaxRemoteLength = EfHatchTrunkBuild.MaxRemoteLength;
    public const int MaxRefLength = EfHatchTrunkBuild.MaxRefLength;
    public const int MaxShaLength = EfHatchTrunkBuild.MaxShaLength;
    public const int MaxHashLength = 64; // lower-hex SHA-256
    public const int MaxUrlLength = EfHatchTrunkBuild.MaxCheckUrlLength;
    public const int MaxProblemLength = 2000;

    public const string ParsedState = "parsed";
    public const string AbsentState = "absent";
    public const string InvalidState = "invalid";
    public static readonly string[] States = [ParsedState, AbsentState, InvalidState];

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(MaxRemoteLength)] public required string Remote { get; set; }
    [MaxLength(MaxRemoteLength)] public required string Canonical { get; set; }
    [MaxLength(MaxRefLength)] public required string Trunk { get; set; }
    [MaxLength(MaxShaLength)] public required string Sha { get; set; }

    [MaxLength(10)] public required string State { get; set; } // one of States

    [MaxLength(MaxHashLength)] public string? Hash { get; set; }

    /// <summary>jsonb; see <see cref="ReadEntries"/>/<see cref="WriteEntries"/> below. Null when <see cref="State"/> is not <see cref="ParsedState"/>.</summary>
    public string? Entries { get; set; }

    [MaxLength(MaxProblemLength)] public string? Problem { get; set; }

    [MaxLength(MaxShaLength)] public string? LastGoodSha { get; set; }
    [MaxLength(MaxHashLength)] public string? LastGoodHash { get; set; }

    [MaxLength(MaxUrlLength)] public string? Url { get; set; }

    public required DateTimeOffset CheckedAt { get; set; }
    [MaxLength(ClaimRequest.MaxRunnerLength)] public required string Runner { get; set; }
    [MaxLength(Common.PersonName.MaxChars)] public required string CheckedBy { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? WriteEntries(IReadOnlyList<DeclaredDependency> entries) =>
        entries.Count == 0 ? null : JsonSerializer.Serialize(entries, Json);

    /// <summary>The stored list, or empty. A row that will not parse reads as empty rather than throwing the verdict away.</summary>
    public static IReadOnlyList<DeclaredDependency> ReadEntries(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<DeclaredDependency>>(stored, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// What a repository's trunk holds at <see cref="ChangelogFile.Path"/>, as the
/// board judged it against its own projection the last time something
/// checked. One row per repository per trunk, keyed on <see cref="Canonical"/>
/// and <see cref="Trunk"/>, the same shape <see cref="EfHatchDependencyFile"/> is.
/// </summary>
[Table("ChangelogFiles")]
[Index(nameof(Canonical), nameof(Trunk), IsUnique = true)]
public class EfHatchChangelogFile
{
    public const int MaxRemoteLength = EfHatchTrunkBuild.MaxRemoteLength;
    public const int MaxRefLength = EfHatchTrunkBuild.MaxRefLength;
    public const int MaxShaLength = EfHatchTrunkBuild.MaxShaLength;
    public const int MaxHashLength = 64; // lower-hex SHA-256
    public const int MaxUrlLength = EfHatchTrunkBuild.MaxCheckUrlLength;
    public const int MaxProblemLength = 2000;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(MaxRemoteLength)] public required string Remote { get; set; }
    [MaxLength(MaxRemoteLength)] public required string Canonical { get; set; }
    [MaxLength(MaxRefLength)] public required string Trunk { get; set; }
    [MaxLength(MaxShaLength)] public required string Sha { get; set; }

    [MaxLength(10)] public required string State { get; set; } // one of ChangelogFile.States

    [MaxLength(MaxHashLength)] public string? Hash { get; set; }

    /// <summary>For <c>behind</c>: the entries missing or differing. Null in every other state.</summary>
    public int? Behind { get; set; }

    /// <summary>For <c>foreign</c>: the sentence saying why and what to do.</summary>
    [MaxLength(MaxProblemLength)] public string? Problem { get; set; }

    [MaxLength(MaxUrlLength)] public string? Url { get; set; }

    public required DateTimeOffset CheckedAt { get; set; }
    [MaxLength(ClaimRequest.MaxRunnerLength)] public required string Runner { get; set; }
    [MaxLength(Common.PersonName.MaxChars)] public required string CheckedBy { get; set; }
}

/// <summary>
/// The verdict a check session wrote about an issue - pass or fail, and
/// whatever findings came with it. One row per claim: a second write under the
/// same <see cref="ClaimToken"/> replaces the first, the way a merge or build
/// check's second write for the same key does.
/// </summary>
/// <remarks>
/// This row is itself the audit record, unlike the bare
/// <see cref="EfHatchIssue.ClaimPlaybookId"/> it was written under - so
/// <see cref="PlaybookId"/> and <see cref="StatusId"/> get real navigation
/// properties here, to say under which playbook and in which column the
/// verdict was given even after the issue has moved on. HA-555's apply
/// endpoint alone reads these rows and alone sets <see cref="AppliedAt"/>;
/// nothing here ever touches it.
/// </remarks>
[Table("Verdicts")]
[Index(nameof(IssueId), nameof(ClaimToken), IsUnique = true)]
public class EfHatchVerdict
{
    public const int MaxVerdictLength = 16;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    public required int PlaybookId { get; set; }
    public EfHatchPlaybook? Playbook { get; set; }

    public required int StatusId { get; set; }
    public EfHatchStatus? Status { get; set; }

    [MaxLength(MaxVerdictLength)]
    public required string Verdict { get; set; }

    [MaxLength(EfHatchComment.MaxBodyLength)]
    public string? Findings { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    public required Guid ClaimToken { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null until HA-555's apply endpoint sets it. Never touched here, even on replace.</summary>
    public DateTimeOffset? AppliedAt { get; set; }
}

/// <summary>
/// One area of a project: a named group of capabilities, put in order, and one level
/// deep - an area under another takes no area under it. See docs/hatch.md, "Area".
/// </summary>
/// <remarks>
/// <see cref="Position"/> runs 1 to n among the areas that share a <see cref="ParentId"/>
/// (the top level being those with none), and a name is unique in its project however
/// it is cased. Both are held by <see cref="AreaWrites"/>, not by an index: Postgres
/// checks a unique index per statement, so a renumber inside one save would trip it.
/// </remarks>
[Table("Areas")]
[Index(nameof(ProjectId), nameof(ParentId), nameof(Position))]
public class EfHatchArea
{
    /// <summary>A name is one line, so a capability name's bound.</summary>
    public const int MaxNameLength = 60;

    public const int MaxSummaryLength = 300;

    /// <summary>A note is a line or two, as long as a summary.</summary>
    public const int MaxNoteLength = 300;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>The area this one sits under, in the same project, or null for the top level.</summary>
    public long? ParentId { get; set; }
    public EfHatchArea? Parent { get; set; }

    public required int Position { get; set; }

    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    [MaxLength(MaxSummaryLength)]
    public string? Summary { get; set; }

    /// <summary>A person's line on where the area stands, the one thing the page cannot work out from capabilities.</summary>
    [MaxLength(MaxNoteLength)]
    public string? Note { get; set; }

    /// <summary>Who wrote <see cref="Note"/>, restamped by every save.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? NoteBy { get; set; }

    /// <summary>When <see cref="Note"/> was last saved, even with the same text.</summary>
    public DateTimeOffset? NoteAt { get; set; }

    /// <summary>The level the area is aimed at, 1 to 9. A person writes it; see <c>AreaWrites.SetGoalAsync</c>.</summary>
    public int? GoalLevel { get; set; }

    /// <summary>The day the goal is for, or null.</summary>
    public DateOnly? GoalBy { get; set; }

    /// <summary>The pitch a yes made this area from, or null. At most one area per pitch.</summary>
    public long? PitchId { get; set; }
    public EfHatchPitch? Pitch { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string CreatedBy { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Why a row of <see cref="EfHatchAreaLevel"/> was written.</summary>
public static class AreaLevelCause
{
    /// <summary>The area was added, at level 0.</summary>
    public const string Added = "added";

    /// <summary>A verdict changed the level.</summary>
    public const string Verdict = "verdict";

    /// <summary>A capability was put in the area, taken out of it, or moved between areas, and the level moved.</summary>
    public const string Placed = "placed";

    /// <summary>A capability in the area was deleted, or taken out of it, and the level moved.</summary>
    public const string Removed = "removed";

    /// <summary>The area became, or stopped being, a heading: no other cause is true then.</summary>
    public const string Regrouped = "regrouped";

    /// <summary>The upgrade's first row for an area that existed before the ledger did.</summary>
    public const string Recorded = "recorded";

    public const int MaxLength = 16;
}

/// <summary>
/// One change of an area's level: the level it stood at from <see cref="At"/>. Written by
/// <see cref="AreaLevelLedger"/> only where the level read now differs from the newest row, so a
/// verdict that leaves the level alone writes none. A heading has no level and no row until it has one.
/// </summary>
/// <remarks>
/// <see cref="CapabilityId"/> is a plain id, as on <see cref="EfHatchProjectEvent"/>: a removed
/// capability's trail stays. The rows go with their area.
/// </remarks>
[Table("AreaLevels")]
public class EfHatchAreaLevel
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public required int ProjectId { get; set; }

    public long AreaId { get; set; }
    public EfHatchArea? Area { get; set; }

    /// <summary>The level from <see cref="At"/>, 0 to 9.</summary>
    public required int Level { get; set; }

    public required DateTimeOffset At { get; set; }

    /// <summary>One of <see cref="AreaLevelCause"/>.</summary>
    [MaxLength(AreaLevelCause.MaxLength)]
    public required string Cause { get; set; }

    /// <summary>The capability whose verdict, placement or removal did it, where one did.</summary>
    public long? CapabilityId { get; set; }
}

/// <summary>
/// One climb of an area: the stretch from a goal being set on it to that goal being met, lowered or cleared.
/// Written by <c>AreaWrites.SetGoalAsync</c> and <c>ClearGoalAsync</c> in the same save as the goal. At most one is
/// open (<see cref="EndedAt"/> null) per area: the database holds that. The rows go with their area.
/// </summary>
[Table("AreaClimbs")]
public class EfHatchAreaClimb
{
    public const int MaxWaitingLength = 300;

    /// <summary>The reasons a climb ends: <see cref="EndedWhy"/>.</summary>
    public const string Cleared = "cleared";
    public const string Lowered = "lowered";
    public const string Met = "met";
    public const string NoLadder = "no_ladder";
    public const string Heading = "heading";
    public const string NothingLeft = "nothing_left";
    public const string Restarted = "restarted";

    /// <summary>Made in code, so the <c>climb_started</c> event can carry it in the save that writes the row.</summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid Id { get; set; }

    public required int ProjectId { get; set; }

    public long AreaId { get; set; }
    public EfHatchArea? Area { get; set; }

    /// <summary>
    /// The person who raised the goal, where one did. Null for a key. Where <see cref="AllowanceKey"/> is set, the
    /// owner whose agent allowance it was raised on.
    /// </summary>
    public Guid? RaisedBy { get; set; }

    /// <summary>Their name, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string RaisedByName { get; set; }

    /// <summary>
    /// The key whose yes on a pitch raised the goal on <see cref="RaisedBy"/>'s allowance, or null where a person
    /// raised it.
    /// </summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? AllowanceKey { get; set; }

    public required DateTimeOffset StartedAt { get; set; }

    /// <summary>When the job placed the climb's levels; null until it does.</summary>
    public DateTimeOffset? PlacedAt { get; set; }

    /// <summary>When the climb ended; null while it is open.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>
    /// One of <see cref="Cleared"/>, <see cref="Lowered"/>, <see cref="Met"/>, <see cref="NoLadder"/>,
    /// <see cref="Heading"/>, <see cref="NothingLeft"/>, <see cref="Restarted"/>; null while open.
    /// </summary>
    [MaxLength(16)]
    public string? EndedWhy { get; set; }

    /// <summary>The sentence saying why the climb waits, as <see cref="ClimbVerdict"/> words it; null while it does not.</summary>
    [MaxLength(MaxWaitingLength)]
    public string? Waiting { get; set; }

    /// <summary>Which wait it is: one of <see cref="ClimbWait"/>'s constants; null while it does not wait.</summary>
    [MaxLength(16)]
    public string? WaitingWhy { get; set; }
}

/// <summary>
/// One issue filed for one level of a climb. One row per climb and level. Written by the job that files the climb.
/// </summary>
[Table("AreaClimbIssues")]
public class EfHatchAreaClimbIssue
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public Guid ClimbId { get; set; }
    public EfHatchAreaClimb? Climb { get; set; }

    public required long IssueId { get; set; }

    public required int ProjectId { get; set; }

    public required long AreaId { get; set; }

    /// <summary>The level the issue is for, 1 to 9.</summary>
    public required int Level { get; set; }

    public required DateTimeOffset FiledAt { get; set; }
}

/// <summary>
/// One number posted on an area: what <see cref="Name"/> read on <see cref="Day"/> - see
/// <see cref="AreaNumberWrites"/>. One row per area, name and day, so posting it again replaces
/// it. Whoever holds the number posts it; Hatch never fetches one.
/// </summary>
[Table("AreaNumbers")]
public class EfHatchAreaNumber
{
    public const int MaxNameLength = 40;

    /// <summary>How many different names one project holds, counted over every row it holds.</summary>
    public const int MaxNames = 10;

    /// <summary>How many days before today, in UTC, a number may be for.</summary>
    public const int KeepDays = 400;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The area's project, kept here so a project's names are counted without a join.</summary>
    public required int ProjectId { get; set; }

    public long AreaId { get; set; }
    public EfHatchArea? Area { get; set; }

    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    public required DateOnly Day { get; set; }

    public required decimal Value { get; set; }

    /// <summary>The actor's name: a person's or a key's.</summary>
    [MaxLength(PersonName.MaxChars)]
    public required string PostedBy { get; set; }

    public required DateTimeOffset PostedAt { get; set; }
}

/// <summary>
/// One capability of an ambition: a statement of what has to be true, and a
/// line saying how anyone would tell - see docs/hatch.md, "Capability".
/// </summary>
/// <remarks>
/// A row rather than text in the ambition's description, for the reason a
/// question is a row rather than text in a comment: it can be counted and it
/// can carry a verdict. <see cref="Position"/> runs 1 to n with no gaps within
/// one ambition. That is held by the controller, not by a unique index -
/// Postgres checks a unique index per statement, not at commit, so a renumber
/// inside one <c>SaveChangesAsync</c> would trip it.
/// </remarks>
[Table("Capabilities")]
public class EfHatchCapability
{
    /// <summary>One line each, so a title's bound.</summary>
    public const int MaxStatementLength = 300;

    public const int MaxHowToTellLength = 300;

    /// <summary>The short name's bound, in characters once trimmed; it is also the bound of the stand-in cut from a statement.</summary>
    public const int MaxNameLength = 60;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>
    /// The project the capability belongs to. Null only on a row an older build
    /// inserted during a rollout, which reads as its ambition's project: see
    /// <see cref="CapabilityWrites.ProjectOf"/>. Not <c>required</c>, so a test can
    /// build a row without it.
    /// </summary>
    public int? ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// The ambition that drives this capability, or null for one that sits on its
    /// project alone. Deleting an ambition sets it null and the row stays.
    /// </summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>
    /// Its place among the ambition's capabilities, 1 to n. Null exactly where
    /// <see cref="IssueId"/> is: a loose capability has no order.
    /// </summary>
    public required int? Position { get; set; }

    /// <summary>
    /// An optional short name, one line. Null where none was written - a row
    /// written before the column existed has none, and reads with the start of
    /// its statement standing in: see <c>CapabilityShortName</c>.
    /// </summary>
    [MaxLength(MaxNameLength)]
    public string? Name { get; set; }

    /// <summary>
    /// The area the capability sits in, or null for one placed in none. Set exactly
    /// when <see cref="Level"/> is: a check constraint holds that, and an older
    /// build's insert leaves both null. An area that holds a capability cannot be deleted.
    /// </summary>
    public long? AreaId { get; set; }
    public EfHatchArea? Area { get; set; }

    /// <summary>The readiness level it is written at, 1 to 9: see <see cref="ReadinessScale"/>. Null exactly where <see cref="AreaId"/> is.</summary>
    public int? Level { get; set; }

    /// <summary>
    /// True where a key was the last to place the capability: its area and level are a draft, which
    /// never lifts its area while it does not hold. A person's placement clears it; editing the words
    /// does not. A row from before the column reads false, a person's.
    /// </summary>
    public bool PlacedByKey { get; set; }

    [MaxLength(MaxStatementLength)]
    public required string Statement { get; set; }

    [MaxLength(MaxHowToTellLength)]
    public required string HowToTell { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string CreatedBy { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One thing that happened to a capability or an area, kept on its project so it reads
/// whether or not an ambition drives the capability, and after the capability
/// or the ambition is gone; and, for <see cref="PriorityChanged"/> and <see cref="LadderChanged"/>, one thing that
/// happened to the project's own level or ladder, or to the numbers it holds. See docs/hatch.md, "ProjectEvents".
/// </summary>
/// <remarks>
/// <see cref="CapabilityId"/> and <see cref="AreaId"/> carry no foreign key: a
/// removed capability's or area's history stays. The
/// payload is the issue event's, as written beside it, with <c>position</c>
/// null where the capability has no ambition.
/// </remarks>
[Table("ProjectEvents")]
[Index(nameof(CapabilityId))]
[Index(nameof(ProjectId))]
public class EfHatchProjectEvent
{
    /// <summary>The kinds, all of them. A string, as an issue event's kind is, so a new one is a write.</summary>
    public const string CapabilityAdded = "capability_added";
    public const string CapabilityEdited = "capability_edited";
    public const string CapabilityNamed = "capability_named";
    public const string CapabilityRemoved = "capability_removed";
    public const string CapabilityJudged = "capability_judged";
    public const string CapabilityPlaced = "capability_placed";
    public const string AreaAdded = "area_added";
    public const string AreaRenamed = "area_renamed";
    public const string AreaMoved = "area_moved";
    public const string AreaRemoved = "area_removed";
    public const string GoalSet = "goal_set";
    public const string GoalCleared = "goal_cleared";

    /// <summary>A goal opened a climb on the area: <c>{ climbId, goal, raisedBy }</c>.</summary>
    public const string ClimbStarted = "climb_started";

    /// <summary>A climb ended: <c>{ climbId, why }</c>, <c>why</c> one of <see cref="EfHatchAreaClimb.EndedWhy"/>'s.</summary>
    public const string ClimbEnded = "climb_ended";

    /// <summary>A climb's level was filed as an issue: <c>{ climbId, level, issueKey }</c>. Written by the job.</summary>
    public const string LevelFiled = "level_filed";

    /// <summary>A climb began to wait, or its reason changed: <c>{ climbId, level, why, reason }</c>. Written by the job.</summary>
    public const string ClimbWaiting = "climb_waiting";

    /// <summary>A person asked for the area's next levels to be shaped: <c>{ shapingId, by }</c>.</summary>
    public const string ShapingAsked = "shaping_asked";

    /// <summary>The board filed the shaping ticket: <c>{ shapingId, issueKey, askedBy }</c>. Written by the job or the ask.</summary>
    public const string ShapingFiled = "shaping_filed";

    /// <summary>A waiting ask went without a ticket: <c>{ shapingId, why }</c>, <c>why</c> one of <c>person</c>, <c>nothing_left</c>.</summary>
    public const string ShapingWithdrawn = "shaping_withdrawn";

    public const string GoalSlotted = "goal_slotted";
    public const string NoteSet = "note_set";
    public const string NoteCleared = "note_cleared";

    /// <summary>
    /// The project's own level changed: <c>{ from, to, since }</c>, <c>since</c> being when the level it
    /// replaced was set (null where it never was). It names no area and no capability, so neither history reads it.
    /// </summary>
    public const string PriorityChanged = "priority_changed";

    /// <summary>
    /// The project's ladder changed: <c>{ before, after, version, proposalId, proposalAuthor }</c>, <c>before</c> and
    /// <c>after</c> the whole ladder or null where there was none. It names no area and no capability, so neither
    /// history reads it.
    /// </summary>
    public const string LadderChanged = "ladder_changed";

    /// <summary>
    /// A name's values were removed from the project: <c>{ name, removed }</c>, <c>removed</c> the count that went.
    /// Written only where at least one value went. It names no area and no capability, so neither history reads it.
    /// </summary>
    public const string NumbersRemoved = "numbers_removed";

    /// <summary>
    /// The project's agent allowance changed: <c>{ from, to }</c>, pitches a day. The actor is the owner who
    /// set it. It names no area and no capability, so neither history reads it.
    /// </summary>
    public const string AgentAllowanceChanged = "agent_allowance_changed";

    /// <summary>Not stored: <c>GET /api/areas/{id}/events</c> draws one from each row of the area's level history.</summary>
    public const string LevelChanged = "level_changed";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// The area the event is about: for an area's own kinds, the area; for a capability's,
    /// the one it sat in (after a placement, the one it was put in - the one left, on a take-out).
    /// No foreign key: a removed area's history stays.
    /// </summary>
    public long? AreaId { get; set; }

    /// <summary>The capability the event is about. No foreign key: the row may be gone.</summary>
    public long? CapabilityId { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    [MaxLength(EfHatchIssueEvent.MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>What changed, as <c>jsonb</c>, in the shape the matching issue event has.</summary>
    public string? Payload { get; set; }

    public required DateTimeOffset At { get; set; }
}

/// <summary>
/// One capability served by one epic - see docs/hatch.md, "Capability". The
/// epic must hang beneath the ambition that owns the capability; the
/// controller holds that, as it holds the position rule, not a constraint.
/// </summary>
/// <remarks>
/// The same shape as <see cref="EfHatchDreamThread"/>, and for the same
/// reasons: a composite key in <see cref="HatchContext.OnModelCreating"/>, and
/// no inverse navigation on either end.
/// </remarks>
[Table("CapabilityLinks")]
public class EfHatchCapabilityLink
{
    public required long CapabilityId { get; set; }
    public EfHatchCapability? Capability { get; set; }

    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    public required DateTimeOffset At { get; set; }
}

/// <summary>
/// A session's verdict on a capability: whether it holds, as of a sha. See
/// docs/hatch.md, "Capability". Not <see cref="EfHatchVerdict"/>, which is a
/// check session's pass or fail against a live claim - that word is taken,
/// so this one is called a capability verdict throughout.
/// </summary>
/// <remarks>
/// Append-only, newest first by <see cref="Id"/>. A capability's state is
/// the newest row's <see cref="Verdict"/>, derived on read and never stored -
/// see <see cref="IssueCapabilitiesController"/>.
/// </remarks>
[Table("CapabilityVerdicts")]
[Index(nameof(CapabilityId))]
public class EfHatchCapabilityVerdict
{
    public const int MaxVerdictLength = 16;
    public const int MaxLookedAtLength = 500;
    public const int MaxShaLength = 64;

    public const string Holds = "holds";
    public const string DoesNotHold = "does_not_hold";
    public const string CannotTell = "cannot_tell";

    /// <summary>A capability's state with no verdict yet - never a stored value, only ever read.</summary>
    public const string NotChecked = "not_checked";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long CapabilityId { get; set; }
    public EfHatchCapability? Capability { get; set; }

    [MaxLength(MaxVerdictLength)]
    public required string Verdict { get; set; }

    [MaxLength(MaxLookedAtLength)]
    public required string LookedAt { get; set; }

    [MaxLength(MaxShaLength)]
    public required string Sha { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One epic's outcome on one change to the ambition above it - see
/// docs/hatch.md, "ChangeOutcome". A change is read, never stored (see
/// <see cref="AmbitionChanges"/>); this is the one thing about it that is.
/// </summary>
/// <remarks>
/// <see cref="ChangeEventId"/> carries no foreign key, the way
/// <see cref="EfHatchWorkLogEntry.QuestionId"/> does not: it names an issue
/// event's id, and an event is never deleted on its own. <see cref="Decision"/>,
/// <see cref="DecidedBy"/> and <see cref="DecidedAt"/> are a person's decision on a
/// <see cref="ServesNothing"/> outcome - written by
/// <c>POST /issues/{key}/changes/outcomes/{id}/decision</c>, and null until then.
/// </remarks>
[Table("ChangeOutcomes")]
public class EfHatchChangeOutcome
{
    public const int MaxOutcomeLength = 16;
    public const int MaxWhyLength = 300;
    public const int MaxDecisionLength = 16;

    public const string CarriesOn = "carries_on";
    public const string NotTouched = "not_touched";
    public const string ServesNothing = "serves_nothing";

    public const string Shelve = "shelve";
    public const string Keep = "keep";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The ambition the change happened to.</summary>
    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The epic, a direct child of <see cref="IssueId"/>'s ambition, this outcome is about.</summary>
    public required long EpicId { get; set; }
    public EfHatchIssue? Epic { get; set; }

    /// <summary>The id of the change's newest event - see <see cref="AmbitionChanges"/>.</summary>
    public required long ChangeEventId { get; set; }

    [MaxLength(MaxOutcomeLength)]
    public required string Outcome { get; set; }

    [MaxLength(MaxWhyLength)]
    public required string Why { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string RecordedBy { get; set; }

    public required DateTimeOffset RecordedAt { get; set; }

    [MaxLength(MaxDecisionLength)]
    public string? Decision { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public string? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }
}

/// <summary>
/// One thing that happened to an issue. Append-only, written by every mutating
/// endpoint, never edited and never deleted except with its issue.
///
/// There is no reporting in the MVP and this table is still written from Phase
/// 1, because an event log is the one feature that cannot be added
/// retroactively: turned on in March, it answers nothing about February. The
/// cost is a row per edit and the benefit is that throughput, cycle time, and
/// "when did this actually move" are a query away rather than a migration away.
/// </summary>
/// <remarks>
/// Rank-only moves are deliberately not events. Dragging a card up its column
/// is board hygiene, not work, and logging it would bury the status changes
/// that matter under a hundred lines of tidying.
/// </remarks>
[Table("IssueEvents")]
[Index(nameof(IssueId), nameof(At))]
[Index(nameof(At), nameof(Id))]
[Index(nameof(Actor), nameof(At))]
// The reports and the health poll read the trail by kind from a time on
// (HA-2782): status changes, stalls, answers, the claim kinds. Without it each
// read walks every kind to keep one.
[Index(nameof(Kind), nameof(At))]
// "The newest earlier event of one kind, per issue" stops at one row only with
// all three columns; (IssueId, At) reads an issue's whole old trail first.
[Index(nameof(IssueId), nameof(Kind), nameof(At))]
public class EfHatchIssueEvent
{
    public const int MaxKindLength = 32;

    /// <summary>The kinds, all of them. A string rather than an enum so a new one is a write, not a migration.</summary>
    public const string Created = "created";
    public const string Retitled = "retitled";
    public const string Redescribed = "redescribed";
    public const string Respecified = "respecified";
    public const string Retyped = "retyped";
    public const string StatusChanged = "status_changed";

    /// <summary>A todo entered or left its list's inbox. Payload <c>{ from, to }</c>, each a time or null. Creation writes none.</summary>
    public const string InboxChanged = "inbox_changed";

    /// <summary>The merge train brought the branch current - see <see cref="EfHatchIssue.BroughtCurrentAt"/>. Written on every call: the train only reports a real update.</summary>
    public const string BroughtCurrent = "brought_current";

    /// <summary>A check session recorded a verdict - see <see cref="EfHatchVerdict"/>. Written unconditionally: this is not a poll, so there is no "only when changed" guard.</summary>
    public const string VerdictRecorded = "verdict_recorded";

    /// <summary>
    /// A second consecutive fail of the same playbook, with no pass or answer
    /// in between, held the issue rather than moving it - see
    /// <see cref="WorkController.VerdictWork"/> and <see cref="VerdictStreak"/>.
    /// Written beside the <c>question</c> comment it pairs with, not instead
    /// of <see cref="VerdictRecorded"/>, which this call writes nothing of its
    /// own: the row it is reading was already written by <c>POST .../verdicts</c>.
    /// </summary>
    public const string VerdictHeld = "verdict_held";

    public const string ParentChanged = "parent_changed";

    /// <summary>
    /// The issue this one was filed from changed. The payload's <c>from</c>
    /// and <c>to</c> are display keys, either null, written on the issue that
    /// changed and on no other.
    /// </summary>
    public const string FiledFromChanged = "filed_from_changed";

    /// <summary>
    /// The board filed a task under this issue as it closed, to bring a
    /// repository's changelog file current - see <see cref="ChangelogTasks"/>.
    /// The payload's <c>key</c> is the task's display key and <c>canonical</c>
    /// the repository it is for; written on the closed issue, by the board.
    /// </summary>
    public const string ChangelogTaskFiled = "changelog_task_filed";

    /// <summary>
    /// The upgrade split an old issue's texts: a key's words moved out of the
    /// description, and the person's last words stayed in it - see
    /// <see cref="IssueTextSplit"/>. The payload is
    /// <c>{ from: { description, specification }, to: { description, specification } }</c>,
    /// both texts as they were and as they are. Written by <c>the board</c>,
    /// once per issue, in place of a <see cref="Redescribed"/> and a
    /// <see cref="Respecified"/>.
    /// </summary>
    public const string TextsSplit = "texts_split";

    /// <summary>
    /// A board upgraded before HA-2972 had already split this issue's texts
    /// while part of its history was written under <c>operator</c> - see
    /// <see cref="IssueTextPutBack"/>. Both texts went back as the
    /// <see cref="TextsSplit"/> event's <c>from</c> held them. The payload is
    /// <c>{ from: { description, specification }, to: { description, specification } }</c>,
    /// both texts as they were (the split's own <c>to</c>) and as they are
    /// now. Written by <c>the board</c>, once per issue, beside the
    /// <see cref="TextsSplit"/> event, which stays.
    /// </summary>
    public const string TextsPutBack = "texts_put_back";

    /// <summary>
    /// The issue moved to another project, carrying the subtree under it
    /// along with it unless a caller asked otherwise. The payload's
    /// <c>from</c> and <c>to</c> are display keys, on every issue the move
    /// touched; the root of the move additionally carries <c>descendants</c>,
    /// a count of how many other issues moved with it.
    /// </summary>
    public const string ProjectChanged = "project_changed";

    public const string ReadyChanged = "ready_changed";

    /// <summary>The day to look again at a parked ticket was set, changed or cleared. Payload <c>{ from, to }</c>, each a bare <c>yyyy-MM-dd</c> or null.</summary>
    public const string LookAgainChanged = "look_again_changed";
    public const string DueChanged = "due_changed";

    /// <summary>Who asked for a todo was set, changed or cleared. Payload <c>{ from, to }</c>, each side <c>{ name, personId }</c> or null.</summary>
    public const string AskedByChanged = "asked_by_changed";

    /// <summary>A todo was marked as needing a ticket, or the mark was taken off. Payload <c>{ from, to }</c>, each side a boolean.</summary>
    public const string NeedsTicketChanged = "needs_ticket_changed";

    /// <summary>A todo was left out of the client's report, or put back in. Payload <c>{ from, to }</c>, each side a boolean.</summary>
    public const string LeftOutOfReportChanged = "left_out_of_report_changed";

    /// <summary>Where a todo's ask came from was set, changed or cleared. Payload <c>{ from, to }</c>, each side <c>{ kind, quote, link }</c> or null.</summary>
    public const string SourceChanged = "source_changed";

    /// <summary>
    /// The issue was pointed at a pull request, or taken off one. The field
    /// holds one URL; this is what makes the trail hold every URL it has ever
    /// held - see <see cref="EfHatchIssue.PullRequestUrl"/>.
    /// </summary>
    public const string PullRequestChanged = "pull_request_changed";

    /// <summary>
    /// The pull request recorded on the issue was read as closed without
    /// merging - see <see cref="EfHatchIssue.PullRequestClosedAt"/>. Written
    /// once; a second read of the same close is a no-op and writes nothing.
    /// </summary>
    public const string PullRequestClosed = "pull_request_closed";

    /// <summary>
    /// What the forge says of the pull request recorded on the issue - its merge
    /// state, its review decision, or the head sha they are about - changed.
    /// The payload is <c>{ from, to }</c>, each side
    /// <c>{ mergeState, reviewDecision, headSha }</c>, and <c>from</c> is null
    /// for the first read. A repeat of the stored state writes nothing - see
    /// <see cref="EfHatchIssue.PullRequestMergeState"/>.
    /// </summary>
    public const string PullRequestStateChanged = "pull_request_state_changed";

    /// <summary>
    /// The issue was given to somebody, handed to somebody else, or taken off
    /// everybody. The payload's <c>from</c> and <c>to</c> each carry a
    /// <c>name</c> beside the kind and the id, and that is load-bearing: an
    /// assignee resolves only while the identity is live, so an id alone would
    /// stop reading the day a person is deleted or a key is revoked - which is
    /// exactly when "whose was this in March" gets asked. The same argument
    /// <see cref="EfHatchIssue.CreatedBy"/> makes for being a name.
    /// </summary>
    public const string AssigneeChanged = "assignee_changed";

    /// <summary>
    /// The issue was pinned to a model, moved to another, or handed back to
    /// the playbook. What a ticket was spent on is a question somebody asks
    /// after the bill, so the trail holds every value the column has held -
    /// see <see cref="EfHatchIssue.ModelOverride"/>.
    /// </summary>
    public const string ModelOverrideChanged = "model_override_changed";

    /// <summary>The same, for the thinking budget - see <see cref="EfHatchIssue.EffortOverride"/>.</summary>
    public const string EffortOverrideChanged = "effort_override_changed";

    /// <summary>
    /// The planning pick on the issue changed - see <see cref="EfHatchIssue.PlanningModel"/>.
    /// The payload carries <c>model</c> and <c>effort</c>, each <c>{ from, to }</c>, for the fields that changed.
    /// </summary>
    public const string PlanningPickChanged = "planning_pick_changed";

    /// <summary>The same, for the coding pick - see <see cref="EfHatchIssue.CodingModel"/>.</summary>
    public const string CodingPickChanged = "coding_pick_changed";

    /// <summary>
    /// The issue's priority level changed - see
    /// <see cref="EfHatchIssue.Priority"/>. The payload carries both sides by
    /// name, so the trail says which way it went rather than only that
    /// somebody touched it: "who put this at the front of the night, and
    /// when" is the question a level that reorders a whole board has to be
    /// able to answer.
    /// </summary>
    public const string PriorityChanged = "priority_changed";

    /// <summary>
    /// The issue was marked express, or unmarked, back when that was a bool -
    /// see <see cref="EfHatchIssue.PreApproval"/>. Superseded by
    /// <see cref="PreApprovalChanged"/>; nothing writes this kind any longer,
    /// but old rows still carry it and nothing reads or migrates them.
    /// </summary>
    public const string ExpressChanged = "express_changed";

    /// <summary>
    /// The issue's pre-approval level changed - see
    /// <see cref="EfHatchIssue.PreApproval"/>. The payload carries both sides
    /// by name, the same as <see cref="PriorityChanged"/>.
    /// </summary>
    public const string PreApprovalChanged = "pre_approval_changed";

    /// <summary>
    /// The issue's local-model level changed - see
    /// <see cref="EfHatchIssue.LocalModel"/>. The payload carries both sides
    /// by name, the same as <see cref="PreApprovalChanged"/>.
    /// </summary>
    public const string LocalModelChanged = "local_model_changed";

    /// <summary>
    /// The issue was marked for design, or the mark was taken off - see
    /// <see cref="EfHatchIssue.Design"/>. The payload carries both sides as
    /// booleans, <c>from</c> and <c>to</c>. Written once at filing as well,
    /// when the issue is born marked.
    /// </summary>
    public const string DesignChanged = "design_changed";

    /// <summary>
    /// A person marked the issue to be split - see <see cref="EfHatchIssue.SplitAskedAt"/>. The payload
    /// carries the question the mark names as <c>questionId</c>.
    /// </summary>
    public const string SplitAsked = "split_asked";

    /// <summary>
    /// The mark to split ended. The payload carries <c>reason</c>: <c>withdrawn</c>, <c>split</c>,
    /// <c>answered</c>, <c>child</c>, <c>finished</c>, <c>deferred</c> or <c>parked</c>.
    /// </summary>
    public const string SplitUnasked = "split_unasked";

    /// <summary>
    /// A session that held the claim declined the mark to split. The payload carries its <c>reason</c>; the
    /// same words are a comment on the issue, and the mark is cleared.
    /// </summary>
    public const string SplitDeclined = "split_declined";

    /// <summary>
    /// The design for a marked issue was finished - see
    /// <see cref="EfHatchIssue.DesignDoneAt"/>. Written once, by whoever said
    /// so; saying it again writes nothing.
    /// </summary>
    public const string Designed = "designed";

    /// <summary>
    /// The issue's title level changed - see <see cref="EfHatchIssue.TitleLevel"/>.
    /// The payload carries both sides by name as <c>from</c> and <c>to</c>, the
    /// same as <see cref="LocalModelChanged"/>.
    /// </summary>
    public const string TitleLevelChanged = "title_level_changed";

    /// <summary>
    /// The issue's category changed - see <see cref="EfHatchIssue.Category"/>.
    /// The payload carries both sides by name as <c>from</c> and <c>to</c>, the
    /// same as <see cref="TitleLevelChanged"/>. A filing writes none.
    /// </summary>
    public const string CategoryChanged = "category_changed";

    /// <summary>
    /// A question's level changed - see <see cref="EfHatchComment.Level"/>. The
    /// payload carries <c>questionId</c> and both levels by name, as
    /// <c>from</c> and <c>to</c>.
    /// </summary>
    public const string QuestionLevelChanged = "question_level_changed";

    /// <summary>
    /// A person stopped a question's clock - see <see cref="EfHatchComment.ClockStoppedAt"/>
    /// and <see cref="QuestionClockStop"/>. The payload is <c>{ questionId }</c>.
    /// </summary>
    public const string QuestionClockStopped = "question_clock_stopped";

    /// <summary>
    /// `POST /issues/{key}/questions/{id}/promote` turned an answered
    /// question's answer into a bullet under the ambition's
    /// <c>## Principles</c> heading. Written on the ambition, beside the
    /// <see cref="Redescribed"/> event the same call writes for the edit
    /// itself. The payload is <c>{ questionId, issueKey, principle }</c>.
    /// </summary>
    public const string PrinciplePromoted = "principle_promoted";

    /// <summary>
    /// An issue's human-work override changed - see
    /// <see cref="EfHatchIssue.HumanWork"/>. The payload carries both sides
    /// as <c>human</c>, <c>local</c>, <c>agent</c> or <c>inherit</c>.
    /// </summary>
    public const string HumanWorkChanged = "human_work_changed";

    /// <summary>
    /// A story's one-PR override changed - see
    /// <see cref="EfHatchIssue.OnePullRequest"/>. The payload carries both
    /// sides as <c>on</c>, <c>off</c> or <c>inherit</c>.
    /// </summary>
    public const string OnePrChanged = "one_pr_changed";

    /// <summary>
    /// An issue's own runner tags changed - see <see cref="EfHatchIssue.RunnerTags"/>.
    /// The payload is <c>{ from, to }</c>, both sides a real array.
    /// </summary>
    public const string RunnerTagsChanged = "runner_tags_changed";

    /// <summary>
    /// An issue's dangerous flag changed - see <see cref="EfHatchIssue.Dangerous"/>.
    /// The payload is <c>{ from, to }</c>, either side null.
    /// </summary>
    public const string DangerousChanged = "dangerous_changed";

    /// <summary>
    /// A runner was omitted from an issue, or the reason it is omitted was
    /// rewritten - see <see cref="EfHatchIssueRunnerOmission"/>. The payload is
    /// <c>{ runner, reason, from }</c>: <c>from</c> is the reason it replaced,
    /// null when the omission is new or had none.
    /// </summary>
    public const string RunnerOmitted = "runner_omitted";

    /// <summary>
    /// An issue's own omission of a runner was lifted - see <see
    /// cref="EfHatchIssueRunnerOmission"/>. The payload is <c>{ runner, moved? }</c>:
    /// <c>moved</c> is the name of the column the ticket moved into, present when
    /// the move ended a runner's own recusal (see <c>Recusals</c>) and absent for
    /// a lift by hand.
    /// </summary>
    public const string RunnerOmissionLifted = "runner_omission_lifted";

    /// <summary>
    /// An issue's no-code declaration changed - see <see cref="EfHatchIssue.NoCode"/>.
    /// The payload is <c>{ from, to }</c>, either side null, and <c>moved</c>
    /// names the column when a move into one left of review cleared it.
    /// </summary>
    public const string NoCodeChanged = "no_code_changed";

    /// <summary>
    /// An issue's stopgap mark changed - see <see cref="EfHatchIssue.Stopgap"/>.
    /// The payload is <c>{ from, to, cause }</c>: the reason before and after,
    /// either null, and the cause's display key or null.
    /// </summary>
    public const string StopgapChanged = "stopgap_changed";

    /// <summary>
    /// A branch or a pull request appeared and the no-code declaration was
    /// cleared - see <see cref="NoCode.SetAside"/>. The payload is
    /// <c>{ reason, ... }</c>: the reason that was set aside, and what set it aside.
    /// </summary>
    public const string NoCodeSetAside = "no_code_set_aside";

    /// <summary>
    /// An issue's waiting pull request was written, replaced, removed or
    /// cleared - see <see cref="EfHatchIssue.WaitingPrTitle"/>. The payload is
    /// <c>{ from, to }</c>, each side <c>{ title, branch, sha }</c> or null, and
    /// <c>pullRequest</c> carries the url when recording one cleared it.
    /// </summary>
    public const string WaitingPullRequestChanged = "waiting_pull_request_changed";

    /// <summary>
    /// A session proposed changes to playbooks - see <see cref="EfHatchPlaybookProposal"/>.
    /// The payload is <c>{ proposalId, changes, reason }</c>.
    /// </summary>
    public const string PlaybookProposed = "playbook_proposed";

    /// <summary>
    /// A person approved a pending playbook proposal naming this issue - see
    /// <see cref="EfHatchPlaybookProposal"/>. The payload is <c>{ proposalId }</c>.
    /// </summary>
    public const string PlaybookProposalApproved = "playbook_proposal_approved";

    /// <summary>
    /// A person rejected a pending playbook proposal naming this issue - see
    /// <see cref="EfHatchPlaybookProposal"/>. The payload is <c>{ proposalId }</c>.
    /// </summary>
    public const string PlaybookProposalRejected = "playbook_proposal_rejected";

    /// <summary>
    /// A session proposed a change to a project's ladder - see <see cref="EfHatchLadderProposal"/>.
    /// The payload is <c>{ proposalId, project, reason }</c>, <c>project</c> being its key.
    /// </summary>
    public const string LadderProposed = "ladder_proposed";

    /// <summary>
    /// An owner approved a pending ladder proposal naming this issue - see <see cref="EfHatchLadderProposal"/>.
    /// The payload is <c>{ proposalId }</c>.
    /// </summary>
    public const string LadderProposalApproved = "ladder_proposal_approved";

    /// <summary>
    /// An owner rejected a pending ladder proposal naming this issue - see <see cref="EfHatchLadderProposal"/>.
    /// The payload is <c>{ proposalId }</c>.
    /// </summary>
    public const string LadderProposalRejected = "ladder_proposal_rejected";

    /// <summary>
    /// An issue's release note changed - see <see cref="EfHatchIssue.ReleaseNote"/>.
    /// The payload is <c>{ from, to }</c>, either side null.
    /// </summary>
    public const string ReleaseNoteChanged = "release_note_changed";

    /// <summary>
    /// An issue's human note changed - see <see cref="EfHatchIssue.HumanNoteDo"/>. The payload is
    /// <c>{ from, to }</c>, each a note (<c>{ do, minutes, with }</c>) or null.
    /// </summary>
    public const string HumanNoteChanged = "human_note_changed";

    /// <summary>An increment left this ticket where it found it - see <see cref="EfHatchIssue.StalledAt"/>.</summary>
    public const string Stalled = "stalled";

    /// <summary>
    /// A runner asked for a stall mark and the board declined, because the
    /// claim spent nothing - see <see cref="SpentNothing"/>. The payload is
    /// <c>{ why, because }</c>, <c>because</c> being <c>spent_nothing</c>;
    /// the actor is whoever sent the mark. The issue's
    /// <see cref="EfHatchIssue.StalledAt"/> is untouched.
    /// </summary>
    public const string StallDeclined = "stall_declined";

    /// <summary>A person marked this ticket for the loop to keep off - see <see cref="EfHatchIssue.Held"/>.</summary>
    public const string Held = "held";

    /// <summary>A person let the loop resume dispatching this ticket.</summary>
    public const string Resumed = "resumed";

    /// <summary>
    /// An epic's <see cref="EfHatchIssue.WipLimit"/> was set, changed or
    /// cleared. The payload carries both sides, the same as
    /// <see cref="PriorityChanged"/>; an unset side is null, not the default.
    /// </summary>
    public const string WipLimitChanged = "wip_limit_changed";

    /// <summary>
    /// An ambition's <see cref="EfHatchIssue.BudgetUsd"/> was set, changed or
    /// cleared. The payload carries both sides, as <see cref="WipLimitChanged"/>
    /// does; an unset side is null.
    /// </summary>
    public const string BudgetChanged = "budget_changed";

    /// <summary>
    /// The issue was made to wait on another, or freed from one. Written on the
    /// issue that waits and on it alone - the edge is that issue's, and a second
    /// event on the blocker would be the same fact filed twice.
    /// </summary>
    public const string DependencyAdded = "dependency_added";

    /// <summary>The reverse - see <see cref="DependencyAdded"/>.</summary>
    public const string DependencyRemoved = "dependency_removed";

    /// <summary>
    /// `PUT /issues/{key}/dreams` replaced the set of dreams this issue drew
    /// on - see HA-1722. The payload is `{ from, to }`, both sides every dream
    /// id sorted ascending.
    /// </summary>
    public const string DreamsWoven = "dreams_woven";

    /// <summary>
    /// `PUT /issues/{key}/serves` replaced the set of capabilities this epic
    /// serves. The payload is `{ from, to }`, both sides every capability id
    /// sorted ascending.
    /// </summary>
    public const string ServesChanged = "serves_changed";

    /// <summary>
    /// `POST /issues/{key}/capabilities` added a capability to this ambition.
    /// The payload is `{ id, position, statement, howToTell, name }`, `name`
    /// null where none was written. An event written before `howToTell` or
    /// `name` was added carries none, so a reader must not assume either.
    /// </summary>
    public const string CapabilityAdded = "capability_added";

    /// <summary>
    /// `PATCH /issues/{key}/capabilities/{id}` changed a capability's words.
    /// The payload is `{ id, position, from: { statement, howToTell, name },
    /// to: { statement, howToTell, name } }`, whole values on each side. An
    /// event written before `name` was added carries none on either side. An
    /// edit that changes the name and nothing else is
    /// <see cref="CapabilityNamed"/> instead.
    /// </summary>
    public const string CapabilityEdited = "capability_edited";

    /// <summary>
    /// `PATCH /issues/{key}/capabilities/{id}` changed a capability's name and
    /// nothing else. The payload is `{ id, position, from, to }`, each side the
    /// name or null. Deliberately not in <c>AmbitionChanges.Kinds</c>: a name
    /// changes no promise, so it opens no change and sends no session.
    /// </summary>
    public const string CapabilityNamed = "capability_named";

    /// <summary>
    /// `PUT /issues/{key}/capabilities/order` put the capabilities in a new
    /// order. One event per call: the payload is `{ from, to }`, both sides
    /// every capability id in order, since one reorder can move every row.
    /// </summary>
    public const string CapabilityMoved = "capability_moved";

    /// <summary>
    /// `DELETE /issues/{key}/capabilities/{id}` removed a capability. The
    /// payload is `{ id, position, statement, howToTell, name }` as it stood.
    /// An event written before `howToTell` or `name` was added carries none,
    /// so a reader must not assume either.
    /// </summary>
    public const string CapabilityRemoved = "capability_removed";

    /// <summary>
    /// `POST /issues/{key}/capabilities/{id}/verdicts` recorded a capability
    /// verdict - see <see cref="EfHatchCapabilityVerdict"/>. Not the same
    /// thing as <see cref="VerdictRecorded"/>, which is a check session's
    /// pass or fail against a live claim. The payload is `{ id, position,
    /// verdict, sha, author }`.
    /// </summary>
    public const string CapabilityJudged = "capability_judged";

    /// <summary>
    /// `POST /issues/{key}/changes/{eventId}/outcomes` recorded an outcome
    /// on this epic - see <see cref="EfHatchChangeOutcome"/>. Written on the
    /// epic, not on the ambition the change happened to. The payload is
    /// `{ ambition, changeEventId, outcome, why }`, `ambition` the ambition's
    /// display key.
    /// </summary>
    public const string ChangeOutcomeRecorded = "change_outcome_recorded";

    /// <summary>
    /// `POST /issues/{key}/changes/outcomes/{id}/decision` recorded a person's
    /// decision on this epic's outcome - shelve it or keep it running. Written
    /// on the epic. The payload is `{ ambition, changeEventId, decision }`,
    /// `ambition` the ambition's display key.
    /// </summary>
    public const string ChangeDecided = "change_decided";

    /// <summary>
    /// `POST /issues/{key}/remand` shelved this issue into a dream - see
    /// HA-2347. Written on the root and on every descendant that moved, beside
    /// the <see cref="StatusChanged"/>. The payload is `{ dreamId, to, toId,
    /// root }`: the column named and numbered as a status change does, and
    /// whether this was the issue the remand was made from.
    /// </summary>
    public const string Remanded = "remanded";

    /// <summary>
    /// A split made this ticket, or moved it, or cut it in two. Written on every ticket the split touched.
    /// The payload is `{ role, from, to, ... }`, `role` one of `original`, `new`, `moved`, `cut` and `second`,
    /// and `from` and `to` the keys of the ticket the work left and the one it reached. (`split` is a
    /// to-do cut in two, and is another thing.)
    /// </summary>
    public const string SplitOff = "split_off";

    /// <summary>A person pressed <b>Leave it parked</b> on the Ballot card for a split a session made. No payload.</summary>
    public const string SplitSeen = "split_seen";

    /// <summary>
    /// A runner took the lease on this issue - see
    /// <see cref="EfHatchIssue.ClaimToken"/>. Written because the trail's
    /// question is "who took this ticket", and on a board worked by several
    /// checkouts that is a question with a wrong answer.
    /// </summary>
    public const string ClaimTaken = "claim_taken";

    /// <summary>
    /// The claim a take found on the row had already gone quiet past its lease -
    /// silence, a session that stopped printing, or a runner giving up on its
    /// own after a partition - and the take that follows is a takeover rather
    /// than a fresh claim. Written before <see cref="ClaimTaken"/>, so the trail
    /// says who stopped answering and when before it says who holds it now. A
    /// kind is a string, so this needed no migration.
    /// </summary>
    public const string ClaimLapsed = "claim_lapsed";

    /// <summary>
    /// The holder let go of it, presenting the token it was given. The payload
    /// carries <c>outcome</c> beside <c>from</c> and <c>to</c> - one of
    /// <see cref="ClaimOutcomes"/>, or absent where the caller did not say how
    /// the increment ended, which is a release nothing here refuses.
    /// </summary>
    public const string ClaimReleased = "claim_released";

    /// <summary>
    /// A person ordered a runner to work this ticket from the Runners page -
    /// see <see cref="EfHatchRunner.OrderKind"/>. The payload is
    /// <c>{ runner, by }</c>.
    /// </summary>
    public const string Ordered = "ordered";

    /// <summary>
    /// A runner's verdict on whether the issue's branch merges with the trunk
    /// changed - see <see cref="EfHatchMergeCheck"/>. The payload carries the
    /// canonical remote, because an issue may hold one verdict per repository,
    /// and <c>from</c> and <c>to</c> as <c>{ verdict, files }</c> (<c>from</c> is
    /// null for the first verdict on that repository). A verdict that repeats
    /// the stored one writes none: the trail is for when a branch started and
    /// stopped conflicting, not for how often somebody looked.
    /// </summary>
    public const string MergeCheckChanged = "merge_check_changed";

    /// <summary>
    /// What a repository holds for this issue's branch changed - see
    /// <see cref="EfHatchLanding"/>. The payload carries the canonical remote,
    /// because an issue may hold one landing per repository, and <c>from</c>
    /// and <c>to</c> as <c>{ sha, containedBy }</c> (<c>from</c> is null for the
    /// first landing on that repository). A write that repeats what is stored
    /// writes none: the trail is for when a sha landed or was confirmed
    /// contained, not for how often somebody looked.
    /// </summary>
    public const string LandingChanged = "landing_changed";

    /// <summary>
    /// A runner's verdict on the build on the tip of the issue's branch changed -
    /// see <see cref="EfHatchBuildCheck"/>. The payload carries the canonical
    /// remote, because an issue may hold one verdict per repository, and
    /// <c>from</c> and <c>to</c> as <c>{ verdict, sha, failing }</c> (<c>from</c>
    /// is null for the first verdict on that repository; <c>failing</c> is the
    /// names of the checks). Written when the verdict, the sha or the set of
    /// failing names changes, so the trail says when a build started failing and
    /// when it stopped. A verdict that repeats the stored one, and a mark that
    /// only sets whether an increment pushed the sha, write none.
    /// </summary>
    public const string BuildCheckChanged = "build_check_changed";

    /// <summary>
    /// The issue fixing a failing trunk changed - see <see cref="EfHatchTrunkBuild"/>.
    /// Written on the issue named and on the issue let go. The payload is
    /// <c>{ trunk, repository, sha, from, to, why }</c>: <c>repository</c> is the
    /// canonical remote, <c>from</c> and <c>to</c> are issue keys or null (the
    /// issue named reads <c>from</c> null, the issue let go reads <c>to</c> null),
    /// and <c>why</c> is one of <see cref="TrunkFixReasons"/>. The actor is the
    /// caller, or <c>Hatch</c> where a verdict let the issue go.
    /// </summary>
    public const string TrunkFixChanged = "trunk_fix_changed";

    /// <summary>
    /// A runner recorded that the issue came from outside - see
    /// <see cref="EfHatchContribution"/>. The actor is the runner's key. The
    /// payload is <c>{ pullRequestUrl, headBranch, authorLogin,
    /// authorAssociation, originInstance, originProjectKey, originKey }</c>,
    /// each null where the record holds none. Written once, by the write that
    /// creates the record; a write that repeats it writes none.
    /// </summary>
    public const string ContributionFiled = "contribution_filed";

    /// <summary>
    /// The operator took it off somebody - the same column cleared, and a
    /// different fact. A runner letting go and a person prising a ticket loose
    /// are told apart by the kind and not by the payload, which is the same
    /// <c>{ from, to }</c> shape either way.
    /// </summary>
    public const string ClaimCleared = "claim_cleared";

    /// <summary>
    /// This issue's runner was told, at a claim heartbeat, that the board had
    /// chosen it to make room for an emergency issue - see <c>Preemption</c>
    /// for the five rules. The payload carries <c>emergencyKey</c> and
    /// <c>emergencyTitle</c>, its own shape rather than <c>{ from, to }</c>:
    /// this is a fact plus a detail, not a transition, the same reasoning
    /// <see cref="MergeCheckChanged"/>'s payload gets its own remark for. Also
    /// doubles as the record of "already told" - a heartbeat asks whether an
    /// issue carries one of these since its own <c>ClaimedAt</c> the same way
    /// <c>WorkController.LetGoAsync</c> asks whether a trail carries a release
    /// since its last status change, so nothing about a preemption is ever
    /// nominated or written down in advance.
    /// </summary>
    public const string ClaimPreempted = "claim_preempted";

    /// <summary>
    /// This head has been judged <see cref="WorkKinds.Merge"/> or
    /// <see cref="WorkKinds.Update"/> continuously past
    /// <see cref="Runners.TrainStallSeconds"/>, and its driver has been passed
    /// over for another live, eligible runner - see
    /// <see cref="TrainWatch.Observe"/>. The payload carries
    /// <c>{ passedOver, elected }</c>, runner names, with <c>elected</c> null
    /// when nobody else was eligible. Written once per window, the same way a
    /// restarted window writes the next one - never on a beat that finds the
    /// clock already clear.
    /// </summary>
    public const string DriverStalled = "driver_stalled";

    /// <summary>
    /// A person set a runner aside from this project's train - see
    /// <see cref="EfHatchProjectRunnerAside"/>. Written on the head ticket, the
    /// actor the person; the payload carries <c>{ runner }</c>.
    /// </summary>
    public const string RunnerSetAside = "runner_set_aside";

    /// <summary>A person put a runner set aside back. The payload carries <c>{ runner }</c>.</summary>
    public const string RunnerPutBack = "runner_put_back";

    /// <summary>
    /// A person chose the runner that drives this project's train. Written on the
    /// head ticket, the actor the person; the payload carries <c>{ runner }</c>.
    /// </summary>
    public const string DriverChosen = "driver_chosen";

    /// <summary>A person cleared the chosen driver. The payload carries <c>{ runner }</c>, the one cleared.</summary>
    public const string DriverCleared = "driver_cleared";

    /// <summary>
    /// An owner or admin restarted this project's merge train while this issue
    /// was its head: the watch was forgotten and the loops were told to forget
    /// their refusals. The payload carries <c>{ project, sequence }</c>. Written
    /// only where the train had a head to write it on.
    /// </summary>
    public const string TrainRestarted = "train_restarted";

    public const string Commented = "commented";

    /// <summary>A message was sent to whichever session is working the issue.</summary>
    public const string Messaged = "messaged";

    /// <summary>A message was put in front of a session. The payload names the comment and the runner.</summary>
    public const string MessageDelivered = "message_delivered";

    /// <summary>A question was asked, and the issue is waiting on a person until it is answered.</summary>
    public const string Asked = "asked";

    /// <summary>A question was answered. The payload names which one.</summary>
    public const string Answered = "answered";

    /// <summary>
    /// A move into a full WIP section was let through because a person said
    /// <em>move anyway</em> - see <see cref="WipGate"/>.
    /// Written beside <see cref="StatusChanged"/> by the same save, actor and
    /// instant, with payload <c>{ limit, load, to }</c> where <c>load</c> is the
    /// load the move left, counting the card itself (so a 5-of-5 refusal that is
    /// overridden writes "6 of 5"). Written only when the move would otherwise
    /// have been refused - an override on a move that had room, or on an issue
    /// already counted, writes nothing.
    /// </summary>
    public const string WipOverridden = "wip_overridden";

    public const string Imported = "imported";

    /// <summary>
    /// A todo was split into two. Written on the first with payload <c>{ into }</c>,
    /// the new todo's display key, and on the second with payload <c>{ from }</c>,
    /// the first's - see <c>POST /api/lists/{key}/todos</c>'s <c>splitFromKey</c>.
    /// </summary>
    public const string Split = "split";

    /// <summary>
    /// A todo was asked for again. Written with a <c>repeat</c> comment, in place of <see cref="Commented"/>. Payload
    /// <c>{ askedBy: { name, personId } | null, meeting: string | null }</c>.
    /// </summary>
    public const string RepeatAsked = "repeat_asked";

    /// <summary>
    /// A key posted a draft on a todo it had, and the todo went back to its owner. Written with the <c>draft</c> comment, in place of
    /// <see cref="Commented"/>, beside <see cref="AssigneeChanged"/> and <see cref="InboxChanged"/>, all at one time. No payload.
    /// </summary>
    public const string Drafted = "drafted";

    /// <summary>
    /// A person said a draft on a todo was sent. Payload <c>{ commentId }</c>, the draft's id. Written once for a draft, however many
    /// people say it; the todo stays as it was.
    /// </summary>
    public const string DraftSent = "draft_sent";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>Set by EF fixup when the event is added through <see cref="EfHatchIssue.Events"/> - see <see cref="EfHatchComment.IssueId"/>.</summary>
    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Actor { get; set; }

    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>
    /// What changed, as <c>jsonb</c>: <c>{ "from": ..., "to": ... }</c> for an
    /// edit, the source filename for an import. Schemaless on purpose - the
    /// shape differs per kind, and a column per field would be a migration
    /// every time a new verb is logged.
    /// </summary>
    public string? Payload { get; set; }

    /// <summary>
    /// When this happened, by the sender's own account where a todo change named one - see
    /// <see cref="HatchContext.HappenedAt"/>. Every read that counts by a time counts by this one.
    /// </summary>
    public required DateTimeOffset At { get; set; }

    /// <summary>
    /// The server's clock when this was written, kept beside <see cref="At"/> only where a todo change named
    /// a time that differs from it. Null where the two are the same moment, as they are for every event
    /// written outside a timed todo change.
    /// </summary>
    public DateTimeOffset? ArrivedAt { get; set; }

    /// <summary>
    /// The conversation whose turn wrote this event, kept only where that conversation's runner key is the key that made the
    /// call (see <see cref="ConversationStamps"/>). Null for every other write. No foreign key, as
    /// <see cref="EfHatchConversation.ApiKeyId"/> has none. Never sent to a client: <see cref="ForPersonId"/> is what is shown.
    /// </summary>
    public Guid? ConversationId { get; set; }

    /// <summary>The person the conversation belongs to, copied when the event was written; null with the wall off, or with no conversation.</summary>
    public Guid? ForPersonId { get; set; }
}

/// <summary>
/// What an agent should be told, and how much thought to spend, when it moves
/// an issue of some type from one column to the next.
///
/// The matrix exists because "do the next increment of work" is not one job.
/// Turning a paragraph of intent into an epic with stories under it is the
/// hardest thinking in the flow and wants the largest model at the highest
/// effort; picking up an already-specified task and writing the code is
/// ordinary work that a smaller one does well. Encoding that as rows rather
/// than as branches in a script means the operator retunes it from a page
/// after watching a run go badly, which is the only way anybody ever finds the
/// right settings.
/// </summary>
/// <remarks>
/// Deliberately not writable by an API key - see
/// <see cref="PlaybooksController"/>. A playbook chooses the model and the
/// prompt for the next agent, so an agent that could edit one could widen its
/// own instructions and its own budget, and the loop that results has no
/// natural end. The operator writes these; agents read them.
/// </remarks>
[Table("Playbooks")]
[Index(nameof(FromStatusId), nameof(ToStatusId), nameof(Types), nameof(Shape), nameof(ProjectId), IsUnique = true)]
public class EfHatchPlaybook
{
    /// <summary>
    /// Room for any set of the types a row can name short of all of them, which
    /// is stored empty: eight of the nine come to 64 characters.
    /// </summary>
    public const int MaxTypesLength = 80;
    public const int MaxModelLength = 60;
    public const int MaxEffortLength = 10;
    public const int MaxShapeLength = 10;
    public const int MaxPromptLength = 20_000;
    public const int MaxDeniedTools = 50;
    public const int MaxToolRuleLength = 200;

    /// <summary>
    /// The thinking budget, as the Claude Code CLI spells it - what
    /// <c>--effort</c> accepts and nothing else, because a value this does not
    /// recognise is one the CLI refuses at spawn time, long after the operator
    /// has stopped looking at the page they typed it on.
    /// </summary>
    public static readonly string[] Efforts = ["low", "medium", "high", "xhigh", "max"];

    public const string AnyShape = "any";
    public const string LeafShape = "leaf";
    public const string ParentShape = "parent";

    /// <summary>
    /// Whether the issue's children are consulted at all (<see cref="AnyShape"/>),
    /// or it must have none (<see cref="LeafShape"/>) or at least one
    /// (<see cref="ParentShape"/>).
    /// </summary>
    public static readonly string[] Shapes = [AnyShape, LeafShape, ParentShape];

    /// <summary>
    /// What a row created without an opinion takes. The middle of the range on
    /// both axes, deliberately: a playbook nobody has tuned yet should do the
    /// work adequately and cost adequately, so that the first thing the
    /// operator learns from it is what the transition actually needs.
    /// </summary>
    public const string DefaultModel = "sonnet";
    public const string DefaultEffort = "medium";
    public const string DefaultShape = AnyShape;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>The column the issue is sitting in when the agent picks it up.</summary>
    public required int FromStatusId { get; set; }
    public EfHatchStatus? FromStatus { get; set; }

    /// <summary>The column it is meant to be in when the agent stops.</summary>
    public required int ToStatusId { get; set; }
    public EfHatchStatus? ToStatus { get; set; }

    /// <summary>
    /// The one project this row speaks for, or null to speak for every project
    /// on the board - what every row written before this column existed means.
    /// </summary>
    public int? ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// Which issue types this applies to, comma separated and normalised by
    /// <see cref="NormalizeTypes"/> - or empty, which means every type.
    ///
    /// A string rather than a join table because the set has four members and
    /// is read whole every time it is read at all; the unique index above is
    /// what the normalisation is for, and it is why "task,bug" and "bug, task"
    /// must not be two rows.
    /// </summary>
    [MaxLength(MaxTypesLength)]
    public required string Types { get; set; }

    /// <summary>
    /// Whether the issue's children matter to this row: <see cref="AnyShape"/>
    /// means they are not consulted, <see cref="LeafShape"/> means the issue
    /// must have none, <see cref="ParentShape"/> means it must have at least
    /// one. A fixed word, not a CSV like <see cref="Types"/> - a row speaks for
    /// exactly one shape.
    /// </summary>
    [MaxLength(MaxShapeLength)]
    public required string Shape { get; set; } = AnyShape;

    /// <summary>
    /// What the agent is told before it is shown the ticket. The ticket body is
    /// the brief; this is the method - what "one increment" means for this
    /// transition, and what shape the answer takes. The operator's own words,
    /// overriding <see cref="DefaultPrompt"/> - null until they have typed one.
    /// <see cref="EffectivePrompt"/> is what a session actually reads; this
    /// field alone is never enough on its own.
    /// </summary>
    [MaxLength(MaxPromptLength)]
    public string? Prompt { get; set; }

    /// <summary>
    /// The prescribed text, moved freely by a migration because nobody's
    /// wording lives here - null until a migration backfills it, and always
    /// null on a playbook built from a repo's <c>.hatch/playbooks.yaml</c>,
    /// whose wording is wholly the file's.
    /// </summary>
    [MaxLength(MaxPromptLength)]
    public string? DefaultPrompt { get; set; }

    /// <summary>
    /// What a dispatched session is actually handed: the operator's own words
    /// where there are any, the prescribed text otherwise, or "" if the row
    /// has neither.
    /// </summary>
    public string EffectivePrompt => Prompt ?? DefaultPrompt ?? "";

    [MaxLength(MaxModelLength)]
    public required string Model { get; set; }

    /// <summary>
    /// The Ollama id a move under this row runs on when it runs locally, blank
    /// unless a person has set one - a row without one never runs locally.
    /// Nothing reads it yet.
    /// </summary>
    [MaxLength(MaxModelLength)]
    public string? LocalModel { get; set; }

    [MaxLength(MaxEffortLength)]
    public required string Effort { get; set; }

    /// <summary>
    /// The thinking budget, in millions of tokens - blank unless a person has
    /// set one, and read by a key but never written by one.
    /// </summary>
    public int? Budget { get; set; }

    /// <summary>
    /// The brief's limit, in characters - blank unless a person has set one,
    /// and read by a key but never written by one.
    /// </summary>
    public int? BriefLimit { get; set; }

    /// <summary>
    /// The seconds a claim under this row may go without a word, blank
    /// (inheriting <c>Hatch:StallLapseMinutes</c>) unless a person has set one.
    /// </summary>
    public int? QuietLimitSeconds { get; set; }

    /// <summary>
    /// The seconds a session under this row may run before it is cut off,
    /// blank (no limit) unless a person has set one.
    /// </summary>
    public int? MaxRunSeconds { get; set; }

    /// <summary>
    /// The tool rules this row denies, as a jsonb array - read and written
    /// through <see cref="ReadDeniedTools"/> and <see cref="WriteDeniedTools"/>
    /// rather than directly, the way <see cref="EfHatchComment.Options"/> is.
    /// No <c>[MaxLength]</c> here: the jsonb column holds the length concern,
    /// via <see cref="MaxDeniedTools"/> and <see cref="MaxToolRuleLength"/>.
    /// </summary>
    public string? DeniedTools { get; set; }

    /// <summary>
    /// Whether a row this playbook moves into is a check: its session judges,
    /// never edits, and the runner - not the session - moves the ticket on
    /// its verdict (HA-422, "this epic adds two things", item 2).
    /// </summary>
    public bool IsCheck { get; set; }

    /// <summary>
    /// Whether this row is the one a session runs on to answer a single
    /// question. It is never a check, and the ordinary match never returns it:
    /// only a dispatch aimed at it by name reaches it.
    /// </summary>
    public bool AnswersQuestions { get; set; }

    /// <summary>
    /// Whether this row works out what a change to an ambition does to its
    /// epics in flight. It is never a check, and the ordinary match never
    /// returns it: only a dispatch aimed at it by name reaches it.
    /// </summary>
    public bool WorksOutChanges { get; set; }

    /// <summary>
    /// Whether this row shapes a draft ambition: its title, its description and
    /// its capabilities. It is never a check, and the ordinary match never
    /// returns it: only a dispatch aimed at it by name reaches it.
    /// </summary>
    public bool ShapesAmbition { get; set; }

    /// <summary>
    /// Whether this row designs a ticket before it is broken down: the flows,
    /// the pictures and the direction, written into the Specification. It is
    /// never a check, and the ordinary match never returns it: only a dispatch
    /// aimed at it by name reaches it.
    /// </summary>
    public bool Designs { get; set; }

    /// <summary>
    /// Whether this row says how a session splits a ticket in two: what stays,
    /// and what is parked until an answer comes. It is never a check, only a
    /// person sets it (a file on a project's trunk cannot), and the ordinary
    /// match never returns it: only a dispatch aimed at it by name reaches it.
    /// Its two columns are never read by the board.
    /// </summary>
    public bool Splits { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Lower case, de-duplicated, in the order <see cref="EfHatchIssue.BoardTypes"/>
    /// declares them, joined with commas. One set of types has exactly one
    /// spelling, so the unique index can do its job.
    /// </summary>
    public static string NormalizeTypes(IEnumerable<string>? types)
    {
        if (types is null) return "";

        var wanted = types
            .Select(t => t?.Trim().ToLowerInvariant())
            .Where(t => !string.IsNullOrEmpty(t))
            .ToHashSet();

        // Every type named is the same as none named - both mean "any issue" -
        // and storing it as the empty set keeps one meaning to one row.
        if (wanted.Count == 0 || EfHatchIssue.BoardTypes.All(wanted.Contains)) return "";

        return string.Join(",", EfHatchIssue.BoardTypes.Where(wanted.Contains));
    }

    /// <summary>The stored string back as a list. Empty stays empty.</summary>
    public static string[] SplitTypes(string? types) =>
        string.IsNullOrEmpty(types) ? [] : types.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether this playbook speaks for an issue of this type and shape.</summary>
    public bool Covers(string issueType, bool isParent) =>
        (Types.Length == 0 || SplitTypes(Types).Contains(issueType)) &&
        (Shape == AnyShape || (Shape == ParentShape) == isParent);

    /// <summary>
    /// How closely it speaks for it. A playbook that names the type beats one
    /// that names every type, so "inbox to todo, epics" can say something
    /// different from "inbox to todo, anything else" without either having to
    /// know about the other. A playbook that names the shape beats one that
    /// does not, on the same footing - but naming the type still outweighs
    /// naming the shape, so a row with a shape and no type (1) never outranks
    /// a row with a type and no shape (2); only a row naming both (3) beats a
    /// row naming just the type.
    /// </summary>
    public int Specificity => (Types.Length == 0 ? 0 : 2) + (Shape == AnyShape ? 0 : 1);

    public static bool IsValidEffort(string? effort) =>
        effort is not null && Efforts.Contains(effort);

    public static bool IsValidModel(string? model, ModelFamilies? families = null) =>
        model is not null &&
        (ModelFamilies.Aliases.Contains(model) || (families ?? ModelFamilies.Default).AgentOf(model) is not null);

    public static bool IsValidShape(string? shape) =>
        shape is not null && Shapes.Contains(shape);

    /// <summary>
    /// The stored list of denied tool rules, or null for none. A row that will
    /// not parse reads as absent rather than throwing the column away - the
    /// same rule <see cref="Questions.ReadOptions"/> follows for its own jsonb
    /// column.
    /// </summary>
    public static IReadOnlyList<string>? ReadDeniedTools(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;

        try
        {
            var tools = JsonSerializer.Deserialize<List<string>>(stored, Json);
            return tools is { Count: > 0 } ? tools : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What goes in the column, or null when nothing is denied.</summary>
    public static string? WriteDeniedTools(IReadOnlyList<string>? tools) =>
        tools is { Count: > 0 } ? JsonSerializer.Serialize(tools, Json) : null;

    /// <summary>
    /// Trimmed, blank-dropped, de-duplicated - the same cleanup
    /// <see cref="NormalizeTypes"/> does, except case is left alone: a rule's
    /// case matters (<c>Bash</c> is a real tool name), where a type's does
    /// not.
    /// </summary>
    public static IReadOnlyList<string> NormalizeDeniedTools(IReadOnlyList<string>? tools) =>
        tools is null ? [] : tools.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToList();

    /// <summary>
    /// camelCase, matching the wire - the same reason <see cref="Questions"/>
    /// keeps its own copy rather than sharing one.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// One Ollama model a person has added to the board-wide table, with what it
/// costs to run: the context it can hold and the memory it takes on the
/// accelerator. Read by every Ollama runner's own heartbeat and by
/// <c>GET /api/runners</c>, each by way of <see cref="LocalModelFit"/>, to say
/// which ids fit that runner's own machine.
/// </summary>
[Table("LocalModels")]
[Index(nameof(OllamaId), IsUnique = true)]
public class EfHatchLocalModel
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>The Ollama id this row names - <see cref="EfHatchPlaybook.LocalModel"/>'s own shape.</summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)]
    public required string OllamaId { get; set; }

    /// <summary>How many tokens of context this model holds.</summary>
    public required int ContextLengthTokens { get; set; }

    /// <summary>How much accelerator memory a copy of this model takes, in bytes.</summary>
    public required long MemoryFootprintBytes { get; set; }

    /// <summary>Who added this row, as a name rather than a foreign key - the same shape as <see cref="EfHatchProject.RepoSourcedBy"/>.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string CreatedBy { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A request to change playbooks, filed by a session that may not edit them
/// itself and waiting for a person to decide. The record outlives the ticket
/// that prompted it (<see cref="IssueId"/> goes null with the ticket) and
/// carries its changes, each holding what the playbook looked like when the
/// proposal was made so that a later page can say what was asked for even
/// after the playbook has moved on.
/// </summary>
[Table("PlaybookProposals")]
[Index(nameof(State), nameof(CreatedAt))]
public class EfHatchPlaybookProposal
{
    public const int MaxStateLength = 10;

    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    public static readonly string[] States = [Pending, Approved, Rejected];

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public required string Reason { get; set; }

    /// <summary>The ticket the session was working, or null once it is deleted - the proposal stays.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string Author { get; set; }

    [MaxLength(MaxStateLength)]
    public required string State { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null while <see cref="State"/> is <see cref="Pending"/>.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public string? DecidedBy { get; set; }

    public List<EfHatchPlaybookProposalChange> Changes { get; set; } = [];
}

/// <summary>
/// One playbook's share of an <see cref="EfHatchPlaybookProposal"/>: the
/// playbook as it stood, and the fields the proposal would change. Both are
/// jsonb, read and written through the helpers below the way
/// <see cref="EfHatchPlaybook.DeniedTools"/> is.
/// </summary>
[Table("PlaybookProposalChanges")]
[Index(nameof(PlaybookId))]
[Index(nameof(ProposalId))]
public class EfHatchPlaybookProposalChange
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public required int ProposalId { get; set; }
    public EfHatchPlaybookProposal? Proposal { get; set; }

    /// <summary>The playbook proposed against, or null once its row is deleted - the change stays, with <see cref="Before"/> to say what it was.</summary>
    public int? PlaybookId { get; set; }
    public EfHatchPlaybook? Playbook { get; set; }

    /// <summary>The playbook as a <see cref="PlaybookDto"/>, as it stood when the proposal was made. Use <see cref="WriteBefore"/> and <see cref="ReadBefore"/>.</summary>
    public required string Before { get; set; }

    /// <summary>The fields to change, as a <see cref="PlaybookPatchRequest"/>. Use <see cref="WritePatch"/> and <see cref="ReadPatch"/>.</summary>
    public required string Patch { get; set; }

    /// <summary>The playbook's <c>UpdatedAt</c> at proposal time, so a later edit to it is noticed.</summary>
    public required DateTimeOffset BasedOnUpdatedAt { get; set; }

    public static string WriteBefore(PlaybookDto before) => JsonSerializer.Serialize(before, Json);

    /// <summary>Throws <see cref="JsonException"/> on corrupt JSON; nothing but <see cref="WriteBefore"/> writes the column.</summary>
    public static PlaybookDto ReadBefore(string stored) =>
        JsonSerializer.Deserialize<PlaybookDto>(stored, Json) ?? throw new JsonException("Before is null.");

    public static string WritePatch(PlaybookPatchRequest patch) => JsonSerializer.Serialize(patch, Json);

    /// <summary>Throws <see cref="JsonException"/> on corrupt JSON; nothing but <see cref="WritePatch"/> writes the column.</summary>
    public static PlaybookPatchRequest ReadPatch(string stored) =>
        JsonSerializer.Deserialize<PlaybookPatchRequest>(stored, Json) ?? throw new JsonException("Patch is null.");

    /// <summary>
    /// camelCase, matching the wire - the same reason <see cref="EfHatchPlaybook"/>
    /// keeps its own copy rather than sharing one.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// A WIP limit: how much of one slice of the board the operator will let stand
/// at once, across every column <see cref="EfHatchStatus.IsWip"/> flags. One row
/// per slice, keyed by <see cref="Types"/>. Hatch knows exactly two slices,
/// <see cref="Slices"/>, in that order - <see cref="StoriesAndBugs"/> and
/// <see cref="Epics"/> - and no row for a slice means no limit, which is why a
/// limit is a nullable read rather than a row that is always there holding a
/// large number.
/// </summary>
[Table("WipLimits")]
[Index(nameof(Types), IsUnique = true)]
public class EfHatchWipLimit
{
    /// <summary>The stories-and-bugs slice, comma separated the way <see cref="EfHatchPlaybook.Types"/> is.</summary>
    public const string StoriesAndBugs = "story,bug";

    /// <summary>The epic slice.</summary>
    public const string Epics = "epic";

    /// <summary>Every slice Hatch knows, in the fixed order the board and the CLI print them in.</summary>
    public static readonly string[] Slices = [StoriesAndBugs, Epics];

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>Which issue types this limit counts, normalised the way <see cref="EfHatchPlaybook.NormalizeTypes"/> does.</summary>
    [MaxLength(EfHatchPlaybook.MaxTypesLength)]
    public required string Types { get; set; }

    /// <summary>
    /// How many issues of these types may sit across the WIP columns at once.
    /// Where <see cref="PerRunner"/> is set this holds that multiple too, so
    /// nothing that ignores <see cref="PerRunner"/> reads a zero.
    /// </summary>
    public required int Limit { get; set; }

    /// <summary>
    /// Set where the limit is a whole multiple of the live runners - the
    /// multiple, one or more - and resolved by <see cref="Wip"/> each time it
    /// is read. Null for a fixed number.
    /// </summary>
    public int? PerRunner { get; set; }
}

/// <summary>
/// One issue waits on another: an edge saying that <see cref="DependsOn"/> must
/// be done before <see cref="Issue"/> is implemented.
///
/// The dependency, and not shared parentage, is what serialises work. An epic
/// whose five stories must land one after another gets a chain of these and the
/// loop walks it in order; an epic whose five stories are independent gets none
/// and they go in whatever order the board puts them in. The rule this replaced
/// - no sibling awaiting review - was a guess about every parent on the board,
/// true of the epics whose stories touch the same files and wrong about the
/// rest.
/// </summary>
/// <remarks>
/// A row with an <c>Id</c> and an author rather than a bare join table, for the
/// reason every other table in the module has one: who said two things must
/// land in order, and when, is worth keeping, and a join entity that already
/// exists is where the next field goes.
///
/// The unique index is what makes re-adding an edge a no-op rather than a
/// second row - a property of the table instead of a check somebody remembered.
/// The index on <see cref="DependsOnId"/> alone is the reverse direction, which
/// the <c>Blocks</c> list and the dispatcher's gate both read, and is there for
/// the reason <see cref="EfHatchComment.AnswersId"/> carries one.
/// </remarks>
[Table("IssueDependencies")]
[Index(nameof(IssueId), nameof(DependsOnId), IsUnique = true)]
[Index(nameof(DependsOnId))]
public class EfHatchIssueDependency
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The issue that waits.</summary>
    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The issue waited on. Satisfied only once it sits in a terminal column.</summary>
    public required long DependsOnId { get; set; }
    public EfHatchIssue? DependsOn { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string CreatedBy { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The breakdown an issue was last given: the description its Specification was
/// written from, the Specification as a session wrote it, and whether a person
/// has changed the Specification since.
/// </summary>
/// <remarks>
/// A table of its own, not columns on <see cref="EfHatchIssue"/>: scans read
/// issues without their texts, both texts may be 200,000 characters, and no
/// scan loads this. One row per issue that has a Specification; the rules that
/// set, mark and remove it are in <see cref="IssueTextWriters"/>.
/// </remarks>
[Table("IssueBreakdowns")]
public class EfHatchIssueBreakdown
{
    [Key]
    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>The description as the session that wrote the Specification was handed it.</summary>
    public required string Description { get; set; }

    /// <summary>The Specification as that session last wrote it.</summary>
    public required string Specification { get; set; }

    /// <summary>A person has changed the Specification since a session wrote it.</summary>
    public bool ChangedByPerson { get; set; }
}

/// <summary>
/// A runner this issue skips, and why - see docs/hatch.md, "Decisions taken".
/// </summary>
/// <remarks>
/// No <c>[Key]</c> on either half of the primary key - a composite key cannot
/// be expressed with data annotations, so <see cref="HatchContext.OnModelCreating"/>
/// carries it, the same as <see cref="EfHatchDreamThread"/>.
/// </remarks>
[Table("IssueRunnerOmissions")]
public class EfHatchIssueRunnerOmission
{
    public required long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(EfHatchRunner.MaxNameLength)]
    public required string RunnerName { get; set; }

    public string? Reason { get; set; }

    [MaxLength(Common.PersonName.MaxChars)]
    public required string By { get; set; }

    public required DateTimeOffset At { get; set; }
}

/// <summary>
/// What one agent session cost, on the ticket it was spent on.
///
/// A row per unattended increment: the session id <c>claude --resume</c> takes,
/// how long it ran, what it burned in tokens and in notional dollars, and a
/// sentence saying what it did. Account-wide utilization is honest but
/// anonymous - no arithmetic over it can say which epic ate the evening - and
/// the dispatcher is the only thing in the system that knows which ticket a
/// session's spend was for. This table is that knowledge, written down.
///
/// The dollars are notional API list price as the CLI reports it, not money
/// that left an account: on a subscription nothing was billed per session. Both
/// figures are stored and both go out on the wire, so which one is the headline
/// is a decision the page makes and not one the schema has baked in.
/// </summary>
/// <remarks>
/// No author column, and it is the one table in the module without one. Every
/// other row records who acted; here the actor <em>is</em> the session, whose
/// id is already the row's identity.
///
/// Two limits are accepted rather than designed around. An interactive session
/// - <c>hatch.sh work -i</c>, or one resumed by hand - leaves no row, because
/// nothing is watching its exit; that hole is smaller than making every
/// terminal session a writer. And a run that dies before it can describe itself
/// still gets a row, marked undescribed: losing an evening's spend because a
/// session could not compose a summary would be the wrong trade.
///
/// Nothing prunes these. One row per increment is small, and the day it is not,
/// a retention window is a sampler's worth of work rather than a schema change.
/// </remarks>
[Table("WorkLogEntries")]
// What makes a retried write idempotent rather than a second row - the same
// property EfHatchIssueDependency's unique index has, and for the same reason:
// the caller is a shell script at the end of a run, and a run can be re-run.
[Index(nameof(IssueId), nameof(SessionId), IsUnique = true)]
// The issue page's one query: this issue's entries, newest first.
[Index(nameof(IssueId), nameof(EndedAt))]
// The reports read sessions by the time they ended (HA-2782), across issues,
// and the first and last end time is one row off either end of this index.
[Index(nameof(EndedAt))]
public class EfHatchWorkLogEntry
{
    public const int MaxSessionIdLength = 64;
    public const int MaxTitleLength = 200;
    public const int MaxSummaryLength = 2000;
    public const int MaxModelPlacementLength = 8;
    public const int MaxModelDigestLength = 80;
    public const int MaxModelSourceLength = 10;
    public const int MaxPickSideLength = 10;
    public const int MaxOutcomeLength = 13;
    public const int MaxReasonLength = 8;

    /// <summary>The placements a row may carry. Anything else is stored as null, never guessed.</summary>
    public static readonly string[] ModelPlacements = ["local", "fallback", "cloud"];

    /// <summary>What may have set a row's model or effort. Anything else is stored as null, never guessed.</summary>
    public static readonly string[] ModelSourceNames =
    [
        Contracts.ModelSources.Row, Contracts.ModelSources.Override, Contracts.ModelSources.Trunk,
        Contracts.ModelSources.Local, Contracts.ModelSources.Pick, Contracts.ModelSources.Flag,
    ];

    public const int MaxReads = 50;
    public const int MaxReadPathLength = 300;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>Set by EF fixup when the entry is added through <see cref="EfHatchIssue.WorkLog"/> - see <see cref="EfHatchComment.IssueId"/>.</summary>
    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>What <c>claude --resume</c> takes, and this row's identity within its issue.</summary>
    [MaxLength(MaxSessionIdLength)]
    public required string SessionId { get; set; }

    /// <summary>Wall clock either side of the CLI, taken by the dispatcher.</summary>
    /// <remarks>
    /// Deliberately not reconciled with <see cref="DurationMs"/>, which is what
    /// the session itself reported. The pair says when the increment occupied
    /// the machine; the duration says how long it was thinking, which is the
    /// smaller number and the honest answer to "how long did this take".
    /// </remarks>
    public required DateTimeOffset StartedAt { get; set; }
    public required DateTimeOffset EndedAt { get; set; }

    /// <summary>The session's own <c>duration_ms</c> - see <see cref="StartedAt"/>.</summary>
    public required long DurationMs { get; set; }

    /// <summary>What the session did, in a few words. Null when it never said.</summary>
    [MaxLength(MaxTitleLength)]
    public string? Title { get; set; }

    /// <summary>The same, at length. Sessions are asked to keep it under 100 words.</summary>
    [MaxLength(MaxSummaryLength)]
    public string? Summary { get; set; }

    /// <summary>
    /// The search vector, on a split entity over this same row. Read only
    /// inside a search predicate or rank, as <c>x.Search!.SearchVector</c>;
    /// a whole load never selects it. Never assigned in code.
    /// </summary>
    public EfHatchWorkLogSearch? Search { get; private set; }

    /// <summary>
    /// Whether the session said what it did. Set by the server from
    /// <see cref="Title"/> and <see cref="Summary"/> and never sent by a caller,
    /// so the two cannot come to disagree.
    /// </summary>
    /// <remarks>
    /// A column rather than a client-side test for an empty title, because
    /// "this run never described itself" is a fact about the run and a client
    /// inferring it from an absent string is a client guessing.
    /// </remarks>
    public bool Described { get; set; }

    /// <summary>The session's <c>is_error</c>. Its spend counted either way.</summary>
    public bool IsError { get; set; }

    /// <summary>The session's <c>num_turns</c>.</summary>
    public int Turns { get; set; }

    /// <summary>
    /// One request per distinct assistant message id the stream carried. Null
    /// on a row posted by an older runner, or by a <c>--quiet</c> run - neither
    /// ever sees the per-message stream this is counted from.
    /// </summary>
    public int? Requests { get; set; }

    /// <summary>The largest <c>input + cache creation + cache read</c> carried by any one request. Null for the same reason <see cref="Requests"/> can be.</summary>
    public long? PeakContextTokens { get; set; }

    /// <summary>How long the prompt the session was handed was, in characters. Known regardless of <c>--quiet</c>.</summary>
    public int? PromptChars { get; set; }

    /// <summary>
    /// Which kind of playbook the session was dispatched against - <c>"board"</c>,
    /// <c>"project"</c> or <c>"file"</c>, mirroring <see cref="PlaybookDto.Source"/>.
    /// Null on a row posted by an older runner, which never sent it.
    /// </summary>
    [MaxLength(10)] public string? PlaybookSource { get; set; }

    /// <summary>The trunk the session's playbook file was read from. Set only when <see cref="PlaybookSource"/> is <c>"file"</c>.</summary>
    [MaxLength(EfHatchPlaybookFile.MaxRefLength)] public string? PlaybookFileTrunk { get; set; }

    /// <summary>The sha the session's playbook file was confirmed against. Set only when <see cref="PlaybookSource"/> is <c>"file"</c>.</summary>
    [MaxLength(EfHatchPlaybookFile.MaxShaLength)] public string? PlaybookFileSha { get; set; }

    /// <summary>The hash of the session's playbook file. Set only when <see cref="PlaybookSource"/> is <c>"file"</c>.</summary>
    [MaxLength(EfHatchPlaybookFile.MaxHashLength)] public string? PlaybookFileHash { get; set; }

    /// <summary>
    /// Which agent ran this session, an id like <c>claude</c>. Null on a row
    /// posted by an older CLI, which never sent it.
    /// </summary>
    [MaxLength(16)] public string? Agent { get; set; }

    /// <summary>
    /// Which playbook the session ran under: a board or project row's own
    /// <c>Id</c> as text, or <c>"{types}:{shape}"</c> for a file row, which has
    /// no stable id. Null on a row posted by an older runner.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxTypesLength + 1 + EfHatchPlaybook.MaxShapeLength)] public string? PlaybookKey { get; set; }

    /// <summary>The column the playbook's transition leaves. Null on a row posted by an older runner.</summary>
    public int? PlaybookFromStatusId { get; set; }

    /// <summary>The column the playbook's transition enters. Null on a row posted by an older runner.</summary>
    public int? PlaybookToStatusId { get; set; }

    /// <summary>The issue's type when the session was dispatched. Null on a row posted by an older runner.</summary>
    [MaxLength(EfHatchIssue.MaxTypeLength)] public string? IssueType { get; set; }

    /// <summary>The model the session ran on. Null on a row posted by an older runner.</summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)] public string? PlaybookModel { get; set; }

    /// <summary>The effort the session ran at. Null on a row posted by an older runner.</summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)] public string? PlaybookEffort { get; set; }

    /// <summary>What set <see cref="PlaybookModel"/>, one of <see cref="ModelSourceNames"/>. Null is unknown: a row posted by an older runner.</summary>
    [MaxLength(MaxModelSourceLength)] public string? ModelFrom { get; set; }

    /// <summary>What set <see cref="PlaybookEffort"/>, read the same way as <see cref="ModelFrom"/>.</summary>
    [MaxLength(MaxModelSourceLength)] public string? EffortFrom { get; set; }

    /// <summary>The model the playbook row named, whatever the session ran on.</summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)] public string? RowModel { get; set; }

    /// <summary>The effort the playbook row named.</summary>
    [MaxLength(EfHatchPlaybook.MaxEffortLength)] public string? RowEffort { get; set; }

    /// <summary><c>planning</c> or <c>coding</c> where a pick lowered a value, and null otherwise.</summary>
    [MaxLength(MaxPickSideLength)] public string? PickSide { get; set; }

    /// <summary>Who set that pick.</summary>
    [MaxLength(Common.PersonName.MaxChars)] public string? PickBy { get; set; }

    /// <summary>
    /// The model dispatch chose for the move. It differs from <see cref="PlaybookModel"/>
    /// exactly when the runner was told to use another model. Null on a row posted by an older runner.
    /// </summary>
    [MaxLength(EfHatchPlaybook.MaxModelLength)] public string? DispatchModel { get; set; }

    /// <summary><c>local</c>, <c>fallback</c> or <c>cloud</c>. Null on a row posted by an older runner.</summary>
    [MaxLength(MaxModelPlacementLength)] public string? ModelPlacement { get; set; }

    /// <summary>
    /// Whether the increment moved its ticket - a <see cref="ClaimOutcomes"/> value, stamped by the
    /// claim release that carries it. Null for a row never stamped, including every row written
    /// before this shipped.
    /// </summary>
    [MaxLength(MaxOutcomeLength)] public string? Outcome { get; set; }

    /// <summary>
    /// Why the runner let go - a <see cref="ClaimLostReasons"/> value, stamped beside
    /// <see cref="Outcome"/>. Null where the release named none.
    /// </summary>
    [MaxLength(MaxReasonLength)] public string? Reason { get; set; }

    /// <summary>
    /// A local model's digest as the server's model list reported it before the
    /// session started. Recorded because a tag can be pushed again. Null unless the model ran locally.
    /// </summary>
    [MaxLength(MaxModelDigestLength)] public string? ModelDigest { get; set; }

    /// <summary>
    /// The question an answering session answered, set only on that session's
    /// row. A <c>worked</c> row naming a question is what keeps the board from
    /// aiming another session at it. Indexed, and no foreign key, so a comment
    /// that is deleted never breaks the log.
    /// </summary>
    public long? QuestionId { get; set; }

    /// <summary>
    /// The id of the change this session answered, set only by a session that
    /// recorded outcomes on it - see <see cref="AmbitionChanges"/>. Indexed,
    /// and no foreign key, so a deleted event never breaks the log.
    /// </summary>
    public long? ChangeEventId { get; set; }

    /// <summary>
    /// Notional API list price, in dollars, as the CLI reported it. Eight
    /// places because a short session costs a fraction of a cent and rounding
    /// it to two would make a night of them add up to nothing. Null means the
    /// agent reported no price - unpriced, which is not the same as free.
    /// </summary>
    public decimal? CostUsd { get; set; }

    /// <summary>
    /// The session's four token counts, summed over <see cref="ModelUsage"/>.
    /// </summary>
    /// <remarks>
    /// A denormalisation, said out loud because a denormalisation nobody wrote
    /// down is a bug waiting for its second writer: these are the sum of the
    /// breakdown and are computed from it by the endpoint that writes the row,
    /// never sent independently. They are columns and not a fold over the json
    /// because every total in the hierarchy is an aggregate over them.
    /// </remarks>
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CacheCreationTokens { get; set; }
    public long CacheReadTokens { get; set; }

    /// <summary>
    /// The per-model breakdown the four counts are the sum of, as <c>jsonb</c>:
    /// an ordered list of <see cref="WorkLogModelUseDto"/>. Null when the run
    /// ended before the accounting arrived.
    /// </summary>
    /// <remarks>
    /// <c>jsonb</c> and not a table, on the grounds
    /// <see cref="EfHatchIssueEvent.Payload"/> is: it is read whole with the row
    /// that owns it, and a table would buy a join and a cascade for nothing. The
    /// day somebody asks which model a quarter went on, it is a query against
    /// this column rather than a migration.
    /// </remarks>
    public string? ModelUsage { get; set; }

    /// <summary>
    /// The files the session read, as <c>jsonb</c>: an ordered list of
    /// <see cref="WorkLogReadDto"/>, heaviest first, at most
    /// <see cref="MaxReads"/> long with each path at most
    /// <see cref="MaxReadPathLength"/> characters. Null when nothing was posted.
    /// </summary>
    /// <remarks>
    /// <c>jsonb</c> and not a table, for the reason <see cref="ModelUsage"/> is:
    /// it is read whole with the row that owns it. Written and read only through
    /// <c>WorkLogRollup.WriteReads</c> and <c>ReadReads</c>, so the caps and the
    /// meaning of the column live in one place.
    /// </remarks>
    public string? Reads { get; set; }

    /// <summary>When the row landed, which is not when the session ended.</summary>
    public required DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A runner: one <c>go-to-work</c> or <c>work</c> process, and what the board
/// would like it to do next.
///
/// The row is written from two directions and they never overlap. The process
/// writes <see cref="Kind"/>, <see cref="LastSeenAt"/> and <see cref="Line"/>
/// on every heartbeat - "I am here, and this is what I am doing". The operator
/// writes <see cref="State"/> and the four bounds - "keep going", "finish and
/// stop", "stay under this epic" - and a heartbeat never overwrites one of
/// those once the row exists. What the loop reads back off its own heartbeat is
/// the second half, which is the whole round trip: nothing on the server starts
/// or stops a process, it says what it would like and the runner obeys between
/// increments.
/// </summary>
/// <remarks>
/// <para>There is no claim key here, deliberately, and it is the one thing
/// somebody adding a column to this table is most likely to want. What a runner
/// is working is <see cref="EfHatchIssue.ClaimRunner"/> read back the other way
/// - <c>Issues WHERE ClaimRunner = Name</c>, judged live - the same way an open
/// question is computed rather than stored. A column here would be a copy that
/// drifts the moment an operator clears a claim out from under the runner
/// holding it.</para>
///
/// <para>Nothing sweeps this table. A row ages through idle, then gone, then
/// out of the read entirely - all three by arithmetic against
/// <see cref="LastSeenAt"/> at the moment somebody asks, which is the same lazy
/// expiry the claim uses and for the same reason: there is no timeout to tune
/// and no sweeper to notice has stopped.</para>
/// </remarks>
[Table("LegacyRunners")]
public class EfHatchRunner
{
    /// <summary>Room for <c>host:/path/to/checkout</c> - the same name a claim carries, because it is the same name.</summary>
    public const int MaxNameLength = ClaimRequest.MaxRunnerLength;

    /// <summary>Room for a line the runner printed, on the terms a claim's chatter has.</summary>
    public const int MaxLineLength = ClaimRequest.MaxChatterLength;

    public const int MaxKindLength = 16;
    public const int MaxStateLength = 16;
    public const int MaxAgentLength = 16;
    public const int MaxHostLength = 64;

    /// <summary>Room for <see cref="RunnerAgentDownKinds.NotStarting"/>, <see cref="RunnerAgentDownKinds.SignedOut"/> and <see cref="RunnerAgentDownKinds.BoardPaused"/>, the longest of the three.</summary>
    public const int MaxAgentDownKindLength = 16;

    /// <summary>Room for what the agent said, on the terms a claim's chatter has.</summary>
    public const int MaxAgentDownLineLength = 200;

    /// <summary>Room for <see cref="RunnerSigning.Off"/>, <see cref="RunnerSigning.Works"/> and <see cref="RunnerSigning.Fails"/>, the longest of the three being <c>works</c> or <c>fails</c>.</summary>
    public const int MaxSigningLength = 8;

    /// <summary>Room for what git said where signing fails: one line, on the terms <see cref="MaxAgentDownLineLength"/> has.</summary>
    public const int MaxSigningWhyLength = RunnerSigning.MaxWhyLength;

    /// <summary>Room for <see cref="RunnerForge.Works"/>, <see cref="RunnerForge.Fails"/> and <see cref="RunnerForge.Limited"/>, the longest being <c>limited</c> at seven; the same eight signing has.</summary>
    public const int MaxForgeLength = 8;

    /// <summary>Room for what the forge said where its sign-in fails: one line, on the terms <see cref="MaxSigningWhyLength"/> has.</summary>
    public const int MaxForgeWhyLength = RunnerForge.MaxWhyLength;

    /// <summary>Room for a registry image reference with its tag, such as <c>ghcr.io/owner/repo/hatch-runner:abc123</c>.</summary>
    public const int MaxImageLength = 256;

    /// <summary>Room for an accelerator backend name: <c>cuda</c>, <c>rocm</c>, <c>metal</c>, <c>vulkan</c> or <c>none</c>.</summary>
    public const int MaxAcceleratorBackendLength = 16;

    /// <summary>Room for a full git sha, or "dev" for an unstamped build.</summary>
    public const int MaxRevisionLength = 40;

    /// <summary>Room for an issue key, which is what <c>--under</c> takes.</summary>
    public const int MaxUnderLength = 32;

    // The five words both sides of the wire act on, read off the contract
    // rather than written down again here - the runner sends one of the kinds
    // and obeys one of the states, and the copy that would be wrong is always
    // the one nobody was looking at.
    public const string LoopKind = RunnerKinds.Loop;
    public const string OnceKind = RunnerKinds.Once;
    public const string Running = RunnerStates.Running;
    public const string Paused = RunnerStates.Paused;
    public const string Stopping = RunnerStates.Stopping;

    /// <summary>The three a <c>PATCH</c> accepts, in the order a control surface should offer them.</summary>
    public static readonly string[] States = RunnerStates.All;

    /// <summary>
    /// What the runner calls itself - <c>host:/path/to/checkout</c>, or
    /// <c>HATCH_RUNNER</c>'s override. The key, because a runner already has
    /// exactly one identity and it is this one; a surrogate id would be a
    /// second name to keep in step with the claim's.
    /// </summary>
    [Key]
    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    /// <summary>
    /// <see cref="LoopKind"/> or <see cref="OnceKind"/> - whether anything will
    /// ever read an instruction back. Written by every heartbeat rather than
    /// only on insert: the same checkout runs both commands, and a row that
    /// still said <c>loop</c> would offer a control surface for a process that
    /// exited an hour ago.
    /// </summary>
    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The first time this name was ever seen, and never moved afterwards.</summary>
    public required DateTimeOffset FirstSeenAt { get; set; }

    /// <summary>
    /// The last heartbeat. Every judgement about this row - idle, gone, dropped
    /// - is arithmetic against this and nothing else.
    /// </summary>
    public required DateTimeOffset LastSeenAt { get; set; }

    /// <summary>
    /// The last line the runner printed while holding no claim: what it is
    /// waiting for, why it is idle, why it stopped. In-increment chatter rides
    /// the claim instead and is read from there, so this is only ever drawn for
    /// a runner between tickets.
    /// </summary>
    [MaxLength(MaxLineLength)]
    public string? Line { get; set; }

    /// <summary>When that line arrived, so a stale one reads as stale.</summary>
    public DateTimeOffset? LineAt { get; set; }

    /// <summary>
    /// What the board would like this runner to do: <see cref="Running"/>,
    /// <see cref="Paused"/> or <see cref="Stopping"/>. Written by a person and
    /// never by a heartbeat - an agent that could set its own state could
    /// un-stop itself.
    /// </summary>
    [MaxLength(MaxStateLength)]
    public required string State { get; set; }

    /// <summary>
    /// The epic to stay inside, or null for the whole board -
    /// <c>go-to-work --under</c>, moved to the board.
    /// </summary>
    [MaxLength(MaxUnderLength)]
    public string? Under { get; set; }

    /// <summary>
    /// The cap on increments, compared against a count the runner keeps itself.
    /// Lowering it below what a night has already spent stops that loop at its
    /// next pass, which is the honest reading of a cap.
    /// </summary>
    public int? MaxRuns { get; set; }

    /// <summary>The cap on dollars, on the same terms.</summary>
    public decimal? MaxSpend { get; set; }

    /// <summary>The cap on tokens for the whole run, on the same terms as <see cref="MaxSpend"/>.</summary>
    public long? MaxTokens { get; set; }

    /// <summary>The cap on tokens per hour, on the same terms as <see cref="MaxSpend"/>.</summary>
    public long? MaxTokensPerHour { get; set; }

    /// <summary>
    /// When to stop, always as an instant. The command line takes a wall clock
    /// (<c>--until 06:00</c>) because somebody is typing it at a terminal in a
    /// timezone; a row on a page is read by a browser that knows its own, so
    /// the stored form is the unambiguous one.
    /// </summary>
    public DateTimeOffset? UntilAt { get; set; }

    /// <summary>
    /// The checkouts this runner is serving, canonical and newline-joined - a
    /// fact about the running process, overwritten on every heartbeat that
    /// names any, the way <see cref="Under"/> and the other bounds are not.
    /// </summary>
    public string? Remotes { get; set; }

    /// <summary>Whether this runner makes a clone for itself when it lacks one.</summary>
    public bool? Clones { get; set; }

    /// <summary>
    /// Whether this runner was started with <c>do-my-work</c> or
    /// <c>--mine</c> - working its owner's tickets only. A fact about the
    /// running process, written on every beat like <see cref="Clones"/> and
    /// <see cref="Remotes"/>, and shown rather than editable: unlike
    /// <see cref="Under"/> it is not a page's to set on a runner that is
    /// already going.
    /// </summary>
    public bool? Mine { get; set; }

    /// <summary>
    /// Whether this runner was started inside one of the checkouts it is
    /// serving. A fact about the running process, written on every beat like
    /// <see cref="Clones"/> and <see cref="Remotes"/>, and shown rather than
    /// editable: unlike <see cref="Under"/> it is not a page's to set on a
    /// runner that is already going.
    /// </summary>
    public bool? Standing { get; set; }

    /// <summary>
    /// The machine and checkout this runner runs from, <c>host:/path</c> - a
    /// fact about the running process, overwritten on every heartbeat that
    /// names one, the same as <see cref="Remotes"/>. It used to be
    /// <see cref="Name"/> itself; now the name is a character, and this is
    /// where a person goes to find the box that character is running on.
    /// </summary>
    [MaxLength(MaxNameLength)]
    public string? Where { get; set; }

    /// <summary>
    /// The increments this runner's loop has run so far - a fact about the
    /// running process, overwritten on every heartbeat that names one, never a
    /// bound an operator sets (unlike <see cref="MaxRuns"/>).
    /// </summary>
    public int? Runs { get; set; }

    /// <summary>The priced spend of those increments, in dollars, on the terms <see cref="Runs"/> has.</summary>
    public decimal? Spent { get; set; }

    /// <summary>The tokens those increments have used so far, on the terms <see cref="Runs"/> has.</summary>
    public long? TokensUsed { get; set; }

    /// <summary>The tokens used in the last hour, on the terms <see cref="Runs"/> has.</summary>
    public long? TokensLastHour { get; set; }

    /// <summary>The short name of the machine this runner is on, on the terms <see cref="Runs"/> has.</summary>
    [MaxLength(MaxHostLength)]
    public string? Host { get; set; }

    /// <summary>
    /// The agent that spawned this process, <c>claude</c> today - a fact about
    /// the running process, overwritten on every heartbeat that names one, the
    /// same as <see cref="Where"/>.
    /// </summary>
    [MaxLength(MaxAgentLength)]
    public string? Agent { get; set; }

    /// <summary>
    /// This runner's own build identity - the full sha it was built from, or
    /// "dev" for an unstamped build. A fact about the running process,
    /// overwritten on every heartbeat that names one, the same as
    /// <see cref="Where"/> and <see cref="Agent"/>.
    /// </summary>
    [MaxLength(MaxRevisionLength)]
    public string? Revision { get; set; }

    /// <summary>This runner's own commit count at build time, read beside <see cref="Revision"/>.</summary>
    public int? Sequence { get; set; }

    /// <summary>When this runner's binary was written, read beside <see cref="Revision"/>.</summary>
    public DateTimeOffset? BuiltAt { get; set; }

    /// <summary>
    /// The sha of the source checkout this runner was started from, when that
    /// checkout holds the CLI's own source. Null for a runner started in any
    /// other checkout, which has no source of its own to fall behind.
    /// </summary>
    [MaxLength(MaxRevisionLength)]
    public string? SourceRevision { get; set; }

    /// <summary>The commit count of <see cref="SourceRevision"/>, read beside <see cref="Sequence"/>.</summary>
    public int? SourceSequence { get; set; }

    /// <summary>
    /// The version of the launcher that started this runner's loop, from its beat.
    /// A fact about the running process: written when a beat names one, and
    /// cleared by a fresh loop beat that names none. Null for a loop with no
    /// launcher, or a runner built before the field existed. Whether it is behind
    /// is never stored: the board compares it with its own build's on every read.
    /// </summary>
    public int? LauncherVersion { get; set; }

    /// <summary>
    /// The tags this runner carries, newline-joined - a fact about the
    /// running process, overwritten on every heartbeat that names any, the
    /// same as <see cref="Remotes"/>.
    /// </summary>
    public string? Tags { get; set; }

    /// <summary>
    /// The models this runner says it can run, newline-joined in the order
    /// given - a fact about the running process, overwritten on every
    /// heartbeat that names any and never seeded once like
    /// <see cref="Tags"/>. Null is never said, and reads as none.
    /// </summary>
    public string? Models { get; set; }

    /// <summary>
    /// The dependencies this runner says it has, newline-joined in the order
    /// given - a fact about the running process, overwritten on every
    /// heartbeat that names any and never seeded once like
    /// <see cref="Tags"/>. Null is never said, and reads as none.
    /// </summary>
    public string? Has { get; set; }

    /// <summary>
    /// The image this runner was started from, baked in by <c>hatch image
    /// build</c> - a fact about the running process, written whenever a
    /// heartbeat names one and cleared only by a fresh <c>loop</c> beat that
    /// names none (a restart onto the generic image). Null for a runner from
    /// that image, or an older one that never said.
    /// </summary>
    [MaxLength(MaxImageLength)]
    public string? Image { get; set; }

    /// <summary>
    /// The total memory, in bytes, across the accelerator devices this
    /// runner's own Ollama can use - a fact about the running process,
    /// written whenever a heartbeat names one and cleared only by a fresh
    /// <c>loop</c> beat that names none (a restart onto a remote Ollama).
    /// Null for a runner that never reported one.
    /// </summary>
    public long? AcceleratorMemoryBytes { get; set; }

    /// <summary>The number of accelerator devices this runner reports, kept on the terms of <see cref="AcceleratorMemoryBytes"/>.</summary>
    public int? AcceleratorDeviceCount { get; set; }

    /// <summary>The accelerator backend this runner reports, kept on the terms of <see cref="AcceleratorMemoryBytes"/>.</summary>
    [MaxLength(MaxAcceleratorBackendLength)]
    public string? AcceleratorBackend { get; set; }

    /// <summary>
    /// Whether this runner refuses dangerous work. Seeded once by a heartbeat
    /// that says it; from then on only a <c>PATCH</c> moves it, so a restart
    /// with a different flag leaves the row alone. Null is never said, and
    /// reads as false.
    /// </summary>
    public bool? RefusesDangerous { get; set; }

    /// <summary>
    /// The project keys this runner is bound to, newline-joined in the order
    /// given - a key cannot contain a newline, and the wire is a JSON list. A
    /// bound, unlike <see cref="Tags"/>: a fresh <c>loop</c> beat re-applies it
    /// (no <c>--project</c> clears it) and a restart leaves it. Null or empty
    /// is unbound.
    /// </summary>
    public string? Projects { get; set; }

    /// <summary>
    /// This runner's own account ran out of Claude usage, and this is when it
    /// expects to reset - a fact about the process, like <see cref="Mine"/>,
    /// never a person's to set. A heartbeat that names one writes it; a loop
    /// heartbeat that says it is not out clears it at once, which is the only
    /// way it ever clears other than the value expiring by arithmetic at read
    /// time, the same lazy expiry the rest of this table uses.
    /// </summary>
    public DateTimeOffset? ExhaustedUntil { get; set; }

    /// <summary>
    /// This runner's own agent is not starting, or is signed out, and this is
    /// when it expects to be checked again - a fact about the process, on the
    /// same terms as <see cref="ExhaustedUntil"/>: a heartbeat that names one
    /// writes it, and a heartbeat that says it is not down clears all three,
    /// which is the only way they ever clear other than expiring by
    /// arithmetic at read time.
    /// </summary>
    public DateTimeOffset? AgentDownUntil { get; set; }

    /// <summary>One of <see cref="RunnerAgentDownKinds"/>, read only while <see cref="AgentDownUntil"/> is set.</summary>
    [MaxLength(MaxAgentDownKindLength)]
    public string? AgentDownKind { get; set; }

    /// <summary>What the agent said, read only while <see cref="AgentDownUntil"/> is set.</summary>
    [MaxLength(MaxAgentDownLineLength)]
    public string? AgentDownLine { get; set; }

    /// <summary>
    /// Whether this runner's loop is pulling a model - a fact about the
    /// process, on the same terms as <see cref="ExhaustedUntil"/>: a loop
    /// heartbeat that says it is pulling writes it, and a loop heartbeat that
    /// does not clears it. A <c>once</c> beat leaves it alone either way.
    /// </summary>
    public bool Pulling { get; set; }

    /// <summary>
    /// When this runner expects its token throttle to lift - a fact about the
    /// process, on the same terms as <see cref="ExhaustedUntil"/>: a loop
    /// heartbeat writes it, and a loop heartbeat that says it is not throttled
    /// clears it, which is the only way it ever clears other than expiring by
    /// arithmetic at read time. A <c>once</c> beat leaves it alone either way.
    /// </summary>
    public DateTimeOffset? ThrottledUntil { get; set; }

    /// <summary>
    /// The seconds this runner's loop waits between looks at the merge trains,
    /// as its last loop beat said. Unlike <see cref="ThrottledUntil"/>, a beat
    /// that omits it leaves it alone, and a <c>once</c> beat never writes it.
    /// </summary>
    public int? MergeIntervalSeconds { get; set; }

    /// <summary>
    /// The account's usage windows, as this runner's own session last read
    /// them off its <c>rate_limit_event</c> stream - JSON, an array of
    /// <see cref="RunnerUsageWindowDto"/>. Written by a heartbeat that carries
    /// a non-empty reading and never cleared: a reading never becomes wrong,
    /// only old, so an incarnation that has just restarted mid-night holds no
    /// reading until its next session's first event, rather than blanking the
    /// one already stored.
    /// </summary>
    public string? Usage { get; set; }

    /// <summary>
    /// When this runner read <see cref="Usage"/>, its own word for it - stored
    /// as reported, so an idle runner re-sending an hour-old reading on every
    /// poll does not make it look new.
    /// </summary>
    public DateTimeOffset? UsageReadAt { get; set; }

    /// <summary>
    /// Hatch's own clock at the moment <see cref="Usage"/> last actually
    /// changed - unlike <see cref="UsageReadAt"/>, which is the runner's own
    /// word and can run ahead or behind, this is what freshness is judged on.
    /// </summary>
    public DateTimeOffset? UsageReceivedAt { get; set; }

    /// <summary>
    /// Where <see cref="Usage"/> came from, as the runner last said. Moves
    /// only on a beat that names a source, and always together with
    /// <see cref="UsageProbeOff"/>.
    /// </summary>
    public string? UsageSource { get; set; }

    /// <summary>
    /// Why this runner's usage probe is off, or null when it is not. Written
    /// with <see cref="UsageSource"/>, never alone.
    /// </summary>
    public string? UsageProbeOff { get; set; }

    /// <summary>
    /// The person this runner works for - the calling key's owner, the same
    /// resolution <c>--mine</c> takes, written on every beat because whose key
    /// this is can change on the API Keys page and the row must follow. Null
    /// is ordinary: a key that belongs to nobody.
    /// </summary>
    public Guid? ForPersonId { get; set; }

    /// <summary>
    /// <see cref="RunnerOrderKinds.Work"/> or <see cref="RunnerOrderKinds.Pass"/> -
    /// what a person ordered this runner to do on its next loop heartbeat, or
    /// null for no standing order. Read and cleared together with
    /// <see cref="OrderKey"/>, <see cref="OrderedBy"/> and <see cref="OrderedAt"/>
    /// the moment a <c>loop</c> beat answers it - an order is a one-shot
    /// instruction, not a standing state like <see cref="State"/>.
    /// </summary>
    [MaxLength(RunnerOrderKinds.MaxLength)]
    public string? OrderKind { get; set; }

    /// <summary>The issue a <see cref="RunnerOrderKinds.Work"/> order names, upper-cased - null for <see cref="RunnerOrderKinds.Pass"/>.</summary>
    [MaxLength(MaxUnderLength)]
    public string? OrderKey { get; set; }

    /// <summary>Who placed the order - the caller's own actor name, so the heartbeat answer can say who asked.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? OrderedBy { get; set; }

    /// <summary>When the order was placed.</summary>
    public DateTimeOffset? OrderedAt { get; set; }

    /// <summary>
    /// When this row was retired - a fact about the row, never a heartbeat:
    /// written by the heartbeat that supersedes it, on the same terms as
    /// <see cref="ExhaustedUntil"/> except that only the row's own heartbeat
    /// clears it - nothing that acts on the row from outside does. Null
    /// means not retired; a row with this set is never live and never elected,
    /// however recent its <see cref="LastSeenAt"/>.
    /// </summary>
    public DateTimeOffset? RetiredAt { get; set; }

    /// <summary>The <see cref="Name"/> of the row that superseded this one, read beside <see cref="RetiredAt"/>.</summary>
    [MaxLength(MaxNameLength)]
    public string? RetiredBy { get; set; }

    /// <summary>
    /// When this row's settings were folded onto a key's
    /// <see cref="EfHatchRunnerConfig"/>, read beside <see cref="AdoptedInto"/>.
    /// Null means not adopted. Nothing reads either yet.
    /// </summary>
    public DateTimeOffset? AdoptedAt { get; set; }

    /// <summary>The name of the key whose config this row's settings went to, read beside <see cref="AdoptedAt"/>.</summary>
    [MaxLength(MaxNameLength)]
    public string? AdoptedInto { get; set; }
}

/// <summary>
/// The board's settings for one runner key - what an operator has chosen for
/// it, as against <see cref="EfHatchRunner"/>, which is what the process
/// reports about itself. Keyed by the API key's id and related to nothing, so
/// a config outlives any one process the key starts.
/// </summary>
/// <remarks>
/// Nothing reads this table yet; it is the board-facing half the runner will
/// take its bounds from once something does.
/// </remarks>
[Table("RunnerConfigs")]
public class EfHatchRunnerConfig
{
    /// <summary>
    /// The API key this config belongs to. A bare <see cref="Guid"/> with no
    /// navigation and no foreign key, because <c>EfApiKey</c> lives in the core
    /// schema and a module never references another module's entities
    /// (Modules/README.md) - the same shape as
    /// <see cref="EfHatchProjectMember.PersonId"/>. Never generated: the id is
    /// the key's, not this row's.
    /// </summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid ApiKeyId { get; set; }

    /// <summary>
    /// The tags this runner carries, as a jsonb array in the order they were
    /// written - normalised, case folded and deduplicated by
    /// <see cref="Hatch.Contracts.RunnerTags"/> before a tag ever reaches this
    /// column. Empty, not null, the way <see cref="EfHatchProject.RunnerTags"/>
    /// is, so <c>EnsureCreated</c> and every migrated row read back "[]".
    /// </summary>
    public string Tags { get; set; } = "[]";

    /// <summary>
    /// The models this key has refused, as a jsonb array in the order they
    /// were written - normalised by <see cref="Hatch.Contracts.RunnerModels.Normalise"/>
    /// before a refusal ever reaches this column, the same way <see cref="Tags"/>
    /// goes through <see cref="Hatch.Contracts.RunnerTags"/>. Empty, not null.
    /// A refusal is a key's own, never the keyless beat's or a session's.
    /// </summary>
    public string RefusedModels { get; set; } = "[]";

    /// <summary>
    /// Which half of <see cref="StatusIds"/> this runner's column rule reads as
    /// - <see cref="Hatch.Contracts.RunnerStatusMode.All"/>, <c>Except</c> or
    /// <c>Only</c>, normalised by <see cref="Hatch.Contracts.RunnerStatusMode.Normalise"/>
    /// before it ever reaches this column. Defaults to <c>all</c>, the same
    /// unbounded rule a runner with no rule at all works today. Empty on a
    /// keyless beat row: the rule lives on the key's own config row, never the
    /// legacy one.
    /// </summary>
    public string StatusMode { get; set; } = "all";

    /// <summary>
    /// The column ids <see cref="StatusMode"/> reads against, as a jsonb array
    /// of ints written through <see cref="RunnerStatusIdsColumn"/>. Empty, not
    /// null, the same way <see cref="Tags"/> is - and meaningless while
    /// <see cref="StatusMode"/> is <c>all</c>, which keeps it <c>[]</c>
    /// regardless of what was sent.
    /// </summary>
    public string StatusIds { get; set; } = "[]";

    /// <summary>
    /// Whether this runner is marked to take work before unmarked runners.
    /// Only a person writes it: unlike a refused model, which only narrows what
    /// a runner is handed, this widens its share, so no route lets a key set
    /// its own. Nothing reads it for dispatch yet.
    /// </summary>
    public bool Preferred { get; set; }

    /// <summary>
    /// The runner's owner switched conversations off for it: it takes no new
    /// message and is handed no turn. Only the owner writes it, never a key.
    /// </summary>
    public bool ConversationsOff { get; set; }

    /// <summary>The epic to stay inside, or null for the whole board, as <see cref="EfHatchRunner.Under"/>.</summary>
    [MaxLength(EfHatchRunner.MaxUnderLength)]
    public string? Under { get; set; }

    /// <summary>The cap on increments, as <see cref="EfHatchRunner.MaxRuns"/>.</summary>
    public int? MaxRuns { get; set; }

    /// <summary>The cap on dollars, as <see cref="EfHatchRunner.MaxSpend"/>.</summary>
    public decimal? MaxSpend { get; set; }

    /// <summary>The cap on tokens for the whole run, as <see cref="EfHatchRunner.MaxTokens"/>.</summary>
    public long? MaxTokens { get; set; }

    /// <summary>The cap on tokens per hour, as <see cref="EfHatchRunner.MaxTokensPerHour"/>.</summary>
    public long? MaxTokensPerHour { get; set; }

    /// <summary>When to stop, always as an instant, as <see cref="EfHatchRunner.UntilAt"/>.</summary>
    public DateTimeOffset? UntilAt { get; set; }

    /// <summary>When this config was last written.</summary>
    public required DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One session a <see cref="EfHatchRunner"/> key has held - inert today, the
/// same way <see cref="EfHatchRunnerConfig"/> was before anything read it.
/// </summary>
[Table("RunnerSessions")]
[Index(nameof(ApiKeyId), nameof(Where))]
[Index(nameof(ApiKeyId), nameof(LastSeenAt))]
public class EfHatchRunnerSession
{
    /// <summary>Surrogate key - a key can hold many sessions over its life, unlike <see cref="EfHatchRunnerConfig.ApiKeyId"/>.</summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// The API key this session belongs to. A bare <see cref="Guid"/> with no
    /// navigation and no foreign key, the same shape as
    /// <see cref="EfHatchRunnerConfig.ApiKeyId"/>.
    /// </summary>
    public required Guid ApiKeyId { get; set; }

    /// <summary>The machine and checkout this session ran from, as <see cref="EfHatchRunner.Where"/>.</summary>
    [MaxLength(EfHatchRunner.MaxNameLength)]
    public string? Where { get; set; }

    /// <summary><see cref="EfHatchRunner.LoopKind"/> or <see cref="EfHatchRunner.OnceKind"/>, as <see cref="EfHatchRunner.Kind"/>.</summary>
    [MaxLength(EfHatchRunner.MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The short name of the machine this session ran on, as <see cref="EfHatchRunner.Host"/>.</summary>
    [MaxLength(EfHatchRunner.MaxHostLength)]
    public string? Host { get; set; }

    /// <summary><see cref="EfHatchRunner.Running"/>, <see cref="EfHatchRunner.Paused"/> or <see cref="EfHatchRunner.Stopping"/>, as <see cref="EfHatchRunner.State"/>.</summary>
    [MaxLength(EfHatchRunner.MaxStateLength)]
    public required string State { get; set; }

    /// <summary>When this session began.</summary>
    public required DateTimeOffset StartedAt { get; set; }

    /// <summary>The last heartbeat this session sent, as <see cref="EfHatchRunner.LastSeenAt"/>.</summary>
    public required DateTimeOffset LastSeenAt { get; set; }

    /// <summary>When this session ended, or null while it is still going.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>The last line this session printed while holding no claim, as <see cref="EfHatchRunner.Line"/>.</summary>
    [MaxLength(EfHatchRunner.MaxLineLength)]
    public string? Line { get; set; }

    /// <summary>When that line arrived, as <see cref="EfHatchRunner.LineAt"/>.</summary>
    public DateTimeOffset? LineAt { get; set; }

    /// <summary>The epic this session stayed inside, as <see cref="EfHatchRunner.Under"/>.</summary>
    [MaxLength(EfHatchRunner.MaxUnderLength)]
    public string? Under { get; set; }

    /// <summary>The cap on increments, as <see cref="EfHatchRunner.MaxRuns"/>.</summary>
    public int? MaxRuns { get; set; }

    /// <summary>The cap on dollars, as <see cref="EfHatchRunner.MaxSpend"/>.</summary>
    public decimal? MaxSpend { get; set; }

    /// <summary>The cap on tokens for the whole run, as <see cref="EfHatchRunner.MaxTokens"/>.</summary>
    public long? MaxTokens { get; set; }

    /// <summary>The cap on tokens per hour, as <see cref="EfHatchRunner.MaxTokensPerHour"/>.</summary>
    public long? MaxTokensPerHour { get; set; }

    /// <summary>When this session was told to stop, as <see cref="EfHatchRunner.UntilAt"/>.</summary>
    public DateTimeOffset? UntilAt { get; set; }

    /// <summary>The increments this session's loop ran, as <see cref="EfHatchRunner.Runs"/>.</summary>
    public int? Runs { get; set; }

    /// <summary>The priced spend of those increments, as <see cref="EfHatchRunner.Spent"/>.</summary>
    public decimal? Spent { get; set; }

    /// <summary>The tokens those increments used, as <see cref="EfHatchRunner.TokensUsed"/>.</summary>
    public long? TokensUsed { get; set; }

    /// <summary>The tokens used in the last hour, as <see cref="EfHatchRunner.TokensLastHour"/>.</summary>
    public long? TokensLastHour { get; set; }

    /// <summary>When this session's account was exhausted until, as <see cref="EfHatchRunner.ExhaustedUntil"/>.</summary>
    public DateTimeOffset? ExhaustedUntil { get; set; }

    /// <summary>When this session's agent was down until, as <see cref="EfHatchRunner.AgentDownUntil"/>.</summary>
    public DateTimeOffset? AgentDownUntil { get; set; }

    /// <summary>This session's own agent-down kind, as <see cref="EfHatchRunner.AgentDownKind"/>.</summary>
    [MaxLength(EfHatchRunner.MaxAgentDownKindLength)]
    public string? AgentDownKind { get; set; }

    /// <summary>What this session's agent said, as <see cref="EfHatchRunner.AgentDownLine"/>.</summary>
    [MaxLength(EfHatchRunner.MaxAgentDownLineLength)]
    public string? AgentDownLine { get; set; }

    /// <summary>
    /// How many of this session's releases in a row the board marked as having
    /// spent nothing. At <see cref="IssueClaims.RunnerPauseAfter"/> the board
    /// pauses the session and this goes back to zero.
    /// </summary>
    public int PauseStreak { get; set; }

    /// <summary>Whether this session's loop is pulling a model, as <see cref="EfHatchRunner.Pulling"/>.</summary>
    public bool Pulling { get; set; }

    /// <summary>When this session's token throttle was due to lift, as <see cref="EfHatchRunner.ThrottledUntil"/>.</summary>
    public DateTimeOffset? ThrottledUntil { get; set; }

    /// <summary>The seconds this session's loop waits between looks at the merge trains, as <see cref="EfHatchRunner.MergeIntervalSeconds"/>.</summary>
    public int? MergeIntervalSeconds { get; set; }

    /// <summary>The account's usage windows this session last read, as <see cref="EfHatchRunner.Usage"/>.</summary>
    public string? Usage { get; set; }

    /// <summary>When this session read <see cref="Usage"/>, as <see cref="EfHatchRunner.UsageReadAt"/>.</summary>
    public DateTimeOffset? UsageReadAt { get; set; }

    /// <summary>When <see cref="Usage"/> last actually changed, as <see cref="EfHatchRunner.UsageReceivedAt"/>.</summary>
    public DateTimeOffset? UsageReceivedAt { get; set; }

    /// <summary>Where <see cref="Usage"/> came from, as <see cref="EfHatchRunner.UsageSource"/>.</summary>
    public string? UsageSource { get; set; }

    /// <summary>Why this session's usage probe is off, as <see cref="EfHatchRunner.UsageProbeOff"/>.</summary>
    public string? UsageProbeOff { get; set; }

    /// <summary>The checkouts this session served, as <see cref="EfHatchRunner.Remotes"/>.</summary>
    public string? Remotes { get; set; }

    /// <summary>Whether this session made a clone for itself, as <see cref="EfHatchRunner.Clones"/>.</summary>
    public bool? Clones { get; set; }

    /// <summary>Whether this session was started with <c>do-my-work</c> or <c>--mine</c>, as <see cref="EfHatchRunner.Mine"/>.</summary>
    public bool? Mine { get; set; }

    /// <summary>Whether this session was started inside one of the checkouts it served, as <see cref="EfHatchRunner.Standing"/>.</summary>
    public bool? Standing { get; set; }

    /// <summary>The agent that ran this session, as <see cref="EfHatchRunner.Agent"/>.</summary>
    [MaxLength(EfHatchRunner.MaxAgentLength)]
    public string? Agent { get; set; }

    /// <summary>This session's own build identity, as <see cref="EfHatchRunner.Revision"/>.</summary>
    [MaxLength(EfHatchRunner.MaxRevisionLength)]
    public string? Revision { get; set; }

    /// <summary>This session's own commit count at build time, as <see cref="EfHatchRunner.Sequence"/>.</summary>
    public int? Sequence { get; set; }

    /// <summary>When this session's binary was written, as <see cref="EfHatchRunner.BuiltAt"/>.</summary>
    public DateTimeOffset? BuiltAt { get; set; }

    /// <summary>The sha of the source checkout this session was started from, as <see cref="EfHatchRunner.SourceRevision"/>.</summary>
    [MaxLength(EfHatchRunner.MaxRevisionLength)]
    public string? SourceRevision { get; set; }

    /// <summary>The commit count of <see cref="SourceRevision"/>, as <see cref="EfHatchRunner.SourceSequence"/>.</summary>
    public int? SourceSequence { get; set; }

    /// <summary>The launcher version this session was started under, as <see cref="EfHatchRunner.LauncherVersion"/>.</summary>
    public int? LauncherVersion { get; set; }

    /// <summary>The project keys this session was bound to, as <see cref="EfHatchRunner.Projects"/>.</summary>
    public string? Projects { get; set; }

    /// <summary>Whether this session refused dangerous work, as <see cref="EfHatchRunner.RefusesDangerous"/>.</summary>
    public bool? RefusesDangerous { get; set; }

    /// <summary>The models this session says it can run, newline-joined in the order given, as <see cref="EfHatchRunner.Models"/>.</summary>
    public string? Models { get; set; }

    /// <summary>The dependencies this session says it has, newline-joined in the order given, as <see cref="EfHatchRunner.Has"/>.</summary>
    public string? Has { get; set; }

    /// <summary>The image this session was started from, as <see cref="EfHatchRunner.Image"/>.</summary>
    [MaxLength(EfHatchRunner.MaxImageLength)]
    public string? Image { get; set; }

    /// <summary>The total accelerator memory, in bytes, across devices this session reports, as <see cref="EfHatchRunner.AcceleratorMemoryBytes"/>.</summary>
    public long? AcceleratorMemoryBytes { get; set; }

    /// <summary>The number of accelerator devices this session reports, as <see cref="EfHatchRunner.AcceleratorDeviceCount"/>.</summary>
    public int? AcceleratorDeviceCount { get; set; }

    /// <summary>The accelerator backend this session reports, as <see cref="EfHatchRunner.AcceleratorBackend"/>.</summary>
    [MaxLength(EfHatchRunner.MaxAcceleratorBackendLength)]
    public string? AcceleratorBackend { get; set; }

    /// <summary>
    /// Whether this session's commits are signed, one of <see cref="RunnerSigning.Words"/>, as its
    /// last beat said. Null where it never said, or said a word the board does not know.
    /// </summary>
    [MaxLength(EfHatchRunner.MaxSigningLength)]
    public string? Signing { get; set; }

    /// <summary>What git said, where <see cref="Signing"/> is <c>fails</c>; null otherwise.</summary>
    [MaxLength(EfHatchRunner.MaxSigningWhyLength)]
    public string? SigningWhy { get; set; }

    /// <summary>Whether this session can hold a conversation (HA-3601). Null where it never said.</summary>
    public bool? Conversations { get; set; }

    /// <summary>Why it cannot, where <see cref="Conversations"/> is false; null otherwise.</summary>
    [MaxLength(EfHatchRunner.MaxSigningWhyLength)]
    public string? ConversationsWhy { get; set; }

    /// <summary>Whether this session can take a pass of the board's part (HA-4005). Null where it never said.</summary>
    public bool? Passes { get; set; }

    /// <summary>Why it cannot, where <see cref="Passes"/> is false; null otherwise.</summary>
    [MaxLength(EfHatchRunner.MaxSigningWhyLength)]
    public string? PassesWhy { get; set; }

    /// <summary>
    /// The takeover this session's loop has stood down for (<see cref="EfHatchRunnerTakeover"/>); null
    /// where it has not. No foreign key: deleting a conversation leaves it naming nothing, which the
    /// loop learns on its next poll.
    /// </summary>
    public Guid? HoldingTakeoverId { get; set; }

    /// <summary>Whether this session's loop can stand down for a takeover. Null where it never said.</summary>
    public bool? Takeovers { get; set; }

    /// <summary>
    /// Whether this session's loop can sign in to its forge, one of <see cref="RunnerForge.Words"/>,
    /// as its last beat said. Null where it never said, or said a word the board does not know.
    /// </summary>
    [MaxLength(EfHatchRunner.MaxForgeLength)]
    public string? Forge { get; set; }

    /// <summary>What the forge said, where <see cref="Forge"/> is <c>fails</c>; null otherwise.</summary>
    [MaxLength(EfHatchRunner.MaxForgeWhyLength)]
    public string? ForgeWhy { get; set; }

    /// <summary>
    /// When the forge lifts the limit, where <see cref="Forge"/> is <c>limited</c>; null otherwise.
    /// A loop that stops beating keeps its row, so a time in the past means no limit: read it
    /// through <see cref="RunnerDeclaration.ForgeAt"/>.
    /// </summary>
    public DateTimeOffset? ForgeUntil { get; set; }

    /// <summary>
    /// The project keys this session's last heartbeat was answered with as the
    /// ones it drives, newline-joined like <see cref="EfHatchRunner.Projects"/>.
    /// Empty when it was told it drives nothing; null before any answer. What
    /// the loop was told, as opposed to what the election gives when the page
    /// asks again.
    /// </summary>
    public string? DrivesTold { get; set; }

    /// <summary><see cref="RunnerOrderKinds.Work"/> or <see cref="RunnerOrderKinds.Pass"/>, as <see cref="EfHatchRunner.OrderKind"/>.</summary>
    [MaxLength(RunnerOrderKinds.MaxLength)]
    public string? OrderKind { get; set; }

    /// <summary>The issue a <see cref="RunnerOrderKinds.Work"/> order named, as <see cref="EfHatchRunner.OrderKey"/>.</summary>
    [MaxLength(EfHatchRunner.MaxUnderLength)]
    public string? OrderKey { get; set; }

    /// <summary>Who placed the order, as <see cref="EfHatchRunner.OrderedBy"/>.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? OrderedBy { get; set; }

    /// <summary>When the order was placed, as <see cref="EfHatchRunner.OrderedAt"/>.</summary>
    public DateTimeOffset? OrderedAt { get; set; }

    public const int MaxOsLength = 64;
    public const int MaxArchLength = 16;
    public const int MaxAgentVersionLength = 64;
    public const int MaxUsernameLength = 64;
    public const int MaxIpLength = 64;

    /// <summary>The operating system this session's process runs on.</summary>
    [MaxLength(MaxOsLength)]
    public string? Os { get; set; }

    /// <summary>The CPU architecture this session's process runs on.</summary>
    [MaxLength(MaxArchLength)]
    public string? Arch { get; set; }

    /// <summary>The agent CLI's own version string, as this session's process reported it.</summary>
    [MaxLength(MaxAgentVersionLength)]
    public string? AgentVersion { get; set; }

    /// <summary>Whether this session's process is running inside a container.</summary>
    public bool? Container { get; set; }

    /// <summary>The OS username this session's process runs as.</summary>
    [MaxLength(MaxUsernameLength)]
    public string? Username { get; set; }

    /// <summary>The address this session's process last connected from, as the server read it off the connection.</summary>
    [MaxLength(MaxIpLength)]
    public string? Ip { get; set; }

    /// <summary>When this session's process itself started.</summary>
    public DateTimeOffset? ProcessStartedAt { get; set; }
}

/// <summary>
/// One row of the goose's record: a run of sweeps that reached the same
/// conclusions. A sweep whose conclusions equal the newest run's is folded into
/// it (<see cref="LastRanAt"/> moves, <see cref="Sweeps"/> counts up) rather
/// than adding a row, so a quiet board costs one row however long it stays
/// quiet. See <see cref="GooseJob"/>.
///
/// Belongs to no project and has no foreign key into one - a sweep reads every
/// project - so it carries no query filter, and <c>QueryFilterModelAuditTests</c>,
/// which audits only tables that reach a project, does not list it. The routes
/// that read it are what keep a bounded caller out.
/// </summary>
[Table("GooseRuns")]
[Index(nameof(LastRanAt))]
public class EfHatchGooseRun
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>When the first sweep of this run started.</summary>
    public DateTimeOffset FirstRanAt { get; set; }

    /// <summary>When the latest sweep of this run started.</summary>
    public DateTimeOffset LastRanAt { get; set; }

    /// <summary>How many sweeps this run holds.</summary>
    public int Sweeps { get; set; }

    /// <summary>The longest any sweep in this run took, in milliseconds.</summary>
    public long LongestMs { get; set; }

    /// <summary>
    /// The latest sweep's entries, one per check in the order they ran, as JSON
    /// (<see cref="GooseEntry"/>). Free-form on purpose, so a new check needs no
    /// new column.
    /// </summary>
    [Column(TypeName = "jsonb")]
    public string Entries { get; set; } = "[]";
}

/// <summary>
/// When a condition a <see cref="FindingCheck"/> watches began, before it has
/// stood long enough to open a row in <see cref="EfHatchGooseFinding"/> - see
/// <see cref="FindingCheck.RunAsync"/>. At most one per <see cref="Check"/> and
/// <see cref="Subject"/>: a sweep that sees <see cref="Token"/> change restarts
/// the clock in place, and a sweep that stops seeing the subject at all deletes
/// the row.
/// </summary>
[Table("GooseSightings")]
[Index(nameof(Check), nameof(Subject), IsUnique = true)]
public class EfHatchGooseSighting
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The check's own name - see <see cref="IGooseCheck.Name"/>.</summary>
    [MaxLength(EfHatchIssueEvent.MaxKindLength)]
    public required string Check { get; set; }

    /// <summary>What the condition is about - a project's key, for <c>train-ready</c>.</summary>
    [MaxLength(200)]
    public required string Subject { get; set; }

    /// <summary>
    /// What the condition is currently of - a head's key, for <c>train-ready</c>.
    /// A sweep that sees this change restarts <see cref="BeganAt"/>, because the
    /// condition it was timing is over and a new one has begun.
    /// </summary>
    [MaxLength(200)]
    public required string Token { get; set; }

    public int? ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>When a sweep first saw this condition, of this token.</summary>
    public DateTimeOffset BeganAt { get; set; }
}

/// <summary>
/// One condition a <see cref="FindingCheck"/> has watched stand longer than its
/// bound - see <see cref="FindingCheck.RunAsync"/>. At most one is open (
/// <see cref="ClosedAt"/> null) for a given <see cref="Check"/> and
/// <see cref="Subject"/> at a time; the database enforces it with a filtered
/// unique index (<c>HatchContext.OnModelCreating</c>).
/// </summary>
[Table("GooseFindings")]
public class EfHatchGooseFinding
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The check's own name - see <see cref="IGooseCheck.Name"/>.</summary>
    [MaxLength(EfHatchIssueEvent.MaxKindLength)]
    public required string Check { get; set; }

    /// <summary>What the condition is about - a project's key, for <c>train-ready</c>.</summary>
    [MaxLength(200)]
    public required string Subject { get; set; }

    /// <summary>
    /// What the condition was of when this finding opened - a head's key, for
    /// <c>train-ready</c>. A later sweep that sees a different token for this
    /// subject closes this finding; it never changes in place.
    /// </summary>
    [MaxLength(200)]
    public required string Token { get; set; }

    public int? ProjectId { get; set; }

    public EfHatchProject? Project { get; set; }

    /// <summary>
    /// When the condition began - copied from <see cref="EfHatchGooseSighting.BeganAt"/>
    /// the sweep that opened this finding, and never touched again.
    /// </summary>
    public DateTimeOffset BeganAt { get; set; }

    /// <summary>When the condition had stood long enough that this row was written.</summary>
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>When a sweep stopped seeing this condition, or null while it is still open.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>A sentence a person can act on. Refreshed by every sweep the finding stays open for.</summary>
    public required string Sentence { get; set; }

    /// <summary>
    /// What the check saw, as a list of <c>{label, value}</c> pairs (<see
    /// cref="GooseFindingEvidence"/>). Refreshed alongside <see cref="Sentence"/>.
    /// </summary>
    [Column(TypeName = "jsonb")]
    public string Evidence { get; set; } = "[]";

    /// <summary>
    /// The bug filed from this finding, or null until one is. In the table from
    /// the start, so a later story that files one needs no migration of its own.
    /// </summary>
    public long? BugIssueId { get; set; }

    public EfHatchIssue? BugIssue { get; set; }
}

/// <summary>
/// One change of a runner's state, with the instant it began: the record the
/// Runners tile's lanes and the state route read. One row per change between
/// <see cref="RunnerStateRule.All"/>, never one for a beat that changed
/// nothing. Written by <see cref="RunnerStateLog"/>, never by a background job:
/// a state the clock ended is written, at the instant it ended, by the next
/// call that touches the runner.
/// </summary>
[Table("RunnerStates")]
[Index(nameof(Runner), nameof(At), nameof(Id))]
public class EfHatchRunnerState
{
    public const int MaxStateLength = 16;
    public const int MaxKindLength = 16;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The runner's name: the key's own when a key has one, else the heartbeat's.</summary>
    [MaxLength(EfHatchRunner.MaxNameLength)]
    public required string Runner { get; set; }

    /// <summary>When the runner came to be in <see cref="State"/>.</summary>
    public required DateTimeOffset At { get; set; }

    /// <summary>One of <see cref="RunnerStateRule.All"/>.</summary>
    [MaxLength(MaxStateLength)]
    public required string State { get; set; }

    /// <summary>The agent-down kind, set only when <see cref="State"/> is <c>agent-down</c>.</summary>
    [MaxLength(MaxKindLength)]
    public string? Kind { get; set; }

    /// <summary>
    /// When the account was due back, set only when <see cref="State"/> is <c>exhausted</c>.
    /// Null on a row written before it was kept.
    /// </summary>
    public DateTimeOffset? ExhaustedUntil { get; set; }

    /// <summary>
    /// The usage window that ran out (<c>session</c> or <c>weekly</c>), set only when
    /// <see cref="State"/> is <c>exhausted</c> and the beat named one.
    /// </summary>
    [MaxLength(MaxKindLength)]
    public string? ExhaustedWindow { get; set; }
}

/// <summary>
/// Why a runner was handed nothing, from the instant the queue first said so.
/// A kept reason is written by <c>GET /api/work/next</c> answering 204 and
/// ended by a claim, so a lane's idle cell can say why it was idle. Kept apart
/// from <see cref="EfHatchRunnerState"/>: that table is one row per state
/// change and folds neighbours of one state, which would drop a reason.
/// </summary>
[Table("RunnerIdleReasons")]
[Index(nameof(Runner), nameof(At), nameof(Id))]
public class EfHatchRunnerIdleReason
{
    public const int MaxWhyLength = 16;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The runner's name: the calling key's.</summary>
    [MaxLength(EfHatchRunner.MaxNameLength)]
    public required string Runner { get; set; }

    /// <summary>When the queue gave this answer, or when a claim ended the last.</summary>
    public required DateTimeOffset At { get; set; }

    /// <summary>One of <see cref="RunnerLanes.IdleWip"/> and <see cref="RunnerLanes.IdleNothingClear"/>; null when a claim ended the reason.</summary>
    [MaxLength(MaxWhyLength)]
    public string? Why { get; set; }
}

/// <summary>
/// One thing a runner could not do, from when it began to when it ended. A
/// row hangs off the key and the checkout, not a session row, so a loop that
/// restarts continues the open row it finds.
/// </summary>
/// <remarks>
/// <para>Written by <see cref="RunnerFailures"/> alone: a loop session's
/// heartbeat, and the board's own pause. Nothing sweeps - a runner gone quiet
/// keeps its open rows until its next beat settles them, and the read leaves
/// them out until then. At most one row is open for a key, checkout and kind,
/// which the database enforces.</para>
///
/// <para>Belongs to no project, like the other runner tables.</para>
/// </remarks>
[Table("RunnerFailures")]
[Index(nameof(ApiKeyId), nameof(EndedAt), nameof(Id))]
public class EfHatchRunnerFailure
{
    public const int MaxKindLength = 24;
    public const int MaxWhyLength = EfHatchRunner.MaxAgentDownLineLength;

    /// <summary>How many ended rows one key keeps; the beat that ends one more deletes the oldest.</summary>
    public const int History = 50;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The runner's key. Bare, with no foreign key, like <see cref="EfHatchRunnerSession.ApiKeyId"/>.</summary>
    public Guid ApiKeyId { get; set; }

    /// <summary>
    /// The checkout the failure is at; the empty string where none was named.
    /// Never null: Postgres treats nulls as distinct, so a null would let the
    /// open-row index admit two.
    /// </summary>
    [MaxLength(EfHatchRunner.MaxNameLength)]
    public required string Where { get; set; }

    /// <summary>One of <see cref="RunnerFailureKinds.All"/>.</summary>
    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>What the tool said, one line.</summary>
    [MaxLength(MaxWhyLength)]
    public string? Why { get; set; }

    public DateTimeOffset BeganAt { get; set; }

    /// <summary>The last beat that still found it failing.</summary>
    public DateTimeOffset LastReportedAt { get; set; }

    /// <summary>Null while it stands.</summary>
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>
/// A ticket a runner let go because of one of its failures - see
/// <see cref="EfHatchRunnerFailure"/>. Written by the release that named the
/// failure, once per row and issue, and cleared with either end.
/// </summary>
[Table("RunnerFailureIssues")]
public class EfHatchRunnerFailureIssue
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long FailureId { get; set; }

    public long IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>When the release linked them.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>
/// A chat workspace Hatch is connected to: one Slack team and the bot token an
/// admin gave for it. Belongs to no project - a workspace is the install's.
/// </summary>
/// <remarks>
/// <para>Later tables that belong to a workspace hang off it with a cascade
/// delete, so removing a workspace takes everything under it in the database,
/// not in controller code. <c>ChatWorkspaceCascadeTests</c> holds that.</para>
///
/// <para>The token is sealed through <c>SecretProtector</c> and never leaves
/// the API: no DTO carries it.</para>
/// </remarks>
[Table("ChatWorkspaces")]
[Index(nameof(Provider), nameof(ExternalId), IsUnique = true)]
public class EfHatchChatWorkspace
{
    public const int MaxProviderLength = 24;
    public const int MaxExternalIdLength = 64;
    public const int MaxNameLength = 200;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>The chat service: <c>slack</c> today.</summary>
    [MaxLength(MaxProviderLength)]
    public required string Provider { get; set; }

    /// <summary>The service's own id for the workspace - a Slack team id.</summary>
    [MaxLength(MaxExternalIdLength)]
    public required string ExternalId { get; set; }

    /// <summary>What the service calls the workspace, as of the last token it accepted.</summary>
    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    /// <summary>The bot token, sealed as <c>v2</c> for the row name <c>SecretStores.ChatWorkspace</c> gives. A value stored before sealing is <c>v1</c> and still reads.</summary>
    public required string Token { get; set; }

    /// <summary>The app-level token, sealed as <c>v2</c> for the row name <c>SecretStores.ChatWorkspaceAppToken</c> gives. Null while none is set. <see cref="ChatListenService"/> opens the socket connection with it.</summary>
    public string? AppToken { get; set; }

    /// <summary>
    /// How this workspace's messages name an issue's type: an emoji name with <c>{type}</c> where the
    /// type goes, such as <c>issue-{type}</c> for custom emoji uploaded as <c>:issue-task:</c> and the
    /// rest. Null means the standard emoji. See <see cref="Services.Chat.ChatTypeEmoji"/>.
    /// </summary>
    [MaxLength(Services.Chat.ChatTypeEmoji.MaxPatternLength)]
    public string? TypeEmoji { get; set; }

    /// <summary>
    /// The column this workspace's chat tickets are born in. Null means the column marked for filing,
    /// and then the leftmost. Never a deferred or a done column: the route refuses one, and the filer
    /// passes over one that was changed since.
    /// </summary>
    public int? FilingStatusId { get; set; }
    public const int MaxFilingEmojiLength = 100;

    /// <summary>
    /// The emoji name that files a ticket from a message: adding it, with no colons, as a reaction
    /// files the message's text as a ticket. Null means no emoji files one. See
    /// <see cref="Services.Chat.ChatTypeEmoji.Normalize"/> for how it is kept.
    /// </summary>
    [MaxLength(MaxFilingEmojiLength)]
    public string? FilingEmoji { get; set; }

    /// <summary>Whether the app joins every public channel on its own. See <see cref="ChatChannelJoiner"/>.</summary>
    public bool JoinPublicChannels { get; set; }

    public const int MaxRefusalLength = 500;

    /// <summary>The sender sends nothing for this workspace until then: a throttle, or the wait after a failure. Null for no wait.</summary>
    public DateTimeOffset? HoldUntil { get; set; }

    /// <summary>How many sends in a row failed on the workspace's account or its network. Resets on a send that works.</summary>
    public int FailStreak { get; set; }

    /// <summary>When the run of failed sends began, or null while sends work.</summary>
    public DateTimeOffset? SendFailingSince { get; set; }

    /// <summary>The last sentence a send was refused with. Never holds the token.</summary>
    [MaxLength(MaxRefusalLength)]
    public string? LastRefusal { get; set; }

    public DateTimeOffset? LastRefusalAt { get; set; }

    /// <summary>When the listener's connection for this workspace last opened and has not been lost since, or null while it is not listening. Written only by <see cref="ChatListenService"/>.</summary>
    public DateTimeOffset? ListeningSince { get; set; }

    /// <summary>When the run of refused connections began, or null while the connection opens. A connection that opened and was lost does not start one.</summary>
    public DateTimeOffset? ListenFailingSince { get; set; }

    /// <summary>The last sentence a connection was refused with. Never holds a token or an address.</summary>
    [MaxLength(MaxRefusalLength)]
    public string? ListenLastRefusal { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A project a chat workspace is bound to. A room may choose only from this
/// set - see <see cref="EfHatchChatRoomProject"/>.
/// </summary>
[Table("ChatWorkspaceProjects")]
public class EfHatchChatWorkspaceProject
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public EfHatchChatWorkspace? Workspace { get; set; }

    /// <summary>A bare foreign key, no inverse navigation, as <see cref="EfHatchProjectMember.ProjectId"/> is.</summary>
    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A Slack channel set up to receive Hatch's changelog, its open questions, its
/// problems, or all three. Belongs to a workspace; names no project directly -
/// what it carries is <see cref="EfHatchChatRoomProject"/>.
/// </summary>
[Table("ChatRooms")]
[Index(nameof(WorkspaceId), nameof(ExternalId), IsUnique = true)]
public class EfHatchChatRoom
{
    public const int MaxExternalIdLength = 64;
    public const int MaxNameLength = 200;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public EfHatchChatWorkspace? Workspace { get; set; }

    /// <summary>The Slack channel id.</summary>
    [MaxLength(MaxExternalIdLength)]
    public required string ExternalId { get; set; }

    /// <summary>The channel's name, as last seen from Slack.</summary>
    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    public bool Changelog { get; set; }
    public bool Questions { get; set; }
    public bool Problems { get; set; }
    public bool UnownedProblems { get; set; }

    /// <summary>
    /// True carries every project. False with no <see cref="EfHatchChatRoomProject"/>
    /// row means the room carries none - never a fallback to every project.
    /// </summary>
    public bool AllProjects { get; set; } = true;

    /// <summary>True files a ticket from every message a person posts in the channel, with no mention.</summary>
    public bool FilesMessages { get; set; }

    /// <summary>When sends to this channel began failing while the workspace's others work, or null.</summary>
    public DateTimeOffset? SendFailingSince { get; set; }

    /// <summary>The last sentence a send to this channel was refused with.</summary>
    [MaxLength(EfHatchChatWorkspace.MaxRefusalLength)]
    public string? LastRefusal { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// When a room's progress report posts. At most one per room, enforced by the
/// schema; removing the room removes it, in the database. Names no project,
/// so it carries no query filter, as <see cref="EfHatchChatRoom"/> carries none.
/// </summary>
/// <remarks>
/// The zone is stored by name, because an offset is wrong the day the clocks
/// change. Nothing here holds a channel id or a token; the room does.
/// </remarks>
[Table("ChatRoomReportSchedules")]
public class EfHatchChatRoomReportSchedule
{
    public const int MaxTimeZoneLength = 64;
    public const int MaxWrittenForLength = 8;

    /// <summary>Both the primary key and the foreign key - one schedule per room, enforced by the schema.</summary>
    [Key]
    public int RoomId { get; set; }

    public EfHatchChatRoom? Room { get; set; }

    /// <summary>Weeks between posts: 1, 2 or 4 (a check constraint).</summary>
    public int Every { get; set; }

    public DayOfWeek Weekday { get; set; }

    /// <summary>The time of day on the clock in <see cref="TimeZone"/>, to the minute.</summary>
    public TimeOnly At { get; set; }

    /// <summary>The zone's name, as the host knows it: <c>Europe/Berlin</c>.</summary>
    [MaxLength(MaxTimeZoneLength)]
    public required string TimeZone { get; set; }

    /// <summary>Who the report is written for: <c>client</c> or <c>team</c>.</summary>
    [MaxLength(MaxWrittenForLength)]
    public required string WrittenFor { get; set; }

    /// <summary>Whether each post sends the report as a PDF under its message.</summary>
    public bool AttachPdf { get; set; }

    /// <summary>The name of the person who last saved it, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string SetBy { get; set; }

    public DateTimeOffset SetAt { get; set; }

    /// <summary>The instant the next report posts, in UTC. Worked out afresh each time the schedule is saved.</summary>
    public DateTimeOffset NextPostAt { get; set; }
}

/// <summary>
/// When a room's flow report posts. At most one per room, enforced by the schema; removing the room removes
/// it, in the database. Names no project, so it carries no query filter, as the report schedule carries none.
/// </summary>
/// <remarks>
/// The zone is stored by name, because an offset is wrong the day the clocks change. The posts fall every
/// <see cref="EveryHours"/> from <see cref="StartsAt"/>, and the one at <see cref="StartsAt"/> is the daily one.
/// </remarks>
[Table("ChatRoomFlowSchedules")]
public class EfHatchChatRoomFlowSchedule
{
    /// <summary>Both the primary key and the foreign key - one schedule per room, enforced by the schema.</summary>
    [Key]
    public int RoomId { get; set; }

    public EfHatchChatRoom? Room { get; set; }

    /// <summary>Hours between posts: 1, 2, 3, 4, 6, 8, 12 or 24 (a check constraint).</summary>
    public int EveryHours { get; set; }

    /// <summary>The time of day of the daily post, on the clock in <see cref="TimeZone"/>, to the minute.</summary>
    public TimeOnly StartsAt { get; set; }

    /// <summary>The zone's name, as the host knows it: <c>Europe/Berlin</c>.</summary>
    [MaxLength(EfHatchChatRoomReportSchedule.MaxTimeZoneLength)]
    public required string TimeZone { get; set; }

    /// <summary>The name of the person who last saved it, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string SetBy { get; set; }

    public DateTimeOffset SetAt { get; set; }

    /// <summary>The instant the next flow report posts, in UTC. Worked out afresh each time the schedule is saved.</summary>
    public DateTimeOffset NextPostAt { get; set; }
}

/// <summary>
/// One scheduled progress report, remembered: the room it went to, its message's subject, and the period it
/// covered. The message row says whether the post was sent but not the period, so the next post reads
/// both. Removing the room removes the row, in the database. Names no project, so it carries no query filter.
/// </summary>
/// <remarks>
/// The room's last post is the latest row whose message was sent. A post that was dropped, or is still
/// waiting, is not the last: the next one covers from the one before it.
/// </remarks>
[Table("ChatRoomReportPosts")]
[Index(nameof(RoomId), nameof(CoversTo))]
public class EfHatchChatRoomReportPost
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int RoomId { get; set; }
    public EfHatchChatRoom? Room { get; set; }

    /// <summary>The subject of the <c>report</c> message the post queued, unique to the room and the slot.</summary>
    [MaxLength(EfHatchChatSubject.MaxSubjectLength)]
    public required string Subject { get; set; }

    /// <summary>The first instant the post covered, in UTC.</summary>
    public DateTimeOffset CoversFrom { get; set; }

    /// <summary>The instant the post was composed, in UTC. Where the next one picks up.</summary>
    public DateTimeOffset CoversTo { get; set; }
}

/// <summary>
/// When a room's readiness posts. At most one per room, enforced by the schema; removing the room removes it,
/// in the database. Names no project, so it carries no query filter, as the progress report schedule carries none.
/// </summary>
/// <remarks>
/// The zone is stored by name, because an offset is wrong the day the clocks change. The areas a post leaves
/// out are <see cref="EfHatchChatRoomReadinessArea"/> rows. Nothing here holds a channel id or a token.
/// </remarks>
[Table("ChatRoomReadinessSchedules")]
public class EfHatchChatRoomReadinessSchedule
{
    /// <summary>Both the primary key and the foreign key - one schedule per room, enforced by the schema.</summary>
    [Key]
    public int RoomId { get; set; }

    public EfHatchChatRoom? Room { get; set; }

    /// <summary>Weeks between posts: 1, 2 or 4 (a check constraint).</summary>
    public int Every { get; set; }

    public DayOfWeek Weekday { get; set; }

    /// <summary>The time of day on the clock in <see cref="TimeZone"/>, to the minute.</summary>
    public TimeOnly At { get; set; }

    /// <summary>The zone's name, as the host knows it: <c>Europe/Berlin</c>.</summary>
    [MaxLength(EfHatchChatRoomReportSchedule.MaxTimeZoneLength)]
    public required string TimeZone { get; set; }

    /// <summary>Who the post is written for: <c>client</c> or <c>team</c>.</summary>
    [MaxLength(EfHatchChatRoomReportSchedule.MaxWrittenForLength)]
    public required string WrittenFor { get; set; }

    /// <summary>Whether each post sends its project's readiness as a PDF under its message.</summary>
    public bool AttachPdf { get; set; }

    /// <summary>The name of the person who last saved it, kept as text so it still reads after the person is gone.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string SetBy { get; set; }

    public DateTimeOffset SetAt { get; set; }

    /// <summary>The instant the next post goes, in UTC. Worked out afresh each time the schedule is saved.</summary>
    public DateTimeOffset NextPostAt { get; set; }
}

/// <summary>
/// An area a room's readiness schedule leaves out: one row per room and area. Removing the room or the area
/// removes the row, in the database, and an area added later is in the next post. Carries the area's query
/// filter, so a caller reads, and replaces, only the areas of projects they may see.
/// </summary>
[Table("ChatRoomReadinessAreas")]
public class EfHatchChatRoomReadinessArea
{
    public int RoomId { get; set; }
    public EfHatchChatRoom? Room { get; set; }

    public long AreaId { get; set; }
    public EfHatchArea? Area { get; set; }
}

/// <summary>
/// One project's readiness message in a scheduled post, remembered: the room it went to, the project, the
/// message's subject, the instant it read what moved from, and the instant it was composed. A post is a
/// slot, the rows of a room that share one <see cref="ComposedAt"/>. Removing the room removes the row, in
/// the database. Holds ids and instants only, so it carries no query filter: a slot is a fact about the room.
/// </summary>
/// <remarks>
/// The room's last post is the latest slot whose every message was sent. A slot with a message dropped, or
/// still waiting, is not the last: the next one reads from the one before it.
/// </remarks>
[Table("ChatRoomReadinessPosts")]
[Index(nameof(RoomId), nameof(ComposedAt))]
public class EfHatchChatRoomReadinessPost
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int RoomId { get; set; }
    public EfHatchChatRoom? Room { get; set; }

    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    /// <summary>The subject of the <c>readiness</c> message the post queued, unique to the room, the project and the slot.</summary>
    [MaxLength(EfHatchChatSubject.MaxSubjectLength)]
    public required string Subject { get; set; }

    /// <summary>The instant the post read what moved from, in UTC.</summary>
    public DateTimeOffset ReadSince { get; set; }

    /// <summary>The instant the post was composed, in UTC. Where the next one picks up.</summary>
    public DateTimeOffset ComposedAt { get; set; }
}

/// <summary>
/// One project a room is scoped to, when <see cref="EfHatchChatRoom.AllProjects"/>
/// is false. The pair <c>(WorkspaceId, ProjectId)</c> is a foreign key into
/// <see cref="EfHatchChatWorkspaceProject"/>'s own pair, cascading: unbinding a
/// project from the workspace takes it out of every room that had chosen it, so
/// a race cannot leave a chosen project that is not bound.
/// </summary>
[Table("ChatRoomProjects")]
[Index(nameof(RoomId), nameof(ProjectId), IsUnique = true)]
public class EfHatchChatRoomProject
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int RoomId { get; set; }
    public EfHatchChatRoom? Room { get; set; }

    /// <summary>Set by the controller from the room, never from the request body.</summary>
    public int WorkspaceId { get; set; }

    public int ProjectId { get; set; }
}

/// <summary>
/// A thing Hatch has announced, whether or not any room heard it. The queue
/// method reads it to tell a first call from a change: without it, a room added
/// after a first call that found no room would be sent the later edit as a
/// fresh post, which a change must never be.
/// </summary>
[Table("ChatSubjects")]
[Index(nameof(Kind), nameof(Subject), IsUnique = true)]
public class EfHatchChatSubject
{
    public const int MaxKindLength = 24;
    public const int MaxSubjectLength = 64;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The message kind, lower case: <c>changelog</c>, <c>question</c>, <c>problem</c>, <c>direct</c>, <c>report</c> or <c>blocker</c>.</summary>
    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The caller's stable id for the thing: <c>issue:12</c>, <c>comment:7</c>, <c>finding:3</c>.</summary>
    [MaxLength(MaxSubjectLength)]
    public required string Subject { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A direct message the board did not send because its person was away: one row for each person and
/// subject, written by <see cref="ChatOutbox.HoldAsync"/>.
/// </summary>
/// <remarks>
/// <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason <see cref="EfHatchPersonAway.PersonId"/>
/// is one. The row names no project, so it has no query filter: a reader that shows what the subject names
/// decides there whether the person may see it.
/// </remarks>
[Table("ChatHeldMessages")]
[Index(nameof(PersonId), nameof(Subject), IsUnique = true)]
public class EfHatchChatHeldMessage
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>The subject the message would have been remembered under - see <see cref="EfHatchChatSubject.Subject"/>.</summary>
    [MaxLength(EfHatchChatSubject.MaxSubjectLength)]
    public required string Subject { get; set; }

    public DateTimeOffset HeldAt { get; set; }
}

/// <summary>
/// The last ticket a member filed by mentioning the app in one thread, kept so that a reply they
/// post just after can be appended to its description (<see cref="ChatMentionFiler"/>). Ids
/// alone: no message's text is stored here.
/// </summary>
[Table("ChatFiledThreads")]
[Index(nameof(WorkspaceId), nameof(ChannelId), nameof(ThreadId), nameof(MemberId), IsUnique = true)]
public class EfHatchChatFiledThread
{
    /// <summary>The longest of the chat service's ids kept here.</summary>
    public const int MaxExternalIdLength = 64;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int WorkspaceId { get; set; }

    public EfHatchChatWorkspace? Workspace { get; set; }

    [MaxLength(MaxExternalIdLength)]
    public required string ChannelId { get; set; }

    [MaxLength(MaxExternalIdLength)]
    public required string ThreadId { get; set; }

    [MaxLength(MaxExternalIdLength)]
    public required string MemberId { get; set; }

    /// <summary>The last message taken from the thread: the mention, then each reply appended.</summary>
    [MaxLength(MaxExternalIdLength)]
    public required string LastMessageId { get; set; }

    public long IssueId { get; set; }

    public EfHatchIssue? Issue { get; set; }

    /// <summary>The column the ticket was filed in. A ticket that has left it takes no more replies.</summary>
    public int StatusId { get; set; }

    public DateTimeOffset FiledAt { get; set; }
}

/// <summary>
/// One reply the app made to a ticket filed from chat, or to a mention it could not file without asking
/// which project. Kept so a press on a button of that reply finds its ticket by the reply's own message
/// id, and so a press cannot name another ticket. A ticket filed twice from one thread has two rows,
/// where <see cref="EfHatchChatFiledThread"/> has one.
/// </summary>
/// <remarks>
/// A row waiting on a project has no <see cref="IssueId"/> and holds the mention that asked, until a
/// press files it or <see cref="ChatMentionFiler.AskLifetime"/> passes. That is the one place a
/// message's words are kept here; filing clears them.
/// </remarks>
[Table("ChatFilingReplies")]
[Index(nameof(WorkspaceId), nameof(ChannelId), nameof(MessageId), IsUnique = true)]
public class EfHatchChatFilingReply
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int WorkspaceId { get; set; }

    public EfHatchChatWorkspace? Workspace { get; set; }

    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string ChannelId { get; set; }

    /// <summary>The reply's own id in the service: its timestamp in Slack.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string MessageId { get; set; }

    /// <summary>The ticket the reply is about, or null while the reply is asking which project.</summary>
    public long? IssueId { get; set; }

    public EfHatchIssue? Issue { get; set; }

    /// <summary>The mention that asked, as JSON, while <see cref="IssueId"/> is null; null once filed.</summary>
    public string? Mention { get; set; }

    /// <summary>The column the ticket was filed in. A ticket that has left it is corrected in Hatch.</summary>
    public int StatusId { get; set; }

    /// <summary>Whether the title was a guess: the reply says it will be tidied.</summary>
    public bool TitleIsGuess { get; set; }

    /// <summary>Whether the thread the mention was in could not be read: the reply says so.</summary>
    public bool ThreadUnread { get; set; }

    /// <summary>
    /// What the reply last showed (<see cref="Services.Chat.ChatFiledReply.Signature"/>), which
    /// <see cref="ChatFiledReplySyncJob"/> compares with the ticket. Null until it is first known.
    /// </summary>
    public string? Shown { get; set; }

    /// <summary>The id of the message the ticket was filed from, which carries the type's emoji. Null where it was not kept: an older ticket, or a command's.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? FiledMessageId { get; set; }

    /// <summary>The type whose emoji the app last tried to put on <see cref="FiledMessageId"/>, whether the service took it or not.</summary>
    [MaxLength(EfHatchIssue.MaxTypeLength)]
    public string? ReactedType { get; set; }

    /// <summary>The exact emoji name the app last tried, since a fallback or a later change of pattern means the type alone does not say. Null where none went on.</summary>
    [MaxLength(128)]
    public string? ReactedName { get; set; }

    /// <summary>
    /// Who ran the command whose private answer this is, by the service's own id: only they may press its
    /// buttons. Null for a reply in a thread.
    /// </summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? MemberId { get; set; }

    /// <summary>
    /// When the reply was made. For a command's private answer, when it was sent: an ask that is answered
    /// takes the time of the answer, and its buttons stop working <see cref="ChatMentionFiler.AskLifetime"/> after it.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A chat thread that carries on a conversation: what <see cref="ChatConversationRelayJob"/> posts the
/// conversation's answers into. Ids alone, bar the words a question asking which runner holds until it
/// is answered.
/// </summary>
[Table("ChatConversations")]
[Index(nameof(WorkspaceId), nameof(ChannelId), nameof(ThreadId), IsUnique = true)]
public class EfHatchChatConversation
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int WorkspaceId { get; set; }

    public EfHatchChatWorkspace? Workspace { get; set; }

    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string ChannelId { get; set; }

    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string ThreadId { get; set; }

    /// <summary>The member who started it, by the service's own id.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string MemberId { get; set; }

    /// <summary>
    /// The conversation the thread carries on. Null while the row is only a claim on the thread: a start
    /// in flight, or a question asking which runner (<see cref="PendingSince"/> is set then).
    /// </summary>
    public Guid? ConversationId { get; set; }

    public EfHatchConversation? Conversation { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>What the question asking which runner will send once one is chosen. Null where nothing is pending.</summary>
    [MaxLength(MaxPendingTextLength)]
    public string? PendingText { get; set; }

    /// <summary>When the question asking which runner was posted, or null where none is waiting.</summary>
    public DateTimeOffset? PendingSince { get; set; }

    public const int MaxPendingTextLength = 4000;
}

/// <summary>
/// A run in a direct message thread: a person said how long they have, and Hatch gives out what waits on
/// them one item at a time until the time is up. Ids and counts alone - no message's text. One row for each
/// thread, so a message the service sends twice starts one run.
/// </summary>
[Table("ChatWaitingRuns")]
[Index(nameof(WorkspaceId), nameof(ChannelId), nameof(ThreadId), IsUnique = true)]
[Index(nameof(LinkId), nameof(EndedAt))]
public class EfHatchChatWaitingRun
{
    /// <summary>A run that ended because the time given was used.</summary>
    public const string TimeUp = "time-up";

    /// <summary>A run that ended because nothing left fits the time that remains, or can be finished from here.</summary>
    public const string NothingFits = "nothing-fits";

    /// <summary>A run that ended because nothing waits on the person.</summary>
    public const string Empty = "empty";

    /// <summary>A run that ended because the person said stop.</summary>
    public const string Stopped = "stopped";

    /// <summary>A run that ended because the person started another.</summary>
    public const string Replaced = "replaced";

    /// <summary>A run that ended because the workspace has no app-level token, so a button could not be pressed.</summary>
    public const string NoButtons = "no-buttons";

    /// <summary>A run that ended because its message could not be posted.</summary>
    public const string NotPosted = "not-posted";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int WorkspaceId { get; set; }
    public EfHatchChatWorkspace? Workspace { get; set; }

    /// <summary>The confirmed link the run was started from, and whose person every press acts as.</summary>
    public int LinkId { get; set; }
    public EfHatchChatLink? Link { get; set; }

    /// <summary>The person the link is for at the start. A bare id, as the link's own is.</summary>
    public Guid PersonId { get; set; }

    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string ChannelId { get; set; }

    /// <summary>The thread the run lives in: the message that said how long.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public required string ThreadId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>
    /// When the time given is up. Judged when an item would be given out, never by a sweep. It moves later by the time
    /// a person waited on their runner after asking about an item, added when the conversation is let go.
    /// </summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary>When the run ended, or null while it is open.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>One of the constants above, once it has ended.</summary>
    [MaxLength(16)]
    public string? EndedBecause { get; set; }

    /// <summary>How many items were finished.</summary>
    public int DoneCount { get; set; }

    /// <summary>How many tickets the finished items freed, by what each said when it was given out.</summary>
    public int FreedCount { get; set; }

    public List<EfHatchChatWaitingRunItem> Items { get; set; } = [];
}

/// <summary>
/// One message of a run: what was given out, which message carries its buttons, and how it ended. The row is
/// the proof a button is Hatch's, and its id is in every button's action id.
/// </summary>
[Table("ChatWaitingRunItems")]
[Index(nameof(RunId))]
public class EfHatchChatWaitingRunItem
{
    public const string Sent = "sent";
    public const string Done = "done";
    public const string Passed = "passed";
    public const string Cleared = "cleared";

    /// <summary>How long the buttons of an item work, from <see cref="SentAt"/>.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromDays(1);

    public const int MaxKindLength = 32;
    public const int MaxIssueKeyLength = 32;
    public const int MaxBasisLength = 64;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long RunId { get; set; }
    public EfHatchChatWaitingRun? Run { get; set; }

    /// <summary>One of <c>WaitingKinds.All</c>.</summary>
    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The ticket it is about, or null where it is about something that is no ticket's.</summary>
    [MaxLength(MaxIssueKeyLength)]
    public string? IssueKey { get; set; }

    /// <summary>About how long it takes a person, as the list said when it was given out.</summary>
    public int Minutes { get; set; }

    /// <summary>How many tickets it freed, as the list said when it was given out.</summary>
    public int Frees { get; set; }

    /// <summary>The service's id for the message that carries it. Null until the post is made.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? MessageId { get; set; }

    /// <summary>One of <see cref="Sent"/>, <see cref="Done"/>, <see cref="Passed"/> and <see cref="Cleared"/>.</summary>
    [MaxLength(8)]
    public required string State { get; set; }

    /// <summary>What the item was about when it was given out - a question's id - so the next one of its ticket is another.</summary>
    [MaxLength(MaxBasisLength)]
    public string? Basis { get; set; }

    public DateTimeOffset SentAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>When its buttons stop working.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// The words of the person's last reply in the run's thread, offered to be sent as their answer or comment, whole.
    /// Null until a reply is offered, and null again once it is sent: that is how the button works once.
    /// </summary>
    [MaxLength(EfHatchComment.MaxBodyLength)]
    public string? OfferText { get; set; }

    /// <summary>The service's id for the message that offers <see cref="OfferText"/>; the button on it carries this item's id.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? OfferMessageId { get; set; }

    /// <summary>The words of the item's message as it was sent, kept so a person can ask about it later. Null for an item sent before this was kept.</summary>
    [MaxLength(MaxToldLength)]
    public string? Told { get; set; }

    /// <summary>The most of an item's words kept: <c>ChatConversationRouter.Told</c> caps at 2000 and adds an ellipsis.</summary>
    public const int MaxToldLength = 2048;

    /// <summary>The service's id for the last reply that was taken, so the same reply sent twice is offered once.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? ReplyMessageId { get; set; }
}

/// <summary>
/// One turn's answer in a chat thread: the messages that carry it and what they last showed. No
/// message's text is stored here.
/// </summary>
/// <remarks>
/// A turn sent from the chat thread gets its row before the turn exists, with <see cref="SourceMessageId"/>
/// set and <see cref="TurnId"/> null; <see cref="ChatConversationRelayJob"/> gives it the turn. A turn with
/// no such row waiting was sent on the Hatch page.
/// </remarks>
[Table("ChatConversationAnswers")]
[Index(nameof(TurnId), IsUnique = true)]
public class EfHatchChatConversationAnswer
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long ChatConversationId { get; set; }

    public EfHatchChatConversation? ChatConversation { get; set; }

    /// <summary>The turn answered; null until the job has bound a row made for a chat message.</summary>
    public Guid? TurnId { get; set; }

    /// <summary>The chat message the turn was sent from, or null for one sent on the Hatch page.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? SourceMessageId { get; set; }

    /// <summary>The ids of the thread messages that carry the answer, in order, as a JSON list.</summary>
    public string MessageIds { get; set; } = "[]";

    /// <summary>The newest of the turn's lines that what is shown takes in.</summary>
    public long CursorEventId { get; set; }

    /// <summary>A hash of what each of <see cref="MessageIds"/> last showed. Null until something is posted.</summary>
    public string? Shown { get; set; }

    /// <summary>When a message was last posted or edited.</summary>
    public DateTimeOffset? EditedAt { get; set; }

    /// <summary>Nothing more will be said: the turn ended and the last edit went, or the thread was refused.</summary>
    public bool Closed { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The one message in a chat thread that offers a takeover of the conversation's runner, then says
/// where the takeover stands (HA-3608). Made when the agent's offer line first shows, or when a takeover
/// opens with no message to follow it; the relay edits it as the takeover moves, whoever moved it.
/// </summary>
/// <remarks>No words are stored: what it says is built from the takeover each time, and
/// <see cref="Shown"/> is only a hash of what was last sent.</remarks>
[Table("ChatTakeoverMessages")]
public class EfHatchChatTakeoverMessage
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long ChatConversationId { get; set; }

    public EfHatchChatConversation? ChatConversation { get; set; }

    /// <summary>The offer line this answers; null where the takeover was started on the page with no offer standing.</summary>
    public long? OfferEventId { get; set; }

    /// <summary>The takeover this message follows, bound once one exists. No foreign key: a takeover is a runner's, and this row only reads it.</summary>
    public Guid? TakeoverId { get; set; }

    /// <summary>The thread message, once it is posted.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? MessageId { get; set; }

    /// <summary>A hash of what the message last showed.</summary>
    [MaxLength(64)]
    public string? Shown { get; set; }

    /// <summary>When the message was last posted or edited.</summary>
    public DateTimeOffset? EditedAt { get; set; }

    /// <summary>Nothing more will be said: the takeover ended and the last edit went, or the offer was put off.</summary>
    public bool Closed { get; set; }

    /// <summary>"Not now" was pressed on the offer.</summary>
    public bool Dismissed { get; set; }

    /// <summary>The chat member who last pressed a button on it, by the service's own id.</summary>
    [MaxLength(EfHatchChatFiledThread.MaxExternalIdLength)]
    public string? PressedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A channel somebody removed the app from, so <see cref="ChatChannelJoiner"/> does not join it
/// again. The row goes when somebody invites the app back. Ids alone.
/// </summary>
[Table("ChatLeftChannels")]
[Index(nameof(WorkspaceId), nameof(ChannelId), IsUnique = true)]
public class EfHatchChatLeftChannel
{
    /// <summary>The longest of the chat service's channel ids kept here.</summary>
    public const int MaxChannelIdLength = 64;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public int WorkspaceId { get; set; }

    public EfHatchChatWorkspace? Workspace { get; set; }

    [MaxLength(MaxChannelIdLength)]
    public required string ChannelId { get; set; }

    public DateTimeOffset RemovedAt { get; set; }
}

/// <summary>
/// One message queued for one room or for one person's direct message
/// conversation, written in the same save as the change that caused it, so the
/// row lands or fails with that write. A later change to the same thing edits
/// this row instead of adding another.
/// </summary>
/// <remarks>
/// <para>Waiting is <see cref="DroppedAt"/> null and <see cref="SentRevision"/>
/// below <see cref="Revision"/>. Sent is the two equal. Dropped is
/// <see cref="DroppedAt"/> set.</para>
///
/// <para>The two sides write disjoint columns, so neither needs a concurrency
/// token and a board write never fails on a send. A caller writes
/// <see cref="Content"/>, <see cref="Revision"/> and <see cref="PendingSince"/>,
/// and resets the send's columns; the sender writes <see cref="ExternalId"/>,
/// <see cref="SentRevision"/>, <see cref="Attempts"/>, <see cref="NextAttemptAt"/>,
/// <see cref="LastRefusal"/> and <see cref="DroppedAt"/>.</para>
///
/// <para>A row has exactly one destination: a <see cref="RoomId"/> or a
/// <see cref="LinkId"/>, never both and never neither (a check constraint). A
/// direct message names no project, and goes with its link.</para>
///
/// <para>The pair <c>(WorkspaceId, ProjectId)</c> is a composite foreign key into
/// <see cref="EfHatchChatWorkspaceProject"/>'s own pair, cascading: unbinding the
/// project removes what is waiting about it in that workspace. A null
/// <see cref="ProjectId"/> skips the key, so a project-less message survives.</para>
/// </remarks>
[Table("ChatMessages")]
[Index(nameof(RoomId), nameof(Kind), nameof(Subject), IsUnique = true)]
[Index(nameof(LinkId), nameof(Kind), nameof(Subject), IsUnique = true)]
public class EfHatchChatMessage
{
    public const int MaxKindLength = EfHatchChatSubject.MaxKindLength;
    public const int MaxSubjectLength = EfHatchChatSubject.MaxSubjectLength;
    public const int MaxExternalIdLength = 64;
    public const int MaxRefusalLength = 500;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The room the message is for, or null for a direct message.</summary>
    public int? RoomId { get; set; }
    public EfHatchChatRoom? Room { get; set; }

    /// <summary>The link whose person the message is for, or null for a room message.</summary>
    public int? LinkId { get; set; }
    public EfHatchChatLink? Link { get; set; }

    /// <summary>Copied from the room or the link by the queue method, never set by a caller.</summary>
    public int WorkspaceId { get; set; }

    /// <summary>The project the message is about, or null for a problem that belongs to none.</summary>
    public int? ProjectId { get; set; }

    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    [MaxLength(MaxSubjectLength)]
    public required string Subject { get; set; }

    /// <summary>A <c>ChatMessageContent</c> as JSON.</summary>
    public required string Content { get; set; }

    /// <summary>Starts at 1; each change to <see cref="Content"/> adds one.</summary>
    public int Revision { get; set; } = 1;

    /// <summary>The revision last delivered, 0 for none.</summary>
    public int SentRevision { get; set; }

    /// <summary>The chat service's id for the delivered message, so an edit can find it.</summary>
    [MaxLength(MaxExternalIdLength)]
    public string? ExternalId { get; set; }

    public DateTimeOffset QueuedAt { get; set; }

    /// <summary>When the revision now waiting was queued. A change to a message still waiting keeps it.</summary>
    public DateTimeOffset PendingSince { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }
    public int Attempts { get; set; }

    /// <summary>Set when the sender gave up on the message. A dropped row is left alone.</summary>
    public DateTimeOffset? DroppedAt { get; set; }

    [MaxLength(MaxRefusalLength)]
    public string? LastRefusal { get; set; }

    /// <summary>
    /// The message this one is a reply to, on the same link, or null for a top-level message. It is posted in the
    /// parent's thread, and waits until the parent has been sent. Set on the first queueing only; it goes null if
    /// the parent's row is deleted.
    /// </summary>
    public long? ParentId { get; set; }
}

/// <summary>
/// The file that goes under one queued message: the progress report as a PDF,
/// or one project's readiness as one.
/// Made once, when the message is queued, so a retry sends the same bytes. A row
/// of its own, so the message table and the reads of it carry no bytes.
/// </summary>
/// <remarks>
/// <para>The sender posts it to the message's own room, and only after the
/// message: <see cref="PendingSince"/> is null until the message has been sent.
/// A file that was sent has no row. A dropped one keeps its row and loses its
/// bytes, so it is still counted. A file that could not be made is a row with no
/// bytes and the sentence saying why.</para>
///
/// <para>It goes with its message. It names no project, so it has no query
/// filter, though a readiness post's message names one: only the sender and the
/// counts for a workspace read it.</para>
/// </remarks>
[Table("ChatMessageFiles")]
public class EfHatchChatMessageFile
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long MessageId { get; set; }

    public EfHatchChatMessage? Message { get; set; }

    /// <summary>The message's own workspace, so the files are counted by it.</summary>
    public int WorkspaceId { get; set; }

    /// <summary>The name the file is posted under, or null where none was made.</summary>
    public string? FileName { get; set; }

    /// <summary>The file itself, or null where none was made or it was dropped.</summary>
    public byte[]? Bytes { get; set; }

    /// <summary>When the message was sent, so the file's day began. Null while it waits.</summary>
    public DateTimeOffset? PendingSince { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }
    public int Attempts { get; set; }

    /// <summary>Set when the sender gave up on the file. A dropped row is left alone.</summary>
    public DateTimeOffset? DroppedAt { get; set; }

    /// <summary>What was last said against the file: why it was not made, or why it was refused.</summary>
    [MaxLength(EfHatchChatMessage.MaxRefusalLength)]
    public string? LastRefusal { get; set; }
}

/// <summary>
/// A problem that belongs to no project - the goose has stopped, the backups need
/// a person - and the one chat message that says so. Nothing else stores these:
/// the attention read judges them afresh on every call, and the chat sender needs
/// to know which it has already announced.
/// </summary>
/// <remarks>
/// <para>One open row per <see cref="Kind"/>, enforced by a unique index on the
/// rows with no <see cref="EndedAt"/>, so two instances cannot both announce the
/// same stoppage. The row and its message are saved together: <see cref="Subject"/>
/// is made in code, not read back from a save.</para>
///
/// <para>It names no project, so it has no query filter. Nothing is pruned.</para>
/// </remarks>
[Table("ChatProblems")]
public class EfHatchChatProblem
{
    public const int MaxKindLength = 24;
    public const int MaxSentenceLength = 500;

    /// <summary>The kind for the goose having stopped.</summary>
    public const string GooseKind = "goose";

    /// <summary>The kind for the backups needing a person.</summary>
    public const string BackupsKind = "backups";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary><see cref="GooseKind"/> or <see cref="BackupsKind"/>.</summary>
    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The chat subject of the message that announced it: a name for this occurrence, not for the kind.</summary>
    [MaxLength(EfHatchChatSubject.MaxSubjectLength)]
    public required string Subject { get; set; }

    /// <summary>When the problem began: the last sweep for the goose, when it was first seen for the backups.</summary>
    public DateTimeOffset BeganAt { get; set; }

    /// <summary>What was said of it, as last announced. A backup problem whose sentence changes is edited.</summary>
    [MaxLength(MaxSentenceLength)]
    public required string Sentence { get; set; }

    /// <summary>When it ended, or null while it stands.</summary>
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>
/// One person's Slack member in one workspace: who Hatch may send a direct
/// message to on their behalf. Waiting until the person opens the link in the
/// confirmation message, then confirmed. Nothing but that one message is sent
/// to a waiting link.
/// </summary>
/// <remarks>
/// <para>Belongs to a workspace and cascades off it, as <see cref="EfHatchChatRoom"/>
/// does. <see cref="PersonId"/> is a bare <see cref="Guid"/>, for the reason
/// <see cref="EfHatchPersonHome.PersonId"/> is one. It names no project, so it has
/// no query filter.</para>
///
/// <para>At most one link per person per workspace, and at most one
/// <em>confirmed</em> link per member: two people may each wait on one member,
/// and the first to confirm holds it. The secret is stored only as its hash and
/// is cleared on confirm, so a used secret finds no row.</para>
/// </remarks>
[Table("ChatLinks")]
[Index(nameof(WorkspaceId), nameof(PersonId), IsUnique = true)]
[Index(nameof(SecretHash), IsUnique = true)]
public class EfHatchChatLink
{
    public const int MaxMemberIdLength = 64;
    public const int MaxMemberNameLength = 200;
    public const int MaxConversationIdLength = 64;
    public const int MaxRefusalLength = EfHatchChatMessage.MaxRefusalLength;

    /// <summary>How long a confirmation link works, from <see cref="CreatedAt"/>.</summary>
    public static readonly TimeSpan SecretLife = TimeSpan.FromHours(24);

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public EfHatchChatWorkspace? Workspace { get; set; }

    /// <summary>The person the link is for. A bare id, not a foreign key.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The key of the runner that answers this person's conversations here, or null to ask each time. A bare id, as <see cref="PersonId"/> is.</summary>
    public Guid? AssistantRunnerKeyId { get; set; }

    /// <summary>The service's own id for the member - a Slack user id.</summary>
    [MaxLength(MaxMemberIdLength)]
    public required string MemberId { get; set; }

    /// <summary>The member's name as last seen. Display only: nothing is looked up by it.</summary>
    [MaxLength(MaxMemberNameLength)]
    public required string MemberName { get; set; }

    /// <summary>The service's id for the direct message conversation with the member.</summary>
    [MaxLength(MaxConversationIdLength)]
    public required string ConversationId { get; set; }

    /// <summary>When the confirmation message was sent: the start of the secret's day.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the person opened the link, or null while it waits.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>The SHA-256 of the secret in the confirmation link. Null once confirmed, so a used secret finds no row.</summary>
    [MaxLength(global::Hatch.Api.Ef.AuthHash.Length)]
    public byte[]? SecretHash { get; set; }

    /// <summary>When the secret stops working. Null once confirmed.</summary>
    public DateTimeOffset? SecretExpiresAt { get; set; }

    /// <summary>Whether a failing runner is told to this person here. Read once, when a failure opens.</summary>
    public bool RunnerFailures { get; set; } = true;

    /// <summary>
    /// Whether a stuck ticket may be told to this person in a direct message. Off, the link counts as nowhere to take one
    /// and the project's blockers channel is told instead, with the person still tagged there. Read when a ticket is about to be told.
    /// </summary>
    public bool StuckTickets { get; set; } = true;

    /// <summary>What the chat service last said when it refused a direct message to this member. Cleared on a send.</summary>
    [MaxLength(MaxRefusalLength)]
    public string? LastRefusal { get; set; }

    /// <summary>When <see cref="LastRefusal"/> was written.</summary>
    public DateTimeOffset? LastRefusalAt { get; set; }
}

/// <summary>
/// One confirmation message sent for a person. It counts the five an hour: the
/// link row cannot, since a replace rewrites it and an unlink deletes it. Per
/// person, because the message goes to whichever member they name. Rows over an
/// hour old are deleted on each write.
/// </summary>
[Table("ChatLinkSends")]
[Index(nameof(PersonId), nameof(SentAt))]
public class EfHatchChatLinkSend
{
    /// <summary>The most confirmation messages a person may send in <see cref="Window"/>.</summary>
    public const int Limit = 5;

    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>A bare id, as <see cref="EfHatchChatLink.PersonId"/> is.</summary>
    public Guid PersonId { get; set; }

    public DateTimeOffset SentAt { get; set; }
}

/// <summary>The links that stand: confirmed by the person, so a message may be sent to them.</summary>
public static class ChatLinkQueries
{
    /// <summary>
    /// A waiting link is left out: nothing but its own confirmation message is ever sent to it.
    /// This does not drop the links of people who are gone. To choose who is sent a
    /// message, read <see cref="ChatLinkRoster.ConfirmedAsync"/> instead.
    /// </summary>
    public static IQueryable<EfHatchChatLink> Confirmed(this IQueryable<EfHatchChatLink> links) =>
        links.Where(l => l.ConfirmedAt != null);
}

/// <summary>
/// One process start of this server: which build it runs, and whether it is
/// still serving. A row is written as the host starts, its last beat moves
/// every half minute, and a clean stop records the stop. A process that dies
/// leaves a row whose beat goes stale, which <see cref="ServingBuilds.Serving"/>
/// reads as no longer serving.
/// </summary>
/// <remarks>
/// It names no project, so it has no query filter. Rows older than thirty days
/// are pruned by <see cref="ServingBuildsPruneJob"/>.
/// </remarks>
[Table("ServingBuilds")]
public class EfHatchServingBuild
{
    public const int MaxHostLength = 255;
    public const int MaxRevisionLength = 40;

    /// <summary>Set in code at each start, so no database round trip is needed to name a row.</summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid Id { get; set; }

    /// <summary>The machine name the process ran on.</summary>
    [MaxLength(MaxHostLength)]
    public required string Host { get; set; }

    /// <summary>The commit this build was made from, or null for a build from source.</summary>
    [MaxLength(MaxRevisionLength)]
    public string? Revision { get; set; }

    /// <summary>The commit count at build time, or null for a build from source.</summary>
    public int? Sequence { get; set; }

    /// <summary>When the build's assembly was written, or null when that cannot be read.</summary>
    public DateTimeOffset? BuiltAt { get; set; }

    /// <summary>The newest migration this build knows, one entry per context, each <c>Context=MigrationId</c>.</summary>
    public string[] Migrations { get; set; } = [];

    /// <summary>The newest contract step (<see cref="EfHatchContractStep"/>) this build carries, or null for none.</summary>
    [MaxLength(EfHatchContractStep.MaxIdLength)]
    public string? ContractStep { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset LastBeatAt { get; set; }

    /// <summary>When the process stopped cleanly, or null while it runs or if it died.</summary>
    public DateTimeOffset? StoppedAt { get; set; }
}

/// <summary>
/// A destructive contract step (<see cref="Modules.IModuleContractStep"/>) that the
/// migrate step has applied: when, and which build applied it.
/// </summary>
/// <remarks>
/// It names no project, so it has no query filter. <see cref="Id"/> is the step's
/// own id and is never generated: the runner sets it from the registered step it
/// just applied, and an id already here is how a second run knows not to apply it
/// again.
/// </remarks>
[Table("ContractSteps")]
public class EfHatchContractStep
{
    public const int MaxIdLength = 100;
    public const int MaxRemovesLength = 500;
    public const int MaxRevisionLength = 40;

    /// <summary>The step's own id, <c>yyyyMMddHHmmss_Name</c>.</summary>
    [Key, MaxLength(MaxIdLength), DatabaseGenerated(DatabaseGeneratedOption.None)]
    public required string Id { get; set; }

    /// <summary>One sentence saying what it removed.</summary>
    [MaxLength(MaxRemovesLength)]
    public required string Removes { get; set; }

    public DateTimeOffset AppliedAt { get; set; }

    /// <summary>The commit the build that applied it was made from, or null for a build from source.</summary>
    [MaxLength(MaxRevisionLength)]
    public string? Revision { get; set; }
}

/// <summary>
/// The board's part: the one standing helper that looks at the board on a
/// clock and keeps a small notebook of what it is watching - see
/// <see cref="EfHatchPartThread"/>. One row per part, named; today only
/// <c>board</c>. No row reads as the defaults, off.
/// </summary>
/// <remarks>
/// Belongs to no project and has no foreign key into one, so it carries no
/// query filter. The routes that read it answer 404 to a caller whose scope is
/// not everything, which is what keeps a bounded caller out.
/// </remarks>
[Table("Parts")]
[Index(nameof(Name), IsUnique = true)]
public class EfHatchPart
{
    public const int MaxNameLength = 40;
    public const int MaxModelLength = 100;

    public const int DefaultGapMinutes = 15;
    public const int DefaultPassesPerDay = 48;
    public const int MinGapMinutes = 1;
    public const int MaxGapMinutes = 1440;
    public const int MinPassesPerDay = 1;
    public const int MaxPassesPerDay = 1000;

    /// <summary>The one part there is.</summary>
    public const string Board = "board";

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(MaxNameLength)]
    public required string Name { get; set; }

    /// <summary>The runner's key, by id. Null is off. No foreign key: keys live in the core schema, which a module does not point across.</summary>
    public Guid? ApiKeyId { get; set; }

    /// <summary>When the part was last switched on for its current runner: set when the runner changes from none or another to one, kept while the same runner is saved again, cleared when there is none. Null reads as no floor: a part already on before this column.</summary>
    public DateTimeOffset? OnSince { get; set; }

    /// <summary>The model for the cheap look at the board.</summary>
    [MaxLength(MaxModelLength)]
    public string? GlanceModel { get; set; }

    /// <summary>The model for the closer look.</summary>
    [MaxLength(MaxModelLength)]
    public string? LookModel { get; set; }

    /// <summary>The least time between two passes, in minutes.</summary>
    public int GapMinutes { get; set; } = DefaultGapMinutes;

    /// <summary>The most passes in a day.</summary>
    public int PassesPerDay { get; set; } = DefaultPassesPerDay;

    /// <summary>When a person asked for a look, or null. The next pass made takes the ask and clears it.</summary>
    public DateTimeOffset? AskedAt { get; set; }

    /// <summary>The person who asked.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? AskedBy { get; set; }

    /// <summary>When the part made its first pass. Kept here because old passes are cleared; null until there is one.</summary>
    public DateTimeOffset? FirstPassAt { get; set; }
}

/// <summary>
/// One project's finished week: what the tickets finished in it had waited on a
/// person, as the time split read said once the week was over. A week runs from
/// Monday 00:00 UTC to the next. A row is not worked out again unless
/// <see cref="Rule"/> is behind <see cref="TimeSplitWeeks.Rule"/>, so a settings
/// change does not rewrite the past.
/// </summary>
[Table("WaitWeeks")]
public class EfHatchWaitWeek
{
    public int ProjectId { get; set; }
    public EfHatchProject? Project { get; set; }

    public DateTimeOffset WeekStart { get; set; }

    /// <summary>The finished tickets the week counts.</summary>
    public int Tickets { get; set; }

    /// <summary>How many of them waited on a person at all.</summary>
    public int Waited { get; set; }

    /// <summary>The seconds they waited on a person, summed.</summary>
    public long PersonSeconds { get; set; }

    /// <summary>The seconds of their spans, summed: what the share is of.</summary>
    public long SpanSeconds { get; set; }

    /// <summary>The <see cref="TimeSplitWeeks.Rule"/> the figures were worked out by.</summary>
    public int Rule { get; set; }
}

/// <summary>
/// One thing the part is watching: a ticket or a free-standing thing, what it
/// is watching for, what it expects, and when to look again. Bounded: see
/// <see cref="PartNotebook"/>. A person can correct and delete one; the part
/// cannot undo that.
/// </summary>
/// <remarks>
/// Exactly one of <see cref="IssueId"/> and <see cref="Thing"/> is set. The
/// query filter reads a ticket's thread by the ticket's project, as a dream's
/// thread is, and lets a thread with no ticket through.
/// </remarks>
[Table("PartThreads")]
[Index(nameof(PartId), nameof(ClosedAt), nameof(LookAt))]
[Index(nameof(IssueId))]
public class EfHatchPartThread
{
    public const int MaxThingLength = 200;
    public const int MaxExpectsLength = 500;
    public const int MaxWatchingLength = 500;

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long PartId { get; set; }
    public EfHatchPart? Part { get; set; }

    /// <summary>The board ticket this is about, or null when it is a free-standing <see cref="Thing"/>.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    [MaxLength(MaxThingLength)]
    public string? Thing { get; set; }

    [MaxLength(MaxWatchingLength)]
    public required string Watching { get; set; }

    [MaxLength(MaxExpectsLength)]
    public required string Expects { get; set; }

    public DateTimeOffset LookAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The person who last changed what it says, or null while it is the part's own words.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? CorrectedBy { get; set; }
    public DateTimeOffset? CorrectedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>A soft delete: the row stays so the part is kept from opening the same thread again at once.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
    [MaxLength(Common.PersonName.MaxChars)]
    public string? DeletedBy { get; set; }
}

/// <summary>
/// One time the part was due to think: what woke it, the text a model is
/// given, what it answered and how it ended. <see cref="PartJob"/> makes one; a
/// runner takes it and ends it. A part has at most one open at a time.
/// </summary>
/// <remarks>
/// The texts are stored whole, as text rather than jsonb, so each reads back
/// exactly as it was given. No query filter, as <see cref="EfHatchPart"/> has
/// none: a pass holds what was seen in every project.
/// </remarks>
[Table("PartPasses")]
[Index(nameof(PartId), nameof(CreatedAt))]
public class EfHatchPartPass
{
    public const int MaxStageLength = 8;
    public const int MaxOutcomeLength = 8;

    public const string Glance = "glance";
    public const string Look = "look";

    public const string Done = "done";
    public const string Refused = "refused";
    public const string Failed = "failed";
    public const string Lost = "lost";

    /// <summary>How long after it was made a pass nobody finished is ended as <see cref="Lost"/>.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(15);

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long PartId { get; set; }
    public EfHatchPart? Part { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Why it was made, as a list of <c>{kind, sentence}</c> (<see cref="PartWake"/>).</summary>
    [Column(TypeName = "jsonb")]
    public string WokeBy { get; set; } = "[]";

    /// <summary><see cref="Glance"/>, then <see cref="Look"/> where the glance asked for a closer one.</summary>
    [MaxLength(MaxStageLength)]
    public string Stage { get; set; } = Glance;

    /// <summary>When a runner took the current stage.</summary>
    public DateTimeOffset? TakenAt { get; set; }

    /// <summary>When it ended, or null while it is open.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary><see cref="Done"/>, <see cref="Refused"/>, <see cref="Failed"/> or <see cref="Lost"/>; null while open.</summary>
    [MaxLength(MaxOutcomeLength)]
    public string? Outcome { get; set; }

    /// <summary>Why it did not end <see cref="Done"/>.</summary>
    public string? Why { get; set; }

    /// <summary>The glance's text without the notebook, kept apart so the longer look can draw the notebook again.</summary>
    public required string Head { get; set; }

    public required string GlanceText { get; set; }
    public string? GlanceAnswer { get; set; }
    [MaxLength(EfHatchPart.MaxModelLength)]
    public string? GlanceModel { get; set; }
    public long GlanceTokens { get; set; }
    public decimal GlanceCost { get; set; }

    public string? LookText { get; set; }
    public string? LookAnswer { get; set; }
    [MaxLength(EfHatchPart.MaxModelLength)]
    public string? LookModel { get; set; }
    public long LookTokens { get; set; }
    public decimal LookCost { get; set; }

    /// <summary>The open threads as the pass was given them.</summary>
    public required string NotebookBefore { get; set; }

    /// <summary>The open threads once its answer was applied.</summary>
    public string? NotebookAfter { get; set; }

    public string? Say { get; set; }
    public string? Proposals { get; set; }
    public string? Read { get; set; }

    /// <summary>The ids of the items on the waiting list when it was made, sorted.</summary>
    [Column(TypeName = "jsonb")]
    public string Seen { get; set; } = "[]";

    /// <summary>The largest issue event's id when it was made, or 0 where there was none.</summary>
    public long SeenEventId { get; set; }
}

/// <summary>
/// A run of looks at the board that made no pass, folded into one row. A new
/// row starts after a pass is made. See <see cref="PartJob"/>.
/// </summary>
[Table("PartLooks")]
[Index(nameof(PartId), nameof(LastAt))]
public class EfHatchPartLook
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public long PartId { get; set; }
    public EfHatchPart? Part { get; set; }

    public DateTimeOffset FirstAt { get; set; }
    public DateTimeOffset LastAt { get; set; }

    /// <summary>How many looks the row stands for.</summary>
    public int Looks { get; set; }
}

/// <summary>
/// How far the part may go on its own with one kind of action: <c>say</c>, <c>propose</c>,
/// <c>do-and-report</c> or <c>do</c>. Only an admin sets it. A kind with no row reads as
/// <c>propose</c>. See <see cref="PartActions"/>.
/// </summary>
[Table("PartLevels")]
[Index(nameof(Kind), IsUnique = true)]
public class EfHatchPartLevel
{
    public const int MaxKindLength = 40;
    public const int MaxLevelLength = 16;

    public const string Say = "say";
    public const string Propose = "propose";
    public const string DoAndReport = "do-and-report";
    public const string Do = "do";

    /// <summary>The levels, from the least the part does to the most.</summary>
    public static readonly IReadOnlyList<string> All = [Say, Propose, DoAndReport, Do];

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(MaxKindLength)]
    public required string Kind { get; set; }

    [MaxLength(MaxLevelLength)]
    public required string Level { get; set; }

    /// <summary>The admin's name when they set it, kept as written.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public required string SetBy { get; set; }

    /// <summary>The admin, by id, or null where the local person set it. No foreign key: people live in the core schema.</summary>
    public Guid? SetById { get; set; }

    public DateTimeOffset SetAt { get; set; }
}

/// <summary>
/// One thing a pass proposed that a person could do - or, at a level that lets it, did. It ends in
/// exactly one stored state, and a press is the one conditional <c>UPDATE</c> that leaves
/// <see cref="Open"/>. See <see cref="PartProposals"/>.
/// </summary>
/// <remarks>
/// Goes with its ticket, and reads by the ticket's project as a thread does. <see cref="PassId"/> is
/// not a foreign key: a pass is pruned with the passes' own age, and a proposal outlives it.
/// </remarks>
[Table("PartProposals")]
[Index(nameof(State), nameof(CreatedAt))]
[Index(nameof(IssueId), nameof(Kind))]
[Index(nameof(PassId))]
public class EfHatchPartProposal
{
    public const int MaxStateLength = 16;

    public const string Open = "open";
    public const string Pressed = "pressed";
    public const string Declined = "declined";
    public const string Expired = "expired";
    public const string Stale = "stale";
    public const string DoneAlone = "done-alone";
    public const string Undone = "undone";

    /// <summary>How long an open proposal waits for an answer.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(3);

    [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    /// <summary>The pass that proposed it.</summary>
    public long PassId { get; set; }

    [MaxLength(EfHatchPartLevel.MaxKindLength)]
    public required string Kind { get; set; }

    /// <summary>The ticket it is about, or null for a kind whose subject is a project, a runner or a finding: see <see cref="Subject"/>.</summary>
    public long? IssueId { get; set; }
    public EfHatchIssue? Issue { get; set; }

    /// <summary>What a proposal with no ticket is about, as the answer named it: <c>project:KEY</c>, <c>finding:ID</c> or <c>runner:NAME:SESSIONID</c>. Null where it has a ticket.</summary>
    public string? Subject { get; set; }

    /// <summary>The part's own words for why.</summary>
    public required string Reason { get; set; }

    /// <summary>The person it was meant for, or null where it is for anybody who may do it.</summary>
    public Guid? ForPersonId { get; set; }

    [MaxLength(MaxStateLength)]
    public string State { get; set; } = Open;

    /// <summary>The ticket's column when it was proposed. A press after the ticket moved does nothing.</summary>
    public long StatusIdAtProposal { get; set; }

    /// <summary>The kind's arguments as the pass gave them, a JSON object; empty where the kind takes none.</summary>
    [Column(TypeName = "jsonb")]
    public string Args { get; set; } = "{}";

    /// <summary>What the action needs to tell whether it still fits and to put it back, as JSON: for human work, the value the ticket held.</summary>
    [Column(TypeName = "jsonb")]
    public string Basis { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Who ended it: a person's name, or the part's own for an end it came to by itself.</summary>
    [MaxLength(Common.PersonName.MaxChars)]
    public string? EndedBy { get; set; }

    public string? EndedWhy { get; set; }

    /// <summary>The admin whose level let the part act alone, or the person who pressed, by id.</summary>
    public Guid? ActedForId { get; set; }

    /// <summary>The level the part acted at: null on a proposal, and on rows made before this was kept.</summary>
    [MaxLength(EfHatchPartLevel.MaxLevelLength)]
    public string? ActedAtLevel { get; set; }
}
