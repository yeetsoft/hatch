using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the stock design row to tie each mockup it drew to the option that
    /// shows it, so a person answering its question chooses by looking.
    /// </summary>
    /// <remarks>
    /// Like <see cref="RewordBreakdownRowsToKeepTheDesign"/> this guards and
    /// writes <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to the frozen old text has nobody's wording in it, an edited
    /// row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not touched.
    /// </remarks>
    public partial class RewordDesignRowToAskWithPictures : Migration
    {
        /// <summary>The design row as it stands today: a frozen copy of <see cref="SeedDesignPlaybook.Stock"/>.</summary>
        public const string DesignStock = """
            You are designing before anyone breaks this down. A person marked this ticket for design: they want the idea explored the way a design conversation explores it, with pictures and a direction, not only a plan. A breakdown session follows you and works from what you leave; it never sees this conversation.

            - Read the ticket's comments, events and answered questions first. A previous design run may have been aborted partway, or stopped on a question that is now answered; continue it rather than starting again.
            - Work from the person's words, the files the ticket links (the prompt lists them) and the repository. The code is the source of truth about what exists; the ticket is the source of truth about what is wanted.
            - Write the design into the Specification under a heading `## Design`, after any summary already there and before anything else: who this is for and what they get; the flows, one at a time; the visual direction; what is out. Leave the description as the person wrote it.
            - Draw. A flow or a state is a Mermaid diagram in the Specification. A screen is a mockup: write it as one self-contained HTML file outside the checkout, render it to a picture with `hatch render`, and attach both with `hatch attachment add --issue <key>`, which links each at the end of the Specification; move the picture's link into the part of the design it belongs to. Where this hatch has no `render`, attach the HTML alone and say so. Where Claude Design is reachable from this session, use it for the mockups and attach what it exports.
            - Where the brief leaves a creative choice that is the person's - a direction, a layout, a name they will live with - ask with `hatch ask`, one call per question, two or three choices named and one recommended, and stop. A design built past an unanswered question is built on a guess. Pick up where you stopped when the answer arrives.
            - File nothing and move nothing. The ticket stays where it stands; the breakdown session that follows files the work. When the design is on the ticket and no question is open, say so with `hatch designed <key>`.
            - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
            """;

        /// <summary>The same words, with a sentence on picturing each option added to the ask bullet.</summary>
        public const string DesignReplaced = """
            You are designing before anyone breaks this down. A person marked this ticket for design: they want the idea explored the way a design conversation explores it, with pictures and a direction, not only a plan. A breakdown session follows you and works from what you leave; it never sees this conversation.

            - Read the ticket's comments, events and answered questions first. A previous design run may have been aborted partway, or stopped on a question that is now answered; continue it rather than starting again.
            - Work from the person's words, the files the ticket links (the prompt lists them) and the repository. The code is the source of truth about what exists; the ticket is the source of truth about what is wanted.
            - Write the design into the Specification under a heading `## Design`, after any summary already there and before anything else: who this is for and what they get; the flows, one at a time; the visual direction; what is out. Leave the description as the person wrote it.
            - Draw. A flow or a state is a Mermaid diagram in the Specification. A screen is a mockup: write it as one self-contained HTML file outside the checkout, render it to a picture with `hatch render`, and attach both with `hatch attachment add --issue <key>`, which links each at the end of the Specification; move the picture's link into the part of the design it belongs to. Where this hatch has no `render`, attach the HTML alone and say so. Where Claude Design is reachable from this session, use it for the mockups and attach what it exports.
            - Where the brief leaves a creative choice that is the person's - a direction, a layout, a name they will live with - ask with `hatch ask`, one call per question, two or three choices named and one recommended, and stop. Where a choice is a mockup you drew, give its option that picture: `--picture` with the link `hatch attachment add` printed, straight after the option, so the person chooses by looking. A design built past an unanswered question is built on a guess. Pick up where you stopped when the answer arrives.
            - File nothing and move nothing. The ticket stays where it stands; the breakdown session that follows files the work. When the design is on the ticket and no question is open, say so with `hatch designed <key>`.
            - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // DefaultPrompt alone: no row's own Prompt to disturb and no UpdatedAt
            // to bump - learning a default is not an edit.
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{DesignReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{DesignStock}}$old$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{DesignStock}}$old$
                 WHERE "DefaultPrompt" = $new${{DesignReplaced}}$new$;
                """);
        }
    }
}
