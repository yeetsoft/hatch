using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;

namespace Hatch.Api.Common;

// How long the host lets a stopping copy finish the requests it holds before
// it gives up on them. A constant rather than a setting: the operator's lever
// is the orchestrator's termination grace, which has to be longer than this
// (kubernetes.md and upgrading.md give the sums).
//
// Derived from the longest ordinary request. That is the manual backup, capped
// at BackupController.RunCap; a report print is bounded at
// ReportPrinter.DefaultPrintSeconds. The two do not stack - one request is one
// of them - so the longer sets the figure, plus the print bound as headroom for
// the response and for a second request that began just before stopping did.
//
// The chat listener (ChatListen.StopBudget, five seconds) and Quartz
// (WaitForJobsToComplete = false) stop inside this and do not lengthen it.
public static class ApiShutdown
{
    public static readonly TimeSpan Timeout =
        BackupController.RunCap + TimeSpan.FromSeconds(ReportPrinter.DefaultPrintSeconds);
}
