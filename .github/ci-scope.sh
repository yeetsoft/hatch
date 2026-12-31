#!/usr/bin/env bash
# Which parts of CI a change needs, from the paths it changes.
#
# Usage: bash .github/ci-scope.sh [trunk]
#
# With no argument the answer is a pull request's. With `trunk`, for a push to
# the trunk, only docker is worked out from the paths: the other three are true.
#
# Reads changed paths on standard input, one per line, and prints four lines for
# $GITHUB_OUTPUT:
#
#   dotnet=true|false   the .NET jobs: api, cli and hatch-cli
#   docker=true|false   the Docker jobs: hatch-runner-image, -recipes, hatch-image-cli,
#                       all in image-jobs.yml
#   migrations=true|false  the migration-safety job
#   browser=true|false  the browser tests: e2e-build and e2e
#
# The first two fail safe. A path this file does not know to be harmless means both
# true, and no path at all means all three. Only a change that is nothing but web files
# and docs can turn either off:
#
#   - docker=false when every path is a web file, a doc or one of the .NET-only
#     paths named in the last case below. The runner image reads src/Hatch.Cli,
#     src/Hatch.Contracts, containers/hatch-runner and what the Docker jobs name;
#     nothing under src/Hatch.Web or docs/ reaches it, nor does the API, the
#     tests, the database image or the scripts.
#   - dotnet=false when, besides, no path is one the .NET build or a .NET test
#     reads. Those are listed below, each with what reads it, and
#     CiScopeTests keeps the list honest: it finds every file those two
#     projects name and checks that this script says true for it.
#
# migrations is the one that is off unless a path asks for it: a migration, a
# contract step, the database's first script, the check, or CI itself. The trunk
# always runs the job.
#
# browser fails safe too: it is off only when every path is one no screen is drawn
# from. Those are listed below. A change to the API alone runs them, since it is
# what a screen shows. A help page is on a screen, but only its words change, so
# it skips them unless a browser test opens it, and CiScopeTests keeps that list
# honest. The trunk always runs them.
#
# docker=true implies dotnet=true, so the cli job's linux-x64 artifact,
# which the Docker jobs download, is always built when they run.
#
# No third-party action, so a path filter is not one more thing to pin.

set -euo pipefail

case "${1:-}" in
  '' | trunk) ;;
  *) echo "usage: ci-scope.sh [trunk]" >&2; exit 2 ;;
esac

dotnet=false
docker=false
migrations=false
browser=false
seen=false

while IFS= read -r path || [ -n "$path" ]; do
  path=${path%$'\r'}
  [ -n "$path" ] || continue
  seen=true

  # Not anchored to the end or the start, so a path git quoted still matches.
  case "$path" in
    *src/*/Migrations/* | *src/*ContractStep* | *containers/hatch-db/* | *scripts/old-code-check.cs* | *.github/*)
      migrations=true; dotnet=true ;;
  esac

  case "$path" in
    # Help pages a browser test opens.
    src/Hatch.Web/apps/hatch/docs/environment-variables.md | \
    src/Hatch.Web/apps/hatch/docs/hatch-in-slack.md | \
    src/Hatch.Web/apps/hatch/docs/peck.md | \
    src/Hatch.Web/apps/hatch/docs/the-runner.md | \
    src/Hatch.Web/apps/hatch/docs/troubleshooting.md)
      browser=true ;;
    # The other help pages, the public site, unit tests, the command line tool,
    # its image and the documents: nothing a browser test draws.
    src/Hatch.Web/apps/hatch/docs/*.md | src/Hatch.Web/apps/site/* | \
    src/Hatch.Web/*.test.ts | src/Hatch.Web/*.test.tsx | \
    src/Hatch.Cli/* | src/Hatch.Cli.Tests/* | containers/hatch-runner/* | docs/*) ;;
    */*) browser=true ;;
    *.md | LICENSE) ;;
    *) browser=true ;;
  esac

  case "$path" in
    # --- Web files and docs that a .NET build or test reads -----------------

    # Hatch.Api.csproj builds these three apps and the shared packages into
    # wwwroot ahead of every build, so the api legs compile them, and tests such
    # as SwaggerPaletteTests serve what they produce. Also its npm install.
    src/Hatch.Web/apps/auth/* | src/Hatch.Web/apps/chrome/* | src/Hatch.Web/apps/peck/* | src/Hatch.Web/packages/*)
      dotnet=true ;;
    src/Hatch.Web/package.json | src/Hatch.Web/package-lock.json | src/Hatch.Web/vite-plugin-hatch-revision.mts)
      dotnet=true ;;
    # ShippedRecipesTests.NodeDefaultIsTheMajorInNvmrc.
    src/Hatch.Web/.nvmrc)
      dotnet=true ;;
    # The docs pages: CliReferenceDocsTests, ApiReferenceDocsTests,
    # DocsContractTests, ReadinessScaleTests and ScanTallyTests each open one.
    src/Hatch.Web/apps/hatch/docs/*)
      dotnet=true ;;
    # RunnerFailureMessagesTests.EachAdviceSentence_IsTheOneTheRunnersPageGives.
    src/Hatch.Web/apps/hatch/src/lib/runnerFailureRows.ts)
      dotnet=true ;;
    # ReadinessMessageTests reads the words the page and the chat post share.
    src/Hatch.Web/apps/hatch/src/lib/readinessWords.fixture.json)
      dotnet=true ;;
    # DocsIndexTests checks the index and the headings of this file.
    docs/hatch.md)
      dotnet=true ;;
    # UnsafeMigrationTests names it in what it says a migration broke.
    docs/migrations.md)
      dotnet=true ;;
    # PromptTests asserts the prompt a session gets names this page.
    docs/hatch-planning.md)
      dotnet=true ;;

    # --- Web files and docs nothing .NET reads ------------------------------
    src/Hatch.Web/* | docs/* ) ;;

    # --- Built and tested by .NET, never by the runner image ---------------
    # The image publishes src/Hatch.Cli and, through it, src/Hatch.Contracts, and
    # nothing else; CiScopeTests reads the project references and the Dockerfile
    # to keep that true.
    src/Hatch.Api/* | src/Hatch.Api.Tests/* | src/Hatch.Cli.Tests/* | containers/hatch-db/* | scripts/*)
      dotnet=true ;;

    */*) dotnet=true; docker=true ;;      # anywhere else but the root
    *.md) ;;                              # a root document: README.md and the like
    *) dotnet=true; docker=true ;;        # any other root file
  esac
done

if [ "$seen" = false ]; then
  dotnet=true
  docker=true
  migrations=true
  browser=true
fi

if [ "${1:-}" = trunk ]; then
  dotnet=true
  migrations=true
  browser=true
fi

printf 'dotnet=%s\ndocker=%s\nmigrations=%s\nbrowser=%s\n' "$dotnet" "$docker" "$migrations" "$browser"
