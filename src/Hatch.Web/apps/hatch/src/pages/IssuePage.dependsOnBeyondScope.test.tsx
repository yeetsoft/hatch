import { describe, expect, it, vi } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { Dependencies } from "./IssuePage";
import type { Issue, IssueCard, Status } from "../types";

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock("../lib/clientLogger", () => ({
  clientLogger: { info() {}, warn() {}, error() {} },
}));

const sentence = "Waits on an issue in a project outside your scope";
/* The Blocks section beside it draws its own dash, so only the Depends on section is read. */
const dependsOnSection = (html: string) =>
  html.slice(0, html.indexOf("Blocks ("));
const draw = (fields: Partial<Issue>) =>
  dependsOnSection(
    renderToStaticMarkup(
      <MemoryRouter>
        <Dependencies
          issue={
            {
              key: "SEE-1",
              dependsOnKeys: [],
              dependentKeys: [],
              ...fields,
            } as Issue
          }
          cards={new Map<string, IssueCard>()}
          statuses={[] as Status[]}
          ownLine={[]}
          onAdd={async () => undefined}
          onRemove={async () => undefined}
        />
      </MemoryRouter>,
    ),
  );

describe("Dependencies, where an edge is out of the reader\u2019s scope", () => {
  it("draws one muted row after the visible ones, with no link and no Remove of its own", () => {
    const html = draw({ dependsOnKeys: ["SEE-3"], dependsOnBeyondScope: true });
    const beyond = html.slice(html.indexOf("hatch-depends-beyond"));

    expect(html.split("hatch-depends-beyond")).toHaveLength(2);
    expect(html.indexOf("SEE-3")).toBeLessThan(
      html.indexOf("hatch-depends-beyond"),
    );
    expect(beyond).toContain(sentence);
    expect(beyond.slice(0, beyond.indexOf("</li>"))).not.toContain("<a ");
    expect(beyond.slice(0, beyond.indexOf("</li>"))).not.toContain(
      "hatch-depends-remove",
    );
  });

  it("counts only the visible keys", () => {
    expect(
      draw({ dependsOnKeys: ["SEE-3"], dependsOnBeyondScope: true }),
    ).toContain("Depends on");
    expect(
      draw({ dependsOnKeys: ["SEE-3"], dependsOnBeyondScope: true }),
    ).toMatch(/Depends on[^]*?\(1\)/);
  });

  it("draws the row and no dash where every edge is hidden", () => {
    const html = draw({ dependsOnKeys: [], dependsOnBeyondScope: true });

    expect(html).toContain(sentence);
    expect(html).not.toContain("\u2014");
  });

  it("draws the dash and no row where there is nothing at all, or the flag is unset", () => {
    for (const html of [draw({}), draw({ dependsOnBeyondScope: false })]) {
      expect(html).toContain("\u2014");
      expect(html).not.toContain("hatch-depends-beyond");
    }
  });
});
