using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// The stock row that designs: what an agent is told when a person has
    /// marked a ticket for design before it is broken down.
    /// </summary>
    /// <remarks>
    /// <para>The row runs from <c>Breakdown</c> to <c>Backlog</c>, the edge the
    /// breakdown session takes, and is flagged <c>Designs</c>, so the ordinary
    /// match, the reflection match and the weave match never return it even
    /// though its <c>Types</c> is empty and covers every type. It is not
    /// read-only: the session writes mockup files outside the checkout and
    /// uploads them, so <c>DeniedTools</c> is left out. <c>Model</c> and
    /// <c>Effort</c> are the biggest there are.</para>
    ///
    /// <para>The columns are found by their stock names, the way
    /// <see cref="SeedAmbitionShapingPlaybook"/> finds them. The insert is
    /// guarded by a flagged row already on that edge, whatever its types, since
    /// the seed covers all of them: nothing is seeded on top of it. A board
    /// missing either column gets nothing. <see cref="Down"/> removes only a
    /// flagged row still saying <see cref="Stock"/> and still without an
    /// operator's prompt; an edited one is somebody's wording. The prompt is a
    /// literal here and not a reference: a migration is frozen text, and an
    /// edit to a constant somewhere else must not change what this one
    /// did.</para>
    /// </remarks>
    public partial class SeedDesignPlaybook : Migration
    {
        /// <summary>The prompt as it is seeded, and so as an unedited row still is.</summary>
        public const string Stock = """
            You are designing before anyone breaks this down. A person marked this ticket for design: they want the idea explored the way a design conversation explores it, with pictures and a direction, not only a plan. A breakdown session follows you and works from what you leave; it never sees this conversation.

            - Read the ticket's comments, events and answered questions first. A previous design run may have been aborted partway, or stopped on a question that is now answered; continue it rather than starting again.
            - Work from the person's words, the files the ticket links (the prompt lists them) and the repository. The code is the source of truth about what exists; the ticket is the source of truth about what is wanted.
            - Write the design into the Specification under a heading `## Design`, after any summary already there and before anything else: who this is for and what they get; the flows, one at a time; the visual direction; what is out. Leave the description as the person wrote it.
            - Draw. A flow or a state is a Mermaid diagram in the Specification. A screen is a mockup: write it as one self-contained HTML file outside the checkout, render it to a picture with `hatch render`, and attach both with `hatch attachment add --issue <key>`, which links each at the end of the Specification; move the picture's link into the part of the design it belongs to. Where this hatch has no `render`, attach the HTML alone and say so. Where Claude Design is reachable from this session, use it for the mockups and attach what it exports.
            - Where the brief leaves a creative choice that is the person's - a direction, a layout, a name they will live with - ask with `hatch ask`, one call per question, two or three choices named and one recommended, and stop. A design built past an unanswered question is built on a guess. Pick up where you stopped when the answer arrives.
            - File nothing and move nothing. The ticket stays where it stands; the breakdown session that follows files the work. When the design is on the ticket and no question is open, say so with `hatch designed <key>`.
            - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollar-quoted, because the prompt is prose and prose has
            // apostrophes in it.
            migrationBuilder.Sql(
                $$"""
                INSERT INTO hatch."Playbooks"
                    ("FromStatusId", "ToStatusId", "Types", "Shape", "Prompt", "DefaultPrompt", "Model", "Effort", "Designs", "CreatedAt", "UpdatedAt")
                SELECT f."Id", t."Id", '', 'any', NULL, $prompt${{Stock}}$prompt$, 'fable', 'max',
                       true, now(), now()
                  FROM hatch."Statuses" f, hatch."Statuses" t
                 WHERE f."Name" = 'Breakdown' AND t."Name" = 'Backlog'
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" p
                     WHERE p."FromStatusId" = f."Id" AND p."ToStatusId" = t."Id"
                       AND p."Designs");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mirror of the guard: only a flagged row on that edge still
            // saying exactly what this migration wrote goes. An edited one is
            // somebody's wording.
            migrationBuilder.Sql(
                $$"""
                DELETE FROM hatch."Playbooks" p
                 USING hatch."Statuses" f, hatch."Statuses" t
                 WHERE f."Name" = 'Breakdown' AND t."Name" = 'Backlog'
                   AND p."FromStatusId" = f."Id" AND p."ToStatusId" = t."Id"
                   AND p."Types" = ''
                   AND p."Designs"
                   AND p."Prompt" IS NULL
                   AND p."DefaultPrompt" = $prompt${{Stock}}$prompt$;
                """);
        }
    }
}
