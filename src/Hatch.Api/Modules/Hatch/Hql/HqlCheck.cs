using System.Linq.Expressions;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>
/// The condition a query puts on an issue, or why it cannot, and the fields it
/// sorts by. <paramref name="Words"/> is the one <c>tsquery</c> the hits are
/// ranked by and marked with: the words of every <c>~</c> clause that is not
/// under a <c>not</c>, or null where there is none. <paramref name="Condition"/>
/// is null both for a refusal and for a query that is <c>order by</c> alone.
/// </summary>
internal sealed record HqlChecked(Expression<Func<EfHatchIssue, bool>>? Condition, HqlRefusal? Refusal, IReadOnlyList<HqlOrder> Order, string? Words = null);

/// <summary>
/// The pass between the tree and the rows: it finds each clause's field, tests
/// its operator, reads its values against the database, and joins what the
/// fields say with <c>and</c>, <c>or</c> and <c>not</c> into one condition. It
/// also checks the fields an <c>order by</c> names against <see cref="HqlSorts"/>.
/// </summary>
/// <remarks>
/// It reads through <see cref="HatchContext"/> with its query filters on, so a
/// project or an issue beyond the reader is refused with the sentence a missing
/// one gets. Every refusal that is not about the shape of the text is here, and
/// every sentence opens with the column it is about. The tree is checked before
/// the order, so a refusal of either stays left to right across the query.
/// </remarks>
internal static class HqlCheck
{
    /// <summary>The condition and the order for <paramref name="parsed"/>, or the first refusal reading it left to right.</summary>
    public static async Task<HqlChecked> RunAsync(
        HatchContext db, TimeProvider time, IActorDirectory actors, HqlParsed parsed, Func<Task<PriorityTree>> priorities, CancellationToken ct)
    {
        var reading = new HqlReading(db, time, actors, ct, priorities);
        var issue = Expression.Parameter(typeof(EfHatchIssue), "i");

        Expression<Func<EfHatchIssue, bool>>? condition = null;

        if (parsed.Tree is { } tree)
        {
            var (body, refusal) = await WalkAsync(reading, issue, tree, underNot: false);
            if (refusal is not null) return new HqlChecked(null, refusal, []);

            condition = Expression.Lambda<Func<EfHatchIssue, bool>>(body!, issue);
        }

        foreach (var order in parsed.Order)
            if (HqlSorts.Find(order.Field) is null)
                return new HqlChecked(null, HqlRefusal.At(order.Column, $"{order.Field} is not a field that sorts - the fields that sort are {HqlSorts.Names}"), []);

        return new HqlChecked(condition, null, parsed.Order, SearchQuery.AnyOf(reading.Words));
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> WalkAsync(
        HqlReading reading, ParameterExpression issue, HqlNode node, bool underNot)
    {
        switch (node)
        {
            case HqlClause clause:
                return await ClauseAsync(reading, issue, clause, underNot);

            case HqlNot not:
            {
                var (inner, refusal) = await WalkAsync(reading, issue, not.Operand, underNot: true);
                return refusal is not null ? (null, refusal) : (Expression.Not(inner!), null);
            }

            case HqlAnd and:
                return await JoinAsync(reading, issue, and.Left, and.Right, Expression.AndAlso, underNot);

            case HqlOr or:
                return await JoinAsync(reading, issue, or.Left, or.Right, Expression.OrElse, underNot);

            default:
                throw new InvalidOperationException($"{node.GetType().Name} is not a node of a query");
        }
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> JoinAsync(
        HqlReading reading, ParameterExpression issue, HqlNode left, HqlNode right,
        Func<Expression, Expression, Expression> join, bool underNot)
    {
        var (l, leftRefusal) = await WalkAsync(reading, issue, left, underNot);
        if (leftRefusal is not null) return (null, leftRefusal);

        var (r, rightRefusal) = await WalkAsync(reading, issue, right, underNot);
        return rightRefusal is not null ? (null, rightRefusal) : (join(l!, r!), null);
    }

    /// <summary>
    /// Why a clause cannot be run however its values read: its field is not a
    /// field, or its operator is not one the field takes. Null when its shape
    /// is sound. It reads no row, so it can be asked without a database.
    /// </summary>
    internal static HqlRefusal? ShapeOf(HqlClause clause)
    {
        var field = HqlFields.Find(clause.Field);
        if (field is null)
            return HqlRefusal.At(clause.Column, $"{clause.Field} is not a field - the fields are {HqlFields.Names}");

        if (!field.Operators.Contains(clause.Op))
            return HqlRefusal.At(clause.OpColumn,
                $"{clause.Field} does not take {HqlOps.Write(clause.Op)} - it takes "
                + string.Join(", ", field.Operators.Select(HqlOps.Write)));

        return null;
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> ClauseAsync(
        HqlReading reading, ParameterExpression issue, HqlClause clause, bool underNot)
    {
        if (ShapeOf(clause) is { } misshapen) return (null, misshapen);

        var field = HqlFields.Find(clause.Field)!;

        Expression<Func<EfHatchIssue, bool>> inSet;

        if (clause.Op is HqlOp.IsEmpty or HqlOp.IsNotEmpty)
        {
            inSet = await field.Empty!(reading);
        }
        else
        {
            var ordering = clause.Op is HqlOp.Lt or HqlOp.Le or HqlOp.Gt or HqlOp.Ge;
            var things = new List<object>();
            foreach (var value in clause.Values)
            {
                // A field that reads a bound for an ordering operator has an Order
                // reader; one that compares the value itself, a date, has Compare.
                var read = ordering && field.Order is { } order
                    ? await order(reading, clause.Op, value)
                    : await field.Read(reading, value);
                if (read.Refusal is not null) return (null, HqlRefusal.At(value.Column, read.Refusal));

                things.AddRange(read.Things!);
            }

            inSet = ordering && field.Compare is { } compare
                ? compare(clause.Op, things)
                : field.InSet(reading, things);

            // Only a "~" that nothing negates asks for a match, so only it ranks:
            // "!~" is its own "not", and a "~" under a "not" is looking for what to leave out.
            if (field.Words && clause.Op == HqlOp.Like && !underNot) reading.Words.Add((string)things[0]);
        }

        var body = new Rebind(inSet.Parameters[0], issue).Visit(inSet.Body)!;

        // "Is one of" (or "matches") is the condition; the other operators that
        // take one are its negation.
        return clause.Op is HqlOp.Ne or HqlOp.NotIn or HqlOp.IsNotEmpty or HqlOp.NotLike
            ? (Expression.Not(body), null)
            : (body, null);
    }

    /// <summary>Puts one parameter where another stood, so conditions written apart share the one the query is run over.</summary>
    internal sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
