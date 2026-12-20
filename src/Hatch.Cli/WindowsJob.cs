using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Hatch.Cli;

/// <summary>
/// A Windows job object holding one unattended session, so that whatever the
/// session started and left running can be ended once the agent CLI is done.
/// No limit is set on it - in particular not kill-on-close, which would end the
/// session whenever the loop dies and change what an orphaned session is. Every
/// call fails closed: a job that cannot be made, or a process that cannot be
/// added, answers null or false and the session runs as it would without one.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsJob : IDisposable
{
    private nint _handle;

    private WindowsJob(nint handle) => _handle = handle;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObjectW(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(nint job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    /// <summary>A new, empty job, or null where Windows would not make one.</summary>
    public static WindowsJob? TryCreate()
    {
        try
        {
            var handle = CreateJobObjectW(nint.Zero, null);
            return handle == nint.Zero ? null : new WindowsJob(handle);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts the process, and so everything it starts from now on, in the job.
    /// False for a process that already ended, or one Windows would not add.
    /// </summary>
    public bool TryAdd(Process process)
    {
        try
        {
            return _handle != nint.Zero && AssignProcessToJobObject(_handle, process.Handle);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// Asks Windows to end every process still in the job. Returns before they
    /// are gone; a failure is swallowed, since there is nothing further to try.
    /// </summary>
    public void End()
    {
        try
        {
            if (_handle != nint.Zero) TerminateJobObject(_handle, 1);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
        }
    }

    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _handle, nint.Zero);
        if (handle == nint.Zero) return;

        try
        {
            CloseHandle(handle);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
        }
    }
}
