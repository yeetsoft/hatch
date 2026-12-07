using System.Reflection;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A C# raw string literal takes its line endings from the source file, and a
/// migration compares the playbook text it holds with the stored rows byte for
/// byte. A checkout that turns <c>*.cs</c> into CRLF therefore builds a binary
/// whose migrations match no row seeded on Linux. These two facts hold the fix
/// (<c>eol=lf</c> in <c>.gitattributes</c>) and the thing it protects.
/// </summary>
public class SourceLineEndingsTests
{
    [Fact]
    public void Gitattributes_checks_cs_files_out_with_LF()
    {
        var path = System.IO.Path.Combine(RepoRoot(), ".gitattributes");
        var line = File.ReadAllLines(path)
            .Select(l => l.Trim())
            .Where(l => !l.StartsWith('#'))
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .SingleOrDefault(parts => parts.Length > 0 && parts[0] == "*.cs");

        Assert.NotNull(line);
        Assert.Contains("eol=lf", line);
    }

    [Fact]
    public void No_migration_holds_a_carriage_return_in_its_text()
    {
        var migrations = typeof(HatchContext).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Migration)) && !t.IsAbstract)
            .ToList();
        Assert.NotEmpty(migrations);

        var found = new List<string>();
        foreach (var type in migrations)
        {
            // Strings held in a field or property.
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var field in type.GetFields(all).Where(f => f.FieldType == typeof(string)))
            {
                var value = field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null);
                if (value is string s && s.Contains('\r'))
                {
                    found.Add($"{type.Name}.{field.Name}");
                }
            }
            foreach (var prop in type.GetProperties(all).Where(p => p.PropertyType == typeof(string) && p.GetMethod is not null))
            {
                if (prop.GetValue(null) is string s && s.Contains('\r'))
                {
                    found.Add($"{type.Name}.{prop.Name}");
                }
            }

            // Strings written inline in Up and Down, which is where raw
            // literals usually sit: run both against a bare builder.
            foreach (var direction in new[] { "Up", "Down" })
            {
                var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
                var method = type.GetMethod(direction, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
                method.Invoke(Activator.CreateInstance(type), [builder]);
                foreach (var op in builder.Operations)
                {
                    if (Strings(op).Any(s => s.Contains('\r')))
                    {
                        found.Add($"{type.Name}.{direction}: {op.GetType().Name}");
                    }
                }
            }
        }

        Assert.True(found.Count == 0, "Carriage return in migration text: " + string.Join(", ", found));
    }

    private static IEnumerable<string> Strings(MigrationOperation op)
    {
        switch (op)
        {
            case SqlOperation sql:
                yield return sql.Sql;
                break;
            case InsertDataOperation insert:
                foreach (var s in insert.Values.Cast<object?>().OfType<string>()) yield return s;
                break;
            case UpdateDataOperation update:
                foreach (var s in update.Values.Cast<object?>().OfType<string>()) yield return s;
                break;
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, ".gitattributes")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }
}
