using System.Diagnostics;

namespace Hatch.Cli;

/// <summary>One clone, made once - the seam <see cref="Clones"/> calls through.</summary>
public interface IClone
{
    /// <summary>Clones into the path. Null on success; git's own last line otherwise.</summary>
    string? Run();
}

/// <summary>The real thing: a plain <c>git clone --quiet</c>.</summary>
public sealed class GitClone(string remote, string path) : IClone
{
    public string? Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); // git clone will not make the parent
        var start = new ProcessStartInfo { FileName = "git" };
        foreach (var a in new[] { "clone", "--quiet", remote, path }) start.ArgumentList.Add(a);

        // No time limit: a clone of a large repository is as long as it is. It cannot prompt, though,
        // so a credential that has lapsed is an error here and not a window nobody sees.
        var result = GitProcess.Run(start);
        if (result.Code == 0) return null;
        if (result.Code == -1 && result.Err.Length == 0) return "could not start git";

        var lines = result.Err.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length > 0 ? lines[^1].Trim() : $"git clone exited {result.Code}";
    }
}
