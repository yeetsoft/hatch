using System.Diagnostics;

namespace Hatch.Cli.Tests;

/// <summary>
/// A file a test is about to start, or to hand to git to start.
/// </summary>
/// <remarks>
/// On Linux it is never written by the test host. Linux will not start a file
/// that any process holds open for writing - "Text file busy" - and a
/// descriptor this process holds is copied into every child another test class
/// starts at that moment, where it stays open until that child's own exec. A
/// program written here and started at once lost that race about twice in a
/// thousand runs (HA-3223; dotnet/runtime issue 58964 is the same race). So
/// <c>cp</c> makes the file, in a process of its own, and there is never a
/// descriptor on it here to be copied. The race is Linux's alone: macOS starts
/// a file that is open for writing, and on Windows a child is not handed this
/// process's open files. Both keep the plain write - on macOS a process
/// started from the test host costs a few hundred milliseconds.
/// </remarks>
public static class RunnableFile
{
    /// <summary>A copy of the program at <paramref name="source"/>, with its mode.</summary>
    public static void CopyOf(string source, string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            File.Copy(source, path);
            return;
        }

        var start = new ProcessStartInfo("cp") { UseShellExecute = false, RedirectStandardError = true };
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(source);
        start.ArgumentList.Add(path);

        using var cp = Process.Start(start) ?? throw new InvalidOperationException("could not start cp");
        var said = cp.StandardError.ReadToEnd();
        cp.WaitForExit();

        if (cp.ExitCode != 0) throw new IOException($"cp {source} {path}: {said.Trim()}");
    }

    /// <summary>A script holding <paramref name="text"/>, which its owner may run. On Windows, the text alone.</summary>
    public static void Script(string path, string text)
    {
        if (OperatingSystem.IsLinux())
        {
            // The text goes to a file nothing starts, and cp makes the one that is started.
            var written = path + ".text";
            File.WriteAllText(written, text);
            try { CopyOf(written, path); }
            finally { File.Delete(written); }
        }
        else
        {
            File.WriteAllText(path, text);
        }

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
