using System.Text;
using Superpower;
using Superpower.Model;
using Superpower.Parsers;

namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>The twelve operators of the language. Which a field takes is the field's say, not the parser's.</summary>
internal enum HqlOp
{
    Eq,
    Ne,
    Lt,
    Le,
    Gt,
    Ge,
    Like,
    NotLike,
    In,
    NotIn,
    IsEmpty,
    IsNotEmpty,
}

internal static class HqlOps
{
    /// <summary>How an operator is written, for a sentence that names it.</summary>
    public static string Write(HqlOp op) => op switch
    {
        HqlOp.Eq => "=",
        HqlOp.Ne => "!=",
        HqlOp.Lt => "<",
        HqlOp.Le => "<=",
        HqlOp.Gt => ">",
        HqlOp.Ge => ">=",
        HqlOp.Like => "~",
        HqlOp.NotLike => "!~",
        HqlOp.In => "in",
        HqlOp.NotIn => "not in",
        HqlOp.IsEmpty => "is empty",
        _ => "is not empty",
    };
}

/// <summary>One value as typed: its text with the quotes taken off, and the column it starts at.</summary>
internal sealed record HqlValue(string Text, int Column);

/// <summary>What a query is made of.</summary>
internal abstract record HqlNode;

/// <summary>
/// <c>field operator value</c>. <see cref="Column"/> is where the field starts and
/// <see cref="OpColumn"/> where the operator does, both counted from 1.
/// </summary>
internal sealed record HqlClause(string Field, HqlOp Op, IReadOnlyList<HqlValue> Values, int Column, int OpColumn) : HqlNode;

internal sealed record HqlAnd(HqlNode Left, HqlNode Right) : HqlNode;

internal sealed record HqlOr(HqlNode Left, HqlNode Right) : HqlNode;

internal sealed record HqlNot(HqlNode Operand) : HqlNode;

/// <summary>
/// One field of an <c>order by</c>: the field it sorts on, the direction, and
/// where each was written - <see cref="Column"/> for the field,
/// <see cref="DirectionColumn"/> for the word that set <see cref="Descending"/>,
/// which is the field's own column where no direction was written.
/// </summary>
internal sealed record HqlOrder(string Field, bool Descending, int Column, int DirectionColumn);

/// <summary>
/// Why a query could not be read: one sentence, opening with the column in the
/// query it is about, counted from 1.
/// </summary>
internal sealed record HqlRefusal(int Column, string Sentence)
{
    public static HqlRefusal At(int column, string what) => new(column, $"column {column}: {what}");
}

/// <summary>
/// The tree of a query that was read, or why it could not be.
/// <see cref="Order"/> is the <c>order by</c> tail, left to right, empty where
/// the query named none; <see cref="Tree"/> is null for a query that is
/// <c>order by</c> alone.
/// </summary>
internal sealed record HqlParsed(HqlNode? Tree, HqlRefusal? Refusal, IReadOnlyList<HqlOrder> Order);

/// <summary>
/// HQL's syntax: text in, a tree of clauses out. It knows the language's
/// shape - the operators, <c>and</c>, <c>or</c>, <c>not</c>, brackets, bare and
/// quoted values - and no field names.
/// </summary>
/// <remarks>
/// <c>not</c> binds tightest, then <c>and</c>, then <c>or</c>. The words are
/// lexed by hand, so the sentence for a stray character or an open quote is
/// ours; the grammar is Superpower's, and the sentences for what it refuses are
/// built from the position it failed at and what it says would have been
/// accepted there.
/// </remarks>
internal static class HqlSyntax
{
    /// <summary>The longest query read.</summary>
    public const int MaxLength = 1000;

    /// <summary>The most clauses one query holds.</summary>
    public const int MaxClauses = 50;

    /// <summary>The most values one <c>in</c> list holds.</summary>
    public const int MaxListValues = 100;

    /// <summary>
    /// The deepest a query nests: open brackets, and <c>not</c>s that follow one
    /// another. The grammar recurses, so a query has to stop somewhere short
    /// of the stack.
    /// </summary>
    public const int MaxDepth = 32;

    /// <summary>The most fields one <c>order by</c> names.</summary>
    public const int MaxOrderFields = 3;

    /// <summary>Reads a query, or says in one sentence why it cannot be.</summary>
    public static HqlParsed Parse(string text)
    {
        if (text.Length > MaxLength)
            return Refused(MaxLength + 1, $"a query is at most {MaxLength} characters - this one has {text.Length}");

        var lexed = Lex(text);
        if (lexed.Refusal is { } lexRefusal) return new HqlParsed(null, lexRefusal, []);

        if (lexed.Tokens.Length == 0) return Refused(1, "a query is missing");

        var result = new Grammar(lexed.Quoted).Query.TryParse(new TokenList<Kind>(lexed.Tokens));

        if (!result.HasValue)
        {
            var orderByColumn = OrderByColumn(lexed.Tokens);
            return new HqlParsed(null, Explain(text, result.Remainder, result.Expectations ?? [], orderByColumn), []);
        }

        if (Limit(result.Value.Tree) is { } over) return new HqlParsed(null, over, []);

        if (ReadOrder(result.Value.Order) is var (order, orderRefusal) && orderRefusal is not null)
            return new HqlParsed(null, orderRefusal, []);

        return new HqlParsed(result.Value.Tree, null, order!);
    }

    private static HqlParsed Refused(int column, string what) => new(null, HqlRefusal.At(column, what), []);

    /// <summary>The column the query's <c>order by</c> starts at, or null where it has none.</summary>
    private static int? OrderByColumn(Token<Kind>[] tokens)
    {
        foreach (var token in tokens)
            if (token.Kind == Kind.OrderBy) return token.Position.Absolute + 1;

        return null;
    }

    /// <summary>
    /// The fields an <c>order by</c> sorts on, read left to right, or the first
    /// refusal: a direction that is not <c>asc</c> or <c>desc</c>, or a fourth field.
    /// </summary>
    private static (IReadOnlyList<HqlOrder>? Order, HqlRefusal? Refusal) ReadOrder(IReadOnlyList<Grammar.RawOrder> raw)
    {
        var order = new List<HqlOrder>();

        for (var n = 0; n < raw.Count; n++)
        {
            if (n >= MaxOrderFields)
                return (null, HqlRefusal.At(raw[n].Field.Position.Absolute + 1, $"order by takes at most {MaxOrderFields} fields"));

            var field = raw[n].Field;
            var column = field.Position.Absolute + 1;
            var descending = false;
            var directionColumn = column;

            if (raw[n].Direction is { } direction)
            {
                directionColumn = direction.Position.Absolute + 1;
                var word = direction.ToStringValue();

                if (string.Equals(word, "asc", StringComparison.OrdinalIgnoreCase)) descending = false;
                else if (string.Equals(word, "desc", StringComparison.OrdinalIgnoreCase)) descending = true;
                else return (null, HqlRefusal.At(directionColumn, $"{word} is not a direction - write asc or desc"));
            }

            order.Add(new HqlOrder(field.ToStringValue(), descending, column, directionColumn));
        }

        return (order, null);
    }

    // ---- Tokens ----

    private enum Kind
    {
        Word,
        Quoted,
        And,
        Or,
        Not,
        In,
        Is,
        Empty,
        Open,
        Close,
        Comma,
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
        Like,
        NotLike,
        OrderBy,
    }

    /// <summary>The tokens of a query, and the text of each quoted one by where it starts.</summary>
    private sealed record Lexed(Token<Kind>[] Tokens, Dictionary<int, string> Quoted, HqlRefusal? Refusal);

    /// <summary>Whether <paramref name="c"/> can be part of a bare word: a field, a value or a keyword.</summary>
    internal static bool IsBare(char c) => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '+';

    private static Kind KeywordOf(string word) => word.ToLowerInvariant() switch
    {
        "and" => Kind.And,
        "or" => Kind.Or,
        "not" => Kind.Not,
        "in" => Kind.In,
        "is" => Kind.Is,
        "empty" => Kind.Empty,
        _ => Kind.Word,
    };

    private static Lexed Lex(string text)
    {
        var tokens = new List<Token<Kind>>();
        var quoted = new Dictionary<int, string>();

        // How deep the query nests so far: brackets open, and the run of nots
        // just before this token.
        var open = 0;
        var nots = 0;

        Lexed Fail(int index, string what) => new([], quoted, HqlRefusal.At(index + 1, what));

        void Add(Kind kind, int start, int length) =>
            tokens.Add(new Token<Kind>(kind, new TextSpan(text, new Position(start, 1, start + 1), length)));

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            var start = i;

            if (c is '"' or '\'')
            {
                var built = new StringBuilder();
                var closed = false;
                i++;

                while (i < text.Length)
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        built.Append(text[i + 1]);
                        i += 2;
                    }
                    else if (text[i] == c)
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    else
                    {
                        built.Append(text[i++]);
                    }
                }

                if (!closed) return Fail(start, $"the {c} opened here is never closed");

                quoted[start] = built.ToString();
                Add(Kind.Quoted, start, i - start);
                nots = 0;
                continue;
            }

            if (IsBare(c))
            {
                while (i < text.Length && IsBare(text[i])) i++;
                var word = text[start..i];

                // "order" plus whitespace plus "by" is one keyword, so "order" and
                // "by" on their own stay words: "title ~ order" and "order = x" read as before.
                if (string.Equals(word, "order", StringComparison.OrdinalIgnoreCase))
                {
                    var byStart = i;
                    while (byStart < text.Length && char.IsWhiteSpace(text[byStart])) byStart++;

                    var byEnd = byStart;
                    while (byEnd < text.Length && IsBare(text[byEnd])) byEnd++;

                    if (byEnd > byStart && string.Equals(text[byStart..byEnd], "by", StringComparison.OrdinalIgnoreCase))
                    {
                        nots = 0;
                        if (open > MaxDepth) return Fail(start, $"a query nests brackets and nots at most {MaxDepth} deep");

                        Add(Kind.OrderBy, start, byEnd - start);
                        i = byEnd;
                        continue;
                    }
                }

                var kind = KeywordOf(word);
                nots = kind == Kind.Not ? nots + 1 : 0;

                if (open + nots > MaxDepth) return Fail(start, $"a query nests brackets and nots at most {MaxDepth} deep");

                Add(kind, start, i - start);
                continue;
            }

            nots = 0;
            var next = i + 1 < text.Length ? text[i + 1] : '\0';

            switch (c)
            {
                case '(':
                    if (++open > MaxDepth) return Fail(start, $"a query nests brackets and nots at most {MaxDepth} deep");
                    Add(Kind.Open, start, 1);
                    break;
                case ')':
                    open--;
                    Add(Kind.Close, start, 1);
                    break;
                case ',':
                    Add(Kind.Comma, start, 1);
                    break;
                case '=':
                    Add(Kind.Eq, start, 1);
                    break;
                case '~':
                    Add(Kind.Like, start, 1);
                    break;
                case '!' when next == '=':
                    Add(Kind.Ne, start, 2);
                    i++;
                    break;
                case '!' when next == '~':
                    Add(Kind.NotLike, start, 2);
                    i++;
                    break;
                case '!':
                    return Fail(start, "! is written != or !~");
                case '<' when next == '=':
                    Add(Kind.Le, start, 2);
                    i++;
                    break;
                case '<':
                    Add(Kind.Lt, start, 1);
                    break;
                case '>' when next == '=':
                    Add(Kind.Ge, start, 2);
                    i++;
                    break;
                case '>':
                    Add(Kind.Gt, start, 1);
                    break;
                default:
                    return Fail(start, $"\"{c}\" is not part of a query");
            }

            i++;
        }

        return new Lexed([.. tokens], quoted, null);
    }

    // ---- Grammar ----

    /// <summary>
    /// The grammar, built over one query's tokens so a quoted value can be read
    /// back from where it started.
    /// </summary>
    private sealed class Grammar
    {
        private readonly Dictionary<int, string> _quoted;

        public Grammar(Dictionary<int, string> quoted)
        {
            _quoted = quoted;

            Query =
                Or.Then(tree => OrderByTail.Select(order => (IReadOnlyList<RawOrder>?)order).OptionalOrDefault()
                        .Select(order => (Tree: (HqlNode?)tree, Order: order ?? [])))
                    .Or(OrderByTail.Select(order => (Tree: (HqlNode?)null, Order: order)))
                    .AtEnd();
        }

        public TokenListParser<Kind, (HqlNode? Tree, IReadOnlyList<RawOrder> Order)> Query { get; }

        /// <summary>One field of an <c>order by</c> as written: the field, and the direction word, if any.</summary>
        public sealed record RawOrder(Token<Kind> Field, Token<Kind>? Direction);

        private TokenListParser<Kind, RawOrder> OrderField =>
            from sortField in Token.EqualTo(Kind.Word).Named("a field to sort by")
            from direction in Token.EqualTo(Kind.Word).Select(t => (Token<Kind>?)t).OptionalOrDefault()
            select new RawOrder(sortField, direction);

        private TokenListParser<Kind, IReadOnlyList<RawOrder>> OrderByTail =>
            Token.EqualTo(Kind.OrderBy).Named("order by")
                .IgnoreThen(OrderField.AtLeastOnceDelimitedBy(Token.EqualTo(Kind.Comma).Named("a comma")))
                .Select(items => (IReadOnlyList<RawOrder>)items);

        private TokenListParser<Kind, HqlNode> Or =>
            And.Then(first => Token.EqualTo(Kind.Or).Named("or").IgnoreThen(And).Many()
                .Select(rest => rest.Aggregate(first, (left, right) => new HqlOr(left, right))));

        private TokenListParser<Kind, HqlNode> And =>
            Not.Then(first => Token.EqualTo(Kind.And).Named("and").IgnoreThen(Not).Many()
                .Select(rest => rest.Aggregate(first, (left, right) => new HqlAnd(left, right))));

        private TokenListParser<Kind, HqlNode> Not =>
            Token.EqualTo(Kind.Not).Named("not").IgnoreThen(Superpower.Parse.Ref(() => Not)).Select(n => (HqlNode)new HqlNot(n))
                .Or(Atom);

        private TokenListParser<Kind, HqlNode> Atom =>
            Token.EqualTo(Kind.Open).Named("an opening bracket")
                .IgnoreThen(Superpower.Parse.Ref(() => Or))
                .Then(inner => Token.EqualTo(Kind.Close).Named("a closing bracket").Value(inner))
                .Or(Clause);

        private TokenListParser<Kind, HqlNode> Clause =>
            from name in Token.EqualTo(Kind.Word).Named("a field")
            from tail in Operation
            select (HqlNode)new HqlClause(
                name.ToStringValue(), tail.Op, tail.Values,
                name.Position.Absolute + 1, tail.Column);

        private sealed record Tail(HqlOp Op, IReadOnlyList<HqlValue> Values, int Column);

        private TokenListParser<Kind, HqlValue> Value =>
            Token.EqualTo(Kind.Word).Or(Token.EqualTo(Kind.Quoted))
                .Select(t => new HqlValue(
                    t.Kind == Kind.Quoted ? _quoted[t.Position.Absolute] : t.ToStringValue(),
                    t.Position.Absolute + 1))
                .Named("a value");

        private TokenListParser<Kind, IReadOnlyList<HqlValue>> List =>
            Token.EqualTo(Kind.Open).Named("an opening bracket")
                .IgnoreThen(Value.AtLeastOnceDelimitedBy(Token.EqualTo(Kind.Comma).Named("a comma")))
                .Then(values => Token.EqualTo(Kind.Close).Named("a closing bracket").Value((IReadOnlyList<HqlValue>)values));

        private TokenListParser<Kind, Tail> Symbol(Kind kind, HqlOp op) =>
            Token.EqualTo(kind).Then(t => Value.Select(v => new Tail(op, [v], t.Position.Absolute + 1)));

        private TokenListParser<Kind, Tail> Operation =>
            Symbol(Kind.Eq, HqlOp.Eq)
                .Or(Symbol(Kind.Ne, HqlOp.Ne))
                .Or(Symbol(Kind.Lt, HqlOp.Lt))
                .Or(Symbol(Kind.Le, HqlOp.Le))
                .Or(Symbol(Kind.Gt, HqlOp.Gt))
                .Or(Symbol(Kind.Ge, HqlOp.Ge))
                .Or(Symbol(Kind.Like, HqlOp.Like))
                .Or(Symbol(Kind.NotLike, HqlOp.NotLike))
                .Or(Token.EqualTo(Kind.In).Then(t => List.Select(v => new Tail(HqlOp.In, v, t.Position.Absolute + 1))))
                .Or(Token.EqualTo(Kind.Not).Then(t => Token.EqualTo(Kind.In).IgnoreThen(List)
                    .Select(v => new Tail(HqlOp.NotIn, v, t.Position.Absolute + 1))))
                .Or(Token.EqualTo(Kind.Is).Then(t =>
                    Token.EqualTo(Kind.Not).IgnoreThen(Token.EqualTo(Kind.Empty)).Value(HqlOp.IsNotEmpty)
                        .Or(Token.EqualTo(Kind.Empty).Value(HqlOp.IsEmpty))
                        .Select(op => new Tail(op, [], t.Position.Absolute + 1))))
                .Named("an operator");
    }

    // ---- Sentences ----

    /// <summary>
    /// The sentence for a failure at <paramref name="at"/>, from where it was
    /// and what Superpower says would have been accepted there.
    /// <paramref name="orderByColumn"/> is where the query's own <c>order by</c>
    /// starts, where it has one - a failure past it is about the order fields,
    /// never about and, or or the end of the query.
    /// </summary>
    private static HqlRefusal Explain(string text, TokenList<Kind> at, string[] expected, int? orderByColumn)
    {
        var next = at.ConsumeToken();
        var end = !next.HasValue;
        var column = end ? text.Length + 1 : next.Value.Position.Absolute + 1;
        var found = end ? "" : next.Value.ToStringValue();
        var previous = PreviousText(text, end ? text.Length : next.Value.Position.Absolute);

        bool Expects(string name) => expected.Contains(name);

        if (Expects("a value"))
        {
            if (!end && next.Value.Kind is Kind.And or Kind.Or or Kind.Not or Kind.In or Kind.Is or Kind.Empty or Kind.OrderBy)
                return HqlRefusal.At(column, $"{found} is a keyword - put it in quotes to use it as a value");

            if (!end && next.Value.Kind == Kind.Close && previous == "(")
                return HqlRefusal.At(column, "a list needs at least one value");

            return HqlRefusal.At(column, end
                ? $"a value is missing after {previous}"
                : $"a value is missing after {previous} - not {found}");
        }

        if (expected is ["an operator"])
        {
            // "order" read with no "by" after it - a field expecting an operator,
            // same as any other, but the hint is worth more than the usual list.
            if (string.Equals(previous, "order", StringComparison.OrdinalIgnoreCase))
                return HqlRefusal.At(column, "to sort, write order by");

            return HqlRefusal.At(column, $"an operator is missing after {previous} - use one of "
                + string.Join(", ", Enum.GetValues<HqlOp>().Select(HqlOps.Write)));
        }

        if (Expects("a field to sort by")) return HqlRefusal.At(column, "order by is missing a field");

        // Where only the end of the query would do, Superpower names nothing.
        if (!end && (expected.Length == 0 || expected is ["end of input"]))
        {
            if (next.Value.Kind == Kind.Close) return HqlRefusal.At(column, "this closing bracket has no opening bracket");

            return orderByColumn is { } ob && column > ob
                ? HqlRefusal.At(column, $"order by comes last - expected a comma or the end of the query, not {found}")
                : HqlRefusal.At(column, $"expected and, or, order by or the end of the query - not {found}");
        }

        if (end && Expects("a closing bracket")) return HqlRefusal.At(column, "a bracket is opened and never closed");

        if (Expects("a field"))
            return HqlRefusal.At(column, end ? "a field is missing at the end of the query" : $"a field is expected here - not {found}");

        var wanted = expected.Length == 0 ? "something else" : string.Join(" or ", expected);
        return HqlRefusal.At(column, end ? $"the query ends where {wanted} was expected" : $"expected {wanted} - not {found}");
    }

    /// <summary>The last word or mark of the query before <paramref name="before"/>, as it was typed.</summary>
    private static string PreviousText(string text, int before)
    {
        var end = before;
        while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
        if (end == 0) return "";

        var start = end - 1;
        if (IsBare(text[start]))
            while (start > 0 && IsBare(text[start - 1])) start--;
        else if (start > 0 && text[start] is '=' && text[start - 1] is '!' or '<' or '>')
            start--;
        else if (start > 0 && text[start] is '~' && text[start - 1] is '!')
            start--;

        return text[start..end];
    }

    // ---- Limits ----

    /// <summary>The refusal for a query with too many clauses or too long a list, or null.</summary>
    private static HqlRefusal? Limit(HqlNode? tree)
    {
        // Left to right, so the clause that passes a limit is the first one a
        // reader counting from the start would pass it at.
        var clauses = new List<HqlClause>();
        Collect(tree, clauses);

        for (var n = 0; n < clauses.Count; n++)
        {
            var clause = clauses[n];

            if (n >= MaxClauses)
                return HqlRefusal.At(clause.Column, $"a query has at most {MaxClauses} clauses");

            if (clause.Values.Count > MaxListValues)
                return HqlRefusal.At(clause.Values[MaxListValues].Column, $"a list holds at most {MaxListValues} values");
        }

        return null;
    }

    /// <summary>The clauses of a tree, left to right. Nothing for a null tree, which <c>order by</c> alone leaves.</summary>
    public static void Collect(HqlNode? node, List<HqlClause> into)
    {
        switch (node)
        {
            case HqlClause c: into.Add(c); break;
            case HqlAnd a: Collect(a.Left, into); Collect(a.Right, into); break;
            case HqlOr o: Collect(o.Left, into); Collect(o.Right, into); break;
            case HqlNot n: Collect(n.Operand, into); break;
        }
    }
}
