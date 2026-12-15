namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>How <see cref="HqlAuto"/> read a search: a tree where it is a query, and a hint where it is words that look like one.</summary>
/// <param name="Query">The query, tree and <c>order by</c> both, when <c>q</c> is HQL. Null means read it as words.</param>
/// <param name="Hint">
/// Where <c>q</c> is read as words although it opens like HQL, the sentence a
/// <c>mode=hql</c> search would refuse it with, as far as that is told without
/// reading a row. Otherwise null.
/// </param>
internal sealed record HqlAutoReading(HqlParsed? Query, string? Hint)
{
    /// <summary>The condition of the query; null for words, and for a query that is an <c>order by</c> alone.</summary>
    public HqlNode? Tree => Query?.Tree;
}

/// <summary>
/// The rule that lets one search box take both languages: <c>q</c> is HQL when
/// it parses as HQL and every field it names is a field, and words otherwise.
/// </summary>
/// <remarks>
/// A function of <c>q</c> and the list of fields, with no database in it. A bad
/// <em>value</em> is not a reason to fall back (<c>type = epik</c> was meant as
/// a query, and the search that follows says so); a name that is not a field is
/// (<c>e = mc2</c> is words).
/// </remarks>
internal static class HqlAuto
{
    /// <summary>Reads a non-blank <paramref name="q"/>.</summary>
    public static HqlAutoReading Decide(string q)
    {
        var parsed = HqlSyntax.Parse(q);

        var clauses = new List<HqlClause>();
        if (parsed.Refusal is null && (parsed.Tree is not null || parsed.Order.Count > 0))
        {
            if (parsed.Tree is { } tree) HqlSyntax.Collect(tree, clauses);

            // A name that is not a field is words, in an order by as in a clause.
            if (clauses.All(c => HqlFields.Find(c.Field) is not null)
                && parsed.Order.All(o => HqlSorts.Find(o.Field) is not null))
                return new HqlAutoReading(parsed, null);
        }

        if (!OpensLikeHql(q)) return new HqlAutoReading(null, null);

        var hint = parsed.Refusal?.Sentence
            ?? clauses.Select(HqlCheck.ShapeOf).FirstOrDefault(r => r is not null)?.Sentence;

        return new HqlAutoReading(null, hint);
    }

    /// <summary>
    /// Whether <paramref name="q"/> starts with a word and then a symbol operator,
    /// or with a field and then a word operator. It reads the text and not the
    /// tokens, since the lexer refuses some of what should still count - an open quote.
    /// </summary>
    public static bool OpensLikeHql(string q)
    {
        var at = 0;
        var word = NextWord(q, ref at);
        if (word.Length == 0) return false;

        var gap = at;
        while (at < q.Length && char.IsWhiteSpace(q[at])) at++;

        if (SymbolOperators.Any(op => string.CompareOrdinal(q, at, op, 0, op.Length) == 0)) return true;

        // A word operator follows a field, and needs a gap before it: "typein" is not "type in".
        if (at == gap || HqlFields.Find(word) is null) return false;

        // Up to three words: "is not empty" is the longest operator.
        var words = new List<string>();
        for (var n = 0; n < 3; n++)
        {
            var next = NextWord(q, ref at);
            if (next.Length == 0) break;
            words.Add(next.ToLowerInvariant());
        }

        return words is ["in", ..] or ["not", "in", ..] or ["is", "empty", ..] or ["is", "not", "empty"];
    }

    /// <summary>The bare word at <paramref name="at"/> after any space, moving <paramref name="at"/> past it; empty if there is none.</summary>
    private static string NextWord(string text, ref int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;

        var start = at;
        while (at < text.Length && HqlSyntax.IsBare(text[at])) at++;

        return text[start..at];
    }

    private static readonly string[] SymbolOperators = ["!=", "<=", ">=", "!~", "=", "<", ">", "~"];
}
