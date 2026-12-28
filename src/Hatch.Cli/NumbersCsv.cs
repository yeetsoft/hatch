using System.Globalization;
using System.Text;

namespace Hatch.Cli;

/// <summary>
/// The CSV a <c>hatch numbers post --file</c> reads: a header, then one row for each number.
/// </summary>
/// <remarks>
/// <para>The header names <c>name</c>, <c>day</c>, <c>value</c> and one of <c>area</c> or <c>areaId</c>, in any
/// case and any order. Fields may be quoted, with a doubled quote for a quote; a row ends at LF or CRLF; a
/// blank line is skipped; every field is trimmed. A row remembers the line it starts on, which is where a quoted
/// field holding a newline would otherwise throw the count off.</para>
///
/// <para>Pure: no file, no request. It refuses only what no server could read - the shape of the file. Whether a
/// day is a day or a value a number is the API's to say, with the row's position.</para>
/// </remarks>
public static class NumbersCsv
{
    /// <summary>The most one post takes.</summary>
    public const int MaxRows = 1000;

    /// <summary>One row: the line it starts on, and its fields as written.</summary>
    /// <param name="AreaId">Set where the file names its areas by id.</param>
    /// <param name="Area">Set where the file names its areas by name.</param>
    public sealed record Row(int Line, long? AreaId, string? Area, string Name, string Day, string Value);

    /// <summary>The rows, or the sentences that refused the file, each naming its line.</summary>
    public sealed record Result(IReadOnlyList<Row> Rows, IReadOnlyList<string> Errors)
    {
        public bool Refused => Errors.Count > 0;
    }

    public static Result Parse(string text)
    {
        var records = new List<(int Line, List<string> Fields)>();
        var errors = new List<string>();
        if (!Split(text.TrimStart('﻿'), records, errors)) return new Result([], errors);

        if (records.Count == 0) return new Result([], ["the file holds no numbers"]);

        var (headerLine, header) = records[0];
        var columns = header.Select(h => h.ToLowerInvariant()).ToList();
        var byId = columns.Contains("areaid");
        var byName = columns.Contains("area");
        var wanted = new[] { "name", "day", "value", byId ? "areaid" : "area" };
        if (byId == byName
            || columns.Count != 4
            || columns.Distinct().Count() != 4
            || wanted.Any(w => !columns.Contains(w)))
            return new Result([], [$"line {headerLine}: the header must name name, day, value and one of area or areaId, each once"]);

        var area = columns.IndexOf(byId ? "areaid" : "area");
        var name = columns.IndexOf("name");
        var day = columns.IndexOf("day");
        var value = columns.IndexOf("value");

        var rows = new List<Row>();
        foreach (var (line, fields) in records.Skip(1))
        {
            if (fields.Count != columns.Count)
            {
                errors.Add($"line {line}: {fields.Count} {(fields.Count == 1 ? "field" : "fields")} where the header has {columns.Count}");
                continue;
            }

            long? id = null;
            if (byId)
            {
                if (!long.TryParse(fields[area], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var read))
                {
                    errors.Add($"line {line}: areaId \"{fields[area]}\" is not a whole number");
                    continue;
                }

                id = read;
            }

            rows.Add(new Row(line, id, byId ? null : fields[area], fields[name], fields[day], fields[value]));
        }

        if (errors.Count > 0) return new Result([], errors);
        if (rows.Count == 0) return new Result([], ["the file holds no numbers"]);
        if (rows.Count > MaxRows)
            return new Result([], [$"the file holds {rows.Count} rows and one post takes at most 1,000 - split the file"]);

        return new Result(rows, []);
    }

    /// <summary>The file as records of fields, each with its starting line. False, with the error, where a quote is never closed.</summary>
    private static bool Split(string text, List<(int Line, List<string> Fields)> records, List<string> errors)
    {
        var at = 0;
        var line = 1;

        while (at < text.Length)
        {
            var start = line;
            var fields = new List<string>();
            var quotedAny = false;

            while (true)
            {
                while (at < text.Length && text[at] is ' ' or '\t') at++;

                string field;
                if (at < text.Length && text[at] == '"')
                {
                    quotedAny = true;
                    var held = new StringBuilder();
                    at++;
                    var closed = false;
                    while (at < text.Length)
                    {
                        var c = text[at++];
                        if (c == '"')
                        {
                            if (at < text.Length && text[at] == '"')
                            {
                                held.Append('"');
                                at++;
                                continue;
                            }

                            closed = true;
                            break;
                        }

                        if (c == '\n') line++;
                        held.Append(c);
                    }

                    if (!closed)
                    {
                        errors.Add($"line {start}: a quote is opened and never closed");
                        return false;
                    }

                    field = held.ToString().Trim();
                    while (at < text.Length && text[at] is ' ' or '\t' or '\r') at++;
                    if (at < text.Length && text[at] is not (',' or '\n'))
                    {
                        errors.Add($"line {start}: text follows a closing quote");
                        // Skip to the end of the record so each later line is still read.
                        while (at < text.Length && text[at] != '\n') at++;
                    }
                }
                else
                {
                    var from = at;
                    while (at < text.Length && text[at] is not (',' or '\n')) at++;
                    field = text[from..at].Trim();
                }

                fields.Add(field);

                if (at < text.Length && text[at] == ',')
                {
                    at++;
                    continue;
                }

                break;
            }

            // The record ends at a newline or the end of the text.
            if (at < text.Length && text[at] == '\n')
            {
                at++;
                line++;
            }

            if (fields.Count == 1 && fields[0].Length == 0 && !quotedAny) continue;
            records.Add((start, fields));
        }

        return errors.Count == 0;
    }
}
