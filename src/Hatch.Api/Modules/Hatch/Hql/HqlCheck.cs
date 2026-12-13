using System.Linq.Expressions;

namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>The condition a query puts on an issue, or why it cannot.</summary>
internal sealed record HqlChecked(Expression<Func<EfHatchIssue, bool>>? Condition, HqlRefusal? Refusal);

/// <summary>
/// The pass between the tree and the rows: it finds each clause's field, tests
/// its operator, reads its values against the database, and joins what the
/// fields say with <c>and</c>, <c>or</c> and <c>not</c> into one condition.
/// </summary>
/// <remarks>
/// It reads through <see cref="HatchContext"/> with its query filters on, so a
/// project or an issue beyond the reader is refused with the sentence a missing
/// one gets. Every refusal that is not about the shape of the text is here, and
/// every sentence opens with the column it is about.
/// </remarks>
internal static class HqlCheck
{
    /// <summary>The condition for <paramref name="tree"/>, or the first refusal reading it left to right.</summary>
    public static async Task<HqlChecked> RunAsync(
        HatchContext db, HqlNode tree, Func<Task<PriorityTree>> priorities, CancellationToken ct)
    {
        var reading = new HqlReading(db, ct, priorities);
        var issue = Expression.Parameter(typeof(EfHatchIssue), "i");

        var (body, refusal) = await WalkAsync(reading, issue, tree);

        return refusal is not null
            ? new HqlChecked(null, refusal)
            : new HqlChecked(Expression.Lambda<Func<EfHatchIssue, bool>>(body!, issue), null);
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> WalkAsync(
        HqlReading reading, ParameterExpression issue, HqlNode node)
    {
        switch (node)
        {
            case HqlClause clause:
                return await ClauseAsync(reading, issue, clause);

            case HqlNot not:
            {
                var (inner, refusal) = await WalkAsync(reading, issue, not.Operand);
                return refusal is not null ? (null, refusal) : (Expression.Not(inner!), null);
            }

            case HqlAnd and:
                return await JoinAsync(reading, issue, and.Left, and.Right, Expression.AndAlso);

            case HqlOr or:
                return await JoinAsync(reading, issue, or.Left, or.Right, Expression.OrElse);

            default:
                throw new InvalidOperationException($"{node.GetType().Name} is not a node of a query");
        }
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> JoinAsync(
        HqlReading reading, ParameterExpression issue, HqlNode left, HqlNode right,
        Func<Expression, Expression, Expression> join)
    {
        var (l, leftRefusal) = await WalkAsync(reading, issue, left);
        if (leftRefusal is not null) return (null, leftRefusal);

        var (r, rightRefusal) = await WalkAsync(reading, issue, right);
        return rightRefusal is not null ? (null, rightRefusal) : (join(l!, r!), null);
    }

    private static async Task<(Expression? Body, HqlRefusal? Refusal)> ClauseAsync(
        HqlReading reading, ParameterExpression issue, HqlClause clause)
    {
        var field = HqlFields.Find(clause.Field);
        if (field is null)
            return (null, HqlRefusal.At(clause.Column, $"{clause.Field} is not a field - the fields are {HqlFields.Names}"));

        if (!field.Operators.Contains(clause.Op))
            return (null, HqlRefusal.At(clause.OpColumn,
                $"{clause.Field} does not take {HqlOps.Write(clause.Op)} - it takes "
                + string.Join(", ", field.Operators.Select(HqlOps.Write))));

        Expression<Func<EfHatchIssue, bool>> inSet;

        if (clause.Op is HqlOp.IsEmpty or HqlOp.IsNotEmpty)
        {
            inSet = field.Empty!;
        }
        else
        {
            var things = new List<object>();
            foreach (var value in clause.Values)
            {
                // A field that lists an ordering operator has an Order reader: the
                // operator test above refuses one it does not list.
                var read = clause.Op is HqlOp.Lt or HqlOp.Le or HqlOp.Gt or HqlOp.Ge
                    ? await field.Order!(reading, clause.Op, value)
                    : await field.Read(reading, value);
                if (read.Refusal is not null) return (null, HqlRefusal.At(value.Column, read.Refusal));

                things.AddRange(read.Things!);
            }

            inSet = field.InSet(things);
        }

        var body = new Rebind(inSet.Parameters[0], issue).Visit(inSet.Body)!;

        // "Is one of" is the condition; the other three operators are its negation.
        return clause.Op is HqlOp.Ne or HqlOp.NotIn or HqlOp.IsNotEmpty
            ? (Expression.Not(body), null)
            : (body, null);
    }

    /// <summary>Puts one parameter where another stood, so conditions written apart share the one the query is run over.</summary>
    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
